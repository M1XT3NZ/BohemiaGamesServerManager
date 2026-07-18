using BohemiaServerManager.Core.Models;
using FluentValidation;

namespace BohemiaServerManager.Core.Validation;

public sealed class ServerSettingsUpdateRequestValidator : AbstractValidator<ServerSettingsUpdateRequest>
{
    public ServerSettingsUpdateRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.ProfileName).NotEmpty().MaximumLength(120);
        RuleFor(x => x.InstallationDirectory).NotEmpty().Must(BeRootedPath).WithMessage("Installation directory must be an absolute path.");
        RuleFor(x => x.SteamCmdDirectory).NotEmpty().Must(BeRootedPath).WithMessage("SteamCMD directory must be an absolute path.");
        RuleFor(x => x.ProfileDirectory).NotEmpty().Must(BeRootedPath).WithMessage("Profile directory must be an absolute path.");
        RuleFor(x => x.ConfigurationDirectory).NotEmpty().Must(BeRootedPath).WithMessage("Configuration directory must be an absolute path.");
        RuleFor(x => x.Port).InclusiveBetween(1024, 65535);
        RuleFor(x => x.QueryPort).InclusiveBetween(1024, 65535).NotEqual(x => x.Port);
        RuleFor(x => x.RconPort).InclusiveBetween(1024, 65535).NotEqual(x => x.Port).NotEqual(x => x.QueryPort);
        RuleFor(x => x.MaxPlayers).InclusiveBetween(1, 256);
        RuleFor(x => x.ModKeySyncMode).IsInEnum();
        RuleFor(x => x.CustomKeysDirectory)
            .Must(path => string.IsNullOrWhiteSpace(path) || BeRootedPath(path))
            .WithMessage("Custom keys directory must be an absolute path.");
    }

    private static bool BeRootedPath(string path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path);
}
