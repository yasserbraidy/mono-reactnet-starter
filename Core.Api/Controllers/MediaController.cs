using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Core.Api.Common.Mapping;
using Core.Application.Features.Media.Commands.CreateMediaUpload;
using Core.Application.Features.Media.Commands.MarkMediaUploaded;
using Core.Application.Features.Media.Queries.GetMediaStatus;

namespace Core.Api.Controllers;

/// <summary>Direct media upload: the file goes from the client straight to R2. The owner checks are in the handlers.</summary>
[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
public sealed class MediaController(IMediator mediator) : ControllerBase
{
    /// <summary>Start an image upload; returns the asset id and a presigned PUT URL.</summary>
    [HttpPost("uploads")]
    public async Task<IActionResult> CreateUpload([FromBody] CreateMediaUploadCommand command, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(command, cancellationToken));

    /// <summary>The file is uploaded: verify the stored object and move the asset to Uploaded.</summary>
    [HttpPost("{id:guid}/uploaded")]
    public async Task<IActionResult> MarkUploaded(Guid id, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new MarkMediaUploadedCommand(id), cancellationToken));

    /// <summary>Status of an own asset.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetStatus(Guid id, CancellationToken cancellationToken) =>
        this.ToActionResult(await mediator.Send(new GetMediaStatusQuery(id), cancellationToken));
}
