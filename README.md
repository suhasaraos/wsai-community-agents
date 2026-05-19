# Daily News Agent

## Executive Summary

`DailyNewsAgent` is a .NET 10 console application that uses **Microsoft's Agents AI framework** to run a production agentic pipeline for the *Western Sydney AI Engineers* community. It runs a single agentic loop: the agent autonomously fetches recent technology and AI news from Bing News RSS, classifies articles into four community-curated channels, and formats the output in WhatsApp syntax ready for posting in the group.

The same agent logic runs against two interchangeable backends — **Ollama** (local, default, `gemma4:latest`) and **Azure OpenAI** (cloud) — with the backend selected at runtime via an environment variable.

---

## Problem Statement

Manually curating daily technology news for a community group is repetitive and time-consuming. `DailyNewsAgent` automates the full pipeline: search → classify → summarise → format, using an LLM with tool-calling to orchestrate the workflow and produce publication-ready WhatsApp copy with cited sources.

---

## Key Features

- **Dual AI backends** — Ollama (`gemma4:latest`, local, default, no cloud required) or Azure OpenAI (via `DefaultAzureCredential`)
- **Agentic tool-calling loop** — the LLM decides when and how to call `SearchNews`; the framework handles the call/respond cycle
- **Bing News RSS ingestion** — no paid API key; fetches the last 24–36 hours of articles and deduplicates across calls
- **Four-channel classification** — AI Agents & MCP · Business Insights · GenAI, LLMs & Cloud AI · Dev Productivity
- **WhatsApp-native formatting** — uses `*bold*`, `_italic_`, and bullet characters; no Markdown leakage
- **Source tracking** — URLs are accumulated by the tool and printed after the agent completes, avoiding hallucinated or truncated links
- **CLI prompt override** — pass any prompt as command-line arguments to run a custom search
- **Ollama bug workarounds** — a custom `DelegatingHandler` patches two serialisation bugs in the preview `OllamaChatClient` and suppresses Gemma 4's "thinking" mode to enable reliable tool calls

---

## High-Level Architecture

```mermaid
flowchart TD
    CLI["CLI / Program.cs\n(entry point)"]
    ENV["Environment Variables\nPROVIDER, endpoint, model…"]
    AGENT["AIAgent\n(Microsoft.Agents.AI)"]
    TOOL["NewsTools.SearchNews\n(function tool)"]
    BING["Bing News RSS\n(public endpoint)"]
    AZURE["Azure OpenAI\ngpt-5.4"]
    OLLAMA["Ollama\ngemma4:latest"]
    OUT["stdout\nWhatsApp-formatted copy + sources"]

    ENV --> CLI
    CLI -->|"provider=azure"| AZURE
    CLI -->|"provider=ollama"| OLLAMA
    AZURE --> AGENT
    OLLAMA --> AGENT
    AGENT -->|"tool call: SearchNews(query)"| TOOL
    TOOL -->|"HTTP GET RSS"| BING
    BING -->|"RSS XML"| TOOL
    TOOL -->|"formatted article list"| AGENT
    AGENT -->|"streaming chunks"| OUT
```

---

## Technology Stack

| Layer | Technology | Version |
|---|---|---|
| Runtime | .NET | 10.0 |
| Language | C# | 13 (nullable + implicit usings) |
| Agent framework | `Microsoft.Agents.AI.OpenAI` | 1.6.1 |
| Azure OpenAI SDK | `Azure.AI.OpenAI` | 2.1.0 |
| Azure authentication | `Azure.Identity` | 1.13.2 |
| Local LLM client | `Microsoft.Extensions.AI.Ollama` | 9.7.0-preview.1.25356.2 |
| OpenAI base library | `OpenAI` | 2.10.0 |
| News source | Bing News RSS | Public (no key) |

---

## Repository Structure

```
DailyNewsAgent.csproj            # Project file — SDK, target framework, NuGet references
Program.cs                       # Entry point, agent construction, agentic loop
tools/
  NewsTools.cs                   # SearchNews tool: Bing RSS fetch, dedup, source accumulation
instructions/
  agent.instructions.md          # System prompt: role, format rules, task steps, output rules
prompts/
  default-query.prompt.md        # Default user query template ({yesterday}, {today} placeholders)
.gitignore                       # Excludes bin/, obj/, .env, launchSettings.json
```

> No tests, Docker files, or CI/CD configuration are present in the repository.

---

## Main Application Flow

