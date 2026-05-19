using System.ComponentModel;
using System.Xml.Linq;

/// <summary>
/// Tool group: news search capabilities surfaced to the AI agent via function calling.
/// Each public static method decorated with [Description] is registered as a callable tool.
/// </summary>
internal static class NewsTools
{
    [Description("Search Bing News for recent articles on a topic and return the top results with source URLs.")]
    public static async Task<string> SearchNews(
        [Description("The search query, e.g. 'AI agents 2025'")] string query)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; AgentFrameworkDemo/1.0)");

        var url = $"https://www.bing.com/news/search?q={Uri.EscapeDataString(query)}&format=RSS";
        var rss  = await http.GetStringAsync(url);

        var doc   = XDocument.Parse(rss);
        var items = doc.Descendants("item")
            .Take(5)
            .Select(item =>
            {
                var title   = item.Element("title")?.Value   ?? "(no title)";
                var pubDate = item.Element("pubDate")?.Value ?? string.Empty;
                var link    = item.Element("link")?.Value    ?? string.Empty;
                var desc    = item.Element("description")?.Value ?? string.Empty;
                // Strip any HTML tags from the snippet
                var clean = System.Text.RegularExpressions.Regex.Replace(desc, "<.*?>", string.Empty);
                return $"• {title} ({pubDate})\n  {clean}\n  {link}";
            })
            .ToList();

        return items.Count > 0
            ? string.Join("\n\n", items)
            : "No news articles found for this query.";
    }
}
