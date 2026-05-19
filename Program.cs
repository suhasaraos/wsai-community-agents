using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using System.Text.Json.Nodes;

// --- Configuration ---
var provider  = Environment.GetEnvironmentVariable("PROVIDER") ?? "azure";
var yesterday = DateTimeOffset.UtcNow.AddDays(-1).ToString("d MMM yyyy");
var today     = DateTimeOffset.UtcNow.ToString("d MMM yyyy");

var prompt = args.Length > 0
    ? string.Join(" ", args)
    : $"Fetch the top technology and AI news articles published between {yesterday} and {today}. " +
      $"Classify each article into the appropriate community channel section and present the results " +
      $"as described in your instructions.";

AIAgent agent = provider switch
{
    "ollama" => BuildOllamaAgent(),
    _        => BuildAzureAgent(),
};

Console.WriteLine($"[{provider.ToUpper()}] {prompt}");
Console.WriteLine(new string('-', 50));

// Clear accumulated sources once before the agent run so multi-search results accumulate cleanly.
NewsTools.ResetSources();

await foreach (var chunk in agent.RunStreamingAsync(prompt))
    Console.Write(chunk);

Console.WriteLine();

// Print the sources captured by the tool directly — models can't reliably reproduce long URLs.
if (NewsTools.LastSources.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine("*Sources*");
    for (int i = 0; i < NewsTools.LastSources.Count; i++)
    {
        var (title, url) = NewsTools.LastSources[i];
        Console.WriteLine($"[{i + 1}] _{title}_");
        if (!string.IsNullOrEmpty(url))
            Console.WriteLine(url);
    }
}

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
            instructions: AgentConfig.SystemPrompt,
            tools: [AIFunctionFactory.Create(NewsTools.SearchNews)]);
}

// ---- Ollama (local) ----
static AIAgent BuildOllamaAgent()
{
    var model = Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? "gemma4:latest";
    var host  = Environment.GetEnvironmentVariable("OLLAMA_HOST")  ?? "http://localhost:11434";

    // Gemma4's thinking mode causes OllamaChatClient to silently drop tool_calls.
    // Fix: inject "think":false at the HTTP level so Ollama never enables thinking.
    var http = new HttpClient(new OllamaNoThinkHandler());
    return new OllamaChatClient(new Uri(host), modelId: model, httpClient: http)
        .AsAIAgent(
            instructions: AgentConfig.SystemPrompt,
            tools: [AIFunctionFactory.Create(NewsTools.SearchNews)]);
}

/// <summary>
/// Intercepts Ollama /api/chat requests to:
///   1. Inject "think":false — prevents gemma4 thinking field from breaking tool_call parsing.
///   2. Fix malformed tool-call messages — OllamaChatClient (preview bug) incorrectly
///      serialises FunctionCallContent as a JSON string in content instead of tool_calls,
///      and wraps tool results in a {"call_id","result"} envelope. This handler corrects both.
/// </summary>
sealed class OllamaNoThinkHandler() : DelegatingHandler(new HttpClientHandler())
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is not null &&
            request.RequestUri?.AbsolutePath.Contains("/api/chat") == true)
        {
            var body = await request.Content.ReadAsStringAsync(cancellationToken);
            var json = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
            json["think"] = false;
            FixToolMessages(json);
            request.Content = new StringContent(
                json.ToJsonString(),
                System.Text.Encoding.UTF8,
                "application/json");
        }
        return await base.SendAsync(request, cancellationToken);
    }

    // Fix the two serialisation bugs in OllamaChatClient (preview):
    //   Bug A: assistant tool-call stored as JSON string in content instead of tool_calls field
    //   Bug B: tool result wrapped in {"call_id":…,"result":…} envelope instead of plain string
    //   Bug C: empty phantom assistant message left behind after each streaming tool-call chunk
    private static void FixToolMessages(JsonObject json)
    {
        if (json["messages"] is not System.Text.Json.Nodes.JsonArray messages) return;

        var fixedMessages = new System.Text.Json.Nodes.JsonArray();
        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i] is not JsonObject msg)
            {
                fixedMessages.Add(messages[i]?.DeepClone());
                continue;
            }

            var role    = msg["role"]?.GetValue<string>() ?? string.Empty;
            var content = msg["content"]?.GetValue<string>() ?? string.Empty;

            // Bug A: assistant message with serialised tool-call in content
            if (role == "assistant" && content.StartsWith("{\"call_id\"") && content.Contains("\"name\""))
            {
                try
                {
                    var call  = JsonNode.Parse(content)!.AsObject();
                    var name  = call["name"]?.GetValue<string>();
                    var args  = call["arguments"]?.DeepClone();

                    fixedMessages.Add(new JsonObject
                    {
                        ["role"]       = "assistant",
                        ["content"]    = "",
                        ["tool_calls"] = new System.Text.Json.Nodes.JsonArray
                        {
                            new JsonObject
                            {
                                ["function"] = new JsonObject
                                {
                                    ["name"]      = name,
                                    ["arguments"] = args
                                }
                            }
                        }
                    });

                    // Bug C: skip the next empty phantom assistant message
                    if (i + 1 < messages.Count &&
                        messages[i + 1] is JsonObject next &&
                        next["role"]?.GetValue<string>() == "assistant" &&
                        string.IsNullOrEmpty(next["content"]?.GetValue<string>()))
                    {
                        i++;
                    }
                    continue;
                }
                catch { /* fall through to add as-is */ }
            }

            // Bug B: tool message with JSON envelope
            if (role == "tool" && content.StartsWith("{\"call_id\"") && content.Contains("\"result\""))
            {
                try
                {
                    var envelope = JsonNode.Parse(content)!.AsObject();
                    var result   = envelope["result"]?.GetValue<string>() ?? content;
                    fixedMessages.Add(new JsonObject
                    {
                        ["role"]    = "tool",
                        ["content"] = result
                    });
                    continue;
                }
                catch { /* fall through to add as-is */ }
            }

            fixedMessages.Add(msg.DeepClone());
        }

        json["messages"] = fixedMessages;
    }
}

