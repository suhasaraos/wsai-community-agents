# WSAI Community Agents

A growing collection of AI agents that serve the **Western Sydney AI Engineers** WhatsApp community. Each agent is an autonomous pipeline built on .NET 10 and Microsoft's Agents AI framework, running against interchangeable backends — Ollama (local) or Azure OpenAI (cloud).

The first agent — **NewsAgent** — fetches, classifies, and formats daily technology and AI news into WhatsApp-ready copy, ready to paste into the community channels.

---

## Solution Structure

```
WsaiAgents.slnx                          # Solution file
src/
  WsaiCommunity.Shared/                  # Shared infrastructure (all agents use this)
    Providers/
      AgentProviderFactory.cs            # Builds AIAgent for Azure or Ollama from env vars
      OllamaNoThinkHandler.cs            # HTTP handler: patches Ollama serialisation bugs,
                                         #   suppresses thinking tokens, enforces tool calls
    Utilities/
      PromptBuilder.cs                   # {today} / {yesterday} placeholder substitution

  WsaiCommunity.NewsAgent/               # News digest agent
    Program.cs                           # Entry point: builds agent, runs loop, writes output
    tools/
      NewsTools.cs                       # SearchNews (36 h news) + SearchBlogs (7 d blogs)
    instructions/
      agent.instructions.md              # System prompt: format rules, channel definitions, steps
    prompts/
      default-query.prompt.md            # Default user prompt template

tests/
  WsaiCommunity.NewsAgent.Tests/         # Unit, integration, and eval tests
    Unit/
      NewsToolsTests.cs                  # RSS parsing, date filtering, dedup, URL unwrapping
      OllamaHandlerTests.cs              # OllamaNoThinkHandler serialisation patches
      PromptBuilderTests.cs              # Placeholder substitution
    Integration/
      BingRssTests.cs                    # Live Bing RSS smoke tests
    Evals/
      FormatComplianceEvals.cs           # Format rules: WhatsApp syntax, no Markdown, sections
      ClassificationEvals.cs             # Article → channel classification accuracy
      CitationEvals.cs                   # Citation format and validity
      HallucinationEvals.cs              # LLM judge: no invented facts beyond sources
      ToolCallCountEvals.cs              # Structural: correct number and variety of tool calls
      JudgeClient.cs                     # Azure OpenAI judge used by hallucination evals
      EvalBase.cs                        # Shared agent construction + mock Bing HTTP client
      Fixtures/                          # System prompts for the LLM judge
```

Output files written to the working directory on each run:
- `news-azure-YYYY-MM-DD.json` / `news-ollama-YYYY-MM-DD.json` — full output, one WhatsApp blob per channel plus a general roundup section
- `news-azure-YYYY-MM-DD-<channel>.txt` / `news-ollama-YYYY-MM-DD-<channel>.txt` — individual channel text files

---

## NewsAgent — What It Does

```mermaid
sequenceDiagram
    actor User
    participant CLI as Program.cs
    participant Agent as AIAgent
    participant Tool as NewsTools
    participant Bing as Bing News RSS

    User->>CLI: dotnet run --project src/WsaiCommunity.NewsAgent [optional prompt]
    CLI->>CLI: Read PROVIDER env var (azure | ollama)
    CLI->>Agent: Build agent with system prompt + SearchNews + SearchBlogs tools
    CLI->>Agent: RunStreamingAsync(prompt)

    loop 8 tool calls: 4x SearchNews + 4x SearchBlogs
        Agent->>Tool: SearchNews(channel query)
        Tool->>Bing: GET RSS (freshness=Day, up to 7 results)
        Bing-->>Tool: RSS XML
        Tool-->>Agent: Numbered article list

        Agent->>Tool: SearchBlogs(channel query)
        Tool->>Bing: GET RSS (freshness=Week, up to 7 results)
        Bing-->>Tool: RSS XML
        Tool-->>Agent: Numbered blog/paper list
    end

    Agent-->>CLI: Streaming JSON (5-section object)
    CLI->>CLI: Extract citations and append canonical source URLs
    CLI->>CLI: Write per-channel .txt files + combined .json file
```

**Four community channels:**

