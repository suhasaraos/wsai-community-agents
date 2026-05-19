using FluentAssertions;

namespace WsaiCommunity.NewsAgent.Tests.Unit;

/// <summary>
/// All tests here use the shared static NewsTools state (Http, LastSources, _seenUrls).
/// The [Collection] attribute ensures they never run in parallel with each other.
/// </summary>
[Collection("NewsTools")]
public class NewsToolsTests
{
    // ── Helpers ─────────────────────────────────────────────────────────────

    private static void SetMockHttp(string rssXml, Action<HttpRequestMessage>? onRequest = null)
    {
        var (client, _) = RssBuilder.CreateMockHttpClient(rssXml, onRequest);
        NewsTools.Http = client;
    }

    // Run before every test — clears shared static state.
    private static void Reset() => NewsTools.ResetSources();

    // ── RSS parsing — happy path ─────────────────────────────────────────────

    [Fact]
    public async Task SearchNews_ParsesTitleAndLink()
    {
        Reset();
        var feed = RssBuilder.Build([("My Article", "https://example.com/a1", "Some content.")]);
        SetMockHttp(feed);

        var result = await NewsTools.SearchNews("test");

        result.Should().Contain("My Article");
        NewsTools.LastSources.Should().ContainSingle();
        NewsTools.LastSources[0].Title.Should().Be("My Article");
        NewsTools.LastSources[0].Url.Should().Be("https://example.com/a1");
    }

    [Fact]
    public async Task SearchNews_FormatsDateLabel()
    {
        Reset();
        var pubDate = new DateTimeOffset(2026, 5, 18, 10, 0, 0, TimeSpan.Zero).ToString("R");
        var xml = $"""
            <?xml version="1.0"?>
            <rss version="2.0"><channel>
              <item>
                <title>Article</title>
                <pubDate>{pubDate}</pubDate>
                <link>https://example.com/b1</link>
                <description>Desc</description>
              </item>
            </channel></rss>
            """;
        SetMockHttp(xml);

        var result = await NewsTools.SearchNews("query");

        result.Should().Contain("18 May 2026");
    }

    // ── 36-hour date filter ──────────────────────────────────────────────────

    [Fact]
    public async Task SearchNews_ExcludesArticlesOlderThan36Hours()
    {
        Reset();
        var oldDate = DateTimeOffset.UtcNow.AddHours(-37).ToString("R");
        var xml = $"""
            <?xml version="1.0"?>
            <rss version="2.0"><channel>
              <item>
                <title>Stale Article</title>
                <pubDate>{oldDate}</pubDate>
                <link>https://example.com/old</link>
                <description>Old</description>
              </item>
            </channel></rss>
            """;
        SetMockHttp(xml);

        var result = await NewsTools.SearchNews("query");

        result.Should().Contain("No recent articles");
        NewsTools.LastSources.Should().BeEmpty();
    }

    [Fact]
    public async Task SearchNews_IncludesArticlesWithin36Hours()
    {
        Reset();
        var feed = RssBuilder.Build([("Fresh", "https://example.com/fresh", "New stuff.")], hoursAgo: 35.9);
        SetMockHttp(feed);

        var result = await NewsTools.SearchNews("query");

        result.Should().Contain("Fresh");
    }

    // ── 7-article cap ────────────────────────────────────────────────────────

    [Fact]
    public async Task SearchNews_ReturnsMaxSevenArticles()
    {
        Reset();
        var articles = Enumerable.Range(1, 15)
            .Select(i => ($"Article {i}", $"https://example.com/a{i}", "desc"))
            .ToArray();
        var feed = RssBuilder.Build(articles);
        SetMockHttp(feed);

        await NewsTools.SearchNews("query");

        NewsTools.LastSources.Should().HaveCount(7);
    }

    // ── Cross-call deduplication ─────────────────────────────────────────────

