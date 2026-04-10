namespace SprintAgent.Models;

public class CodebaseConfig {
    public string Name { get; set; } = string.Empty;
    public string RootPath { get; set; } = string.Empty;
    public string[] FileExtensions { get; set; } = new[] { ".cs" };
    public string[] ExcludeFolders { get; set; } = new[] { "bin", "obj", ".git" };
    public string[] MatchKeywords { get; set; } = Array.Empty<string>();
}