| Channel | What it covers |
|---|---|
| *AI Agents & MCP* | Agent frameworks, orchestration, MCP, multi-agent systems |
| *Business Insights* | Enterprise AI adoption, ROI, regulation, market direction |
| *GenAI, LLMs & Cloud AI* | New models, foundation model research, cloud AI platform releases |
| *Dev Productivity* | AI coding tools, IDE assistants, developer workflow automation |

Plus a plain-language *Tech & AI Roundup* for the general channel.

---

## Technology Stack

| Layer | Technology | Version |
|---|---|---|
| Runtime | .NET | 10.0 |
| Language | C# | 13 (nullable + implicit usings) |
| Agent framework | `Microsoft.Agents.AI.OpenAI` | 1.6.1 |
| AI abstraction | `Microsoft.Extensions.AI` | 10.5.1 |
| Azure OpenAI SDK | `Azure.AI.OpenAI` | 2.1.0 |
| Azure authentication | `Azure.Identity` | 1.13.2 |
| OpenAI-compatible client | `OpenAI` | 2.10.0 |
| News source | Bing News RSS | Public (no key) |
| Test framework | `xunit` | 2.9.3 |
| Test assertions | `FluentAssertions` | 6.12.2 |
| Test mocking | `Moq` | 4.20.72 |

---

## Configuration

All configuration is via environment variables. No config files are required.

### Common

| Variable | Default | Description |
|---|---|---|
| `PROVIDER` | `ollama` | Backend: `ollama` or `azure` |

### Azure OpenAI (`PROVIDER=azure`)

| Variable | Default | Description |
|---|---|---|
| `AZURE_OPENAI_ENDPOINT` | *required* | Your Azure OpenAI resource URL, e.g. `https://<your-resource>.cognitiveservices.azure.com/` |
| `AZURE_OPENAI_DEPLOYMENT` | `gpt-4o` | Chat deployment name |

