using System.ComponentModel;
using System.Xml.Linq;

/// <summary>
/// Tool group: news search capabilities surfaced to the AI agent via function calling.
/// Each public static method decorated with [Description] is registered as a callable tool.
///
/// Design notes:
///   • LastSources is accumulated across multiple SearchNews calls so the caller can print
///     a complete, deduplicated sources list after the agent finishes its agentic loop.
///   • The caller (Program.cs) is responsible for clearing LastSources once before starting
///     an agent run — not the tool itself — so multi-search runs are handled correctly.
/// </summary>
internal static class NewsTools
{
    // Accumulated across all SearchNews calls within one agent run.
    // Program.cs clears this once before invoking the agent.
    public static List<(string Title, string Url)> LastSources { get; } = new();

    // Replaceable for testing — tests inject a mock HttpClient.
    // Defaults to a shared singleton with the correct User-Agent.
    public static HttpClient Http { get; set; } = CreateDefaultHttpClient();

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; AgentFrameworkDemo/1.0)");
        return client;
    }

    // A set for O(1) deduplication across search calls.
    private static readonly HashSet<string> _seenUrls = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Clear accumulated sources before starting a new agent run.</summary>
    public static void ResetSources()
    {
        LastSources.Clear();
        _seenUrls.Clear();
    }

    [Description(
        "Search Bing News for recent articles (last ~36 hours) on a topic and return up to " +
        "10 results numbered sequentially relative to the running source list. " +
        "Call this once per community channel topic to gather articles for that channel. " +
        "Use the returned reference numbers as citations in your response.")]
    public static async Task<string> SearchNews(
        [Description("The search query targeting one channel topic, e.g. 'AI agents Model Context Protocol 2026'")] string query)
    {
        // Gate: only include articles published in the last 36 hours to handle cross-timezone publishing.
        var cutoff = DateTimeOffset.UtcNow.AddHours(-36);

        // freshness=Day restricts Bing's feed to the last 24 hours at source;
        // the pubDate code-filter below adds a further 36-hour safety net.
        var url = $"https://www.bing.com/news/search?q={Uri.EscapeDataString(query)}&format=RSS&freshness=Day";
        var rss = await Http.GetStringAsync(url);

        var doc = XDocument.Parse(rss);

        var newItems = new List<string>();

        foreach (var item in doc.Descendants("item"))
        {
            if (newItems.Count >= 10) break;

            var title   = item.Element("title")?.Value   ?? "(no title)";
            var rawDate = item.Element("pubDate")?.Value ?? string.Empty;
            var rawLink = item.Element("link")?.Value    ?? string.Empty;
            var desc    = item.Element("description")?.Value ?? string.Empty;

            // Unwrap Bing tracking redirect to get the canonical article URL.
            var link = UnwrapBingUrl(rawLink);

            // Skip duplicates seen in earlier SearchNews calls within the same agent run.
            if (!string.IsNullOrEmpty(link) && !_seenUrls.Add(link))
                continue;

            // Skip articles published before the cutoff (cross-timezone safety net).
            if (!string.IsNullOrEmpty(rawDate) &&
                DateTimeOffset.TryParse(rawDate, out var pubDate) &&
                pubDate < cutoff)
                continue;

            // Strip HTML tags from the description snippet.
            var clean = System.Text.RegularExpressions.Regex.Replace(desc, "<.*?>", string.Empty);

            // Format pubDate as a short, readable date string.
            var dateLabel = DateTimeOffset.TryParse(rawDate, out var pd)
                ? pd.ToString("d MMM yyyy")
                : rawDate;

            // Reference index is 1-based relative to the full accumulated sources list.
            int refNum = LastSources.Count + 1;
            LastSources.Add((title, link));

            newItems.Add($"[{refNum}] {title} ({dateLabel})\n  {clean}");
        }

        return newItems.Count > 0
            ? string.Join("\n\n", newItems) +
              "\n\n(Cite articles by their reference number, e.g. [1], [2]. Do not write out full URLs.)"
            : $"No recent articles found for query: {query}";
    }

    // Bing redirect URLs have the real destination in the "url" query parameter.
    private static string UnwrapBingUrl(string url)
    {
        if (!url.Contains("bing.com/news/apiclick.aspx")) return url;
        var match = System.Text.RegularExpressions.Regex.Match(url, @"[?&]url=([^&]+)");
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : url;
    }
}
