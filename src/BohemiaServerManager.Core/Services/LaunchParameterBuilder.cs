using System.Text;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Services;

public sealed class LaunchParameterBuilder : ILaunchParameterBuilder
{
    public IReadOnlyList<string> BuildArguments(GameServer server, IReadOnlyList<LaunchParameter> parameters)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var parameter in parameters.Where(x => x.IsEnabled).OrderBy(x => x.SortOrder))
        {
            var name = parameter.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (!name.StartsWith("-", StringComparison.Ordinal))
            {
                name = "-" + name;
            }

            var key = parameter.Kind == LaunchParameterKind.Raw ? parameter.Value ?? name : name;
            if (!seen.Add(key))
            {
                continue;
            }

            switch (parameter.Kind)
            {
                case LaunchParameterKind.Flag:
                    result.Add(name);
                    break;
                case LaunchParameterKind.KeyValue:
                    result.Add(string.IsNullOrWhiteSpace(parameter.Value) ? name : $"{name}={parameter.Value}");
                    break;
                case LaunchParameterKind.Raw:
                    if (!string.IsNullOrWhiteSpace(parameter.Value))
                    {
                        result.Add(parameter.Value);
                    }
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(server.StartupParameters))
        {
            result.AddRange(SplitCommandLine(server.StartupParameters));
        }

        return result;
    }

    public string BuildPreview(string executablePath, IReadOnlyList<string> arguments, bool windows)
    {
        var builder = new StringBuilder();
        builder.Append(Quote(executablePath, windows));
        foreach (var argument in arguments)
        {
            builder.Append(' ');
            builder.Append(Quote(argument, windows));
        }

        return builder.ToString();
    }

    private static IEnumerable<string> SplitCommandLine(string value)
    {
        var current = new StringBuilder();
        var inQuote = false;
        foreach (var c in value)
        {
            if (c == '"')
            {
                inQuote = !inQuote;
                current.Append(c);
                continue;
            }

            if (char.IsWhiteSpace(c) && !inQuote)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    private static string Quote(string value, bool windows)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "\"\"";
        }

        if (!value.Any(char.IsWhiteSpace) && !value.Contains('"'))
        {
            return value;
        }

        var escaped = windows
            ? value.Replace("\"", "\\\"", StringComparison.Ordinal)
            : value.Replace("'", "'\\''", StringComparison.Ordinal);

        return windows ? $"\"{escaped}\"" : $"'{escaped}'";
    }
}
