using Microsoft.EntityFrameworkCore;
using Core.Application.Common.Interfaces.Repositories;
using Core.Domain.Media;

namespace Core.Infrastructure.Persistence.Repositories;

/// <summary>There is no global tenancy filter: every read names the workspace and the owner.</summary>
public sealed class MediaAssetRepository(CoreDbContext dbContext) : IMediaAssetRepository
{
    public void Add(MediaAsset asset) => dbContext.MediaAssets.Add(asset);

    public Task<MediaAsset?> GetOwnedAsync(Guid id, Guid workspaceId, Guid ownerUserId, CancellationToken cancellationToken = default) =>
        dbContext.MediaAssets.FirstOrDefaultAsync(a => a.Id == id && a.WorkspaceId == workspaceId && a.OwnerUserId == ownerUserId, cancellationToken);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => dbContext.SaveChangesAsync(cancellationToken);
}
