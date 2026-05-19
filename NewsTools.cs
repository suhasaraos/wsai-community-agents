using System.ComponentModel;
using System.Xml.Linq;

/// <summary>
/// Tool group: news search capabilities surfaced to the AI agent via function calling.
/// Each public static method decorated with [Description] is registered as a callable tool.
/// </summary>
internal static class NewsTools
{
    // Populated on each SearchNews call so Program.cs can print a guaranteed-correct sources list
    // rather than relying on the model to reproduce long URLs verbatim.
    public static List<(string Title, string Url)> LastSources { get; } = new();

    [Description("Search Bing News for recent articles on a topic and return the top results numbered [1]-[5]. Use these numbers as citations in your response.")]
    public static async Task<string> SearchNews(
        [Description("The search query, e.g. 'AI agents 2025'")] string query)
    {
        LastSources.Clear();

        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; AgentFrameworkDemo/1.0)");

        var url = $"https://www.bing.com/news/search?q={Uri.EscapeDataString(query)}&format=RSS";
        var rss  = await http.GetStringAsync(url);

        var doc   = XDocument.Parse(rss);
        var items = doc.Descendants("item")
            .Take(5)
            .Select((item, idx) =>
            {
                var title   = item.Element("title")?.Value   ?? "(no title)";
                var pubDate = item.Element("pubDate")?.Value ?? string.Empty;
                var rawLink = item.Element("link")?.Value    ?? string.Empty;
                // Bing RSS wraps article URLs in a tracking redirect (/news/apiclick.aspx?...&url=<encoded>&...).
                // Extract and decode the real destination URL.
                var link = UnwrapBingUrl(rawLink);
                var desc    = item.Element("description")?.Value ?? string.Empty;
                // Strip any HTML tags from the snippet
                var clean = System.Text.RegularExpressions.Regex.Replace(desc, "<.*?>", string.Empty);
                LastSources.Add((title, link));
                return $"[{idx + 1}] {title} ({pubDate})\n  {clean}";
            })
            .ToList();

        return items.Count > 0
            ? string.Join("\n\n", items) + "\n\n(Cite articles by number, e.g. [1], [2]. Do not write out full URLs.)"
            : "No news articles found for this query.";
    }

    // Bing redirect URLs have the real destination in the "url" query parameter.
    private static string UnwrapBingUrl(string url)
    {
        if (!url.Contains("bing.com/news/apiclick.aspx")) return url;
        var match = System.Text.RegularExpressions.Regex.Match(url, @"[?&]url=([^&]+)");
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : url;
    }
}