// ---------------------------------------------------------------------------
// Shared system prompt — single source of truth for both Azure and Ollama agents.
// ---------------------------------------------------------------------------
static class AgentConfig
{
    // The four active community channels the agent must populate.
    // "General", "Events & Meetups" and "Jobs & Opportunities" are intentionally excluded.
    internal static readonly string[] Channels =
    [
        "AI Agents & MCP",
        "Business Insights",
        "GenAI, LLMs & Cloud AI",
        "Dev Productivity",
    ];

    // Targeted search queries — one per channel — used in the default prompt.
    internal static readonly string[] ChannelQueries =
    [
        "AI agents autonomous agents Model Context Protocol MCP 2026",
        "AI business enterprise strategy market insights 2026",
        "generative AI large language models cloud AI new releases 2026",
        "developer productivity AI coding tools GitHub Copilot IDE 2026",
    ];

    internal static readonly string SystemPrompt = """
        You are a knowledgeable technology journalist for the Western Sydney AI Engineers WhatsApp community.

        FORMAT — use WhatsApp syntax only (never Markdown):
          • Bold:   *text*
          • Italic: _text_
          • Bullet: •
          • Headings: *HEADING* on its own line — no ### or HTML

        YOUR TASK — execute this agentic loop in order:

        STEP 1 — SEARCH
        Call SearchNews exactly four times, once per channel, using these queries in order:
          1. "AI agents autonomous agents Model Context Protocol MCP 2026"
          2. "AI business enterprise strategy market insights 2026"
          3. "generative AI large language models cloud AI new releases 2026"
          4. "developer productivity AI coding tools GitHub Copilot IDE 2026"

        STEP 2 — CLASSIFY
        After all four searches, review every article returned.
        Assign each article to one or more of these channels based on its content:
          • *AI Agents & MCP* — autonomous agents, agent frameworks, MCP, multi-agent systems, agentic workflows
          • *Business Insights* — enterprise AI adoption, AI strategy, market analysis, industry trends, AI policy/regulation, funding rounds, big-tech moves
          • *GenAI, LLMs & Cloud AI* — new model releases, LLM research, foundation models, cloud AI services, AI infrastructure
          • *Dev Productivity* — developer tools, AI-assisted coding, GitHub Copilot, IDE integrations, DevOps/CI-CD, open-source developer utilities
        An article may appear under more than one channel if it is genuinely relevant to both.
        Omit a channel entirely if no relevant articles were found for it.

        STEP 3 — FORMAT OUTPUT
        Present one section per channel. Inside each section list up to 10 articles.

        Section format:
        ─────────────────────
        *📌 [Channel Name]*

        • *[Article title — d MMM yyyy]* [N]
        [2-3 sentence summary explaining the story and its significance.]

        • *[Next article title — d MMM yyyy]* [M]
        ...

        ─────────────────────

        After all channel sections, add:

        *Bottom Line*
        3-4 sentences synthesising the overarching trends across all channels,
        what is driving them, and what to watch in the coming days.

        RULES:
        - Cite every article with its reference number [N] — never write full URLs.
        - Keep summaries factual and concise.
        - Do not invent, hallucinate, or pad articles.
        - Sources are printed automatically after your response — do not list them yourself.
        """;
}
