using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ratisparapi.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFactory api)
{
    [SqlServerFact]
    public async Task Duplicate_registration_is_rejected()
    {
        var user = await api.CreateUserAsync("dup");
        var response = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = user.Email, userName = "another_name1", password = "Str0ng!Pass", firstName = "X", dateOfBirth = "1990-01-01", gender = "Man",
            acceptedTermsVersion = "1.0", acceptedPrivacyVersion = "1.0", consentToSensitiveDataProcessing = false, consentToMarketing = false
        }, ApiFactory.Json);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [SqlServerFact]
    public async Task Underage_registration_is_rejected()
    {
        var dob = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-17).ToString("yyyy-MM-dd");
        var response = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = $"teen_{Guid.NewGuid():N}@example.com", userName = "teen_user1", password = "Str0ng!Pass", firstName = "T", dateOfBirth = dob, gender = "Man",
            acceptedTermsVersion = "1.0", acceptedPrivacyVersion = "1.0", consentToSensitiveDataProcessing = false, consentToMarketing = false
        }, ApiFactory.Json);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SqlServerFact]
    public async Task Invalid_login_returns_401_without_revealing_the_account()
    {
        var user = await api.CreateUserAsync("login");
        var wrong = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new { login = user.Email, password = "Wrong!Pass1" }, ApiFactory.Json);
        var unknown = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new { login = "nobody@example.com", password = "Wrong!Pass1" }, ApiFactory.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        var a = await wrong.Content.ReadFromJsonAsync<JsonElement>();
        var b = await unknown.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(a.GetProperty("code").GetString(), b.GetProperty("code").GetString());
    }

    [SqlServerFact]
    public async Task Refresh_token_rotates_and_reuse_revokes_the_session()
    {
        var user = await api.CreateUserAsync("refresh");
        var client = api.CreateClient();

        var first = await client.PostAsJsonAsync("/api/v1/auth/refresh-token", new { refreshToken = user.RefreshToken }, ApiFactory.Json);
        first.EnsureSuccessStatusCode();
        var rotated = (await first.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json)).GetProperty("data");
        var newRefresh = rotated.GetProperty("refreshToken").GetString();
        Assert.NotEqual(user.RefreshToken, newRefresh);

        await Task.Delay(TimeSpan.FromSeconds(11)); // beyond the reuse grace window
        var reuse = await client.PostAsJsonAsync("/api/v1/auth/refresh-token", new { refreshToken = user.RefreshToken }, ApiFactory.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.Equal("TOKEN_REUSED", (await reuse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // The whole session is revoked: the rotated token no longer works either.
        var afterRevoke = await client.PostAsJsonAsync("/api/v1/auth/refresh-token", new { refreshToken = newRefresh }, ApiFactory.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
    }

    [SqlServerFact]
    public async Task Protected_endpoints_require_a_valid_token_and_staff_endpoints_require_a_role()
    {
        var anonymous = await api.CreateClient().GetAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var forged = api.CreateClient();
        forged.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4In0.invalid");
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/v1/users/me")).StatusCode);

        var user = await api.CreateUserAsync("plain");
        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync("/api/v1/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.GetAsync("/api/v1/admin/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.GetAsync("/api/v1/admin/dashboard")).StatusCode);
    }

    [SqlServerFact]
    public async Task Logout_revokes_the_access_token_session()
    {
        var user = await api.CreateUserAsync("logout");
        (await user.Client.PostAsJsonAsync("/api/v1/auth/logout", new { }, ApiFactory.Json)).EnsureSuccessStatusCode();
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.Client.GetAsync("/api/v1/users/me")).StatusCode);
    }
}
