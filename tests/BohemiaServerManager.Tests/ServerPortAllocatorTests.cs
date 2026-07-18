using BohemiaServerManager.Core.Services;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class ServerPortAllocatorTests
{
    [Fact]
    public void FindNextAvailable_moves_default_block_when_any_requested_port_is_used()
    {
        var usedPorts = new HashSet<int> { 2302, 2303, 2304 };

        var result = ServerPortAllocator.FindNextAvailable(
            usedPorts,
            new ServerPortSet(2302, 2303, 2304));

        result.Should().Be(new ServerPortSet(2402, 2403, 2404));
    }

    [Fact]
    public void FindNextAvailable_preserves_custom_port_offsets()
    {
        var usedPorts = new HashSet<int> { 2500 };

        var result = ServerPortAllocator.FindNextAvailable(
            usedPorts,
            new ServerPortSet(2500, 2700, 2900));

        result.Should().Be(new ServerPortSet(2600, 2800, 3000));
    }
}
