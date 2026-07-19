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
    private static string? ReadCfgArrayFirstString(string content, string key)
    {
        var match = Regex.Match(content, $@"^\s*{Regex.Escape(key)}\[\]\s*=\s*\{{(?<body>.*?)\}}\s*;", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var item = Regex.Match(match.Groups["body"].Value, @"""(?<value>(?:\\""|[^""])*)""", RegexOptions.Singleline);
        return item.Success ? item.Groups["value"].Value.Replace("\\\"", "\"", StringComparison.Ordinal) : null;
    }

    private static IReadOnlyList<string> ReadCfgArrayStrings(string content, string key)
    {
        var match = Regex.Match(content, $@"^\s*{Regex.Escape(key)}\[\]\s*=\s*\{{(?<body>.*?)\}}\s*;", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return [];
        }

        return Regex.Matches(match.Groups["body"].Value, @"""(?<value>(?:\\""|[^""])*)""", RegexOptions.Singleline)
            .Select(x => x.Groups["value"].Value.Replace("\\\"", "\"", StringComparison.Ordinal))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToArray();
    }

    private static string ToCsv(IEnumerable<string> values) =>
        string.Join(", ", values.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static string? ReadMissionTemplate(string content)
    {
        var match = Regex.Match(content, @"template\s*=\s*""?(?<value>[^"";]+)""?\s*;", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        return match.Success ? match.Groups["value"].Value.Trim() : null;
    }

    private static string ReadMissionClassName(string content)
    {
        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            return "Mission1";
        }

        var body = content.Substring(missionsBlock.BodyStart, missionsBlock.BodyEnd - missionsBlock.BodyStart);
        var match = Regex.Match(body, @"\bclass\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["name"].Value : "Mission1";
    }

    private static string ReadMissionParameters(string content)
    {
        if (!TryFindFirstMissionBlock(content, out var missionBlock))
        {
            return "";
        }

        var missionBody = content.Substring(missionBlock.BodyStart, missionBlock.BodyEnd - missionBlock.BodyStart);
        if (!TryFindClassBlock(missionBody, "Params", out var paramsBlock))
        {
            return "";
        }

        var parameters = missionBody.Substring(paramsBlock.BodyStart, paramsBlock.BodyEnd - paramsBlock.BodyStart);
        return TrimCommonIndent(parameters).Trim();
    }

    private static IReadOnlyList<Arma3MissionConfigurationModel> ReadArma3Missions(string content)
    {
        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            var legacyTemplate = ReadMissionTemplate(content);
            return string.IsNullOrWhiteSpace(legacyTemplate)
                ? []
                : [new Arma3MissionConfigurationModel("Mission1", legacyTemplate, ReadCfgString(content, "difficulty") ?? "Regular", "")];
        }

        var missions = new List<Arma3MissionConfigurationModel>();
        foreach (var missionBlock in GetChildClassBlocks(content, missionsBlock))
        {
            var missionBody = content.Substring(missionBlock.BodyStart, missionBlock.BodyEnd - missionBlock.BodyStart);
            var template = ReadCfgString(missionBody, "template");
            if (string.IsNullOrWhiteSpace(template))
            {
                continue;
            }

            var parameters = "";
            if (TryFindClassBlock(missionBody, "Params", out var paramsBlock))
            {
                parameters = TrimCommonIndent(missionBody.Substring(paramsBlock.BodyStart, paramsBlock.BodyEnd - paramsBlock.BodyStart)).Trim();
            }

            missions.Add(new Arma3MissionConfigurationModel(
                missionBlock.Name,
                template,
                ReadCfgString(missionBody, "difficulty") ?? "Regular",
                parameters));
        }

        return missions;
    }
}
