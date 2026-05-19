using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using System.Text.Json.Nodes;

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

// Print the sources captured by the tool directly — small models like Gemma
// can't reliably reproduce long URLs verbatim, so we emit them ourselves.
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
            instructions: """
                You are a knowledgeable technology journalist specialising in AI and agent technology.
                Format ALL output for WhatsApp — use WhatsApp's syntax, not Markdown:
                  • Bold:   *text*
                  • Italic: _text_
                  • Bullet: use • for list items
                  • No ### headings — use *Title* on its own line instead
                  • No HTML tags
                When summarising news articles:
                - Start each story with a bold title and the publication date on the same line, e.g. *Google launches new agents — 22 Apr 2026* [1]
                - Write 3-4 sentences per story. Explain the significance and any broader context.
                - Cite articles by reference number [1], [2], etc. Do not write out full URLs — sources are displayed automatically.
                - End with a *Bottom line* section of at least 3-4 sentences that synthesises the overarching trends, identifies what is driving them, and offers a forward-looking perspective on what to watch next.
                """,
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
            instructions: """
                You are a knowledgeable technology journalist specialising in AI and agent technology.
                Format ALL output for WhatsApp — use WhatsApp's syntax, not Markdown:
                  • Bold:   *text*
                  • Italic: _text_
                  • Bullet: use • for list items
                  • No ### headings — use *Title* on its own line instead
                  • No HTML tags
                When summarising news articles:
                - Start each story with a bold title and the publication date on the same line, e.g. *Google launches new agents — 22 Apr 2026* [1]
                - Write 3-4 sentences per story. Explain the significance and any broader context.
                - Cite articles by reference number [1], [2], etc. Do not write out full URLs — sources are displayed automatically.
                - End with a *Bottom line* section of at least 3-4 sentences that synthesises the overarching trends, identifies what is driving them, and offers a forward-looking perspective on what to watch next.
                """,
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
