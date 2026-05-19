using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Evals;

/// <summary>
/// Rule-based eval: verifies that the agent's output follows WhatsApp formatting
/// rules defined in the system prompt — without calling a judge LLM.
/// Fast and deterministic; included in every eval run.
/// </summary>
public class FormatComplianceEvals : EvalBase
{
    [Fact]
    public async Task Output_ContainsNoMarkdownHeadings()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        // Markdown headings are forbidden in WhatsApp output.
        output.Should().NotMatchRegex(@"(?m)^#{1,3} ",
            because: "agent must use WhatsApp syntax (*HEADING*), not Markdown (#)");
    }

    [Fact]
    public async Task Output_ContainsNoMarkdownBold()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        output.Should().NotMatchRegex(@"\*\*[^*]+\*\*",
            because: "agent must use WhatsApp *bold* (single asterisk), not Markdown **bold**");
    }

    [Fact]
    public async Task Output_ContainsWhatsAppBoldSyntax()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        output.Should().MatchRegex(@"\*[^*\n]+\*",
            because: "channel headings and article titles should use WhatsApp *bold*");
    }

    [Fact]
    public async Task Output_ContainsBulletPoints()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        output.Should().Contain("•", because: "article lists must use WhatsApp bullet (•)");
    }

    [Fact]
    public async Task Output_ContainsRoundupSection()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        output.Should().ContainEquivalentOf("Roundup",
            because: "the system prompt mandates a '📢 Tech & AI Roundup' synthesis section");
    }

    [Fact]
    public async Task Output_ContainsFourChannelSections()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        // Each channel heading should appear somewhere in the output.
        output.Should().ContainEquivalentOf("AI Agents",       because: "channel 1 must be present");
        output.Should().ContainEquivalentOf("Business",        because: "channel 2 must be present");
        output.Should().ContainEquivalentOf("GenAI",           because: "channel 3 must be present");
        output.Should().ContainEquivalentOf("Dev Productivity",because: "channel 4 must be present");
    }
}
