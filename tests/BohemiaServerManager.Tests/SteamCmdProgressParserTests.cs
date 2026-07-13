using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class SteamCmdProgressParserTests
{
    [Theory]
    [InlineData("[ 12%] Checking for available updates...", "Checking updates", 12)]
    [InlineData("[ 34%] Downloading update...", "Downloading", 34)]
    [InlineData("[----] Verifying installation...", "Validating", null)]
    [InlineData("Success! App '233780' fully installed.", "Completed", null)]
    [InlineData("connection timeout", "Failed", null)]
    public void Parse_returns_known_state_without_inventing_percentages(string line, string expectedState, int? expectedPercent)
    {
        var result = SteamCmdProgressParser.Parse(line);

        result.Should().NotBeNull();
        result!.State.Should().Be(expectedState);
        result.Percent.Should().Be(expectedPercent);
    }
}
