using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;

namespace WsaiCommunity.Shared.Providers;

/// <summary>
/// Builds an <see cref="AIAgent"/> for either Azure OpenAI or a local Ollama instance,
/// driven by the PROVIDER environment variable ("azure" | "ollama", defaults to "ollama").
///
/// Usage from any agent's Program.cs:
///   var agent = AgentProviderFactory.Build(systemPrompt, tools: [...]);
/// </summary>
public static class AgentProviderFactory
{
    public static AIAgent Build(
        string systemPrompt,
        IList<AITool> tools)
    {
        var provider = Environment.GetEnvironmentVariable("PROVIDER") ?? "ollama";
        return provider switch
        {
            "azure" => BuildAzure(systemPrompt, tools),
            _       => BuildOllama(systemPrompt, tools),
        };
    }

    /// <summary>Returns the active provider name for use in file names and log output.</summary>
    public static string ProviderName() =>
        Environment.GetEnvironmentVariable("PROVIDER") ?? "ollama";

    private static AIAgent BuildAzure(string systemPrompt, IList<AITool> tools)
    {
        var endpoint   = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
            ?? throw new InvalidOperationException(
                "AZURE_OPENAI_ENDPOINT environment variable is required when PROVIDER=azure. "
              + "Set it to your Azure OpenAI resource URL, e.g. https://<your-resource>.cognitiveservices.azure.com/");
        var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT")
            ?? "gpt-4o";

        var client = new AzureOpenAIClient(new Uri(endpoint), new DefaultAzureCredential());
        return client.GetChatClient(deployment)
            .AsIChatClient()
            .AsAIAgent(instructions: systemPrompt, tools: tools);
    }

    private static AIAgent BuildOllama(string systemPrompt, IList<AITool> tools)
    {
        var model = Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? "gemma4:latest";
        var host  = Environment.GetEnvironmentVariable("OLLAMA_HOST")  ?? "http://localhost:11434";

        var http = new HttpClient(new OllamaNoThinkHandler()) { Timeout = TimeSpan.FromMinutes(10) };
        var options = new OpenAIClientOptions
        {
            Endpoint  = new Uri($"{host}/v1/"),
            Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(http)
        };
        var client = new OpenAIClient(new System.ClientModel.ApiKeyCredential("ollama"), options);
        return client.GetChatClient(model)
            .AsIChatClient()
            .AsAIAgent(instructions: systemPrompt, tools: tools);
    }
}
