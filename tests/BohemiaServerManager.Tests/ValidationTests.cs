using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Validation;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class ValidationTests
{
    [Fact]
    public void ServerCreateRequestValidator_rejects_conflicting_ports()
    {
        var request = new ServerCreateRequest(
            GameKind.Arma3,
            ReleaseBranch.Stable,
            "Server",
            Path.GetFullPath("server"),
            Path.GetFullPath("steamcmd"),
            "anonymous",
            null,
            "default",
            Path.GetFullPath("profiles"),
            Path.GetFullPath("cfg"),
            2302,
            2302,
            2304,
            null,
            null,
            32,
            null,
            null,
            true,
            true,
            "",
            new Dictionary<string, string>());

        var result = new ServerCreateRequestValidator().Validate(request);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(x => x.PropertyName == "QueryPort");
    }
}
