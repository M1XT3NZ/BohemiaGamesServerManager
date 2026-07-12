using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BohemiaServerManager.Tests;

public sealed class SteamCmdServiceTests
{
    [Fact]
    public async Task TryReadInstalledBuildIdAsync_reads_build_id_from_manifest()
    {
        var root = Path.Combine(Path.GetTempPath(), "bsm-tests", Guid.NewGuid().ToString("N"));
        var steamApps = Path.Combine(root, "steamapps");
        Directory.CreateDirectory(steamApps);
        await File.WriteAllTextAsync(Path.Combine(steamApps, "appmanifest_233780.acf"), """
            "AppState"
            {
                "appid" "233780"
                "buildid" "123456"
            }
            """);

        try
        {
            var service = new SteamCmdService(new OperationLockManager(), NullLogger<SteamCmdService>.Instance);

            var buildId = await service.TryReadInstalledBuildIdAsync(root, 233780, CancellationToken.None);

            buildId.Should().Be("123456");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
