using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Evals;

/// <summary>
/// Structural eval: verifies the agent calls tools the correct number of times
/// (4 SearchNews + 4 SearchBlogs = 8 calls total) by counting outbound HTTP requests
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

        requestLog.Should().HaveCount(8,
            because: "the system prompt instructs 8 tool calls: 4 SearchNews + 4 SearchBlogs (one per channel each)");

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

        capturedQueries.Should().HaveCount(8, because: "4 SearchNews + 4 SearchBlogs queries, one of each per channel");
        capturedQueries.Distinct().Should().HaveCount(8,
            because: "each search query should be unique — news and blog queries per channel should differ");
    }
}
