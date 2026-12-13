using EcommerceMiddleware.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using static EcommerceMiddleware.Models.PaymentModel;

public class EcommerceDbContext : IdentityDbContext<User>
{

    public EcommerceDbContext(DbContextOptions<EcommerceDbContext> options) : base(options)
    {
    }
    public DbSet<Product> Products { get; set; }
    public DbSet<Order> Orders { get; set; }
    public DbSet<OrderItem> OrderItems { get; set; }
    public DbSet<Payment> Payments { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }

    // PostgreSQL 'timestamp with time zone' only accepts UTC: normalise every DateTime on the way in
    // and mark it UTC on the way out.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        v => ToUtc(v), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcDateTimeConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? ToUtc(v.Value) : v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

    private static DateTime ToUtc(DateTime v) => v.Kind switch
    {
        DateTimeKind.Utc => v,
        DateTimeKind.Local => v.ToUniversalTime(),
        _ => DateTime.SpecifyKind(v, DateTimeKind.Utc)
    };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrderItem>()
            .Property(o => o.Price)
            .HasColumnType("decimal(18, 2)");

        modelBuilder.Entity<OrderItem>()
       .HasOne(oi => oi.Product)           // Configuring the Product relationship
       .WithMany()                          // If Product has a collection of OrderItems, use WithMany(p => p.OrderItems)
       .HasForeignKey(oi => oi.ProductId)
       .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Payment>()
            .Property(p => p.Amount)
            .HasColumnType("decimal(18, 2)");

        modelBuilder.Entity<Order>()
            .Property(o => o.TotalAmount)
            .HasColumnType("decimal(18, 2)");

        modelBuilder.Entity<Product>()
            .Property(p => p.Price)
            .HasColumnType("decimal(18, 2)");

        modelBuilder.Entity<ConditionPrice>()
           .Property(cp => cp.Price)
           .HasColumnType("decimal(18, 2)");

        modelBuilder.Entity<Product>()
            .Property(p => p.Rating)
            .HasColumnType("float");

        modelBuilder.Entity<SourceData>().Ignore(sd => sd.ExtraFields);

        modelBuilder.Entity<ConditionPrice>().HasNoKey();
        modelBuilder.Entity<SourceData>().HasNoKey();

        modelBuilder.Entity<RefreshToken>(rt =>
        {
            rt.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            rt.HasIndex(t => t.TokenHash).IsUnique();
            rt.Property(t => t.ReplacedByTokenHash).HasMaxLength(64);
            rt.Ignore(t => t.IsActive);
            rt.HasOne(t => t.User)
              .WithMany()
              .HasForeignKey(t => t.UserId)
              .OnDelete(DeleteBehavior.Cascade);
        });


        base.OnModelCreating(modelBuilder);
    }

}


// public DbSet<User> Users { get; set; }
// public DbSet<Product> Products { get; set; }
//// public DbSet<Cart> Carts { get; set; }
// public DbSet<Order> Orders { get; set; }
//// public DbSet<Payment> Payments { get; set; }
