using BohemiaServerManager.Infrastructure.Platform;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class PathSecurityServiceTests
{
    [Fact]
    public void IsPathInsideRoot_blocks_parent_traversal()
    {
        var service = new PathSecurityService();
        var root = Path.GetFullPath(Path.Combine("sandbox", "server"));
        var outside = Path.GetFullPath(Path.Combine(root, "..", "secret.txt"));

        service.IsPathInsideRoot(root, outside).Should().BeFalse();
    }
}
