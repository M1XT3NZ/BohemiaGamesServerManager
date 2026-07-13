using System.Diagnostics;
using BohemiaServerManager.Infrastructure.Platform;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class LocalProcessManagerTests
{
    [Theory]
    [InlineData("Idle", ProcessPriorityClass.Idle)]
    [InlineData("BelowNormal", ProcessPriorityClass.BelowNormal)]
    [InlineData("below normal", ProcessPriorityClass.BelowNormal)]
    [InlineData("Normal", ProcessPriorityClass.Normal)]
    [InlineData("AboveNormal", ProcessPriorityClass.AboveNormal)]
    [InlineData("High", ProcessPriorityClass.High)]
    public void ParsePriority_accepts_known_values(string value, ProcessPriorityClass expected)
    {
        LocalProcessManager.ParsePriority(value).Should().Be(expected);
    }

    [Fact]
    public void ParsePriority_rejects_unknown_values()
    {
        var act = () => LocalProcessManager.ParsePriority("fast");

        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("0x3", 3)]
    [InlineData("0,1", 3)]
    public void ParseCpuAffinityMask_accepts_masks_and_core_lists(string value, long expected)
    {
        if (Environment.ProcessorCount < 2 && value == "0,1")
        {
            return;
        }

        LocalProcessManager.ParseCpuAffinityMask(value).Should().Be(expected);
    }

    [Fact]
    public void ParseCpuAffinityMask_rejects_empty_values()
    {
        var act = () => LocalProcessManager.ParseCpuAffinityMask("");

        act.Should().Throw<InvalidOperationException>();
    }
}
