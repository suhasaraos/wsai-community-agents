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
            tools: [AIFunctionFactory.Create(NewsTools.SearchNews)]);
}

// ---- Ollama (local) ----
static AIAgent BuildOllamaAgent()
{
    var model = Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? "llama3.2";
    var host  = Environment.GetEnvironmentVariable("OLLAMA_HOST")  ?? "http://localhost:11434";

    return new OllamaChatClient(new Uri(host), modelId: model)
        .AsAIAgent(
            instructions: "You are a helpful assistant that retrieves and summarises the latest AI and agent technology news. Be concise. Always include the source URL for each story you mention.",
            tools: [AIFunctionFactory.Create(NewsTools.SearchNews)]);
}
