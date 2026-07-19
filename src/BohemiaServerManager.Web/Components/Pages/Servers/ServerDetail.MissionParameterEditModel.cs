namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private sealed class MissionParameterEditModel
    {
        public string Name { get; set; } = "";
        public string ValueKind { get; set; } = "Number";
        public string Value { get; set; } = "";

        public static List<MissionParameterEditModel> ParseMany(string value)
        {
            var rows = new List<MissionParameterEditModel>();
            foreach (var line in value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                var match = System.Text.RegularExpressions.Regex.Match(
                    trimmed,
                    @"^(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?<value>.*?)\s*;?$",
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                if (!match.Success)
                {
                    rows.Add(new MissionParameterEditModel { ValueKind = "Raw", Value = trimmed });
                    continue;
                }

                var rawValue = match.Groups["value"].Value.Trim();
                rows.Add(new MissionParameterEditModel
                {
                    Name = match.Groups["name"].Value,
                    ValueKind = InferKind(rawValue),
                    Value = Unquote(rawValue)
                });
            }

            return rows;
        }

        public string ToCfgAssignment()
        {
            if (string.Equals(ValueKind, "Raw", StringComparison.OrdinalIgnoreCase))
            {
                var raw = Value.Trim();
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return "";
                }

                return raw.EndsWith(';') ? raw : raw + ";";
            }

            var name = SanitizeCfgIdentifier(Name);
            if (string.IsNullOrWhiteSpace(name))
            {
                return "";
            }

            var value = ValueKind switch
            {
                "String" => "\"" + Value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
                "Boolean" => IsTruthy(Value) ? "1" : "0",
                _ => string.IsNullOrWhiteSpace(Value) ? "0" : Value.Trim()
            };
            return $"{name} = {value};";
        }

        private static string InferKind(string value)
        {
            var trimmed = value.Trim();
            if (trimmed.StartsWith('"') && trimmed.EndsWith('"'))
            {
                return "String";
            }

            if (trimmed is "true" or "false" or "True" or "False")
            {
                return "Boolean";
            }

            return "Number";
        }

        private static string Unquote(string value)
        {
            var trimmed = value.Trim();
            return trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"')
                ? trimmed[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal)
                : trimmed;
        }

        private static bool IsTruthy(string value) =>
            value.Trim().Equals("1", StringComparison.OrdinalIgnoreCase)
            || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase);

        private static string SanitizeCfgIdentifier(string value) =>
            System.Text.RegularExpressions.Regex.Replace(value.Trim(), @"[^A-Za-z0-9_]", "", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }
}
