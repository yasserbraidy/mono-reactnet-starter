using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Core.Api.Common;
using Core.Api.Common.Mapping;
using Core.Application.Common;
using Core.Application.Features.Platform.Commands.CompleteSetup;
using Core.Application.Features.Platform.Commands.CreateAssistant;
using Core.Application.Features.Platform.Commands.EndSupportSession;
using Core.Application.Features.Platform.Commands.ResetUserMfa;
using Core.Application.Features.Platform.Commands.RevokeAllSessions;
using Core.Application.Features.Platform.Commands.SetAssistantGrants;
using Core.Application.Features.Platform.Commands.SetMfaChannel;
using Core.Application.Features.Platform.Commands.SetMfaResetDelegation;
using Core.Application.Features.Platform.Commands.SetUserEmailVerification;
using Core.Application.Features.Platform.Commands.StartSupportSession;
using Core.Application.Features.Platform.Queries.GetAssistants;
using Core.Application.Features.Platform.Queries.GetMfaChannelImpact;
using Core.Application.Features.Platform.Queries.GetMfaChannels;
using Core.Application.Features.Platform.Queries.GetSetupStatus;
using Core.Domain.Identity;

namespace Core.Api.Controllers;

/// <summary>
/// Platform-operator endpoints (platform admin only — enforced inside each handler via
/// <c>CallerContext.IsPlatformAdmin</c>). Home for the S0 emergency session kill-switch
/// and future platform administration surfaces.
/// </summary>
[ApiController]
[Route("api/v1/platform")]
[Authorize]
public sealed class PlatformController(IMediator mediator, IWebHostEnvironment env) : ControllerBase
{
    private const string RefreshTokenCookieName = "refresh_token";

    /// <summary>
    /// Emergency command: revokes every refresh token of every user, stores the
    /// access-token cutoff, closes realtime connections, and returns a fresh token pair
    /// for the caller (who re-authenticated with password + MFA code). Cookie handling
    /// and the response shape mirror <c>POST /api/v1/auth/login</c> exactly, including native mode
    /// (<see cref="NativeClientMode"/>): the refresh token is then in the body and no cookie is set.
    /// </summary>
    [HttpPost("sessions/revoke-all")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> RevokeAllSessions(RevokeAllSessionsCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (!result.IsSuccess)
        {
            return this.ToActionResult(result);
        }

        if (NativeClientMode.IsRequested(Request))
        {
            return this.ToActionResult(Result<NativeRevokeAllSessionsResponse>.Success(
                new NativeRevokeAllSessionsResponse(result.Value!.AccessToken, result.Value.RefreshToken, result.Value.MustChangeCredentials)));
        }

        SetRefreshTokenCookie(result.Value!.RefreshToken);
        return this.ToActionResult(Result<RevokeAllSessionsResponse>.Success(
            new RevokeAllSessionsResponse(result.Value.AccessToken, result.Value.MustChangeCredentials)));
    }

    /// <summary>First-run setup status (platform admin only).</summary>
    [HttpGet("setup")]
    public async Task<IActionResult> GetSetupStatus(CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new GetSetupStatusQuery(), cancellationToken));

