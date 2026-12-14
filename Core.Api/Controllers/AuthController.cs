using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Core.Api.Common;
using Core.Api.Common.Mapping;
using Core.Application.Common;
using Core.Application.Features.Auth.Commands.CancelMfaReset;
using Core.Application.Features.Auth.Commands.ForgotPassword;
using Core.Application.Features.Auth.Commands.Logout;
using Core.Application.Features.Auth.Commands.Refresh;
using Core.Application.Features.Auth.Commands.Register;
using Core.Application.Features.Auth.Commands.RequestMfaReset;
using Core.Application.Features.Auth.Commands.ResetPasswordWithCode;
using Core.Application.Features.Auth.Commands.SendMfaCode;
using Core.Application.Features.Auth.Commands.SignInWithGoogle;
using Core.Application.Features.Auth.Commands.SwitchWorkspace;
using Core.Application.Features.Auth.Commands.VerifyEmail;
using Core.Application.Features.Auth.Commands.VerifyMfa;
using Core.Application.Features.Auth.Queries.GetMfaResetStatus;
using Core.Application.Features.Auth.Queries.GetMyWorkspaces;
using Core.Application.Features.Auth.Queries.Login;
using Core.Domain.Identity;

namespace Core.Api.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public sealed class AuthController : ControllerBase
{
    private const string RefreshTokenCookieName = "refresh_token";
    private readonly IMediator _mediator;
    private readonly IWebHostEnvironment _env;

    public AuthController(IMediator mediator, IWebHostEnvironment env)
    {
        _mediator = mediator;
        _env = env;
    }

    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(RegisterCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return this.ToActionResult(result);
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginQuery query, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(query, cancellationToken);
        if (!result.IsSuccess)
        {
            return this.ToActionResult(result);
        }

        if (result.Value!.RequiresMfa)
        {
            return this.ToActionResult(Result<MfaChallengeResponse>.Success(
                new MfaChallengeResponse(
                    result.Value!.MfaChallengeToken!,
                    result.Value.AvailableChannels!,
                    result.Value.PreferredChannel!.Value)));
        }

        return TokenResult(result.Value!);
    }

    /// <summary>
    /// Signs in (or signs up) with a Google ID token from Google Identity Services. Same answer as <c>login</c>: an
    /// access token plus the refresh cookie, or an MFA challenge when the account has MFA (never skipped).
    /// 403 <c>Feature.Disabled</c> while no Google client id is configured.
    /// </summary>
    [HttpPost("external/google")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> SignInWithGoogle(SignInWithGoogleCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess)
        {
            return this.ToActionResult(result);
        }

        if (result.Value!.RequiresMfa)
        {
            return this.ToActionResult(Result<MfaChallengeResponse>.Success(
                new MfaChallengeResponse(
                    result.Value!.MfaChallengeToken!,
                    result.Value.AvailableChannels!,
                    result.Value.PreferredChannel!.Value)));
        }

        return TokenResult(result.Value!);
    }

