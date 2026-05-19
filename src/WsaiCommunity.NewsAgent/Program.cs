using Microsoft.Extensions.AI;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WsaiCommunity.Shared.Providers;
using WsaiCommunity.Shared.Utilities;

// --- Configuration ---
var provider = AgentProviderFactory.ProviderName();
var today    = DateOnly.FromDateTime(DateTime.UtcNow);

var queryTemplate = File.ReadAllText(
    Path.Combine(AppContext.BaseDirectory, "prompts", "default-query.prompt.md"));
var systemPrompt = File.ReadAllText(
    Path.Combine(AppContext.BaseDirectory, "instructions", "agent.instructions.md"));

var prompt = args.Length > 0
    ? string.Join(" ", args)
    : PromptBuilder.Build(queryTemplate, today);

// Build agent — both providers share the same agentic loop.
var agent = AgentProviderFactory.Build(
    systemPrompt,
    tools: [
        AIFunctionFactory.Create(NewsTools.SearchNews),
        AIFunctionFactory.Create(NewsTools.SearchBlogs)
    ]);

Console.WriteLine($"[{provider.ToUpper()}] {prompt}");
Console.WriteLine(new string('-', 50));

// Clear accumulated sources before the run so all tool calls share a single numbered list.
NewsTools.ResetSources();

// Stream the agent response to stdout and capture it for parsing.
var responseBuilder = new StringBuilder();
await foreach (var chunk in agent.RunStreamingAsync(prompt))
{
    Console.Write(chunk);
    responseBuilder.Append(chunk);
}
Console.WriteLine();

var rawResponse = responseBuilder.ToString();

// --- Parse sections by channel name ---
var channelKeys = new[] { "ai_agents_mcp", "business_insights", "gen_ai_llms_cloud", "dev_productivity" };

var sections = ParseByChannelHeaders(rawResponse);

if (sections.Count == 0)
{
    Console.Error.WriteLine("[WARN] No channel headers found — writing raw output as fallback.");
    var fallbackPath = $"news-{provider}-{today:yyyy-MM-dd}.txt";
    await File.WriteAllTextAsync(fallbackPath, rawResponse,
        new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    Console.WriteLine($"Raw output → {fallbackPath}");
    return;
}

// Append per-channel sources to each channel blob (except "general" which has no citations).
foreach (var key in channelKeys)
{
    if (!sections.TryGetValue(key, out var blob) || string.IsNullOrWhiteSpace(blob)) continue;
    var refs = ExtractRefNumbers(blob);
    if (refs.Count > 0)
        sections[key] = AppendSources(blob, refs, NewsTools.LastSources);
}

var outputPath = $"news-{provider}-{today:yyyy-MM-dd}.json";
var jsonOutput = JsonSerializer.Serialize(sections, new JsonSerializerOptions { WriteIndented = true });
await File.WriteAllTextAsync(outputPath, jsonOutput, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

// Write individual .txt files — actual newlines, ready to copy directly into WhatsApp.
var noBom = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
var date  = today.ToString("yyyy-MM-dd");
var txtFiles = new List<string>();
foreach (var (key, blob) in sections)
{
    if (string.IsNullOrWhiteSpace(blob)) continue;
    var txtPath = $"news-{provider}-{date}-{key}.txt";
    await File.WriteAllTextAsync(txtPath, blob, noBom);
    txtFiles.Add($"  {key,-22} → {txtPath}");
}

Console.WriteLine();
Console.WriteLine(new string('-', 50));
Console.WriteLine($"JSON  → {outputPath}");
Console.WriteLine("TXT (copy-paste into WhatsApp):");
foreach (var line in txtFiles) Console.WriteLine(line);

// --- Helpers ---

static List<int> ExtractRefNumbers(string text)
{
    var matches = Regex.Matches(text, @"\[(\d+)\]");
    return matches
        .Select(m => int.Parse(m.Groups[1].Value))
        .Distinct()
        .OrderBy(n => n)
        .ToList();
}

static string AppendSources(string blob, List<int> refs, List<(string Title, string Url)> allSources)
{
    var lines = refs
        .Where(n => n >= 1 && n <= allSources.Count)
        .Select(n =>
        {
            var (title, url) = allSources[n - 1];
            return string.IsNullOrEmpty(url)
                ? $"[{n}] _{title}_"
                : $"[{n}] _{title}_\n{url}";
        });

    return blob.TrimEnd() + "\n\n*Sources*\n" + string.Join("\n", lines);
}

static Dictionary<string, string> ParseByChannelHeaders(string text)
{
    var markers = new (string Search, string Key)[]
    {
        ("AI Agents & MCP",        "ai_agents_mcp"),
        ("Business Insights",       "business_insights"),
        ("GenAI, LLMs & Cloud AI", "gen_ai_llms_cloud"),
        ("Dev Productivity",        "dev_productivity"),
        ("Tech & AI Roundup",       "general"),
    };

    var hits = markers
        .Select(m => (m.Key, Pos: text.IndexOf(m.Search, StringComparison.OrdinalIgnoreCase)))
        .Where(h => h.Pos >= 0)
        .OrderBy(h => h.Pos)
        .ToList();

    var sections = new Dictionary<string, string>(StringComparer.Ordinal);
    for (int i = 0; i < hits.Count; i++)
    {
        var lineStart = text.LastIndexOf('\n', hits[i].Pos);
        lineStart = lineStart < 0 ? 0 : lineStart + 1;

        var end = text.Length;
        if (i + 1 < hits.Count)
        {
            var nextLineStart = text.LastIndexOf('\n', hits[i + 1].Pos);
            end = nextLineStart < 0 ? hits[i + 1].Pos : nextLineStart;
        }

        var content = text[lineStart..end].Trim();
        if (!string.IsNullOrWhiteSpace(content))
            sections[hits[i].Key] = content;
    }

    return sections;
}
