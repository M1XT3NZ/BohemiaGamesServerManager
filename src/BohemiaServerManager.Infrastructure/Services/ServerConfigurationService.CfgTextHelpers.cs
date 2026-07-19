using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using static BohemiaServerManager.Infrastructure.Services.CfgText;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerConfigurationService
{
    private static string ReplaceCfgAssignment(string content, string key, string value)
    {
        var pattern = $@"^\s*{Regex.Escape(key)}\s*=.*?;";
        var replacement = $"{key} = {value};";
        return Regex.IsMatch(content, pattern, RegexOptions.Multiline | RegexOptions.IgnoreCase)
            ? Regex.Replace(content, pattern, replacement, RegexOptions.Multiline | RegexOptions.IgnoreCase)
            : replacement + Environment.NewLine + content;
    }

    private static string ReplaceCfgArray(string content, string key, IReadOnlyList<string> values)
    {
        var escaped = values.Select(x => $"\"{x.Replace("\"", "\\\"", StringComparison.Ordinal)}\"");
        var replacement = $"{key}[] = {{{Environment.NewLine}    {string.Join($",{Environment.NewLine}    ", escaped)}{Environment.NewLine}}};";
        var pattern = $@"^\s*{Regex.Escape(key)}\[\]\s*=\s*\{{.*?\}}\s*;";
        return Regex.IsMatch(content, pattern, RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase)
            ? Regex.Replace(content, pattern, replacement, RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase)
            : replacement + Environment.NewLine + content;
    }

    private static string ReplaceCsvArray(string content, string key, string csv)
    {
        var values = csv
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (values.Length == 0)
        {
            return content;
        }

        return ReplaceCfgArray(content, key, values);
    }

    private static string ReplaceOptionalCfgInt(string content, string key, int value) =>
        value <= 0 ? content : ReplaceCfgAssignment(content, key, value.ToString());

    private static string ReplaceMissionTemplate(string content, string missionTemplate)
    {
        if (string.IsNullOrWhiteSpace(missionTemplate))
        {
            return content;
        }

        var pattern = @"template\s*=\s*""?[^"";]+""?\s*;";
        var replacement = $"template = \"{missionTemplate.Replace("\"", "\\\"", StringComparison.Ordinal)}\";";
        return Regex.IsMatch(content, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline)
            ? Regex.Replace(content, pattern, replacement, RegexOptions.IgnoreCase | RegexOptions.Multiline)
            : content;
    }

    private static string ReplaceArma3Missions(string content, Arma3ConfigurationModel model)
    {
        var managedMissions = GetManagedMissions(model);
        if (managedMissions.Count == 0)
        {
            return content;
        }

        var missionBlocks = managedMissions
            .GroupBy(x => SanitizeCfgClassName(x.ClassName), StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToDictionary(x => SanitizeCfgClassName(x.ClassName), BuildArma3MissionBlock, StringComparer.OrdinalIgnoreCase);

        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            return content.TrimEnd()
                + Environment.NewLine
                + Environment.NewLine
                + "class Missions"
                + Environment.NewLine
                + "{"
                + Environment.NewLine
                + string.Join(Environment.NewLine, missionBlocks.Values)
                + Environment.NewLine
                + "};"
                + Environment.NewLine;
        }

        var existingBlocks = GetChildClassBlocks(content, missionsBlock);
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var replacementBody = new System.Text.StringBuilder();
        var cursor = missionsBlock.BodyStart;

        foreach (var existingBlock in existingBlocks)
        {
            replacementBody.Append(content[cursor..existingBlock.Start]);
            if (missionBlocks.TryGetValue(existingBlock.Name, out var replacement))
            {
                replacementBody.Append(replacement);
                written.Add(existingBlock.Name);
            }
            else if (!IsParseableMissionBlock(content, existingBlock))
            {
                replacementBody.Append(content[existingBlock.Start..existingBlock.End]);
            }

            cursor = existingBlock.End;
        }

        replacementBody.Append(content[cursor..missionsBlock.BodyEnd]);

        foreach (var mission in missionBlocks.Where(x => !written.Contains(x.Key)))
        {
            if (replacementBody.Length > 0 && !replacementBody.ToString().EndsWith(Environment.NewLine, StringComparison.Ordinal))
            {
                replacementBody.AppendLine();
            }

            replacementBody.AppendLine();
            replacementBody.Append(mission.Value);
        }

        return content[..missionsBlock.BodyStart] + replacementBody + content[missionsBlock.BodyEnd..];
    }

    private static IReadOnlyList<Arma3MissionConfigurationModel> GetManagedMissions(Arma3ConfigurationModel model)
    {
        if (model.Missions is { Count: > 0 })
        {
            return model.Missions
                .Where(x => !string.IsNullOrWhiteSpace(x.Template))
                .ToArray();
        }

        return string.IsNullOrWhiteSpace(model.MissionTemplate)
            ? []
            : [new Arma3MissionConfigurationModel(model.MissionClassName, model.MissionTemplate, model.Difficulty, model.MissionParameters)];
    }

    private static bool IsParseableMissionBlock(string content, CfgClassBlock missionBlock)
    {
        var missionBody = content.Substring(missionBlock.BodyStart, missionBlock.BodyEnd - missionBlock.BodyStart);
        return !string.IsNullOrWhiteSpace(ReadCfgString(missionBody, "template"));
    }

    private static string BuildArma3MissionBlock(Arma3MissionConfigurationModel mission)
    {
        var className = SanitizeCfgClassName(mission.ClassName);
        var difficulty = NormalizeArma3Difficulty(mission.Difficulty);
        var template = mission.Template.Replace("\"", "\\\"", StringComparison.Ordinal);
        var lines = new List<string>
        {
            $"    class {className}",
            "    {",
            $"        template = \"{template}\";",
            $"        difficulty = \"{difficulty}\";"
        };

        var parameters = TrimCommonIndent(mission.Parameters ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(parameters))
        {
            lines.Add("        class Params");
            lines.Add("        {");
            foreach (var line in parameters.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                lines.Add($"            {line.Trim()}");
            }

            lines.Add("        };");
        }

        lines.Add("    };");
        return string.Join(Environment.NewLine, lines);
    }

    private static string NormalizeArma3Difficulty(string? difficulty)
    {
        var value = difficulty?.Trim();
        return value?.ToLowerInvariant() switch
        {
            "recruit" => "Recruit",
            "regular" => "Regular",
            "veteran" => "Veteran",
            "custom" => "Custom",
            _ => "Regular"
        };
    }

    private static string SanitizeCfgClassName(string? value)
    {
        var clean = Regex.Replace(value ?? "", @"[^A-Za-z0-9_]", "", RegexOptions.CultureInvariant);
        if (string.IsNullOrWhiteSpace(clean))
        {
            return "Mission1";
        }

        return char.IsLetter(clean[0]) || clean[0] == '_'
            ? clean
            : "Mission" + clean;
    }

    private static bool TryFindFirstMissionBlock(string content, out CfgClassBlock block)
    {
        block = default;
        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            return false;
        }

        var missionsBody = content.Substring(missionsBlock.BodyStart, missionsBlock.BodyEnd - missionsBlock.BodyStart);
        var match = Regex.Match(missionsBody, @"\bclass\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return false;
        }

        var absoluteStart = missionsBlock.BodyStart + match.Index;
        return TryFindClassBlockAt(content, absoluteStart, out block);
    }

    private static IReadOnlyList<CfgClassBlock> GetChildClassBlocks(string content, CfgClassBlock parentBlock)
    {
        var blocks = new List<CfgClassBlock>();
        var searchIndex = parentBlock.BodyStart;
        while (searchIndex < parentBlock.BodyEnd)
        {
            var match = Regex.Match(
                content[searchIndex..parentBlock.BodyEnd],
                @"\bclass\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success)
            {
                break;
            }

            var absoluteStart = searchIndex + match.Index;
            if (!TryFindClassBlockAt(content, absoluteStart, out var block) || block.End > parentBlock.BodyEnd)
            {
                break;
            }

            blocks.Add(block);
            searchIndex = block.End;
        }

        return blocks;
    }

    private static string TrimCommonIndent(string value)
    {
        var lines = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var nonEmpty = lines.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (nonEmpty.Length == 0)
        {
            return "";
        }

        var minIndent = nonEmpty.Min(x => x.TakeWhile(char.IsWhiteSpace).Count());
        return string.Join(Environment.NewLine, lines.Select(x => x.Length >= minIndent ? x[minIndent..] : x));
    }

    private static string ToCfgBool(bool value) => value ? "1" : "0";

    private static string QuoteCfg(string? value) =>
        "\"" + (value ?? "").Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
