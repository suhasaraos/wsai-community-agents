using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.AI;

namespace WsaiCommunity.NewsAgent.Tests.Evals;

/// <summary>
/// Thin wrapper around Azure OpenAI used as an LLM judge.
/// Uses IChatClient (Microsoft.Extensions.AI) to avoid the ChatCompletionOptions
/// version-mismatch bug in Azure.AI.OpenAI 2.1.0 + OpenAI 2.10.0.
/// Temperature=0 for deterministic, reproducible verdicts.
/// </summary>
internal static class JudgeClient
{
    private static readonly Lazy<IChatClient> _client = new(() =>
    {
        var endpoint   = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
                         ?? throw new InvalidOperationException(
                             "AZURE_OPENAI_ENDPOINT is required for eval tests. "
                           + "Set it to your Azure OpenAI resource URL.");
        var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT")
                         ?? "gpt-4o";

        return new AzureOpenAIClient(new Uri(endpoint), new DefaultAzureCredential())
            .GetChatClient(deployment)
            .AsIChatClient();
    });

    /// <summary>
    /// Ask the judge LLM to evaluate <paramref name="userContent"/> against
    /// <paramref name="systemPrompt"/>. Returns a parsed <see cref="JudgeVerdict"/>.
    /// </summary>
    public static async Task<JudgeVerdict> EvaluateAsync(string systemPrompt, string userContent)
    {
        var options = new ChatOptions { Temperature = 0 };

        var response = await _client.Value.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, systemPrompt),
                new ChatMessage(ChatRole.User,   userContent)
            ],
            options);

        var raw = response.Text
                  ?? throw new InvalidOperationException("Judge returned an empty response.");

        return JsonSerializer.Deserialize<JudgeVerdict>(raw)
               ?? throw new InvalidOperationException(
                   $"Judge returned non-JSON response:\n{raw}");
    }
}

internal sealed record JudgeVerdict(
    [property: JsonPropertyName("pass")]           bool                      Pass,
    [property: JsonPropertyName("issues")]         List<string>              Issues,
    [property: JsonPropertyName("confidence")]     float                     Confidence,
    // Classification eval only
    [property: JsonPropertyName("misclassified")]  List<MisclassifiedArticle>? Misclassified = null);

internal sealed record MisclassifiedArticle(
    [property: JsonPropertyName("article")]  string Article,
    [property: JsonPropertyName("expected")] string Expected,
    [property: JsonPropertyName("actual")]   string Actual);

