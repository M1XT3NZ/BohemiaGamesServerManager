using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerMetricHistoryService(ApplicationDbContext dbContext)
{
    public async Task<IReadOnlyList<ServerMetric>> GetHistoryAsync(Guid serverId, TimeSpan range, CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow - range;
        var rows = await dbContext.ServerMetrics
            .AsNoTracking()
            .Where(x => x.GameServerId == serverId)
            .ToListAsync(cancellationToken);

        return rows
            .Where(x => x.ObservedAt >= cutoff)
            .OrderBy(x => x.ObservedAt)
            .ToList();
    }
}
