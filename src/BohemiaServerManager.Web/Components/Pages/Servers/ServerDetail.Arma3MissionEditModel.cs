using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private sealed class Arma3MissionEditModel
    {
        private const string GenericPreset = "Generic";
        private const string AntistasiPreset = "Antistasi";

        public string ClassName { get; set; } = "Mission1";
        public string Template { get; set; } = "";
        public string Difficulty { get; set; } = "Regular";
        public string MissionPreset { get; set; } = GenericPreset;
        public int AntistasiAutoLoadLastGame { get; set; } = 60;
        public int AntistasiLogLevel { get; set; } = 2;
        public int AntistasiLogDebugConsole { get; set; } = 1;
        public string AntistasiMapTemplate { get; set; } = "";
        public List<MissionParameterEditModel> Parameters { get; set; } = [];
        public bool IsAntistasiPreset => string.Equals(MissionPreset, AntistasiPreset, StringComparison.OrdinalIgnoreCase);
        public IEnumerable<MissionParameterEditModel> EditableParameters => IsAntistasiPreset
            ? Parameters.Where(x => !IsAntistasiManagedParameter(x.Name))
            : Parameters;

        public static List<Arma3MissionEditModel> FromModel(Arma3ConfigurationModel model)
        {
            if (model.Missions is { Count: > 0 })
            {
                return model.Missions
                    .Select(FromMissionModel)
                    .ToList();
            }

            if (string.IsNullOrWhiteSpace(model.MissionTemplate))
            {
                return [];
            }

            return
            [
                FromMissionModel(new Arma3MissionConfigurationModel(
                    model.MissionClassName,
                    model.MissionTemplate,
                    string.IsNullOrWhiteSpace(model.Difficulty) ? "Regular" : model.Difficulty,
                    model.MissionParameters))
            ];
        }

        public void ApplyPresetDefaults()
        {
            if (!IsAntistasiPreset)
            {
                return;
            }

            AntistasiAutoLoadLastGame = ReadIntParameter("autoLoadLastGame", AntistasiAutoLoadLastGame);
            AntistasiLogLevel = ReadIntParameter("LogLevel", AntistasiLogLevel);
            AntistasiLogDebugConsole = ReadIntParameter("A3A_logDebugConsole", AntistasiLogDebugConsole);
            AntistasiMapTemplate = Template;
        }

        public Arma3MissionConfigurationModel ToModel() =>
            new(ClassName, Template, Difficulty, SerializeParameters());

        public string SerializeParameters() =>
            string.Join(
                Environment.NewLine,
                BuildParameters()
                    .Select(x => x.ToCfgAssignment())
                    .Where(x => !string.IsNullOrWhiteSpace(x)));

        private IReadOnlyList<MissionParameterEditModel> BuildParameters()
        {
            var parameters = Parameters.ToList();
            if (IsAntistasiPreset)
            {
                UpsertNumberParameter(parameters, "autoLoadLastGame", AntistasiAutoLoadLastGame);
                UpsertNumberParameter(parameters, "LogLevel", AntistasiLogLevel);
                UpsertNumberParameter(parameters, "A3A_logDebugConsole", AntistasiLogDebugConsole);
            }

            return parameters;
        }

        private int ReadIntParameter(string name, int fallback)
        {
            var parameter = Parameters.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            return parameter is not null && int.TryParse(parameter.Value, out var value)
                ? value
                : fallback;
        }

        private static void UpsertNumberParameter(List<MissionParameterEditModel> parameters, string name, int value)
        {
            var parameter = parameters.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (parameter is null)
            {
                parameters.Add(new MissionParameterEditModel
                {
                    Name = name,
                    ValueKind = "Number",
                    Value = value.ToString()
                });
                return;
            }

            parameter.Name = name;
            parameter.ValueKind = "Number";
            parameter.Value = value.ToString();
        }

        private static Arma3MissionEditModel FromMissionModel(Arma3MissionConfigurationModel model)
        {
            var mission = new Arma3MissionEditModel
            {
                ClassName = model.ClassName,
                Template = model.Template,
                Difficulty = string.IsNullOrWhiteSpace(model.Difficulty) ? "Regular" : model.Difficulty,
                Parameters = MissionParameterEditModel.ParseMany(model.Parameters)
            };
            if (LooksLikeAntistasi(mission))
            {
                mission.MissionPreset = AntistasiPreset;
                mission.ApplyPresetDefaults();
            }

            return mission;
        }

        private static bool LooksLikeAntistasi(Arma3MissionEditModel mission) =>
            mission.Template.Contains("Antistasi", StringComparison.OrdinalIgnoreCase)
            || mission.Parameters.Any(x => string.Equals(x.Name, "autoLoadLastGame", StringComparison.OrdinalIgnoreCase))
            || mission.Parameters.Any(x => string.Equals(x.Name, "A3A_logDebugConsole", StringComparison.OrdinalIgnoreCase));

        private static bool IsAntistasiManagedParameter(string name) =>
            string.Equals(name, "autoLoadLastGame", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "LogLevel", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "A3A_logDebugConsole", StringComparison.OrdinalIgnoreCase);
    }
}
