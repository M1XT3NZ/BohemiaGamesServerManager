using System.Text;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class SteamServerQueryServiceTests
{
    [Fact]
    public void ParseInfoResponse_reads_players_max_players_and_map()
    {
        var packet = BuildInfoPacket("OverThrow", "Altis", players: 12, maxPlayers: 64);

        var result = SteamServerQueryService.ParseInfoResponse(packet);

        result.Should().NotBeNull();
        result!.Responding.Should().BeTrue();
        result.PlayerCount.Should().Be(12);
        result.MaxPlayers.Should().Be(64);
        result.MapOrMission.Should().Be("Altis");
        result.ServerName.Should().Be("OverThrow");
    }

    [Fact]
    public void ParseInfoResponse_ignores_malformed_packets()
    {
        var result = SteamServerQueryService.ParseInfoResponse([0x00, 0x01, 0x02]);

        result.Should().BeNull();
    }

    private static byte[] BuildInfoPacket(string name, string map, byte players, byte maxPlayers)
    {
        var bytes = new List<byte> { 0xff, 0xff, 0xff, 0xff, 0x49, 17 };
        AddString(bytes, name);
        AddString(bytes, map);
        AddString(bytes, "arma3");
        AddString(bytes, "Arma 3");
        bytes.AddRange([0x34, 0x12]); // app id, little-endian
        bytes.Add(players);
        bytes.Add(maxPlayers);
        bytes.Add(0); // bots
        bytes.Add((byte)'d');
        bytes.Add((byte)'w');
        bytes.Add(0); // visibility
        bytes.Add(1); // vac
        AddString(bytes, "1.0");
        return bytes.ToArray();
    }

    private static void AddString(List<byte> bytes, string value)
    {
        bytes.AddRange(Encoding.UTF8.GetBytes(value));
        bytes.Add(0);
    }
}