    [Fact]
    public async Task SearchNews_DeduplicatesAcrossMultipleCalls()
    {
        Reset();
        // Both calls return the same URL.
        var feed = RssBuilder.Build([("Shared Article", "https://example.com/shared", "Desc")]);
        SetMockHttp(feed);

        await NewsTools.SearchNews("q1");
        await NewsTools.SearchNews("q2");

        // URL seen in first call; second call skips it.
        NewsTools.LastSources.Should().ContainSingle(s => s.Url == "https://example.com/shared");
    }

    [Fact]
    public async Task SearchNews_AssignsSequentialReferenceNumbers()
    {
        Reset();
        var feed1 = RssBuilder.Build([("First", "https://example.com/f1", "d")]);
        var feed2 = RssBuilder.Build([("Second", "https://example.com/f2", "d")]);
        var client = RssBuilder.CreateSequentialMockHttpClient([feed1, feed2]);
        NewsTools.Http = client;

        var r1 = await NewsTools.SearchNews("q1");
        var r2 = await NewsTools.SearchNews("q2");

        r1.Should().Contain("[1]");
        r2.Should().Contain("[2]");
    }

    // ── HTML stripping ───────────────────────────────────────────────────────

    [Fact]
    public async Task SearchNews_StripsHtmlTagsFromDescription()
    {
        Reset();
        var feed = RssBuilder.Build([("Article", "https://example.com/h", "<b>Bold</b> and <em>italic</em> text.")]);
        SetMockHttp(feed);

        var result = await NewsTools.SearchNews("query");

        result.Should().Contain("Bold and italic text.");
        result.Should().NotContain("<b>");
        result.Should().NotContain("<em>");
    }

    // ── Bing redirect URL unwrapping ─────────────────────────────────────────

    [Fact]
    public async Task SearchNews_UnwrapsBingRedirectUrls()
    {
        Reset();
        var canonical = "https://techcrunch.com/article";
        var bingRedirect = $"https://www.bing.com/news/apiclick.aspx?ref=FexRss&amp;aid=123&amp;url={Uri.EscapeDataString(canonical)}&amp;c=xyz";
        var xml = $"""
            <?xml version="1.0"?>
            <rss version="2.0"><channel>
              <item>
                <title>TC Article</title>
                <pubDate>{DateTimeOffset.UtcNow.AddHours(-1):R}</pubDate>
                <link>{bingRedirect}</link>
                <description>Content</description>
              </item>
            </channel></rss>
            """;
        SetMockHttp(xml);

        await NewsTools.SearchNews("query");

        NewsTools.LastSources.Should().ContainSingle(s => s.Url == canonical);
    }

    // ── Empty / malformed feed ───────────────────────────────────────────────

    [Fact]
    public async Task SearchNews_ReturnsNoArticlesMessageOnEmptyFeed()
    {
        Reset();
        var empty = """<?xml version="1.0"?><rss version="2.0"><channel></channel></rss>""";
        SetMockHttp(empty);

        var result = await NewsTools.SearchNews("query");

        result.Should().Contain("No recent articles");
        NewsTools.LastSources.Should().BeEmpty();
    }

    [Fact]
    public async Task SearchNews_DoesNotThrowOnMissingFields()
    {
        Reset();
        // Item has no link or description.
        var xml = $"""
            <?xml version="1.0"?>
            <rss version="2.0"><channel>
              <item>
                <title>Minimal</title>
                <pubDate>{DateTimeOffset.UtcNow.AddHours(-1):R}</pubDate>
              </item>
            </channel></rss>
            """;
        SetMockHttp(xml);

        var act = () => NewsTools.SearchNews("query");

        await act.Should().NotThrowAsync();
    }

    // ── ResetSources ────────────────────────────────────────────────────────

    [Fact]
    public async Task ResetSources_ClearsPreviousRunState()
    {
        Reset();
        var feed = RssBuilder.Build([("A", "https://example.com/a", "d")]);
        SetMockHttp(feed);
        await NewsTools.SearchNews("q");
        NewsTools.LastSources.Should().HaveCount(1);

        // Second run starts clean.
        NewsTools.ResetSources();
        NewsTools.LastSources.Should().BeEmpty();

        // Same URL is accepted again after reset.
        await NewsTools.SearchNews("q");
        NewsTools.LastSources.Should().HaveCount(1);
    }
}
