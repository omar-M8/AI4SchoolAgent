# AI4School Agent

An AI agent for school administration, built with **Blazor (.NET 10)** and the **GitHub Copilot SDK**.
Staff ask questions in plain English, such as *"What is the status of student 76?"* or *"Process a withdrawal for
student 12"*. A Copilot model answers by calling C# tools that read and update a SQLite student database.

**Live demo: https://ai4school-omar-m8.azurewebsites.net**

> The demo runs on Azure's free F1 tier, so the first request after a quiet period can take 20–30 seconds while the
> app starts. Agent replies can also take more than 20 seconds. The sample data resets whenever the app restarts.

![The live app on Azure: chat panel on the left, student sidebar on the right](docs/screenshots/azure-live-2026-11-27.png)

Built for COMP 4976 (BCIT), Lab 11, starting from Medhat Elmasry's tutorial
[Develop a Blazor app with GitHub Copilot](https://blog.medhat.ca/2026/11/develop-blazor-app-with-github-copilot.html)
and extended well beyond it.

---

## Contents

- [Features](#features)
- [How it works](#how-it-works)
- [Agent tools, function calling and MCP](#agent-tools-function-calling-and-mcp)
- [Authentication with a GitHub PAT](#authentication-with-a-github-pat)
- [Choosing a model](#choosing-a-model)
- [Security decisions](#security-decisions)
- [Tech stack](#tech-stack)
- [Project structure](#project-structure)
- [Running locally](#running-locally)
- [Deploying to Azure](#deploying-to-azure)
- [Example prompts](#example-prompts)
- [Changes from the tutorial](#changes-from-the-tutorial)
- [Known limitations](#known-limitations)

---

## Features

| Feature | Description |
|---|---|
| **Natural-language agent** | Ask about students in plain English; the model picks and calls the right database tools. |
| **Six database tools** | Look up a student, list by school, gender or age, list all, and process a withdrawal. |
| **Model picker** | A dropdown filled at runtime from the models GitHub allows for the token's owner, with **Auto** as the default. |
| **GitHub PAT authentication** | The app signs in to Copilot with a fine-grained personal access token only. It never falls back to the developer's own `gh` or Copilot CLI login. |
| **Authentication banner** | In Development, the page shows how the app is authenticated (`token`) and as which GitHub user, which proves the PAT is in use. |
| **Student sidebar with CRUD** | Search, add, edit and delete students beside the chat, with form validation and a delete confirmation. |
| **Agent and sidebar stay in sync** | The sidebar refreshes after every agent reply (for example, after a withdrawal), and the agent always reads fresh data after a sidebar edit. |
| **Clear error handling** | Missing or unsupported tokens, model errors, session errors and timeouts are shown on the page instead of failing silently. |
| **One-command Azure deployment** | `deploy.sh` publishes the app, creates the Azure resources, sets the PAT as an app setting and deploys. |

---

## How it works

```
 Browser (Blazor Server, SignalR)
        │  prompt + chosen model
        ▼
 Home.razor ──► AgentService.AskAsync(prompt, model)
                     │
                     │ 1. CopilotClientFactory creates a client that uses the GitHub PAT only
                     │ 2. Creates a session: model + 6 custom tools + no built-in tools
                     ▼
              GitHub Copilot SDK  ◄──JSON-RPC──►  bundled Copilot runtime  ◄──HTTPS──►  GitHub Copilot API
                     │                                                                    (the model)
                     │ 3. The model asks for a tool call, e.g. get_student_details(76)
                     ▼
              StudentsAgentTools ──EF Core──► SQLite (students)
                     │
                     │ 4. The tool result goes back to the model, which writes the answer
                     ▼
              The reply streams back as session events until SessionIdleEvent
```

1. **The page loads.** `AgentService.GetStatusAsync()` checks the token with `GetAuthStatusAsync()` and fills the model
   dropdown from `ListModelsAsync()`.
2. **The user sends a prompt.** `AgentService.AskAsync()` opens a Copilot session with the chosen model, the six student
   tools and an approve-all permission handler. Approve-all is safe here because only those six tools exist (see
   [Security decisions](#security-decisions)).
3. **The session runs.** The app listens to session events: `AssistantMessageEvent` (reply text), `ToolExecutionStartEvent`
   (logged), `AssistantUsageEvent` (logs which model actually answered), `SessionErrorEvent` (shown on the page) and
   `SessionIdleEvent` (the reply is complete). A 120-second timeout stops a request that hangs.
4. **The sidebar refreshes**, since the agent may have changed a student's status.

---

## Agent tools, function calling and MCP

The agent's "skills" are ordinary C# methods in `Tools/StudentsAgentTools.cs`. `AgentService` turns them into tools with
`Microsoft.Extensions.AI`'s `AIFunctionFactory.Create`, which builds each tool's name, description and JSON parameter
schema. The model sees these schemas and decides when to call a tool and with which arguments.

| Tool | Parameters | What it does |
|---|---|---|
| `get_student_details` | `studentId: int` | Name, school, gender and status of one student |
| `get_students_by_school` | `school: string` | Every student in a school (e.g. `Medicine`) |
| `get_students_by_gender` | `gender: string` | Every student of a gender |
| `get_students_by_age` | none | Every student with date of birth and computed age |
| `get_all_students` | none | The whole student list |
| `process_withdrawal` | `studentId: int`, `reason: string` | Sets the student's status to `Withdrawal Initiated` (a write) |

```csharp
AIFunctionFactory.Create(
  (int studentId) => RunAsync(() => toolService.GetStudentDetailsByIdAsync(studentId)),
  "get_student_details", "Look up student details.")
```

A model may call several tools at once, but an EF Core `DbContext` is not thread-safe. Every tool call therefore runs
through `RunAsync`, which serializes database access with a `SemaphoreSlim`.

### How this relates to MCP

The [Model Context Protocol (MCP)](https://modelcontextprotocol.io) is an open standard for exposing tools, resources and
prompts to AI models through a separate server process. The Copilot runtime used by this SDK supports MCP servers and
also ships built-in tools such as shell and file access.

This app **does not run or connect to an MCP server**. Its tools are *in-process custom tools*: they are registered on
the session and executed inside the ASP.NET Core app, so they can use the app's own `DbContext` directly without a second
process to deploy. The idea is the same as MCP (the model receives a tool name, a description and a JSON schema, and asks
the host to run the tool), but the transport is the SDK's own session API.

The app also restricts the runtime on purpose:

```csharp
Mode = CopilotClientMode.Empty,                 // no built-in tools such as shell or file access
AvailableTools = new ToolSet().AddCustom("*"),  // the session may use only our custom tools
```

**Moving the tools to an MCP server** would be a natural next step if other agents (VS Code Copilot Chat, Claude Desktop
and so on) should query the same student database. The six methods in `StudentsAgentTools` map one-to-one onto MCP tools,
for example with the official C# MCP SDK (`ModelContextProtocol` NuGet package) and `[McpServerTool]` attributes.

---

## Authentication with a GitHub PAT

The tutorial relies on the developer's local Copilot login. This app uses a **fine-grained personal access token**
(`github_pat_...`) with the **Copilot Requests** account permission instead, so it works the same on a laptop and on
Azure.

All clients are created in one place, `Services/CopilotClientFactory.cs`:

```csharp
return new CopilotClient(new CopilotClientOptions {
  GitHubToken = token,                     // the PAT from configuration
  UseLoggedInUser = false,                 // never fall back to gh / Copilot CLI credentials
  BaseDirectory = _baseDirectory,          // runtime state in the temp folder, not ~/.copilot
  Mode = CopilotClientMode.Empty,          // no built-in tools
  LogLevel = CopilotLogLevel.Info
});
```

- **Where the token lives:** locally in `dotnet user-secrets` under `GitHub:Token`; on Azure in the `GitHub__Token` app
  setting. It is never committed, logged or shown on the page.
- **Validation:** a missing token and classic `ghp_` tokens (which Copilot does not accept) are rejected with a clear
  message before any request is made.

### Proving the app really uses the PAT

| Test | Result |
|---|---|
| Valid PAT | The banner and log show `authenticated=True, type=token, login=<token owner>`; a prompt calls `get_student_details`. |
| No token | Clear error on the page: no token configured. |
| Classic `ghp_` token | Clear error: classic tokens are not supported. |
| Fake `github_pat_` token, with a real `GH_TOKEN` also set in the environment | `authenticated=False`. The app did **not** fall back to ambient credentials. |

---

## Choosing a model

The tutorial hardcodes `auto`. This app shows a dropdown:

- **Auto (default)** is always listed.
- The other entries come from `ListModelsAsync()` at runtime, so the list always matches what GitHub allows for the
  token's owner (disabled models are filtered out).
- The selected model is passed to `SessionConfig.Model`. The log records both the requested model and the model that
  actually answered (`AssistantUsageEvent`), which makes it easy to check that the choice is respected.
- If GitHub returns no individual models, the page says so instead of showing an unexplained empty list.

> **Note on Copilot plans:** Copilot Free and Copilot Student are limited to **Auto**. For those accounts GitHub returns
> no selectable models, so the dropdown shows only "Auto (default)" and the explanatory note. With a plan that includes
> model choice (such as Copilot Pro), the same code lists the models with no changes.

---

## Security decisions

The live site is public and has no login, so the agent is locked down:

- **No built-in tools.** `Mode = Empty` plus `AvailableTools = AddCustom("*")` means the model cannot run shell commands,
  read files or browse. `PermissionHandler.ApproveAll` therefore only ever approves the six student tools.
- **Token only, no ambient credentials.** `UseLoggedInUser = false` and a private `BaseDirectory` stop the runtime from
  picking up a developer's `gh` login or `~/.copilot` state.
- **Secrets stay out of the repo and the logs.** `deploy.sh` copies the PAT from user secrets to Azure through a private
  temporary file (`umask 077`) and never prints it.
- **Thread-safe data access.** Parallel tool calls are serialized, and each request and sidebar action uses its own
  short-lived `DbContext` (via `AddDbContextFactory`), so there is no shared state between users or stale data.

---

## Tech stack

| Layer | Technology |
|---|---|
| UI | Blazor Web App, Interactive Server rendering, Bootstrap 5 |
| AI | `GitHub.Copilot.SDK` 1.0.34, `Microsoft.Extensions.AI` 11.0.1 |
| Data | Entity Framework Core 10 with SQLite; seed data from a JSON gist |
| Runtime | .NET 10 |
| Hosting | Azure App Service (Linux, F1), deployed with the Azure CLI |

---

## Project structure

```
AI4SchoolAgent/
├── Components/
│   ├── Pages/Home.razor          # Chat UI, model dropdown, authentication banner
│   ├── StudentSidebar.razor      # Student list, search, add/edit/delete
│   └── Layout/                   # Layout, navigation, reconnect modal
├── Data/
│   ├── SchoolDbContext.cs        # EF Core context; seeds students from a JSON gist
│   └── Migrations/
├── Models/Student.cs             # Student entity
├── Services/
│   ├── CopilotClientFactory.cs   # The only place Copilot clients are created (PAT only)
│   ├── AgentService.cs           # Auth status, model list, prompt → session → reply
│   └── StudentService.cs         # CRUD for the sidebar
├── Tools/StudentsAgentTools.cs   # The database operations exposed to the model
├── Program.cs                    # DI setup, migrations on startup
└── deploy.sh                     # Publish + create Azure resources + deploy
```

---

## Running locally

**Prerequisites:** the [.NET 10 SDK](https://dotnet.microsoft.com/download), a GitHub account with Copilot (the free
plan works), and network access (the database is seeded from a gist on first run).

1. **Create a fine-grained PAT** at <https://github.com/settings/personal-access-tokens/new>. Under *Account
   permissions*, set **Copilot Requests** to *Read-only*. Classic `ghp_` tokens do not work.

2. **Store it in user secrets** without echoing it to the terminal or your shell history:

   ```zsh
   cd AI4SchoolAgent
   read -s "T?PAT: "; printf '{"GitHub:Token":"%s"}' "$T" | dotnet user-secrets set; unset T
   ```

   (In bash, use `read -s -p "PAT: " T` instead.)

3. **Run the app:**

   ```zsh
   dotnet watch
   ```

   Open <https://localhost:7070>. The green banner should read *Authentication: token as &lt;your login&gt;*.

---

## Deploying to Azure

`deploy.sh` does the whole deployment. It needs the Azure CLI (`az login`) and the PAT in user secrets.

```zsh
cd AI4SchoolAgent
./deploy.sh <globally-unique-app-name> [region] [sku]
# e.g. ./deploy.sh ai4school-omar-m8 eastus2 F1
```

It will:

1. `dotnet publish` for `linux-x64` and zip the output (without any local database).
2. Create the resource group, Linux App Service plan and web app (`DOTNETCORE:10.0`, HTTPS only), if they do not exist.
3. Set the app settings: `GitHub__Token` (copied from user secrets, never printed), a SQLite connection string under
   `/tmp`, and forwarded-headers support.
4. Enable WebSockets (needed by Blazor Server) and set a startup command that restores the executable bit on the bundled
   Copilot runtime, which zip deployment can drop.
5. Zip-deploy and print the site URL.

**Azure notes**

- SQLite lives in `/tmp` because file locking is unreliable on App Service's `/home` network share. The trade-off is that
  the data resets to the sample students on every restart.
- The publish output is about 400 MB, mostly the bundled Copilot runtime. It fits on the free F1 tier.
- If a deployment fails with `Kudu Status: 502`, run `az webapp restart -g <app>-rg -n <app>`, wait about 30 seconds and
  run `deploy.sh` again.

---

## Example prompts

| Prompt | Expected behaviour |
|---|---|
| `What is the status of student 76?` | Calls `get_student_details`; answers with the student's name and status. |
| `Initiate a withdrawal for student 12 because they are moving.` | Calls `process_withdrawal`; the sidebar then shows *Withdrawal Initiated*. |
| `List the students in Medicine.` | Calls `get_students_by_school`. |
| `Count students in each school.` | Calls `get_all_students` and aggregates. |
| `Who is the oldest student in Medicine?` | Combines `get_students_by_school` and `get_students_by_age`. |
| `How many female students are there?` | Calls `get_students_by_gender`. |

---

## Changes from the tutorial

| Area | Tutorial | This project |
|---|---|---|
| Model | Hardcoded `auto` | Dropdown filled from `ListModelsAsync()` |
| Authentication | Local Copilot login | Fine-grained PAT only, with no fallback and clear errors |
| Built-in tools | Runtime defaults | Disabled (`Mode = Empty`, custom tools only) for a public site |
| Concurrency | Single shared `DbContext` | `AddDbContextFactory`, a context per request, serialized tool calls |
| Timeout | 30 s | 120 s, and `SessionErrorEvent` is shown on the page |
| UI | Chat only | Chat plus a student sidebar with search and CRUD |
| EF Core packages | 11.x | Pinned to `10.0.*` (11.x needs .NET 11) |
| Deployment | Not covered | `deploy.sh` for Azure App Service |

---

## Known limitations

- **Public demo with no login.** Visitors share one Copilot quota and can change the sample data (it resets on restart).
- **Auto only on free and student plans.** See [Choosing a model](#choosing-a-model).
- **Cold starts.** The F1 tier puts the app to sleep when it is idle.
- **Seeding needs the network.** Migrations download the student list from a GitHub gist.

---

## Acknowledgements

- Tutorial and sample student data: [Medhat Elmasry](https://blog.medhat.ca/2026/11/develop-blazor-app-with-github-copilot.html)
- [GitHub Copilot SDK](https://github.com/github/copilot-sdk)
