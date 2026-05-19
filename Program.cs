using System.ComponentModel;
using System.Xml.Linq;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

// --- Configuration ---
var provider = Environment.GetEnvironmentVariable("PROVIDER") ?? "azure";
var prompt   = args.Length > 0
    ? string.Join(" ", args)
    : "Search for the latest news on AI and Agents, then provide a concise summary of the top stories.";

AIAgent agent = provider switch
{
    "ollama" => BuildOllamaAgent(),
    _        => BuildAzureAgent(),
};

Console.WriteLine($"[{provider.ToUpper()}] {prompt}");
Console.WriteLine(new string('-', 50));

await foreach (var chunk in agent.RunStreamingAsync(prompt))
    Console.Write(chunk);

Console.WriteLine();

// ---- Azure (Azure.AI.OpenAI SDK + DefaultAzureCredential) ----
static AIAgent BuildAzureAgent()
{
    var endpoint   = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
        ?? "https://suhasopenai.cognitiveservices.azure.com/";

    var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT")
        ?? "gpt-5.4";

    var client = new AzureOpenAIClient(new Uri(endpoint), new DefaultAzureCredential());

    return client.GetChatClient(deployment)
        .AsIChatClient()
        .AsAIAgent(
            instructions: "You are a helpful assistant that retrieves and summarises the latest AI and agent technology news. Be concise. Always include the source URL for each story you mention.",
            tools: [AIFunctionFactory.Create(SearchNews)]);
}

// ---- Ollama (local) ----
static AIAgent BuildOllamaAgent()
{
    var model = Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? "llama3.2";
    var host  = Environment.GetEnvironmentVariable("OLLAMA_HOST")  ?? "http://localhost:11434";

    return new OllamaChatClient(new Uri(host), modelId: model)
        .AsAIAgent(
            instructions: "You are a helpful assistant that retrieves and summarises the latest AI and agent technology news. Be concise. Always include the source URL for each story you mention.",
            tools: [AIFunctionFactory.Create(SearchNews)]);
}

// ---- Web Search Tool (Bing News RSS, no API key required) ----
[Description("Search Bing News for recent articles on a topic and return the top results.")]
static async Task<string> SearchNews(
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
