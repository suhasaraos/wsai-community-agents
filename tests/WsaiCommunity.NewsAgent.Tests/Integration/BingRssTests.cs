using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Integration;

/// <summary>
/// Integration tests that call the real Bing News RSS endpoint.
/// Gated with Category=Integration — skipped in CI unless explicitly opted in.
/// Run locally: dotnet test --filter "Category=Integration"
/// </summary>
[Collection("NewsTools")]
[Trait("Category", "Integration")]
public class BingRssTests
{
    public BingRssTests()
    {
        // Restore the real shared HttpClient before each integration test.
        NewsTools.Http = new HttpClient();
        NewsTools.Http.DefaultRequestHeaders.UserAgent
            .ParseAdd("Mozilla/5.0 (compatible; AgentFrameworkDemo/1.0)");
        NewsTools.ResetSources();
    }

    [Fact]
    public async Task SearchNews_RealBing_ReturnsAtLeastOneArticle()
    {
        var result = await NewsTools.SearchNews("artificial intelligence 2026");

        result.Should().NotContain("No recent articles",
            because: "Bing should have at least one recent AI article");
        NewsTools.LastSources.Should().NotBeEmpty();
    }

    [Fact]
    public async Task SearchNews_RealBing_ArticlesHaveUrlsAndTitles()
    {
        await NewsTools.SearchNews("large language models 2026");

        foreach (var (title, url) in NewsTools.LastSources)
        {
            title.Should().NotBeNullOrWhiteSpace();
            url.Should().StartWith("http", because: "Bing redirect should be unwrapped to canonical URL");
        }
    }

    [Fact]
    public async Task SearchNews_RealBing_DeduplicatesAcrossTwoCalls()
    {
        // Same query twice — second call should add 0 new articles with overlapping URLs.
        await NewsTools.SearchNews("GitHub Copilot 2026");
        var countAfterFirst = NewsTools.LastSources.Count;

        await NewsTools.SearchNews("GitHub Copilot 2026");

        NewsTools.LastSources.Count.Should().Be(countAfterFirst,
            because: "all URLs from the first call are already in the seen set");
    }
}
