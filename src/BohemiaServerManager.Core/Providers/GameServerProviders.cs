using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Providers;

public abstract class GameServerProviderBase : IGameServerProvider
{
    protected GameServerProviderBase(ILaunchParameterBuilder launchParameterBuilder)
    {
        LaunchParameterBuilder = launchParameterBuilder;
    }

    protected ILaunchParameterBuilder LaunchParameterBuilder { get; }

    public abstract GameKind GameKind { get; }

    public virtual bool Supports(GameDefinition definition) => definition.Kind == GameKind;

    public virtual string GetExecutableName(GameDefinition definition, bool windows) =>
        windows ? definition.WindowsExecutable : definition.LinuxExecutable;

    public virtual IReadOnlyList<string> BuildArguments(GameServer server, IReadOnlyList<LaunchParameter> parameters)
    {
        var args = new List<string>
        {
            "-port=" + server.Port
        };

        if (!string.IsNullOrWhiteSpace(server.ConfigurationFileName))
        {
            args.Add("-config=" + Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName));
        }

        if (!string.IsNullOrWhiteSpace(server.ProfileDirectory))
        {
            args.Add("-profiles=" + server.ProfileDirectory);
        }

        if (GameKind == GameKind.Arma3 && !string.IsNullOrWhiteSpace(server.ProfileName))
        {
            args.Add("-name=" + server.ProfileName);
        }

        var (clientMods, serverMods, headlessClientMods) = GetAssignedModPaths(server);
        if (clientMods.Count > 0)
        {
            args.Add("-mod=" + string.Join(';', clientMods));
        }

        if (GameKind == GameKind.Arma3 && headlessClientMods.Count > 0)
        {
            args.Add("-clientMod=" + string.Join(';', headlessClientMods));
        }

        if (serverMods.Count > 0)
        {
            args.Add("-serverMod=" + string.Join(';', serverMods));
        }

        args.AddRange(LaunchParameterBuilder.BuildArguments(server, parameters));
        return args;
    }

    public string BuildCommandPreview(GameServer server, IReadOnlyList<LaunchParameter> parameters, bool windows)
    {
        var executable = string.IsNullOrWhiteSpace(server.ExecutablePath)
            ? GetExecutableName(server.GameDefinition ?? new GameDefinition(), windows)
            : server.ExecutablePath;
        return LaunchParameterBuilder.BuildPreview(executable, BuildArguments(server, parameters), windows);
    }

    public virtual string? GetBetaBranch(GameDefinition definition) =>
        definition.Branch == ReleaseBranch.Experimental ? "experimental" : null;

    protected static (IReadOnlyList<string> ClientMods, IReadOnlyList<string> ServerMods, IReadOnlyList<string> HeadlessClientMods) GetAssignedModPaths(GameServer server)
    {
        var clientMods = new List<string>();
        var serverMods = new List<string>();
        var headlessClientMods = new List<string>();
        foreach (var entry in server.ModAssignments
                     .SelectMany(x => x.ModPreset?.Entries ?? [])
                     .Where(x => x.IsEnabled)
                     .OrderBy(x => x.SortOrder))
        {
            var path = entry.WorkshopMod?.LocalPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (entry.IsServerSide)
            {
                serverMods.Add(path);
            }
            else if (entry.IsHeadlessClientSide)
            {
                headlessClientMods.Add(path);
            }
            else if (entry.WorkshopMod?.IsClientSide == true)
            {
                clientMods.Add(path);
            }
        }

        return (clientMods, serverMods, headlessClientMods);
    }
}

public sealed class Arma3ServerProvider(ILaunchParameterBuilder builder) : GameServerProviderBase(builder)
{
    public override GameKind GameKind => GameKind.Arma3;
}

public sealed class DayZServerProvider(ILaunchParameterBuilder builder) : GameServerProviderBase(builder)
{
    public override GameKind GameKind => GameKind.DayZ;
}

public sealed class DayZExperimentalServerProvider(ILaunchParameterBuilder builder) : GameServerProviderBase(builder)
{
    public override GameKind GameKind => GameKind.DayZExperimental;
}

public sealed class ArmaReforgerServerProvider(ILaunchParameterBuilder builder) : GameServerProviderBase(builder)
{
    public override GameKind GameKind => GameKind.ArmaReforger;

    public override IReadOnlyList<string> BuildArguments(GameServer server, IReadOnlyList<LaunchParameter> parameters)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(server.ConfigurationFileName))
        {
            args.Add("-config");
            args.Add(Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName));
        }

        args.AddRange(LaunchParameterBuilder.BuildArguments(server, parameters));
        return args.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

public sealed class GameServerProviderRegistry(IEnumerable<IGameServerProvider> providers) : IGameServerProviderRegistry
{
    private readonly IReadOnlyDictionary<GameKind, IGameServerProvider> _providers =
        providers.ToDictionary(x => x.GameKind);

    public IGameServerProvider GetProvider(GameKind gameKind) =>
        _providers.TryGetValue(gameKind, out var provider)
            ? provider
            : throw new InvalidOperationException($"No provider registered for {gameKind}.");
}
