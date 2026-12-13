using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace EcommerceMiddleware.Tests;

public class AccountTests(ShopApp app) : IClassFixture<ShopApp>
{
    // Generated per run: no credentials (even fake ones) live in the source.
    // Satisfies Identity's default policy: upper, lower, digit and symbol.
    private static readonly string Password = "Tp-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

    // 1x1 transparent PNG
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static MultipartFormDataContent SignUpForm(string email, string? userName = null, byte[]? photo = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(email), "Email" },
            { new StringContent(Password), "Password" }
        };
        if (userName != null) form.Add(new StringContent(userName), "UserName");
        if (photo != null)
        {
            var file = new ByteArrayContent(photo);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "ProfilePhoto", "avatar.png");
        }
        return form;
    }

    private async Task<string> LoginAsync(HttpClient client, string email, CancellationToken ct)
    {
        var login = await client.PostAsJsonAsync("/api/DataTransfer/login", new { email, password = Password }, ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("return_token").GetString()!;
    }

    // Regression: sign-up returned 400 "The ProfilePhoto field is required" unless a photo was attached.
    [Fact]
    public async Task Sign_up_works_with_only_email_and_password()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();

        var register = await client.PostAsync("/api/DataTransfer/register", SignUpForm("no-photo@test.example"), ct);
        Assert.True(register.StatusCode == HttpStatusCode.OK, await register.Content.ReadAsStringAsync(ct));

        Assert.False(string.IsNullOrEmpty(await LoginAsync(client, "no-photo@test.example", ct)));
    }

    [Fact]
    public async Task Sign_up_with_a_profile_photo_still_works()
    {
        var ct = TestContext.Current.CancellationToken;
        var register = await app.CreateClient().PostAsync("/api/DataTransfer/register",
            SignUpForm("with-photo@test.example", userName: "withphoto", photo: TinyPng), ct);
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
    }

    // Same root cause: every UpdateProfileModel field was implicitly required, so partial updates got a 400.
    [Fact]
    public async Task Profile_can_be_updated_one_field_at_a_time()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync("/api/DataTransfer/register", SignUpForm("partial@test.example"), ct)).StatusCode);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync(client, "partial@test.example", ct));
        var update = await client.PutAsJsonAsync("/api/DataTransfer/update-profile", new { userName = "partial-renamed" }, ct);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
    }
}
