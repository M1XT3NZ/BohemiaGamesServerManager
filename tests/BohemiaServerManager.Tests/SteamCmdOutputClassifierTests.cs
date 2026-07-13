using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class SteamCmdOutputClassifierTests
{
    [Theory]
    [InlineData("Steam Guard code required.", SteamCmdFailureKind.SteamGuardRequired)]
    [InlineData("This computer has not been authenticated. Please check your email for the Steam Guard code.", SteamCmdFailureKind.SteamGuardRequired)]
    [InlineData("Enter the code sent to your email address.", SteamCmdFailureKind.SteamGuardRequired)]
    [InlineData("Steam password was rejected.", SteamCmdFailureKind.InvalidCredentials)]
    [InlineData("ERROR! Download item 843425103 failed (Failure).", SteamCmdFailureKind.WorkshopItemUnavailable)]
    [InlineData("No subscription", SteamCmdFailureKind.AccessDenied)]
    [InlineData("connection timeout", SteamCmdFailureKind.Network)]
    [InlineData("No space left on device", SteamCmdFailureKind.DiskSpace)]
    [InlineData("Permission denied", SteamCmdFailureKind.Permission)]
    [InlineData("SteamCMD failed to start.", SteamCmdFailureKind.ProcessStart)]
    public void Classify_returns_specific_failure_kind_for_known_steamcmd_output(string line, SteamCmdFailureKind expectedKind)
    {
        var result = SteamCmdOutputClassifier.Classify(line);

        result.Should().NotBeNull();
        result!.Kind.Should().Be(expectedKind);
        result.Message.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Classify_extracts_workshop_item_id_from_download_failure()
    {
        var result = SteamCmdOutputClassifier.Classify("ERROR! Download item 843425103 failed (Failure).");

        result.Should().NotBeNull();
        result!.WorkshopId.Should().Be("843425103");
        result.Message.Should().Contain("843425103");
    }
}
