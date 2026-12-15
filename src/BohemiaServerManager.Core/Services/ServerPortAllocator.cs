using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Services;

public static class ServerPortAllocator
{
    public const int MinimumPort = 1024;
    public const int MaximumPort = 65535;
    public const int DefaultBlockStep = 100;

    public static ServerPortSet FindNextAvailable(
        IEnumerable<GameServer> existingServers,
        ServerPortSet requested,
        int blockStep = DefaultBlockStep,
        GameKind? gameKind = null)
    {
        return FindNextAvailable(GetOccupiedPorts(existingServers), requested, blockStep, gameKind);
    }

    public static ServerPortSet FindNextAvailable(
        IReadOnlySet<int> usedPorts,
        ServerPortSet requested,
        int blockStep = DefaultBlockStep,
        GameKind? gameKind = null)
    {
        var reservedGamePorts = GamePortRules.GetReservedGamePortCount(gameKind);
        var queryOffset = requested.QueryPort > requested.Port
            ? requested.QueryPort - requested.Port
            : 1;
        var rconOffset = requested.RconPort > requested.Port && requested.RconPort != requested.QueryPort
            ? requested.RconPort - requested.Port
            : queryOffset + 1;

        // Keep the query and RCon ports clear of the game's own port block (DayZ uses port..port+3).
        if (queryOffset < reservedGamePorts)
        {
            queryOffset = Math.Max(reservedGamePorts, rconOffset + 1);
        }

        if (rconOffset < reservedGamePorts || rconOffset == queryOffset)
        {
            rconOffset = queryOffset == reservedGamePorts ? reservedGamePorts + 1 : reservedGamePorts;
        }

        var maxOffset = Math.Max(Math.Max(queryOffset, rconOffset), reservedGamePorts - 1);
        var start = Math.Clamp(requested.Port, MinimumPort, MaximumPort - maxOffset);
        var step = Math.Max(1, blockStep);

        for (var candidate = start; candidate <= MaximumPort - maxOffset; candidate += step)
        {
            var ports = new ServerPortSet(candidate, candidate + queryOffset, candidate + rconOffset);
            if (IsAvailable(usedPorts, ports, gameKind))
            {
                return ports;
            }
        }

        for (var candidate = MinimumPort; candidate <= MaximumPort - maxOffset; candidate++)
        {
            var ports = new ServerPortSet(candidate, candidate + queryOffset, candidate + rconOffset);
            if (IsAvailable(usedPorts, ports, gameKind))
            {
                return ports;
            }
        }

        throw new InvalidOperationException("No available server port block was found.");
    }

    public static bool IsAvailable(IReadOnlySet<int> usedPorts, ServerPortSet ports, GameKind? gameKind = null)
    {
        if (ports.Port is < MinimumPort or > MaximumPort
            || ports.QueryPort is < MinimumPort or > MaximumPort
            || ports.RconPort is < MinimumPort or > MaximumPort
            || ports.Port == ports.QueryPort
            || ports.Port == ports.RconPort
            || ports.QueryPort == ports.RconPort
            || GamePortRules.Validate(gameKind, ports) is not null)
        {
            return false;
        }

        var occupied = GamePortRules.GetOccupiedPorts(gameKind, ports).ToArray();
        return occupied.All(x => x <= MaximumPort && !usedPorts.Contains(x));
    }

    /// <summary>
    /// Ports held by existing servers, including each game's own reserved block.
    /// Load <see cref="GameServer.GameDefinition"/> so the game kind is known.
    /// </summary>
    public static HashSet<int> GetOccupiedPorts(IEnumerable<GameServer> servers) =>
        servers
            .SelectMany(x => GamePortRules.GetOccupiedPorts(
                x.GameDefinition?.Kind,
                new ServerPortSet(x.Port, x.QueryPort, x.RconPort)))
            .ToHashSet();
}

public readonly record struct ServerPortSet(int Port, int QueryPort, int RconPort);
