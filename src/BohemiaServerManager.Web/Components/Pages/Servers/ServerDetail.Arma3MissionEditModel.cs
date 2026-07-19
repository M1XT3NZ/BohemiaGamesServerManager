using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private sealed class Arma3MissionEditModel
    {
        public string ClassName { get; set; } = "Mission1";
        public string Template { get; set; } = "";
        public string Difficulty { get; set; } = "Regular";
        public List<MissionParameterEditModel> Parameters { get; set; } = [];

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
                new()
                {
                    ClassName = model.MissionClassName,
                    Template = model.MissionTemplate,
                    Difficulty = string.IsNullOrWhiteSpace(model.Difficulty) ? "Regular" : model.Difficulty,
                    Parameters = MissionParameterEditModel.ParseMany(model.MissionParameters)
                }
            ];
        }

        public Arma3MissionConfigurationModel ToModel() =>
            new(ClassName, Template, Difficulty, SerializeParameters());

        public string SerializeParameters() =>
            string.Join(
                Environment.NewLine,
                Parameters
                    .Select(x => x.ToCfgAssignment())
                    .Where(x => !string.IsNullOrWhiteSpace(x)));

        private static Arma3MissionEditModel FromMissionModel(Arma3MissionConfigurationModel model) => new()
        {
            ClassName = model.ClassName,
            Template = model.Template,
            Difficulty = string.IsNullOrWhiteSpace(model.Difficulty) ? "Regular" : model.Difficulty,
            Parameters = MissionParameterEditModel.ParseMany(model.Parameters)
        };
    }
}
