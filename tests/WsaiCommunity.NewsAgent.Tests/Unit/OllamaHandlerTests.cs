using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using WsaiCommunity.Shared.Providers;
using Moq;
using Moq.Protected;

namespace WsaiCommunity.NewsAgent.Tests.Unit;

public class OllamaHandlerTests
{
    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Create an OllamaNoThinkHandler wired to a capturing inner handler.
    /// Returns the handler and a way to inspect what JSON body was sent downstream.
    /// </summary>
    private static (OllamaNoThinkHandler handler, Func<JsonObject?> capturedBody) CreateCapturingHandler()
    {
        JsonObject? captured = null;

        var inner = new Mock<HttpMessageHandler>(MockBehavior.Loose);
        inner.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>(async (req, ct) =>
            {
                if (req.Content is not null)
                {
                    var body = await req.Content.ReadAsStringAsync(ct);
                    captured = JsonNode.Parse(body)?.AsObject();
                }
                return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json")
                };
            });

        var ollamaHandler = new OllamaNoThinkHandler(inner.Object);
        return (ollamaHandler, () => captured!);
    }

    private static HttpRequestMessage BuildChatRequest(string jsonBody) =>
        new(HttpMethod.Post, "http://localhost:11434/api/chat")
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };

    // ── think:false injection ────────────────────────────────────────────────

    [Fact]
    public async Task SendAsync_InjectsThinkFalse()
    {
        var (handler, getBody) = CreateCapturingHandler();
        using var client = new HttpClient(handler);

        var req = BuildChatRequest("""{"model":"gemma4","messages":[]}""");
        await client.SendAsync(req);

        var body = getBody();
        body["think"]!.GetValue<bool>().Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_OverwritesExistingThinkTrue()
    {
        var (handler, getBody) = CreateCapturingHandler();
        using var client = new HttpClient(handler);

        var req = BuildChatRequest("""{"model":"gemma4","think":true,"messages":[]}""");
        await client.SendAsync(req);

        getBody()["think"]!.GetValue<bool>().Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_OnlyPatchesChatEndpoint()
    {
        var (handler, getBody) = CreateCapturingHandler();
        using var client = new HttpClient(handler);

        // A non-chat endpoint (e.g. /api/tags) should pass through unchanged.
        var req = new HttpRequestMessage(HttpMethod.Get, "http://localhost:11434/api/tags");
        await client.SendAsync(req);

        // No body patching should have occurred — captured body remains null.
        getBody().Should().BeNull("non-chat endpoints are not intercepted by OllamaNoThinkHandler");
    }

    // ── Bug A: malformed tool-call in content → proper tool_calls field ──────

    [Fact]
    public async Task SendAsync_RewritesMalformedToolCallInContent()
    {
        var (handler, getBody) = CreateCapturingHandler();
        using var client = new HttpClient(handler);

        var malformedMessages = JsonSerializer.Serialize(new[]
        {
            new { role = "user", content = "What is the news?" },
            new
            {
                role = "assistant",
                content = """{"call_id":"c1","name":"SearchNews","arguments":{"query":"AI 2026"}}"""
            }
        });

        var req = BuildChatRequest($$$"""{"model":"gemma4","messages":{{{malformedMessages}}}}""");
        await client.SendAsync(req);

        var messages = getBody()["messages"]!.AsArray();
        var assistantMsg = messages.First(m => m!["role"]!.GetValue<string>() == "assistant")!.AsObject();

        assistantMsg.Should().ContainKey("tool_calls", "Bug A fix: tool_calls field should be present");
        assistantMsg["content"]!.GetValue<string>().Should().BeEmpty("content should be cleared after tool-call rewrite");
    }

    // ── Bug B: tool result JSON envelope → plain string ──────────────────────

    [Fact]
    public async Task SendAsync_RewritesToolResultEnvelope()
    {
        var (handler, getBody) = CreateCapturingHandler();
        using var client = new HttpClient(handler);

        var messages = JsonSerializer.Serialize(new[]
        {
            new { role = "user", content = "News please." },
            new
            {
                role = "tool",
                content = """{"call_id":"c1","result":"Article 1: Some news..."}"""
            }
        });

        var req = BuildChatRequest($$$"""{"model":"gemma4","messages":{{{messages}}}}""");
        await client.SendAsync(req);

        var sentMessages = getBody()["messages"]!.AsArray();
        var toolMsg = sentMessages.First(m => m!["role"]!.GetValue<string>() == "tool")!.AsObject();

        toolMsg["content"]!.GetValue<string>().Should()
            .Be("Article 1: Some news...", "Bug B fix: envelope should be unwrapped to plain string");
    }

    // ── Bug C: phantom empty assistant message is skipped ────────────────────

    [Fact]
    public async Task SendAsync_SkipsPhantomEmptyAssistantMessageAfterToolCall()
    {
        var (handler, getBody) = CreateCapturingHandler();
        using var client = new HttpClient(handler);

        var messages = JsonSerializer.Serialize(new object[]
        {
            new { role = "user", content = "News?" },
            new
            {
                role = "assistant",
                content = """{"call_id":"c1","name":"SearchNews","arguments":{"query":"AI"}}"""
            },
            // Phantom empty assistant message (Bug C)
            new { role = "assistant", content = "" },
            new { role = "tool", content = "results" }
        });

        var req = BuildChatRequest($$$"""{"model":"gemma4","messages":{{{messages}}}}""");
        await client.SendAsync(req);

        var sentMessages = getBody()["messages"]!.AsArray();
        var assistantMessages = sentMessages
            .Where(m => m!["role"]!.GetValue<string>() == "assistant")
            .ToArray();

        assistantMessages.Should().HaveCount(1, "the phantom empty assistant message should be dropped");
    }
}