```mermaid
sequenceDiagram
    actor User
    participant CLI as Program.cs
    participant Agent as AIAgent
    participant Tool as NewsTools.SearchNews
    participant Bing as Bing News RSS

    User->>CLI: dotnet run [optional prompt]
    CLI->>CLI: Read PROVIDER env var (azure | ollama)
    CLI->>Agent: Build agent with system prompt + SearchNews tool
    CLI->>CLI: ResetSources()
    CLI->>Agent: RunStreamingAsync(prompt)

    loop Agentic loop (4 iterations by default)
        Agent->>Tool: SearchNews(channel query)
        Tool->>Bing: GET RSS feed (freshness=Day)
        Bing-->>Tool: RSS XML
        Tool->>Tool: Parse, filter by cutoff, deduplicate, unwrap Bing redirect URLs
        Tool-->>Agent: Numbered article list
    end

    Agent-->>CLI: Streaming WhatsApp-formatted text chunks
    CLI->>User: Print formatted output
    CLI->>User: Print numbered sources (title + canonical URL)
```

---

## Data Flow

```mermaid
flowchart LR
    subgraph Input
        ENV2["Env vars\n(PROVIDER, endpoint, model)"]
        ARGS["CLI args\n(optional prompt)"]
    end

    subgraph Agent Loop
        SYS["System Prompt\n(instructions/agent.instructions.md)"]
        LLM["LLM\n(Azure OpenAI / Ollama)"]
        TOOL2["SearchNews tool\n(x4 calls)"]
    end

    subgraph External
        BING2["Bing News RSS\nfreshness=Day"]
    end

    subgraph Output
        STDOUT["stdout\nStreaming WhatsApp copy"]
        SOURCES["Sources list\nTitle + canonical URL"]
    end

    ENV2 --> LLM
    ARGS --> LLM
    SYS --> LLM
    LLM -->|"tool_call"| TOOL2
    TOOL2 -->|"HTTP GET"| BING2
    BING2 -->|"RSS XML"| TOOL2
    TOOL2 -->|"article summaries + ref numbers"| LLM
    LLM --> STDOUT
    TOOL2 -->|"accumulate (title, url)"| SOURCES
```

---

## Configuration and Environment Variables

All configuration is supplied via environment variables. There are no configuration files.

### Common

| Variable | Default | Description |
|---|---|---|
| `PROVIDER` | `ollama` | Backend selector: `ollama` or `azure` |

### Azure OpenAI backend (`PROVIDER=azure`)

| Variable | Default | Description |
|---|---|---|
| `AZURE_OPENAI_ENDPOINT` | `https://suhasopenai.cognitiveservices.azure.com/` | Azure OpenAI resource endpoint |
| `AZURE_OPENAI_DEPLOYMENT` | `gpt-5.4` | Chat deployment name |

