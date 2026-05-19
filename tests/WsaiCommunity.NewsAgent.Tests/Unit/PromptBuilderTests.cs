using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Unit;
using WsaiCommunity.Shared.Providers;
using WsaiCommunity.Shared.Utilities;

public class PromptBuilderTests
{
    [Fact]
    public void Build_ReplacesTodayPlaceholder()
    {
        var date = new DateOnly(2026, 5, 19);
        var result = PromptBuilder.Build("Today is {today}.", date);
        result.Should().Be("Today is 19 May 2026.");
    }

    [Fact]
    public void Build_ReplacesYesterdayPlaceholder()
    {
        var date = new DateOnly(2026, 5, 19);
        var result = PromptBuilder.Build("Yesterday was {yesterday}.", date);
        result.Should().Be("Yesterday was 18 May 2026.");
    }

    [Fact]
    public void Build_ReplacesBothPlaceholders()
    {
        var date = new DateOnly(2026, 5, 19);
        var template = "From {yesterday} to {today}.";
        var result = PromptBuilder.Build(template, date);
        result.Should().Be("From 18 May 2026 to 19 May 2026.");
    }

    [Fact]
    public void Build_TrimsLeadingAndTrailingWhitespace()
    {
        var result = PromptBuilder.Build("  hello  ", new DateOnly(2026, 5, 19));
        result.Should().Be("hello");
    }

    [Fact]
    public void Build_WorksCorrectlyAtMonthBoundary()
    {
        // May 1 — yesterday should roll back to April 30.
        var date = new DateOnly(2026, 5, 1);
        var result = PromptBuilder.Build("{yesterday} -> {today}", date);
        result.Should().Be("30 Apr 2026 -> 1 May 2026");
    }

    [Fact]
    public void Build_LeavesTemplateUnchangedWhenNoPlaceholders()
    {
        var result = PromptBuilder.Build("No placeholders here.", new DateOnly(2026, 5, 19));
        result.Should().Be("No placeholders here.");
    }
}
