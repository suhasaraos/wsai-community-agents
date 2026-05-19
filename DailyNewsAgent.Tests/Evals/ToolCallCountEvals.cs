using FluentAssertions;

namespace DailyNewsAgent.Tests.Evals;

/// <summary>
/// Structural eval: verifies the agent calls SearchNews the correct number of times
/// (exactly once per community channel = 4 calls) by counting outbound HTTP requests
/// to Bing — no judge LLM required.
/// </summary>
[Collection("NewsTools")]
[Trait("Category", "Eval")]
public class ToolCallCountEvals : EvalBase
{
    [Fact]
    public async Task Agent_CallsSearchNewsExactlyFourTimes()
    {
        var requestLog = new List<Uri?>();

        var mockHttp = RssBuilder.CreateSequentialMockHttpClient(
            BuildPerChannelFeeds(),
            onRequest: req => requestLog.Add(req.RequestUri));

        var agent = BuildAgentWithMockBing(mockHttp);

        await RunAgentAsync(agent);

        requestLog.Should().HaveCount(4,
            because: "the system prompt instructs the agent to call SearchNews once per channel (4 channels)");

        // All requests should hit the Bing News RSS endpoint.
        requestLog.Should().OnlyContain(
            u => u!.Host.Contains("bing.com"),
            because: "SearchNews only calls Bing News RSS");
    }

    [Fact]
    public async Task Agent_SendsDifferentQueryPerChannel()
    {
        var capturedQueries = new List<string>();

        var mockHttp = RssBuilder.CreateSequentialMockHttpClient(
            BuildPerChannelFeeds(),
            onRequest: req =>
            {
                var q = System.Web.HttpUtility.ParseQueryString(req.RequestUri!.Query)["q"];
                if (q is not null) capturedQueries.Add(q);
            });

        var agent = BuildAgentWithMockBing(mockHttp);
        await RunAgentAsync(agent);

        capturedQueries.Should().HaveCount(4, because: "one query per channel");
        capturedQueries.Distinct().Should().HaveCount(4,
            because: "each channel query should be unique — the agent shouldn't reuse the same query");
    }
}
