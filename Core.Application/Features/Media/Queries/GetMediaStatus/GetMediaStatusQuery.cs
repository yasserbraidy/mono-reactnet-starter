using Core.Application.Common.Cqrs;

namespace Core.Application.Features.Media.Queries.GetMediaStatus;

/// <summary>Status of the caller's own media asset (<c>GET /media/{id}</c>); an asset of another member or another workspace is 404.</summary>
public sealed record GetMediaStatusQuery(Guid Id) : IQuery<MediaStatusDto>;
