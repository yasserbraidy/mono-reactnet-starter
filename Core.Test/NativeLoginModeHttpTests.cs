using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OtpNet;
using Core.Application.Features.Account.Commands.ConfirmMfa;
using Core.Application.Features.Account.Commands.EnableMfa;
using Core.Domain.Identity;
using Core.Infrastructure.Identity;
using Core.Test.Infrastructure;
using Xunit;

namespace Core.Test;

/// <summary>
/// Native login mode (<c>X-Client: native</c>) through the REAL <c>Core.Api</c> pipeline (see <see cref="ApiHost"/>),
/// with a cookie-less <see cref="HttpClient"/> so every cookie is read and sent by hand. A native request gets the
/// refresh token in the body and no cookie, and sends it back in the body; a web request (no header, or a header sent
/// together with an <c>Origin</c>, which a browser always adds) behaves exactly as before. The token rules themselves
/// (rotate on use, reuse revokes every session, lockout, MFA challenge) live in the handlers and are not duplicated:
/// these tests show they still hold through each mode.
/// </summary>
[Collection("Integration")]
public sealed class NativeLoginModeHttpTests(PgContainerFixture pg) : IntegrationTestBase(pg)
{
    private const string Password = "Str0ng!Passw0rd#1";
    private const string CookieName = "refresh_token";

    private static readonly PasswordHasher StaticPasswordHasher = new();

    private static readonly (string, string) HighAuthLimit = ("RateLimiting__Auth__PermitLimit", "1000");

    // ── Native login ──────────────────────────────────────────────────────────