    /// <summary>
    /// Lost every second factor: asks for the delayed self-service MFA reset (Plan.md Phase 8). Always 200 whether or not the
    /// account exists or is eligible; 403 <c>Feature.Disabled</c> while email is not active (the challenge screen hides the
    /// option then, from the public <c>GET /settings</c> flag <c>mfaResetByEmail</c>). An eligible request emails a cancel link at once.
    /// </summary>
    [HttpPost("mfa/reset/request")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> RequestMfaReset(RequestMfaResetCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>Where a pending reset stands, by the token from the email (POST so the token stays out of URLs and logs).</summary>
    [HttpPost("mfa/reset/status")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> GetMfaResetStatus(GetMfaResetStatusQuery query, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(query, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>Cancels a pending reset with the token from the email; works any time before it takes effect.</summary>
    [HttpPost("mfa/reset/cancel")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> CancelMfaReset(CancelMfaResetCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return this.ToActionResult(result);
    }

    [HttpPost("mfa/send-code")]
    [EnableRateLimiting("mfa-send-code")]
    public async Task<IActionResult> SendMfaCode(SendMfaCodeCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return this.ToActionResult(result);
    }

    [HttpPost("mfa/verify")]
    [EnableRateLimiting("mfa-verify")]
    public async Task<IActionResult> VerifyMfa(VerifyMfaCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess)
        {
            return this.ToActionResult(result);
        }

        return TokenResult(result.Value!);
    }

    /// <summary>
    /// Rotates the refresh token. Web: the HttpOnly cookie (or, without a cookie, the body) holds it and the new one is
    /// set as a cookie. Native (<c>X-Client: native</c>, see <see cref="NativeClientMode"/>): the token is read from the
    /// body only, never from a cookie, and the new one is returned in the body with no cookie.
    /// </summary>
    [HttpPost("refresh")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Refresh(RefreshCommand command, CancellationToken cancellationToken)
    {
        var token = ReadRefreshToken(command.RefreshToken);

        var result = await _mediator.Send(new RefreshCommand(token), cancellationToken);
        if (!result.IsSuccess)
        {
            return this.ToActionResult(result);
        }

        return TokenResult(result.Value!);
    }

    /// <summary>Phase 19 workspace switching — verifies membership via the refresh-token cookie
    /// (same trust model as <see cref="Refresh"/>), then mints a token scoped to that workspace.</summary>
    [HttpPost("switch-workspace")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> SwitchWorkspace(SwitchWorkspaceCommand command, CancellationToken cancellationToken)
    {
        var token = ReadRefreshToken(command.RefreshToken);

        var result = await _mediator.Send(command with { RefreshToken = token }, cancellationToken);
        if (!result.IsSuccess)
        {
            return this.ToActionResult(result);
        }

        return TokenResult(result.Value!);
    }

    /// <summary>Every workspace the signed-in identity belongs to — populates the workspace switcher.</summary>
    [HttpGet("my-workspaces")]
    [Authorize]
    public async Task<IActionResult> GetMyWorkspaces(CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new GetMyWorkspacesQuery(), cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Emails a password-reset code. Always 200 whether or not the account exists; 403
    /// <c>Feature.Disabled</c> while email is not active (the login page hides the link then).
    /// </summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>Chooses a new password with the emailed code and signs every session out.</summary>
    [HttpPost("reset-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPasswordWithCode(ResetPasswordWithCodeCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return this.ToActionResult(result);
    }

    [HttpPost("verify-email")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailCommand command, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return this.ToActionResult(result);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(LogoutCommand command, CancellationToken cancellationToken)
    {
        var token = ReadRefreshToken(command.RefreshToken);

        var result = await _mediator.Send(new LogoutCommand(token), cancellationToken);
        if (result.IsSuccess && !IsNativeClient)
        {
            ClearRefreshTokenCookie();
        }

        return this.ToActionResult(result);
    }

    /// <summary>True for a native client (see <see cref="NativeClientMode"/>): no cookies, refresh token in the body.</summary>
    private bool IsNativeClient => NativeClientMode.IsRequested(Request);

    /// <summary>
    /// The refresh token of this request. Native: the body only (the cookie is never read, so a script that cannot read
    /// its HttpOnly cookie cannot make the server hand it over). Web, unchanged: the cookie first, else the body.
    /// </summary>
    private string? ReadRefreshToken(string? bodyToken)
        => IsNativeClient ? bodyToken : GetRefreshTokenFromCookie() ?? bodyToken;

    /// <summary>
    /// The success answer of every call that issues a session. Web: refresh token as an HttpOnly cookie, never in the
    /// body (<see cref="AccessTokenResponse"/>). Native: the refresh token in the body, no cookie
    /// (<see cref="NativeAccessTokenResponse"/>). A separate record keeps the web body identical to what it always was.
    /// </summary>
    private IActionResult TokenResult(AuthTokenResponse tokens)
    {
        if (IsNativeClient)
        {
            return this.ToActionResult(Result<NativeAccessTokenResponse>.Success(
                new NativeAccessTokenResponse(tokens.AccessToken, tokens.RefreshToken, tokens.MustChangeCredentials, tokens.MustChangePassword)));
        }

        SetRefreshTokenCookie(tokens.RefreshToken);
        return this.ToActionResult(Result<AccessTokenResponse>.Success(
            new AccessTokenResponse(tokens.AccessToken, tokens.MustChangeCredentials, tokens.MustChangePassword)));
    }

    private string? GetRefreshTokenFromCookie()
    {
        return Request.Cookies.TryGetValue(RefreshTokenCookieName, out var token) ? token : null;
    }

    private void SetRefreshTokenCookie(string refreshToken)
    {
        Response.Cookies.Append(RefreshTokenCookieName, refreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = !_env.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Expires = DateTimeOffset.UtcNow.AddDays(30),
            Path = "/api/v1/auth"
        });
    }

    private void ClearRefreshTokenCookie()
    {
        Response.Cookies.Delete(RefreshTokenCookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = !_env.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Path = "/api/v1/auth"
        });
    }

    /// <param name="MustChangeCredentials">Surfaced for the client to route flagged
    /// sessions straight to the credentials-change screen (the JWT also carries the
    /// <c>must_change_credentials</c> claim for boot-time checks).</param>
    /// <param name="MustChangePassword">UX hint for the "password only" forced change (admin-created or
    /// reset user in a Managed organisation, or the organisation's required-since date). Enforcement
    /// is always server-side: 403 <c>Auth.PasswordChangeRequired</c>.</param>
    public sealed record AccessTokenResponse(string AccessToken, bool MustChangeCredentials, bool MustChangePassword = false);
    /// <summary>
    /// The answer for a native client (<c>X-Client: native</c>): the same fields as <see cref="AccessTokenResponse"/> plus the
    /// refresh token, which a native app stores itself because it has no cookie. Never returned to a web client.
    /// </summary>
    public sealed record NativeAccessTokenResponse(string AccessToken, string RefreshToken, bool MustChangeCredentials, bool MustChangePassword = false);
    public sealed record MfaChallengeResponse(
        string MfaChallengeToken,
        IReadOnlyList<MfaChannel> AvailableChannels,
        MfaChannel PreferredChannel);
}
