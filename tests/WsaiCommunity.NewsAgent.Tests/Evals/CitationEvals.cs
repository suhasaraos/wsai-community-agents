using System.Text.RegularExpressions;
using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Evals;

/// <summary>
/// Rule-based eval: verifies that every [N] citation in the output refers to
/// a valid source index. No judge LLM required.
/// </summary>
public class CitationEvals : EvalBase
{
    [Fact]
    public async Task AllCitations_ReferToValidSourceIndices()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        var totalSources = NewsTools.LastSources.Count;

        // Extract every [N] from the output.
        var citations = Regex.Matches(output, @"\[(\d+)\]")
            .Select(m => int.Parse(m.Groups[1].Value))
            .Distinct()
            .ToList();

        citations.Should().NotBeEmpty(because: "agent must use [N] citations");

        foreach (var n in citations)
        {
            n.Should().BeGreaterThan(0,       because: $"[{n}] is below the 1-based index floor");
            n.Should().BeLessThanOrEqualTo(totalSources,
                because: $"[{n}] references a source that does not exist (total sources: {totalSources})");
        }
    }

    [Fact]
    public async Task Output_ContainsAtLeastOneCitation()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        output.Should().MatchRegex(@"\[\d+\]",
            because: "agent must cite at least one article using [N] notation");
    }

    [Fact]
    public async Task Output_DoesNotContainRawUrls()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        // Agent should cite [N], not write out full URLs in the body.
        output.Should().NotMatchRegex(@"https?://\S+",
            because: "URLs must be kept in the source list, not written inline (prevents hallucinated URLs)");
    }
}
