using Core.Domain.Media;

namespace Core.Application.Common.Interfaces.Repositories;

public interface IMediaAssetRepository
{
    void Add(MediaAsset asset);

    /// <summary>Tracked asset of this workspace that belongs to this owner, or null (also for another workspace or another owner).</summary>
    Task<MediaAsset?> GetOwnedAsync(Guid id, Guid workspaceId, Guid ownerUserId, CancellationToken cancellationToken = default);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
