using EcommerceMiddleware.Config;
using EcommerceMiddleware.Services.Catalog;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Secrets in production are mounted as files (Docker secrets), one file per key, e.g.
// /run/secrets/ConnectionStrings__DefaultConnection. They never appear in environment variables.
builder.Configuration.AddKeyPerFile(
    builder.Configuration["SecretsPath"] ?? "/run/secrets", optional: true, reloadOnChange: false);

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;                     // don't advertise the server software
    k.Limits.MaxRequestBodySize = 4 * 1024 * 1024; // 2 MB profile photo + form overhead
});

// ---------- Database ----------
// PostgreSQL whenever a connection string is configured. Without one, Development and tests use an
// in-memory database; any other environment refuses to start rather than silently losing data.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
var useInMemory = string.IsNullOrWhiteSpace(connectionString);
if (useInMemory && !(builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")))
    throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required outside Development.");

builder.Services.AddDbContext<EcommerceDbContext>(options =>
{
    if (useInMemory) options.UseInMemoryDatabase("ShopDevelopment");
    else options.UseNpgsql(connectionString, npg => npg.EnableRetryOnFailure(3));
});

// ---------- Identity ----------
builder.Services.AddIdentity<User, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;      // email is the login identifier
        options.Password.RequiredLength = 10;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<EcommerceDbContext>()
    .AddDefaultTokenProviders();

// Password-reset tokens and other protected payloads use Data Protection keys. In a container they must
// live on a volume, otherwise every restart invalidates outstanding reset links.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("ecommerce-middleware");
if (!string.IsNullOrWhiteSpace(keysPath))
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

// ---------- Authentication ----------
// Fails fast at startup if the signing key is missing/weak (see DefaultConfigs.GetJwtSigningKey).
var jwtSigningKey = DefaultConfigs.GetJwtSigningKey(builder.Configuration);

// AddIdentity() makes the Identity cookie the default scheme, so JWT must be set explicitly
// as the authenticate/challenge scheme or [Authorize] would ignore bearer tokens.
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // keep "sub"/"role" as issued
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
            ValidAudience = builder.Configuration["JwtSettings:Audience"],
            IssuerSigningKey = jwtSigningKey,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtRegisteredClaimNames.Sub,
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

// ---------- CORS ----------
// Only origins listed in Cors:AllowedOrigins may call the API from a browser.
var allowedOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .Where(o => !string.IsNullOrWhiteSpace(o)).ToArray();
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        if (allowedOrigins.Length > 0)
            policy.WithOrigins(allowedOrigins).AllowAnyMethod().AllowAnyHeader();
        // With no origins configured, no cross-origin browser calls are allowed.
    });
});

// ---------- Reverse proxy ----------
// Behind Caddy the client's real IP and scheme arrive in X-Forwarded-* headers. Only the proxy's network
// is trusted to set them; without this every visitor shares one rate-limit bucket.
var behindProxy = builder.Configuration.GetValue<bool>("ReverseProxy:Enabled");
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var cidr in builder.Configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [])
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
});

// ---------- Rate limiting ----------
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    static string ClientIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // Auth endpoints (login/register/refresh/forgot-password): 10 per minute per client IP.
    var authPermits = builder.Configuration.GetValue("RateLimiting:AuthPermitsPerMinute", 10);
    options.AddPolicy(DefaultConfigs.AUTH_RATE_LIMIT_POLICY, ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = authPermits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    // Everything else: a generous per-IP ceiling against scraping and floods.
    var globalPermits = builder.Configuration.GetValue("RateLimiting:GlobalPermitsPerMinute", 1200);
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = globalPermits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

// ---------- Catalog ----------
// Suppliers are called by one background refresh (every Catalog:RefreshMinutes), never by a request.
// Standard resilience: per-attempt timeout, retries with backoff, circuit breaker.
builder.Services.AddHttpClient(VendorCatalogClient.HttpClientName, c => c.DefaultRequestHeaders.UserAgent.ParseAdd("EcommerceMiddleware/1.0"))
    .AddStandardResilienceHandler();
builder.Services.AddSingleton<VendorCatalogClient>();
builder.Services.AddSingleton<CatalogStore>();
builder.Services.AddSingleton<CatalogUpdater>();
builder.Services.AddHostedService<CatalogRefreshService>();

// ---------- Health ----------
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"])
    .AddDbContextCheck<EcommerceDbContext>("database")
    .AddCheck<CatalogHealthCheck>("catalog");

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();
}

var app = builder.Build();

// ---------- Database setup ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<EcommerceDbContext>();
    if (useInMemory)
        db.Database.EnsureCreated();
    else if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
        await db.Database.MigrateAsync(); // single-instance deployment: simplest safe option
}

// ---------- Pipeline ----------
if (behindProxy) app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    // Swagger exposes the full API surface - Development only.
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseExceptionHandler(); // JSON problem details, never a stack trace
    // Behind Caddy, TLS and HSTS are handled at the proxy (and health probes arrive over plain HTTP).
    if (!behindProxy) app.UseHsts();
}

if (!behindProxy) app.UseHttpsRedirection();

app.UseRouting();
app.UseCors("Frontend");      // must run before auth so preflight requests aren't rejected
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Probes for Docker and Caddy (the public site blocks these paths).
app.MapHealthChecks("/health").DisableRateLimiting();
app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = r => r.Tags.Contains("live") }).DisableRateLimiting();
app.MapControllers();

app.Run();

// Lets the integration tests start the app with WebApplicationFactory<Program>.
public partial class Program;
