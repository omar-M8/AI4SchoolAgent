using GitHub.Copilot;

namespace AI4SchoolAgent.Services;

// Creates Copilot clients that authenticate ONLY with the configured GitHub PAT.
public class CopilotClientFactory {
  public const string TokenKey = "GitHub:Token";
  private readonly IConfiguration _configuration;
  private readonly string _baseDirectory = Path.Combine(Path.GetTempPath(), "ai4school-copilot");

  public CopilotClientFactory(IConfiguration configuration) {
    _configuration = configuration;
  }

  public CopilotClient Create() {
    // Local: dotnet user-secrets. Azure: the GitHub__Token app setting.
    var token = _configuration[TokenKey]?.Trim();
    if (string.IsNullOrEmpty(token))
      throw new InvalidOperationException(
        "No GitHub personal access token is configured. Set GitHub:Token in user secrets, or GitHub__Token in Azure.");
    if (token.StartsWith("ghp_", StringComparison.Ordinal))
      throw new InvalidOperationException(
        "Classic tokens (ghp_) are not supported by Copilot. Use a fine-grained token (github_pat_) with the 'Copilot Requests' permission.");

    Directory.CreateDirectory(_baseDirectory);
    return new CopilotClient(new CopilotClientOptions {
      GitHubToken = token,
      // Never fall back to the Copilot CLI / gh login stored on this computer.
      UseLoggedInUser = false,
      // Keep runtime state away from ~/.copilot.
      BaseDirectory = _baseDirectory,
      // Server-safe defaults: no shell, file, or other built-in tools.
      Mode = CopilotClientMode.Empty,
      LogLevel = CopilotLogLevel.Info
    });
  }
}