    /// <summary>Marks the first-run setup wizard as finished (platform admin only, idempotent).</summary>
    [HttpPost("setup/complete")]
    public async Task<IActionResult> CompleteSetup(CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new CompleteSetupCommand(), cancellationToken));

    /// <summary>Every MFA channel with its platform switch, service state and why it cannot be enabled (Settings screen).</summary>
    [HttpGet("mfa/channels")]
    public async Task<IActionResult> GetMfaChannels(CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new GetMfaChannelsQuery(), cancellationToken));

    /// <summary>The impact list shown before a channel is switched off: affected and stranded users.</summary>
    [HttpGet("mfa/channels/{channel}/impact")]
    public async Task<IActionResult> GetMfaChannelImpact(MfaChannel channel, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new GetMfaChannelImpactQuery(channel), cancellationToken));

    /// <summary>Switch a channel on or off (password re-checked). Body: <c>{ enabled, password, retireFirst, retireDays }</c>.</summary>
    [HttpPost("mfa/channels/{channel}")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> SetMfaChannel(MfaChannel channel, [FromBody] SetMfaChannelBody body, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(
            new SetMfaChannelCommand(channel, body.Enabled, body.Password, body.RetireFirst, body.RetireDays ?? 14), cancellationToken));

    /// <summary>Reset every MFA method of a user (platform admin; delegated organisation admins for ordinary members).</summary>
    [HttpPost("users/{userId:guid}/mfa/reset")]
    public async Task<IActionResult> ResetUserMfa(Guid userId, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new ResetUserMfaCommand(userId), cancellationToken));

    /// <summary>Support override: mark a user's email verified and/or replace it (platform admin; support user for granted organisations). Body: <c>{ email?, markVerified }</c>.</summary>
    [HttpPost("users/{userId:guid}/email")]
    public async Task<IActionResult> SetUserEmailVerification(Guid userId, [FromBody] SetUserEmailVerificationBody body, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new SetUserEmailVerificationCommand(userId, body.Email, body.MarkVerified), cancellationToken));

    /// <summary>Delegate (or take back) MFA reset to a Managed organisation's admins. Body: <c>{ delegated }</c>.</summary>
    [HttpPost("workspaces/{workspaceId:guid}/mfa-reset-delegation")]
    public async Task<IActionResult> SetMfaResetDelegation(Guid workspaceId, [FromBody] SetMfaResetDelegationBody body, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new SetMfaResetDelegationCommand(workspaceId, body.Delegated), cancellationToken));

    /// <summary>
    /// Start a support session: the platform admin (any organisation and role) or a support user
    /// (granted pairs only) acts as the chosen role. Returns a SHORT access token, never a refresh
    /// token. Body: <c>{ workspaceId, roleId, password }</c>.
    /// </summary>
    [HttpPost("support-sessions")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> StartSupportSession(StartSupportSessionCommand command, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(command, cancellationToken));

    /// <summary>Marks the end of the caller's support session in the audit log; the client discards the token.</summary>
    [HttpPost("support-sessions/end")]
    public async Task<IActionResult> EndSupportSession(CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new EndSupportSessionCommand(), cancellationToken));

    /// <summary>Create a support user (platform admin only). Body: <c>{ email?, username?, password, firstName?, lastName? }</c>.</summary>
    [HttpPost("assistants")]
    public async Task<IActionResult> CreateAssistant(CreateAssistantCommand command, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(command, cancellationToken));

    /// <summary>Every support user with their (organisation, role) grants.</summary>
    [HttpGet("assistants")]
    public async Task<IActionResult> GetAssistants(CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new GetAssistantsQuery(), cancellationToken));

    /// <summary>Replace a support user's grants. Body: <c>{ grants: [{ workspaceId, roleId }] }</c>.</summary>
    [HttpPut("assistants/{userId:guid}/grants")]
    public async Task<IActionResult> SetAssistantGrants(Guid userId, [FromBody] SetAssistantGrantsBody body, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new SetAssistantGrantsCommand(userId, body.Grants), cancellationToken));

    private void SetRefreshTokenCookie(string refreshToken)
    {
        Response.Cookies.Append(RefreshTokenCookieName, refreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = !env.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Expires = DateTimeOffset.UtcNow.AddDays(30),
            Path = "/api/v1/auth"
        });
    }

    /// <summary>Same wire shape as <c>AuthController.AccessTokenResponse</c> — the refresh
    /// token travels only in the HttpOnly cookie, never in the body.</summary>
    public sealed record RevokeAllSessionsResponse(string AccessToken, bool MustChangeCredentials);

    /// <summary>The answer for a native client: <see cref="RevokeAllSessionsResponse"/> plus the new refresh token.</summary>
    public sealed record NativeRevokeAllSessionsResponse(string AccessToken, string RefreshToken, bool MustChangeCredentials);
}

public sealed record SetMfaChannelBody(bool Enabled, string Password, bool RetireFirst = false, int? RetireDays = null);
public sealed record SetMfaResetDelegationBody(bool Delegated);
public sealed record SetUserEmailVerificationBody(string? Email, bool MarkVerified = false);
public sealed record SetAssistantGrantsBody(IReadOnlyList<AssistantGrantInput> Grants);
