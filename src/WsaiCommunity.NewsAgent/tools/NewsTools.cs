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
public static class NewsTools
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
        "Search Bing News for recent news articles (last ~36 hours) on a topic and return up to " +
        "7 results numbered sequentially relative to the running source list. " +
        "Call this once per community channel topic to gather breaking news for that channel. " +
        "Use the returned reference numbers as citations in your response.")]
    public static async Task<string> SearchNews(
        [Description("The search query targeting one channel topic, e.g. 'AI agents Model Context Protocol 2026'")] string query)
    {
        Console.Error.WriteLine($"[TOOL] SearchNews({query})");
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
            if (newItems.Count >= 7) break;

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
            var clean = System.Text.RegularExpressions.Regex.Replace(desc, "<.*?>", string.Empty).Trim();

            // Format pubDate as a short, readable date string.
            var dateLabel = DateTimeOffset.TryParse(rawDate, out var pd)
                ? pd.ToString("d MMM yyyy")
                : rawDate;

            // Reference index is 1-based relative to the full accumulated sources list.
            int refNum = LastSources.Count + 1;
            LastSources.Add((title, link));
            var snippet = clean.Length > 150 ? clean[..150] + "…" : clean;

            newItems.Add($"[{refNum}] {title} ({dateLabel})\n  {snippet}");
        }

        return newItems.Count > 0
            ? string.Join("\n\n", newItems) +
              "\n\n(Cite articles by their reference number, e.g. [1], [2]. Do not write out full URLs.)"
            : $"No recent articles found for query: {query}";
    }

    [Description(
        "Search for recent blog posts, research papers, and technical writeups (last ~7 days) on a topic. " +
        "Fetches from reputable AI/tech sources including HuggingFace Blog, AWS Machine Learning Blog, " +
        "Google Research, Microsoft Research, Google DeepMind Blog, arXiv (cs.AI + cs.LG), and " +
        "Towards Data Science, supplemented by a Bing News search. Returns up to 10 results numbered " +
        "sequentially relative to the running source list. Call this once per community channel topic after SearchNews. " +
        "Use the returned reference numbers as citations in your response.")]
    public static async Task<string> SearchBlogs(
        [Description("The search query for blogs/papers, e.g. 'AI agents autonomous research paper blog 2026'")] string query)
    {
        Console.Error.WriteLine($"[TOOL] SearchBlogs({query})");
        // Wider 7-day window — blog posts and papers take longer to surface.
        var cutoff = DateTimeOffset.UtcNow.AddDays(-7);

        // Curated RSS feeds from reputable AI/tech sources, always fetched regardless of query.
        // Results are keyword-filtered against the query before inclusion.
        var curatedFeeds = new[]
        {
            "https://huggingface.co/blog/feed.xml",
            "https://aws.amazon.com/blogs/machine-learning/feed/",
            "https://research.google/blog/rss/",
            "https://www.microsoft.com/en-us/research/feed/",
            "https://deepmind.google/blog/rss.xml",
            "https://rss.arxiv.org/rss/cs.AI",
            "https://rss.arxiv.org/rss/cs.LG",
            "https://towardsdatascience.com/feed",
        };

        var newItems = new List<string>();
        var queryTerms = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const int maxCurated = 5;

        // --- 1. Curated feeds ---
        var feedTasks = curatedFeeds.Select(feedUrl => FetchRssFeedAsync(feedUrl));
        var feedResults = await Task.WhenAll(feedTasks);

        foreach (var items in feedResults)
        {
            if (newItems.Count >= maxCurated) break;   // ← outer break
            foreach (var item in items)
            {
                if (newItems.Count >= maxCurated) break;

                var title = item.Element("title")?.Value ?? string.Empty;
                var desc  = item.Element("description")?.Value
                         ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == "summary")?.Value
                         ?? string.Empty;
                var rawDate = item.Element("pubDate")?.Value
                           ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == "updated")?.Value
                           ?? string.Empty;
                var rawLink = item.Element("link")?.Value
                           ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == "link")?.Attribute("href")?.Value
                           ?? string.Empty;

                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(rawLink)) continue;

                // Relevance filter: at least one query term must appear in title or description.
                var combined = (title + " " + desc).ToLowerInvariant();
                if (!queryTerms.Any(t => t.Length > 3 && combined.Contains(t))) continue;

                if (!_seenUrls.Add(rawLink)) continue;

                if (!string.IsNullOrEmpty(rawDate) &&
                    DateTimeOffset.TryParse(rawDate, out var pubDate) &&
                    pubDate < cutoff)
                    continue;

                var clean     = System.Text.RegularExpressions.Regex.Replace(desc, "<.*?>", string.Empty).Trim();
                var dateLabel = DateTimeOffset.TryParse(rawDate, out var pd)
                    ? pd.ToString("d MMM yyyy")
                    : rawDate;

                int refNum = LastSources.Count + 1;
                LastSources.Add((title, rawLink));
                var snippet = clean.Length > 150 ? clean[..150] + "…" : clean;
                newItems.Add($"[{refNum}] {title} ({dateLabel})\n  {snippet}");
            }
        }

        // --- 2. Bing News supplement (freshness=Week) ---
        var bingUrl = $"https://www.bing.com/news/search?q={Uri.EscapeDataString(query)}&format=RSS&freshness=Week";
        string bingRss;
        try { bingRss = await Http.GetStringAsync(bingUrl); }
        catch { bingRss = string.Empty; }

        if (!string.IsNullOrEmpty(bingRss))
        {
            XDocument bingDoc;
            try { bingDoc = XDocument.Parse(bingRss); }
            catch { bingDoc = null!; }

            if (bingDoc != null)
            {
                foreach (var item in bingDoc.Descendants("item"))
                {
                    if (newItems.Count >= 8) break;

                    var title   = item.Element("title")?.Value   ?? "(no title)";
                    var rawDate = item.Element("pubDate")?.Value ?? string.Empty;
                    var rawLink = UnwrapBingUrl(item.Element("link")?.Value ?? string.Empty);
                    var desc    = item.Element("description")?.Value ?? string.Empty;

                    if (!string.IsNullOrEmpty(rawLink) && !_seenUrls.Add(rawLink)) continue;

                    if (!string.IsNullOrEmpty(rawDate) &&
                        DateTimeOffset.TryParse(rawDate, out var pubDate) &&
                        pubDate < cutoff)
                        continue;

                    var clean     = System.Text.RegularExpressions.Regex.Replace(desc, "<.*?>", string.Empty).Trim();
                    var dateLabel = DateTimeOffset.TryParse(rawDate, out var pd)
                        ? pd.ToString("d MMM yyyy")
                        : rawDate;

                    int refNum = LastSources.Count + 1;
                    LastSources.Add((title, rawLink));
                    var snippet = clean.Length > 150 ? clean[..150] + "…" : clean;
                    newItems.Add($"[{refNum}] {title} ({dateLabel})\n  {snippet}");
                }
            }
        }

        return newItems.Count > 0
            ? string.Join("\n\n", newItems) +
              "\n\n(Cite articles by their reference number, e.g. [1], [2]. Do not write out full URLs.)"
            : $"No recent blog/paper results found for query: {query}";
    }

    // Fetch an RSS/Atom feed, silently returning an empty list on any error.
    private static async Task<IEnumerable<XElement>> FetchRssFeedAsync(string feedUrl)
    {
        try
        {
            var xml = await Http.GetStringAsync(feedUrl);
            var doc = XDocument.Parse(xml);
            // RSS <item> or Atom <entry>
            return doc.Descendants("item")
                .Concat(doc.Descendants()
                    .Where(e => e.Name.LocalName == "entry"));
        }
        catch
        {
            return Enumerable.Empty<XElement>();
        }
    }

    // Bing redirect URLs have the real destination in the "url" query parameter.
    private static string UnwrapBingUrl(string url)
    {
        if (!url.Contains("bing.com/news/apiclick.aspx")) return url;
        var match = System.Text.RegularExpressions.Regex.Match(url, @"[?&]url=([^&]+)");
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : url;
    }
}
