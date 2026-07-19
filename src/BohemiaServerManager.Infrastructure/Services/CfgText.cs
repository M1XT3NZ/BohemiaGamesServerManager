using System.Text.RegularExpressions;

namespace BohemiaServerManager.Infrastructure.Services;

internal static class CfgText
{
    public static string? ReadCfgString(string content, string key)
    {
        var match = Regex.Match(content, $@"^\s*{Regex.Escape(key)}\s*=\s*""?([^"";]*)""?\s*;", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static int? ReadCfgInt(string content, string key)
    {
        var value = ReadCfgString(content, key);
        return int.TryParse(value, out var parsed) ? parsed : null;
    }

    public static double? ReadCfgDouble(string content, string key)
    {
        var value = ReadCfgString(content, key);
        return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    public static bool? ReadCfgBool(string content, string key)
    {
        var value = ReadCfgString(content, key);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" => true,
            "0" or "false" or "no" => false,
            _ => null
        };
    }

    public static bool TryFindClassBlock(string content, string className, out CfgClassBlock block)
    {
        block = default;
        var match = Regex.Match(content, $@"\bclass\s+{Regex.Escape(className)}\s*\{{", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return false;
        }

        return TryFindClassBlockAt(content, match.Index, out block);
    }

    public static bool TryFindClassBlockAt(string content, int classStart, out CfgClassBlock block)
    {
        block = default;
        var nameMatch = Regex.Match(
            content[classStart..],
            @"^\s*class\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!nameMatch.Success)
        {
            return false;
        }

        var openBrace = content.IndexOf('{', classStart);
        if (openBrace < 0)
        {
            return false;
        }

        var depth = 0;
        for (var index = openBrace; index < content.Length; index++)
        {
            if (content[index] == '{')
            {
                depth++;
            }
            else if (content[index] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    var end = index + 1;
                    while (end < content.Length && char.IsWhiteSpace(content[end]))
                    {
                        end++;
                    }

                    if (end < content.Length && content[end] == ';')
                    {
                        end++;
                    }

                    block = new CfgClassBlock(nameMatch.Groups["name"].Value, classStart, openBrace + 1, index, end);
                    return true;
                }
            }
        }

        return false;
    }
}

internal readonly record struct CfgClassBlock(string Name, int Start, int BodyStart, int BodyEnd, int End);
