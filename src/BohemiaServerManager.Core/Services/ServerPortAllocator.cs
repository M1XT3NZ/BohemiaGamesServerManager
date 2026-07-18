using BohemiaServerManager.Core.Entities;

namespace BohemiaServerManager.Core.Services;

public static class ServerPortAllocator
{
    public const int MinimumPort = 1024;
    public const int MaximumPort = 65535;
    public const int DefaultBlockStep = 100;

    public static ServerPortSet FindNextAvailable(
        IEnumerable<GameServer> existingServers,
        ServerPortSet requested,
        int blockStep = DefaultBlockStep)
    {
        var usedPorts = existingServers
            .SelectMany(x => new[] { x.Port, x.QueryPort, x.RconPort })
            .ToHashSet();

        return FindNextAvailable(usedPorts, requested, blockStep);
    }

    public static ServerPortSet FindNextAvailable(
        IReadOnlySet<int> usedPorts,
        ServerPortSet requested,
        int blockStep = DefaultBlockStep)
    {
        var queryOffset = requested.QueryPort > requested.Port
            ? requested.QueryPort - requested.Port
            : 1;
        var rconOffset = requested.RconPort > requested.Port && requested.RconPort != requested.QueryPort
            ? requested.RconPort - requested.Port
            : queryOffset + 1;
        var maxOffset = Math.Max(queryOffset, rconOffset);
        var start = Math.Clamp(requested.Port, MinimumPort, MaximumPort - maxOffset);
        var step = Math.Max(1, blockStep);

        for (var candidate = start; candidate <= MaximumPort - maxOffset; candidate += step)
        {
            var ports = new ServerPortSet(candidate, candidate + queryOffset, candidate + rconOffset);
            if (IsAvailable(usedPorts, ports))
            {
                return ports;
            }
        }

        for (var candidate = MinimumPort; candidate <= MaximumPort - maxOffset; candidate++)
        {
            var ports = new ServerPortSet(candidate, candidate + queryOffset, candidate + rconOffset);
            if (IsAvailable(usedPorts, ports))
            {
                return ports;
            }
        }

        throw new InvalidOperationException("No available server port block was found.");
    }

    public static bool IsAvailable(IReadOnlySet<int> usedPorts, ServerPortSet ports) =>
        ports.Port is >= MinimumPort and <= MaximumPort
        && ports.QueryPort is >= MinimumPort and <= MaximumPort
        && ports.RconPort is >= MinimumPort and <= MaximumPort
        && ports.Port != ports.QueryPort
        && ports.Port != ports.RconPort
        && ports.QueryPort != ports.RconPort
        && !usedPorts.Contains(ports.Port)
        && !usedPorts.Contains(ports.QueryPort)
        && !usedPorts.Contains(ports.RconPort);
}

public readonly record struct ServerPortSet(int Port, int QueryPort, int RconPort);
