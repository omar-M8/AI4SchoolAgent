using System.Text;
using AI4SchoolAgent.Data;
using AI4SchoolAgent.Tools;
using GitHub.Copilot;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace AI4SchoolAgent.Services;

public record ModelOption(string Id, string Name);

public record CopilotStatus(
  bool IsAuthenticated, string? AuthType, string? Login, string? Message, IReadOnlyList<ModelOption> Models);

// Coordinates Copilot sessions and exposes student-related tools to answer prompts.
public class AgentService {
  public const string DefaultModel = "auto";
  private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(120);
  private readonly IDbContextFactory<SchoolDbContext> _dbFactory;
  private readonly CopilotClientFactory _clientFactory;
  private readonly ILogger<AgentService> _logger;

  public AgentService(IDbContextFactory<SchoolDbContext> dbFactory, CopilotClientFactory clientFactory, ILogger<AgentService> logger) {
    _dbFactory = dbFactory;
    _clientFactory = clientFactory;
    _logger = logger;
  }

  // Reports how the app is authenticated and which models the token's owner may use.
  public async Task<CopilotStatus> GetStatusAsync() {
    await using var client = _clientFactory.Create();
    await client.StartAsync();
    var auth = await client.GetAuthStatusAsync();
    _logger.LogInformation(
      "Copilot auth: authenticated={IsAuthenticated}, type={AuthType}, login={Login}",
      auth.IsAuthenticated, auth.AuthType, auth.Login);

    var options = new List<ModelOption>();
    if (auth.IsAuthenticated) {
      var models = await client.ListModelsAsync();
      options.AddRange(models
        .Where(m => m.Id != DefaultModel && m.Policy?.State != "disabled")
        .Select(m => new ModelOption(m.Id, m.Name ?? m.Id))
        .OrderBy(m => m.Name));
      _logger.LogInformation("Copilot models available: {Count} ({Models})",
        options.Count, string.Join(", ", options.Select(m => m.Id)));
    }
    return new CopilotStatus(
      auth.IsAuthenticated, auth.AuthType?.ToString(), auth.Login, auth.StatusMessage, options);
  }

  // Sends a prompt to a Copilot session that uses the chosen model and the student tools.
  public async Task<string> AskAsync(string prompt, string model = DefaultModel) {
    await using var client = _clientFactory.Create();
    await client.StartAsync();
    // A fresh context per prompt, so edits made in the sidebar are never hidden by stale tracked data.
    await using var db = await _dbFactory.CreateDbContextAsync();
    var toolService = new StudentsAgentTools(db);
    // EF Core contexts are not thread-safe, but a model may call several tools in parallel.
    using var dbLock = new SemaphoreSlim(1, 1);
    async Task<string> RunAsync(Func<Task<string>> action) {
      await dbLock.WaitAsync();
      try { return await action(); } finally { dbLock.Release(); }
    }

    // Register database operations as tools that Copilot can invoke.
    var tools = new List<AIFunctionDeclaration> {
      AIFunctionFactory.Create(
        (int studentId) => RunAsync(() => toolService.GetStudentDetailsByIdAsync(studentId)),
        "get_student_details", "Look up student details."),
      AIFunctionFactory.Create(
        (int studentId, string reason) => RunAsync(() => toolService.ProcessWithdrawalAsync(studentId, reason)),
        "process_withdrawal", "Process a withdrawal request."),
      AIFunctionFactory.Create(
        (string gender) => RunAsync(() => toolService.GetStudentsByGenderAsync(gender)),
        "get_students_by_gender", "Find students by gender"),
      AIFunctionFactory.Create(
        (string school) => RunAsync(() => toolService.GetStudentsBySchoolAsync(school)),
        "get_students_by_school", "Find students by school"),
      AIFunctionFactory.Create(
        () => RunAsync(() => toolService.GetStudentsByAgeAsync()),
        "get_students_by_age", "Find students by age"),
      AIFunctionFactory.Create(
        () => RunAsync(() => toolService.GetAllStudentsAsync()),
        "get_all_students", "Get all students")
    };

    var config = new SessionConfig {
      Model = model,
      OnPermissionRequest = PermissionHandler.ApproveAll,
      Tools = tools,
      // Approve-all is limited to the student tools above; no built-in tools are exposed.
      AvailableTools = new ToolSet().AddCustom("*")
    };
    _logger.LogInformation("Requested model: {Model}", model);
    await using var session = await client.CreateSessionAsync(config);

    var responseBuilder = new StringBuilder();
    // Complete only after the session reports that it is idle.
    var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    using var subscription = session.On<SessionEvent>(evt => {
      switch (evt) {
        case AssistantMessageEvent msg:
          responseBuilder.Append(msg.Data.Content);
          break;
        case AssistantUsageEvent usage:
          _logger.LogInformation("Model used: {Model}", usage.Data.Model);
          break;
        case SessionErrorEvent error:
          tcs.TrySetException(new InvalidOperationException(error.Data.Message));
          break;
        case SessionIdleEvent:
          tcs.TrySetResult(responseBuilder.ToString());
          break;
        case ToolExecutionStartEvent tool:
          _logger.LogInformation("Executing tool: {ToolName}", tool.Data.ToolName);
          break;
      }
    });
    await session.SendAsync(new MessageOptions { Prompt = prompt });
    return await tcs.Task.WaitAsync(ResponseTimeout);
  }
}
