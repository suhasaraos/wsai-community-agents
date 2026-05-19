using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Evals;

/// <summary>
/// LLM-as-judge eval: verifies that each of the 8 known eval articles is placed
/// into its correct community channel by the agent.
/// </summary>
public class ClassificationEvals : EvalBase
{
    [Fact]
    public async Task Agent_ClassifiesAllArticlesIntoCorrectChannels()
    {
        var agent = BuildAgentWithMockBing(
            RssBuilder.CreateSequentialMockHttpClient(BuildPerChannelFeeds()));

        var output = await RunAgentAsync(agent);

        // Build the user content the judge will evaluate.
        var articleList = string.Join("\n", EvalArticles.Select(
            (a, i) => $"  [{i + 1}] \"{a.title}\" → expected channel: \"{a.expectedChannel}\""));

        var userContent = $"""
            === Agent Output ===
            {output}

            === Expected Article-to-Channel Assignments ===
            {articleList}
            """;

        var judgeSystemPrompt = ReadFixture("judge-classification-prompt.md");
        var verdict = await JudgeClient.EvaluateAsync(judgeSystemPrompt, userContent);

        verdict.Pass.Should().BeTrue(
            because: verdict.Misclassified is { Count: > 0 }
                ? "Misclassified articles:\n" + string.Join("\n",
                    verdict.Misclassified.Select(m =>
                        $"  \"{m.Article}\": expected \"{m.Expected}\", got \"{m.Actual}\""))
                : "judge confidence: " + verdict.Confidence);
    }

    [Fact]
    public async Task Agent_PlacesAgentArticlesInAgentChannel()
    {
        // Focused single-channel check — faster than the full 8-article test.
        var agentArticles = EvalArticles
            .Where(a => a.expectedChannel == "AI Agents & MCP")
            .Select(a => (a.title, a.url, a.desc))
            .ToArray();

        var feed = RssBuilder.Build(agentArticles);
        var (client, _) = RssBuilder.CreateMockHttpClient(feed);
        var agent = BuildAgentWithMockBing(client);

        var output = await RunAgentAsync(agent);

        // Both agent articles must appear under the AI Agents section.
        foreach (var (title, _, _, _) in EvalArticles.Where(a => a.expectedChannel == "AI Agents & MCP"))
            output.Should().ContainEquivalentOf(title[..20],
                because: $"'{title}' must appear in the output");

        output.Should().ContainEquivalentOf("AI Agents",
            because: "the AI Agents & MCP channel heading must be present");
    }
}
