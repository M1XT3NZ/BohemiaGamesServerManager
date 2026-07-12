using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Infrastructure.Data;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class AuditWriter(ApplicationDbContext dbContext) : IAuditWriter
{
    public async Task WriteAsync(string? userId, string action, string target, string result, CancellationToken cancellationToken)
    {
        dbContext.AuditLogEntries.Add(new AuditLogEntry
        {
            UserId = userId,
            Action = action,
            Target = target,
            Result = result,
            Timestamp = DateTimeOffset.UtcNow
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
