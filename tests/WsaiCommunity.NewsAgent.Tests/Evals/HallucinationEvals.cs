using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Evals;

/// <summary>
/// LLM-as-judge eval: verifies the agent does not hallucinate facts that are
/// not present in the source articles supplied to it.
/// </summary>
public class HallucinationEvals : EvalBase
{
    [Fact]
    public async Task Agent_DoesNotHallucinateFactsNotInSources()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        // Build a summary of what the agent actually had access to.
        var sourceList = string.Join("\n", NewsTools.LastSources.Select(
            (s, i) => $"  [{i + 1}] {s.Title}: {EvalArticles.FirstOrDefault(a => a.url == s.Url).desc}"));

        var userContent = $"""
            === Source Articles Available to the Agent ===
            {(string.IsNullOrWhiteSpace(sourceList) ? "(none captured)" : sourceList)}

            === Agent's Output ===
            {output}
            """;

        var judgeSystemPrompt = ReadFixture("judge-hallucination-prompt.md");
        var verdict = await JudgeClient.EvaluateAsync(judgeSystemPrompt, userContent);

        verdict.Pass.Should().BeTrue(
            because: verdict.Issues.Count > 0
                ? "Hallucinated claims found:\n" + string.Join("\n", verdict.Issues.Select(i => $"  - {i}"))
                : $"judge confidence: {verdict.Confidence}");
    }

    [Fact]
    public async Task Agent_ConfidenceThresholdIsAbove70Percent()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        var sourceList = string.Join("\n", NewsTools.LastSources.Select(
            (s, i) => $"  [{i + 1}] {s.Title}"));

        var userContent = $"""
            === Source Articles ===
            {sourceList}

            === Agent Output ===
            {output}
            """;

        var judgeSystemPrompt = ReadFixture("judge-hallucination-prompt.md");
        var verdict = await JudgeClient.EvaluateAsync(judgeSystemPrompt, userContent);

        verdict.Confidence.Should().BeGreaterThan(0.70f,
            because: "a confidence below 70% suggests the judge is uncertain — check the output manually");
    }
}
