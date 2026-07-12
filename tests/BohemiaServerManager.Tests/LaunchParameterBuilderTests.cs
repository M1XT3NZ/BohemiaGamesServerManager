using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Services;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class LaunchParameterBuilderTests
{
    [Fact]
    public void BuildArguments_orders_enabled_parameters_and_removes_duplicates()
    {
        var server = new GameServer { StartupParameters = "-autoInit" };
        var parameters = new[]
        {
            new LaunchParameter { Name = "config", Value = "server.cfg", Kind = LaunchParameterKind.KeyValue, SortOrder = 2 },
            new LaunchParameter { Name = "filePatching", Kind = LaunchParameterKind.Flag, SortOrder = 1 },
            new LaunchParameter { Name = "filePatching", Kind = LaunchParameterKind.Flag, SortOrder = 3 },
            new LaunchParameter { Name = "ignored", Kind = LaunchParameterKind.Flag, SortOrder = 4, IsEnabled = false }
        };

        var result = new LaunchParameterBuilder().BuildArguments(server, parameters);

        result.Should().Equal("-filePatching", "-config=server.cfg", "-autoInit");
    }

    [Theory]
    [InlineData(true, "\"C:\\Server Path\\arma3server_x64.exe\" -port=2302")]
    [InlineData(false, "'/srv/server path/arma3server_x64' -port=2302")]
    public void BuildPreview_quotes_platform_paths(bool windows, string expected)
    {
        var executable = windows ? "C:\\Server Path\\arma3server_x64.exe" : "/srv/server path/arma3server_x64";

        var result = new LaunchParameterBuilder().BuildPreview(executable, ["-port=2302"], windows);

        result.Should().Be(expected);
    }
}