    /// <summary>Native login returns the refresh token in the body, next to the access token, and sets no cookie at all.</summary>
    [Fact]
    public async Task Native_login_returns_the_refresh_token_in_the_body_and_sets_no_cookie()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);

        var response = await PostAsync(client, "/api/v1/auth/login", new { identifier = user.Email, password = Password }, native: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(SetCookie(response));
        var payload = await PayloadAsync(response);
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("accessToken").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("refreshToken").GetString()));
    }

    /// <summary>The web path is unchanged: an HttpOnly cookie carries the refresh token and the body has no refreshToken property.</summary>
    [Fact]
    public async Task Web_login_still_sets_the_cookie_and_returns_no_refresh_token_in_the_body()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);

        var response = await PostAsync(client, "/api/v1/auth/login", new { identifier = user.Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = SetCookie(response);
        Assert.NotNull(cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        var payload = await PayloadAsync(response);
        Assert.False(payload.TryGetProperty("refreshToken", out _), "the web body must never carry the refresh token");
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("accessToken").GetString()));
    }

    /// <summary>
    /// A browser always sends an Origin header on a POST, so X-Client: native together with Origin is treated as a web
    /// request: cookie set, no refresh token in the body. CORS is not what stops this (it allows any header).
    /// </summary>
    [Fact]
    public async Task A_request_with_an_origin_header_never_gets_native_mode()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);

        var response = await PostAsync(client, "/api/v1/auth/login", new { identifier = user.Email, password = Password },
            native: true, origin: "https://evil.example");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(SetCookie(response));
        Assert.False((await PayloadAsync(response)).TryGetProperty("refreshToken", out _));
    }

    // ── Refresh ───────────────────────────────────────────────────────────────

    /// <summary>Native refresh takes the token from the body, answers a new one in the body (no cookie) and the old one stops working.</summary>
    [Fact]
    public async Task Native_refresh_rotates_the_token_and_the_old_one_fails()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var first = await NativeLoginAsync(client, user);

        var refreshed = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = first.Refresh }, native: true);

        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Null(SetCookie(refreshed));
        var payload = await PayloadAsync(refreshed);
        var second = payload.GetProperty("refreshToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(second));
        Assert.NotEqual(first.Refresh, second);

        var replay = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = first.Refresh }, native: true);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var next = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = second }, native: true);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }

    /// <summary>The reuse check still fires in native mode: a rotated-out token coming back after the grace window revokes every session of the user.</summary>
    [Fact]
    public async Task Reusing_a_rotated_out_token_after_the_grace_window_revokes_every_session()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var first = await NativeLoginAsync(client, user);
        var secondDevice = await NativeLoginAsync(client, user);

        var rotated = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = first.Refresh }, native: true);
        var current = (await PayloadAsync(rotated)).GetProperty("refreshToken").GetString();

        // Move the rotation 1 minute into the past, out of the 10 second grace window.
        await using (var db = SeedDb())
        {
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE \"RefreshTokens\" SET \"RevokedAt\" = \"RevokedAt\" - interval '1 minute' WHERE \"UserId\" = {0} AND \"RevokedAt\" IS NOT NULL", user.Id);
        }

        var reuse = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = first.Refresh }, native: true);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        // Every session of the user is now dead: the newest token of this device and the token of the other device.
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = current }, native: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = secondDevice.Refresh }, native: true)).StatusCode);
    }

    /// <summary>Native refresh never reads the cookie: a valid cookie with no token in the body is refused.</summary>
    [Fact]
    public async Task Native_refresh_never_reads_the_cookie()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var web = await WebLoginAsync(client, user);

        var response = await PostAsync(client, "/api/v1/auth/refresh", new { }, native: true, cookie: web.Cookie);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(SetCookie(response));
        // ... and the web session behind that cookie was not touched.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, "/api/v1/auth/refresh", new { }, cookie: web.Cookie)).StatusCode);
    }

    /// <summary>Web refresh is as before: the cookie wins over a body token, a new cookie is set, the body has no refresh token.</summary>
    [Fact]
    public async Task Web_refresh_still_uses_the_cookie_and_sets_a_new_one()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var web = await WebLoginAsync(client, user);

        var response = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = "ignored-because-the-cookie-wins" }, cookie: web.Cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = SetCookie(response);
        Assert.NotNull(cookie);
        Assert.NotEqual(web.Cookie, CookieValue(cookie!));
        Assert.False((await PayloadAsync(response)).TryGetProperty("refreshToken", out _));
    }

    /// <summary>A wrong token and a missing token answer the same generic 401 (code and message), in native and in web mode.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Wrong_and_missing_tokens_give_the_same_generic_401(bool native)
    {
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);

        var wrong = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = "not-a-real-token" }, native: native);
        var missing = await PostAsync(client, "/api/v1/auth/refresh", new { }, native: native);

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Null(SetCookie(wrong));
        var wrongBody = await ErrorAsync(wrong);
        var missingBody = await ErrorAsync(missing);
        Assert.Equal("Auth.InvalidRefreshToken", wrongBody.Code);
        Assert.Equal(wrongBody, missingBody);
    }

    // ── Logout ────────────────────────────────────────────────────────────────

    /// <summary>Native logout takes the token from the body, revokes it, touches no cookie, and the token no longer refreshes.</summary>
    [Fact]
    public async Task Native_logout_revokes_the_token()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var session = await NativeLoginAsync(client, user);

        var logout = await PostAsync(client, "/api/v1/auth/logout", new { refreshToken = session.Refresh }, native: true);

        Assert.True(logout.IsSuccessStatusCode, $"logout answered {(int)logout.StatusCode}");
        Assert.Null(SetCookie(logout));
        var after = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = session.Refresh }, native: true);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    /// <summary>Web logout still revokes the cookie token and clears the cookie.</summary>
    [Fact]
    public async Task Web_logout_still_clears_the_cookie()
    {
        var user = await SeedUserAsync();
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var web = await WebLoginAsync(client, user);

        var logout = await PostAsync(client, "/api/v1/auth/logout", new { }, cookie: web.Cookie);

        Assert.True(logout.IsSuccessStatusCode);
        Assert.NotNull(SetCookie(logout));
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(client, "/api/v1/auth/refresh", new { }, cookie: web.Cookie)).StatusCode);
    }

    // ── MFA ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// The MFA challenge path in native mode: login answers the challenge (no tokens, no cookie), and verify then answers
    /// the tokens in the body with no cookie. The challenge itself is unchanged.
    /// </summary>
    [Fact]
    public async Task Native_mfa_challenge_path_returns_the_refresh_token_in_the_body()
    {
        var user = await SeedUserAsync();
        var recoveryCode = await EnableTotpAndGetRecoveryCodeAsync(user);
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);

        var login = await PostAsync(client, "/api/v1/auth/login", new { identifier = user.Email, password = Password }, native: true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Null(SetCookie(login));
        var challenge = await PayloadAsync(login);
        Assert.False(challenge.TryGetProperty("refreshToken", out _));
        Assert.False(challenge.TryGetProperty("accessToken", out _));
        var challengeToken = challenge.GetProperty("mfaChallengeToken").GetString();

        var verify = await PostAsync(client, "/api/v1/auth/mfa/verify", new { challengeToken, code = recoveryCode }, native: true);

        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        Assert.Null(SetCookie(verify));
        var payload = await PayloadAsync(verify);
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("accessToken").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("refreshToken").GetString()));
    }

    /// <summary>The MFA verify answer of a web client is unchanged: cookie, and no refresh token in the body.</summary>
    [Fact]
    public async Task Web_mfa_verify_still_sets_the_cookie()
    {
        var user = await SeedUserAsync();
        var recoveryCode = await EnableTotpAndGetRecoveryCodeAsync(user);
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);

        var login = await PostAsync(client, "/api/v1/auth/login", new { identifier = user.Email, password = Password });
        var challengeToken = (await PayloadAsync(login)).GetProperty("mfaChallengeToken").GetString();
        var verify = await PostAsync(client, "/api/v1/auth/mfa/verify", new { challengeToken, code = recoveryCode });

        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        Assert.NotNull(SetCookie(verify));
        Assert.False((await PayloadAsync(verify)).TryGetProperty("refreshToken", out _));
    }

    // ── Switch workspace ──────────────────────────────────────────────────────

    /// <summary>
    /// switch-workspace rotates the refresh token like refresh does, so native mode covers it too: the new token comes back
    /// in the body (no cookie), otherwise a native client would lose its session when it switches workspace.
    /// </summary>
    [Fact]
    public async Task Native_switch_workspace_rotates_the_token_in_the_body()
    {
        var user = await SeedUserAsync();
        var second = new Workspace { Id = Guid.NewGuid(), Name = $"ws2-{Uid()}" };
        await using (var db = SeedDb())
        {
            db.Workspaces.Add(second);
            db.WorkspaceMemberships.Add(new WorkspaceMembership
            {
                Id = Guid.NewGuid(), UserId = user.Id, WorkspaceId = second.Id, RoleId = UserRoleId, IsActive = true, JoinedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var session = await NativeLoginAsync(client, user);

        var response = await PostAsync(client, "/api/v1/auth/switch-workspace", new { workspaceId = second.Id, refreshToken = session.Refresh }, native: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(SetCookie(response));
        var rotated = (await PayloadAsync(response)).GetProperty("refreshToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(rotated));
        Assert.NotEqual(session.Refresh, rotated);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = session.Refresh }, native: true)).StatusCode);
    }

    // ── Revoke all sessions ───────────────────────────────────────────────────

    /// <summary>
    /// Revoke-all gives the caller a new session. A native platform admin must get its refresh token in the body (no
    /// cookie) and be able to refresh with it, otherwise the command would sign them out too.
    /// </summary>
    [Fact]
    public async Task Native_revoke_all_returns_a_working_refresh_token_in_the_body()
    {
        var admin = await SeedUserAsync(platformAdmin: true);
        await using var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit);
        using var client = NewClient(api);
        var session = await NativeLoginAsync(client, admin);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/platform/sessions/revoke-all")
        {
            Content = JsonContent.Create(new { password = Password }),
        };
        request.Headers.Add("X-Client", "native");
        request.Headers.Add("Authorization", $"Bearer {session.Access}");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(SetCookie(response));
        var refreshToken = (await PayloadAsync(response)).GetProperty("refreshToken").GetString();
        var refreshed = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken }, native: true);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
    }

    // ── Logs ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// With logging at Debug (the most verbose level), a native login, a native refresh and a native logout leave the refresh
    /// tokens out of the log files. The file must hold the request lines, so the check cannot pass on an empty log.
    /// </summary>
    [Fact]
    public async Task The_refresh_token_never_appears_in_the_log_output()
    {
        var user = await SeedUserAsync();
        var logDirectory = Path.Combine(Path.GetTempPath(), "core-test-native-logs", Guid.NewGuid().ToString("N"));
        var tokens = new List<string>();

        await using (var api = await ApiHost.StartAsync(pg.ConnectionString, HighAuthLimit,
            ("Serilog__MinimumLevel__Default", "Debug"),
            ("Serilog__WriteTo__1__Args__path", Path.Combine(logDirectory, "log.txt"))))
        {
            using var client = NewClient(api);
            var session = await NativeLoginAsync(client, user);
            tokens.Add(session.Refresh);
            var refreshed = await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = session.Refresh }, native: true);
            var next = (await PayloadAsync(refreshed)).GetProperty("refreshToken").GetString()!;
            tokens.Add(next);
            await PostAsync(client, "/api/v1/auth/refresh", new { refreshToken = session.Refresh }, native: true); // a replayed token is logged too
            await PostAsync(client, "/api/v1/auth/logout", new { refreshToken = next }, native: true);
        }

        var logs = string.Concat(Directory.GetFiles(logDirectory, "log*.txt").Select(ReadShared));
        Assert.Contains("Request LoginQuery succeeded", logs);
        Assert.Contains("Request RefreshCommand", logs);
        foreach (var token in tokens)
            Assert.DoesNotContain(token, logs);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static HttpClient NewClient(ApiHost api)
        => new(new SocketsHttpHandler { UseCookies = false }) { BaseAddress = api.Client.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };

    private static Task<HttpResponseMessage> PostAsync(
        HttpClient client, string url, object body, bool native = false, string? cookie = null, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (native) request.Headers.Add("X-Client", "native");
        if (cookie is not null) request.Headers.Add("Cookie", $"{CookieName}={cookie}");
        if (origin is not null) request.Headers.Add("Origin", origin);
        return client.SendAsync(request);
    }

    private static string? SetCookie(HttpResponseMessage response)
        => response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith($"{CookieName}=", StringComparison.Ordinal))
            : null;

    private static string CookieValue(string setCookie) => setCookie[(CookieName.Length + 1)..].Split(';')[0];

    private static async Task<JsonElement> PayloadAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("payload").Clone();
    }

    private static async Task<(string? Code, string? Message)> ErrorAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        return (root.GetProperty("code").GetString(), root.TryGetProperty("message", out var m) ? m.GetString() : null);
    }

    private static async Task<(string Access, string Refresh)> NativeLoginAsync(HttpClient client, User user)
    {
        var response = await PostAsync(client, "/api/v1/auth/login", new { identifier = user.Email, password = Password }, native: true);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await PayloadAsync(response);
        return (payload.GetProperty("accessToken").GetString()!, payload.GetProperty("refreshToken").GetString()!);
    }

    private static async Task<(string Access, string Cookie)> WebLoginAsync(HttpClient client, User user)
    {
        var response = await PostAsync(client, "/api/v1/auth/login", new { identifier = user.Email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await PayloadAsync(response);
        return (payload.GetProperty("accessToken").GetString()!, CookieValue(SetCookie(response)!));
    }

    /// <summary>Turns authenticator-app MFA on for the user through the real commands and returns one recovery code.</summary>
    private async Task<string> EnableTotpAndGetRecoveryCodeAsync(User user)
    {
        await using var enableCtx = As(user.Id, user.Email);
        var enable = await enableCtx.Sender.Send(new EnableMfaCommand(MfaChannel.Totp));
        Assert.True(enable.IsSuccess, enable.IsSuccess ? "" : enable.Error.Message);

        await using var confirmCtx = As(user.Id, user.Email);
        var code = new Totp(Base32Encoding.ToBytes(enable.Value!.Secret!)).ComputeTotp();
        var confirm = await confirmCtx.Sender.Send(new ConfirmMfaCommand(MfaChannel.Totp, code));
        Assert.True(confirm.IsSuccess, confirm.IsSuccess ? "" : confirm.Error.Message);
        return confirm.Value!.RecoveryCodes[0];
    }

    private async Task<User> SeedUserAsync(bool platformAdmin = false)
    {
        var userId = Guid.NewGuid();
        var workspace = new Workspace { Id = Guid.NewGuid(), Name = $"ws-{Uid()}" };
        var user = new User
        {
            Id = userId,
            Email = $"native-{Uid()}@test.local",
            FirstName = "Native",
            PasswordHash = StaticPasswordHasher.HashPassword(Password),
            IsActive = true,
            EmailVerified = true,
            IsPlatformAdmin = platformAdmin,
            LastWorkspaceId = workspace.Id,
            Mfa = new MfaSettings { UserId = userId },
            Notifications = new NotificationSettings { UserId = userId },
        };

        await using var db = SeedDb();
        db.Workspaces.Add(workspace);
        db.Users.Add(user);
        db.WorkspaceMemberships.Add(new WorkspaceMembership
        {
            Id = Guid.NewGuid(), UserId = userId, WorkspaceId = workspace.Id, RoleId = UserRoleId, IsActive = true, JoinedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return user;
    }
}