Authentication uses [`DefaultAzureCredential`](https://learn.microsoft.com/en-us/dotnet/api/azure.identity.defaultazurecredential) — no API key is stored in code. Supported credential chain: environment, workload identity, managed identity, Azure CLI, Visual Studio, etc.

### Ollama backend (`PROVIDER=ollama`)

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
| [Ollama](https://ollama.com/) + `gemma4:latest` | Required for Ollama backend (default) |
| Azure CLI (`az login`) | Required for Azure backend only |

### Ollama backend (default)

```bash
# 1. Pull the model
ollama pull gemma4:latest

# 2. Start Ollama (if not already running as a service)
ollama serve &

# 3. Run (Ollama is the default — no PROVIDER variable needed)
dotnet run
```

### Azure backend

```bash
# 1. Authenticate with Azure
az login

# 2. Set optional overrides (if your endpoint or deployment differs from the defaults)
export AZURE_OPENAI_ENDPOINT="https://<your-resource>.cognitiveservices.azure.com/"
export AZURE_OPENAI_DEPLOYMENT="<your-deployment>"

# 3. Run with Azure provider
PROVIDER=azure dotnet run
```

### Custom prompt

Pass any prompt as positional CLI arguments:

```bash
dotnet run "Summarise the latest news on quantum computing from the past 24 hours"
```

---

## Build and Run Commands

```bash
# Restore NuGet packages
dotnet restore

# Build (Debug)
dotnet build

# Build (Release)
dotnet build -c Release

# Run (Ollama, default)
dotnet run

# Run (Azure)
PROVIDER=azure dotnet run

# Run with custom prompt
dotnet run -- "Your custom prompt here"

# Publish self-contained binary (example: macOS arm64)
dotnet publish -c Release -r osx-arm64 --self-contained
```

> There are no automated tests in the repository.

---

## Docker Instructions

No `Dockerfile` or container configuration is present in the repository. Containerisation is not currently supported.

---

## Deployment Overview

This is a command-line tool intended for local or developer workstation execution. There is no server, web API, or long-running service component.

For cloud execution, the application could be wrapped in:
- An **Azure Container App Job** (run on a schedule via CRON)
- An **Azure Function** (timer trigger)

Both would benefit from managed identity, eliminating the need for any stored credentials.

---

## Observability and Logging

- All output (formatted news copy and sources) is written to **stdout**.
- No structured logging framework is used.
- The provider and prompt are echoed to stdout before the agent run for traceability.
- A separator line (`---`) delimits the header from the streamed agent output.
- Source URLs are printed as a numbered list after the agent output to facilitate verification.

---

## Security Considerations

- **No credentials in source code** — Azure authentication uses `DefaultAzureCredential`; no API keys or secrets are hardcoded.
- **`.env` and `launchSettings.json` are gitignored** — prevents accidental secret commits.
- **Bing News RSS requires no API key** — the only network dependency is a public endpoint.
- **URL unwrapping** — Bing redirect URLs are unwrapped client-side using a regex; the canonical URLs are never executed, only displayed.
- **No user-supplied HTML rendered** — RSS description HTML tags are stripped with a regex before display.
- **Prompt injection risk** — article titles and descriptions from Bing RSS are passed into the LLM context. Malicious content in a news headline could attempt prompt injection. Mitigated by the tightly scoped system prompt, but not fully eliminated.

---

## Troubleshooting

| Symptom | Likely Cause | Resolution |
|---|---|---|
| `AuthenticationFailedException` | Not logged in to Azure | Run `az login` |
| `No recent articles found for query: …` | Bing RSS returned no results within the 36-hour window | Try a broader query or check Bing availability |
| Ollama: tool calls silently dropped | Gemma 4 thinking mode enabled | Already patched by `OllamaNoThinkHandler`; ensure `OLLAMA_MODEL=gemma4:latest` |
| Ollama: empty response or malformed tool result | OllamaChatClient preview serialisation bugs | Already patched by `OllamaNoThinkHandler.FixToolMessages`; update `Microsoft.Extensions.AI.Ollama` when a stable release is available |
| Model not found on Ollama | Model not pulled | Run `ollama pull gemma4:latest` |
| `AZURE_OPENAI_ENDPOINT` not set | Using default endpoint that may not exist in your subscription | Set `AZURE_OPENAI_ENDPOINT` to your resource URL |

---

## Known Assumptions and Gaps

- **No automated tests** — the repository contains no unit, integration, or end-to-end tests.
- **No Docker support** — containerisation must be added manually if needed.
- **No CI/CD pipeline** — there are no GitHub Actions, Azure DevOps, or other pipeline definitions.
- **Bing RSS is undocumented** — the `format=RSS&freshness=Day` parameters work as of May 2026 but are not part of a supported public API and may change without notice.
- **Ollama workarounds target a preview SDK** — `OllamaNoThinkHandler` patches bugs in `Microsoft.Extensions.AI.Ollama` 9.7.0-preview; these patches should be removed once the bugs are fixed upstream.
- **Default endpoint hardcoded** — `AZURE_OPENAI_ENDPOINT` defaults to a specific Azure resource (`suhasopenai.cognitiveservices.azure.com`); other users must override this.
- **WhatsApp channel list is static** — the four channels and their search queries are defined in `instructions/agent.instructions.md`; there is no dynamic channel management, but they can be edited without recompiling.
- **Single-run, no persistence** — the application has no database or state store; each run starts fresh.

---

## Contribution Guidelines

1. **Fork and branch** — create a feature branch from `main`.
2. **Do not commit secrets** — `.env` and `launchSettings.json` are gitignored; keep credentials out of source control.
3. **Test both backends** — verify changes work with both `PROVIDER=azure` and `PROVIDER=ollama` before submitting a pull request.
4. **Keep `OllamaNoThinkHandler` up to date** — if the upstream `Microsoft.Extensions.AI.Ollama` library fixes the patched bugs, remove the corresponding workaround and update this README.
5. **Edit channels and queries in `instructions/agent.instructions.md`** — the channel definitions and search queries live in the instructions file; update them there without recompiling.
6. **Pull requests** — provide a clear description of the change, motivation, and any environment variables added or modified.

---

*README last updated 19 May 2026.*
