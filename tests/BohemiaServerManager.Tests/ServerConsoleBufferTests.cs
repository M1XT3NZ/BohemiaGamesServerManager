using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class ServerConsoleBufferTests
{
    [Fact]
    public void GetRecent_returns_requested_tail()
    {
        var serverId = Guid.NewGuid();
        var buffer = new ServerConsoleBuffer();

        for (var i = 0; i < 10; i++)
        {
            buffer.Append(serverId, $"line-{i}", isError: false);
        }

        var recent = buffer.GetRecent(serverId, 3);

        recent.Select(x => x.Line).Should().Equal("line-7", "line-8", "line-9");
    }

    [Fact]
    public void Append_trims_buffer_to_maximum_retained_lines()
    {
        var serverId = Guid.NewGuid();
        var buffer = new ServerConsoleBuffer();

        for (var i = 0; i < 2100; i++)
        {
            buffer.Append(serverId, $"line-{i}", isError: i % 2 == 0);
        }

        var recent = buffer.GetRecent(serverId, 2100);

        recent.Should().HaveCount(2000);
        recent.First().Line.Should().Be("line-100");
        recent.Last().Line.Should().Be("line-2099");
    }

    [Fact]
    public void Subscribe_receives_lines_until_disposed()
    {
        var serverId = Guid.NewGuid();
        var buffer = new ServerConsoleBuffer();
        var received = new List<string>();

        using var subscription = buffer.Subscribe(serverId, output => received.Add(output.Line));

        buffer.Append(serverId, "first", isError: false);
        buffer.Append(Guid.NewGuid(), "other-server", isError: false);

        received.Should().Equal("first");

        subscription.Dispose();
        buffer.Append(serverId, "second", isError: false);

        received.Should().Equal("first");
    }
}
