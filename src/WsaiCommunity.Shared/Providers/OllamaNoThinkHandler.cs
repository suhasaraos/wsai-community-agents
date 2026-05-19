using System.Text.Json.Nodes;

namespace WsaiCommunity.Shared.Providers;

/// <summary>
/// Delegating HTTP handler that patches every request to Ollama's chat endpoints:
///   1. Sets think:false to suppress chain-of-thought tokens in the streamed output.
///   2. Forces tool_choice=required until 8 tool results exist, then switches to auto.
///   3. Fixes three serialisation bugs in the OllamaChatClient preview:
///      Bug A — assistant tool-call stored as JSON string in content instead of tool_calls field.
///      Bug B — tool result wrapped in {"call_id":…,"result":…} envelope instead of plain string.
///      Bug C — empty phantom assistant message left behind after each streaming tool-call chunk.
/// </summary>
public sealed class OllamaNoThinkHandler : DelegatingHandler
{
    public OllamaNoThinkHandler() : base(new HttpClientHandler()) { }

    /// <summary>Inject a test double without touching the outer HttpClientHandler.</summary>
    public OllamaNoThinkHandler(HttpMessageHandler inner) : base(inner) { }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is not null &&
            (request.RequestUri?.AbsolutePath.Contains("/api/chat") == true ||
             request.RequestUri?.AbsolutePath.Contains("/v1/chat/completions") == true))
        {
            var body = await request.Content.ReadAsStringAsync(cancellationToken);
            var json = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
            json["think"] = false;

            // For the OpenAI-compatible endpoint: force tool calls until 8 tool results
            // exist in the history — after that let the model write the final answer.
            if (request.RequestUri.AbsolutePath.Contains("/v1/chat/completions") &&
                json["tools"] is not null &&
                json["messages"] is JsonArray msgs)
            {
                int toolResultCount = 0;
                foreach (var m in msgs)
                    if (m?["role"]?.GetValue<string>() == "tool") toolResultCount++;

                json["tool_choice"] = toolResultCount < 8 ? "required" : "auto";
            }

            FixToolMessages(json);
            request.Content = new StringContent(
                json.ToJsonString(),
                System.Text.Encoding.UTF8,
                "application/json");
        }
        return await base.SendAsync(request, cancellationToken);
    }

    private static void FixToolMessages(JsonObject json)
    {
        if (json["messages"] is not JsonArray messages) return;

        var fixedMessages = new JsonArray();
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
                    var call = JsonNode.Parse(content)!.AsObject();
                    var name = call["name"]?.GetValue<string>();
                    var args = call["arguments"]?.DeepClone();

                    fixedMessages.Add(new JsonObject
                    {
                        ["role"]       = "assistant",
                        ["content"]    = "",
                        ["tool_calls"] = new JsonArray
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
