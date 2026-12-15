using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Services;

/// <summary>
/// Game-specific port layout rules.
/// </summary>
/// <remarks>
/// DayZ binds a block of UDP ports starting at the game port for its own use (port+2 is bound even
/// when nothing else is configured). A Steam query port or BattlEye RCon port inside that block
/// collides with the game: the server still starts and answers Steam queries, but clients time out
/// before joining and RCon never answers. Keep both outside the block.
/// </remarks>
public static class GamePortRules
{
    public const int DayZReservedGamePortCount = 4;
    public const int DayZDefaultSteamQueryPort = 27016;

    public static ServerPortSet GetDefaultPorts(GameKind? gameKind) => gameKind switch
    {
        GameKind.DayZ or GameKind.DayZExperimental => new ServerPortSet(2302, DayZDefaultSteamQueryPort, 2302 + DayZReservedGamePortCount),
        _ => new ServerPortSet(2302, 2303, 2304)
    };

    /// <summary>Number of consecutive ports, starting at the game port, that the game binds itself.</summary>
    public static int GetReservedGamePortCount(GameKind? gameKind) => gameKind switch
    {
        GameKind.DayZ or GameKind.DayZExperimental => DayZReservedGamePortCount,
        _ => 1
    };

    /// <summary>Every port a server with this layout occupies, including the game's own reserved block.</summary>
    public static IEnumerable<int> GetOccupiedPorts(GameKind? gameKind, ServerPortSet ports)
    {
        var reserved = GetReservedGamePortCount(gameKind);
        for (var offset = 0; offset < reserved; offset++)
        {
            yield return ports.Port + offset;
        }

        yield return ports.QueryPort;
        yield return ports.RconPort;
    }

    /// <summary>Returns an error message when the layout cannot work for the game, otherwise null.</summary>
    public static string? Validate(GameKind? gameKind, ServerPortSet ports)
    {
        var reserved = GetReservedGamePortCount(gameKind);
        if (reserved <= 1)
        {
            return null;
        }

        var first = ports.Port;
        var last = ports.Port + reserved - 1;
        if (ports.QueryPort >= first && ports.QueryPort <= last)
        {
            return $"Query port {ports.QueryPort} collides with the ports DayZ uses itself ({first}-{last}). Use a port outside that range, for example {DayZDefaultSteamQueryPort}.";
        }

        if (ports.RconPort >= first && ports.RconPort <= last)
        {
            return $"RCon port {ports.RconPort} collides with the ports DayZ uses itself ({first}-{last}). Use a port outside that range, for example {last + 1}.";
        }

        return null;
    }
}
