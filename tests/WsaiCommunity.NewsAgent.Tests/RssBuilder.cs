using System.Net;
using System.Text;
using Moq;
using Moq.Protected;

namespace WsaiCommunity.NewsAgent.Tests;

/// <summary>
/// Helpers for building RSS XML and mock HttpClients used across unit tests and evals.
/// </summary>
internal static class RssBuilder
{
    /// <summary>Generate a minimal valid RSS feed XML string from the provided articles.</summary>
    /// <param name="hoursAgo">How many hours ago the articles were published. Defaults to 1.</param>
    public static string Build(
        IEnumerable<(string title, string url, string desc)> articles,
        double hoursAgo = 1.0)
    {
        var pubDate = DateTimeOffset.UtcNow.AddHours(-hoursAgo).ToString("R");
        var items = string.Concat(articles.Select(a => $"""

            <item>
              <title><![CDATA[{a.title}]]></title>
              <pubDate>{pubDate}</pubDate>
              <link>{a.url}</link>
              <description><![CDATA[{a.desc}]]></description>
            </item>
"""));

        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <rss version="2.0">
              <channel>
                <title>Bing News</title>{items}
              </channel>
            </rss>
            """;
    }

    /// <summary>
    /// Create an HttpClient backed by a mock handler that returns the same RSS XML for every request.
    /// Optionally supplies a callback so callers can record which requests were made.
    /// </summary>
    public static (HttpClient Client, Mock<HttpMessageHandler> Handler) CreateMockHttpClient(
        string rssXml,
        Action<HttpRequestMessage>? onRequest = null)
    {
        var handler = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>((req, _) =>
            {
                onRequest?.Invoke(req);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(rssXml, Encoding.UTF8, "application/rss+xml")
                });
            });

        return (new HttpClient(handler.Object), handler);
    }

    /// <summary>
    /// Create an HttpClient that returns a different RSS feed per sequential call.
    /// Useful for simulating distinct SearchNews queries returning different article batches.
    /// </summary>
    public static HttpClient CreateSequentialMockHttpClient(
        IReadOnlyList<string> perCallRssXmls,
        Action<HttpRequestMessage>? onRequest = null)
    {
        var callIndex = 0;
        var handler = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>((req, _) =>
            {
                onRequest?.Invoke(req);
                var index = Math.Min(callIndex++, perCallRssXmls.Count - 1);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(perCallRssXmls[index], Encoding.UTF8, "application/rss+xml")
                });
            });

        return new HttpClient(handler.Object);
    }
}
