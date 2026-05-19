using System.Text;
using WsaiCommunity.Shared.Providers;
using WsaiCommunity.Shared.Utilities;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace WsaiCommunity.NewsAgent.Tests.Evals;

/// <summary>
/// Base class for all AI evals. Provides agent construction (Azure OpenAI + mock Bing),
/// a streaming runner, and a Fixture file reader. Evals share this setup to avoid
/// duplicating Azure credential and agent-wiring code.
/// </summary>
[Collection("NewsTools")]
[Trait("Category", "Eval")]
public abstract class EvalBase
{
    // ── Agent construction ───────────────────────────────────────────────────

    /// <summary>
    /// Build an AIAgent backed by real Azure OpenAI with Bing RSS replaced by
    /// <paramref name="mockBingHttp"/> so the agent receives controlled article input.
    /// </summary>
    protected static AIAgent BuildAgentWithMockBing(HttpClient mockBingHttp)
    {
        NewsTools.Http = mockBingHttp;
        NewsTools.ResetSources();

        var endpoint   = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
                         ?? throw new InvalidOperationException(
                             "AZURE_OPENAI_ENDPOINT is required for eval tests. "
                           + "Set it to your Azure OpenAI resource URL.");
        var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT")
                         ?? "gpt-4o";

        var azureClient = new AzureOpenAIClient(new Uri(endpoint), new DefaultAzureCredential());

        return azureClient
            .GetChatClient(deployment)
            .AsIChatClient()
            .AsAIAgent(
                instructions: File.ReadAllText(
                    Path.Combine(AppContext.BaseDirectory, "instructions", "agent.instructions.md")),
                tools: [AIFunctionFactory.Create(NewsTools.SearchNews), AIFunctionFactory.Create(NewsTools.SearchBlogs)]);
    }

    // ── Agent runner ─────────────────────────────────────────────────────────

    /// <summary>Run the agent and collect the full streamed output into one string.</summary>
    protected static async Task<string> RunAgentAsync(AIAgent agent)
    {
        var sb = new StringBuilder();
        var prompt = PromptBuilder.Build(
            "Fetch the top technology and AI news articles published between {yesterday} and {today}. " +
            "Classify each article into the appropriate community channel section and present " +
            "the results as described in your instructions.",
            DateOnly.FromDateTime(DateTime.UtcNow));

        await foreach (var chunk in agent.RunStreamingAsync(prompt))
            sb.Append(chunk);

        return sb.ToString();
    }

    // ── Fixture reader ───────────────────────────────────────────────────────

    protected static string ReadFixture(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Evals", "Fixtures", fileName));

    // ── Well-known eval articles ─────────────────────────────────────────────

    /// <summary>
    /// Eight articles with unambiguous channel assignments — 2 per channel.
    /// Used in classification and hallucination evals.
    /// </summary>
    protected static readonly (string title, string url, string desc, string expectedChannel)[] EvalArticles =
    [
        (
            "Anthropic Releases Model Context Protocol 2.0 with Multi-Agent Support",
            "https://example.com/mcp-2",
            "MCP 2.0 adds native multi-agent orchestration, enabling complex pipelines across tool providers.",
            "AI Agents & MCP"
        ),
        (
            "Microsoft AutoGen 4.0 Enables Fully Autonomous Agent Workflows",
            "https://example.com/autogen-4",
            "AutoGen's new release allows agents to plan, execute, and self-correct without human intervention.",
            "AI Agents & MCP"
        ),
        (
            "Goldman Sachs Reports AI Adoption Saving $500M Annually in Operations",
            "https://example.com/gs-ai-savings",
            "Enterprise AI tools have delivered measurable ROI across compliance, trading, and back-office workflows.",
            "Business Insights"
        ),
        (
            "EU AI Act Compliance Deadline Looms for Enterprise Software Vendors",
            "https://example.com/eu-ai-act",
            "Vendors selling AI systems in the EU must meet transparency and risk-management requirements by August.",
            "Business Insights"
        ),
        (
            "Google Releases Gemini Ultra 3 with One Million Token Context Window",
            "https://example.com/gemini-ultra-3",
            "The new model sets a context-length record and outperforms GPT-4o on long-document benchmarks.",
            "GenAI, LLMs & Cloud AI"
        ),
        (
            "OpenAI Launches GPT-5 with Real-Time Reasoning Capabilities",
            "https://example.com/gpt-5",
            "GPT-5 introduces an on-demand reasoning mode that reduces hallucination on structured tasks.",
            "GenAI, LLMs & Cloud AI"
        ),
        (
            "GitHub Copilot Workspace Now Supports Full Repository Refactoring",
            "https://example.com/copilot-workspace",
            "Copilot Workspace can now plan and apply multi-file refactors end-to-end with a single prompt.",
            "Dev Productivity"
        ),
        (
            "JetBrains AI Assistant Adds Inline Code Review for All IDEs",
            "https://example.com/jetbrains-ai",
            "The new inline review feature surfaces AI-suggested improvements directly in the editor gutter.",
            "Dev Productivity"
        ),
    ];

    /// <summary>Build four per-channel RSS feeds from EvalArticles (2 articles per feed).</summary>
    protected static IReadOnlyList<string> BuildPerChannelFeeds()
    {
        return EvalArticles
            .Select(a => (a.title, a.url, a.desc))
            .Chunk(2)
            .Select(batch => RssBuilder.Build(batch))
            .ToArray();
    }
}