Authentication uses [`DefaultAzureCredential`](https://learn.microsoft.com/en-us/dotnet/api/azure.identity.defaultazurecredential) — no API key stored in code. Log in with `az login`, a managed identity, or any other supported credential.

### Ollama (`PROVIDER=ollama`, default)

| Variable | Default | Description |
|---|---|---|
| `OLLAMA_MODEL` | `gemma4:latest` | Ollama model ID |
| `OLLAMA_HOST` | `http://localhost:11434` | Ollama server base URL |

---

## Local Development Setup

### Prerequisites

| Requirement | Notes |
|---|---|
| [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | Required |
| [Ollama](https://ollama.com/) + a model | Required for Ollama backend |
| Azure CLI (`az login`) | Required for Azure backend only |

### Run with Ollama (default)

```bash
# Pull a model (gemma4:latest recommended for tool calling)
ollama pull gemma4:latest

# Run from solution root
dotnet run --project src/WsaiCommunity.NewsAgent
```

### Run with Azure OpenAI

```bash
az login

export AZURE_OPENAI_ENDPOINT="https://<your-resource>.cognitiveservices.azure.com/"
export AZURE_OPENAI_DEPLOYMENT="<your-deployment>"  # optional, defaults to gpt-4o

PROVIDER=azure dotnet run --project src/WsaiCommunity.NewsAgent
```

### Custom prompt

```bash
dotnet run --project src/WsaiCommunity.NewsAgent "Summarise the latest news on quantum computing"
```

---

## Build and Test

```bash
# Restore and build the whole solution
dotnet build WsaiAgents.slnx

# Run unit tests (fast, no Azure/Ollama needed)
dotnet test tests/WsaiCommunity.NewsAgent.Tests \
  --filter "Category!=Eval&FullyQualifiedName!~Integration"

# Run integration tests (hits live Bing RSS — needs internet)
dotnet test tests/WsaiCommunity.NewsAgent.Tests \
  --filter "FullyQualifiedName~Integration"

# Run evals (hits live Azure OpenAI — needs AZURE_OPENAI_ENDPOINT set)
AZURE_OPENAI_ENDPOINT="https://<your-resource>.cognitiveservices.azure.com/" \
dotnet test tests/WsaiCommunity.NewsAgent.Tests \
  --filter "Category=Eval"
```

---

## OllamaNoThinkHandler

Local Ollama models (especially `gemma4:latest`) have serialisation quirks that prevent reliable tool calling with the preview `OllamaChatClient`. `OllamaNoThinkHandler` is a `DelegatingHandler` that patches outbound requests and inbound responses:

| Bug | Symptom | Patch |
|---|---|---|
| **A — tool-call in `content`** | Ollama returns tool calls inside the message `content` string instead of the `tool_calls` field | Deserialised and moved to `tool_calls` |
| **B — tool result JSON envelope** | Ollama rejects tool result messages when the result is a JSON object; expects a plain string | Result serialised to a JSON string |
| **C — phantom empty assistant message** | Ollama injects an empty assistant message after a tool call | Empty message stripped |
| **Thinking tokens** | `gemma4:latest` emits chain-of-thought XML that garbles tool call parsing | `think: false` injected into every request |
| **Premature tool-call termination** | Model stops calling tools too early | `tool_choice: required` enforced until 8 tool results are collected, then `auto` |

These patches should be removed once the upstream `Microsoft.Extensions.AI.Ollama` library addresses them.

---

## Security

- **No credentials in source code** — Azure auth uses `DefaultAzureCredential`; `AZURE_OPENAI_ENDPOINT` is a required env var with no default.
- **`.env` and `launchSettings.json` are gitignored** — prevents accidental secret commits.
- **Bing News RSS requires no API key** — the only external dependency is a public endpoint.
- **URL unwrapping** — Bing redirect URLs are unwrapped client-side; canonical URLs are never executed, only displayed.
- **HTML stripping** — RSS description HTML is stripped before being passed to the LLM.
- **Prompt injection risk** — article titles and descriptions from Bing RSS are passed to the LLM. Malicious content in a news headline could attempt prompt injection. Mitigated by a tightly scoped system prompt, but not fully eliminated.

---

## Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| `AZURE_OPENAI_ENDPOINT is required` | Env var not set | `export AZURE_OPENAI_ENDPOINT="https://..."` |
| `AuthenticationFailedException` | Not logged in to Azure | `az login` |
| `No recent articles found` | Bing RSS returned nothing within the time window | Try a broader query or check Bing availability |
| `Agent did not return valid JSON` | Model deviated from format instructions | Raw output saved to `.txt` fallback; retry or switch provider |
| Ollama: tool calls silently dropped | Thinking mode active | Patched by `OllamaNoThinkHandler`; ensure correct `OLLAMA_MODEL` |
| Ollama: empty or malformed response | Preview SDK serialisation bug | Patched by `OllamaNoThinkHandler`; update when stable SDK releases |
| Model not found | Model not pulled | `ollama pull gemma4:latest` |

---

## Adding a New Agent

1. Create `src/WsaiCommunity.<AgentName>/` with its own `.csproj` referencing `WsaiCommunity.Shared`.
2. Add agent-specific tools in `tools/`, instructions in `instructions/`, and prompts in `prompts/`.
3. Use `AgentProviderFactory.Build(systemPrompt, tools)` — same Azure/Ollama switching, zero boilerplate.
4. Create `tests/WsaiCommunity.<AgentName>.Tests/` mirroring the NewsAgent test structure.
5. Add both projects to `WsaiAgents.slnx`.

---

## Known Limitations

- **Bing RSS is undocumented** — `format=RSS&freshness=Day/Week` works as of May 2026 but is not a supported API; may change without notice.
- **Blog search uses Bing News RSS** — `SearchBlogs` surfaces blog posts indexed by Bing News, not a true academic paper search. A future improvement could add arXiv Atom feeds.
- **Ollama workarounds target a preview SDK** — remove `OllamaNoThinkHandler` patches once fixed upstream.
- **WhatsApp channel list is static** — channel definitions live in `instructions/agent.instructions.md`; edit there without recompiling.
- **Single-run, no persistence** — no database or state store; each run starts fresh.
- **No CI/CD pipeline** — no GitHub Actions workflow included yet.

---

## Contribution Guidelines

1. **Fork and branch** — create a feature branch from `main`.
2. **Do not commit secrets** — `.env` and `launchSettings.json` are gitignored; `AZURE_OPENAI_ENDPOINT` must be an env var, never hardcoded.
3. **Test both backends** — verify with `PROVIDER=azure` and `PROVIDER=ollama` before raising a PR.
4. **Keep `OllamaNoThinkHandler` up to date** — remove patches once fixed in the upstream SDK.
5. **Edit channels in `instructions/agent.instructions.md`** — no recompile needed.
6. **Pull requests** — include a clear description, motivation, and any new env vars.

---

*README last updated 20 May 2026.*
