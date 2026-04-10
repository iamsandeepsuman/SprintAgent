using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SprintAgent.Models;

namespace SprintAgent.Analysis;

public class CodebaseAnalyzer {
    private readonly string _name;
    private readonly string _rootPath;
    private readonly string[] _fileExtensions;
    private readonly string[] _excludeFolders;
    private List<string>? _allFiles;

    public CodebaseAnalyzer(string name, string rootPath,
        string[] fileExtensions, string[] excludeFolders) {
        _name = name;
        _rootPath = rootPath;
        _fileExtensions = fileExtensions;
        _excludeFolders = excludeFolders;
    }

    /// <summary>
    /// Analyze the codebase for a given work item
    /// and return a CodeInsight with affected files,
    /// complexity, dependencies, and suggestions.
    /// </summary>
    public CodeInsight Analyze(SprintWorkItem workItem) {
        var keywords = ExtractKeywords(workItem);
        var matchedFiles = FindMatchingFiles(keywords);
        var affectedFiles = matchedFiles
            .Select(f => AnalyzeFile(f.FilePath, f.MatchedKeywords))
            .OrderByDescending(f => f.MatchedKeywords.Count)
            .ThenByDescending(f => f.ComplexityScore)
            .Take(15)
            .ToList();

        var insight = new CodeInsight {
            WorkItem = workItem,
            AffectedFiles = affectedFiles,
            SuggestedApproach = GenerateSuggestions(
                workItem, affectedFiles),
            Summary = GenerateSummary(workItem, affectedFiles)
        };

        return insight;
    }

    /// <summary>
    /// Extract meaningful keywords from work item
    /// title, description, and acceptance criteria.
    /// </summary>
    private List<string> ExtractKeywords(SprintWorkItem workItem) {
        var text = $"{workItem.Title} {workItem.Description} " +
            $"{workItem.AcceptanceCriteria}";

        // Remove common stop words and short words
        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "the", "and", "for", "that", "this", "with", "from",
            "are", "was", "were", "been", "have", "has", "had",
            "will", "would", "could", "should", "can", "may",
            "must", "shall", "not", "but", "its", "all", "any",
            "each", "when", "then", "than", "into", "over",
            "also", "some", "such", "only", "other", "new",
            "used", "using", "use", "need", "needs", "make",
            "add", "update", "change", "fix", "ensure", "test",
            "check", "verify", "implement", "create", "delete",
            "remove", "modify", "set", "get", "given", "user",
            "system", "data", "value", "values", "field", "page"
        };

        // Split on non-alphanumeric, filter
        var words = Regex.Split(text.ToLower(), @"[^a-z0-9]+")
            .Where(w => w.Length > 2
                && !stopWords.Contains(w)
                && !int.TryParse(w, out _))
            .Distinct()
            .ToList();

        // Also extract PascalCase/camelCase identifiers from title
        var identifiers = Regex.Matches(workItem.Title,
            @"[A-Z][a-z]+(?=[A-Z])|[A-Z][a-z]+|[a-z]+")
            .Select(m => m.Value.ToLower())
            .Where(w => w.Length > 2 && !stopWords.Contains(w))
            .Distinct();

        words.AddRange(identifiers);
        return words.Distinct().ToList();
    }

    /// <summary>
    /// Find files in the codebase that match the keywords.
    /// </summary>
    private List<(string FilePath, List<string> MatchedKeywords)>
        FindMatchingFiles(List<string> keywords) {
        var files = GetAllFiles();
        var results = new List<(string, List<string>)>();

        foreach (var file in files) {
            try {
                var content = File.ReadAllText(file);
                var contentLower = content.ToLower();
                var fileNameLower = Path.GetFileNameWithoutExtension(file)
                    .ToLower();

                var matched = new List<string>();
                foreach (var keyword in keywords) {
                    // Check file name match (higher relevance)
                    if (fileNameLower.Contains(keyword)) {
                        matched.Add($"[name]{keyword}");
                    }
                    // Check content match
                    if (contentLower.Contains(keyword)) {
                        matched.Add(keyword);
                    }
                }

                if (matched.Count > 0) {
                    results.Add((file, matched));
                }
            } catch {
                // Skip files that can't be read
            }
        }

        return results
            .OrderByDescending(r => r.Item2
                .Count(k => k.StartsWith("[name]")))
            .ThenByDescending(r => r.Item2.Count)
            .ToList();
    }

    /// <summary>
    /// Analyze a single file using Roslyn for
    /// structural information and complexity.
    /// </summary>
    private AffectedFile AnalyzeFile(
        string filePath, List<string> matchedKeywords) {
        var result = new AffectedFile {
            CodebaseName = _name,
            FilePath = filePath,
            RelativePath = Path.GetRelativePath(_rootPath, filePath),
            MatchedKeywords = matchedKeywords
                .Select(k => k.Replace("[name]", ""))
                .Distinct()
                .ToList()
        };

        try {
            var content = File.ReadAllText(filePath);
            result.LineCount = content.Split('\n').Length;

            var ext = Path.GetExtension(filePath).ToLower();
            if (ext != ".cs") {
                // Non-C# files: basic line count only
                return result;
            }

            var tree = CSharpSyntaxTree.ParseText(content);
            var root = tree.GetRoot();

            // Extract classes
            var classes = root.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .ToList();
            result.ClassCount = classes.Count;
            result.ClassNames = classes
                .Select(c => c.Identifier.Text)
                .ToList();

            // Extract methods
            var methods = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .ToList();
            result.MethodCount = methods.Count;
            result.MethodNames = methods
                .Select(m => m.Identifier.Text)
                .Take(20)
                .ToList();

            // Extract dependencies (using directives)
            var usings = root.DescendantNodes()
                .OfType<UsingDirectiveSyntax>()
                .Select(u => u.Name?.ToString() ?? "")
                .Where(u => !string.IsNullOrEmpty(u))
                .ToList();
            result.Dependencies = usings;

            // Calculate complexity score
            result.ComplexityScore = CalculateComplexity(root);
        } catch {
            // If Roslyn parsing fails, provide basic info
        }

        return result;
    }

    /// <summary>
    /// Calculate cyclomatic complexity approximation
    /// based on control flow statements.
    /// </summary>
    private double CalculateComplexity(SyntaxNode root) {
        double score = 1; // Base complexity

        score += root.DescendantNodes()
            .OfType<IfStatementSyntax>().Count();
        score += root.DescendantNodes()
            .OfType<ForStatementSyntax>().Count();
        score += root.DescendantNodes()
            .OfType<ForEachStatementSyntax>().Count();
        score += root.DescendantNodes()
            .OfType<WhileStatementSyntax>().Count();
        score += root.DescendantNodes()
            .OfType<CatchClauseSyntax>().Count();
        score += root.DescendantNodes()
            .OfType<SwitchSectionSyntax>().Count();
        score += root.DescendantNodes()
            .OfType<ConditionalExpressionSyntax>().Count();
        score += root.DescendantNodes()
            .OfType<BinaryExpressionSyntax>()
            .Count(b => b.IsKind(SyntaxKind.LogicalAndExpression)
                || b.IsKind(SyntaxKind.LogicalOrExpression));

        return score;
    }

    /// <summary>
    /// Generate implementation suggestions based on
    /// work item and affected files analysis.
    /// </summary>
    private List<string> GenerateSuggestions(
        SprintWorkItem workItem,
        List<AffectedFile> affectedFiles) {
        var suggestions = new List<string>();

        if (affectedFiles.Count == 0) {
            suggestions.Add(
                "No matching files found. This may require new files/classes.");
            return suggestions;
        }

        // Identify high-complexity files
        var complexFiles = affectedFiles
            .Where(f => f.ComplexityScore > 20)
            .ToList();
        if (complexFiles.Count > 0) {
            suggestions.Add(
                $"High complexity detected in {complexFiles.Count} file(s): " +
                string.Join(", ", complexFiles
                    .Select(f => Path.GetFileName(f.FilePath))) +
                ". Consider refactoring before making changes.");
        }

        // Identify files with many methods
        var largeFiles = affectedFiles
            .Where(f => f.MethodCount > 15)
            .ToList();
        if (largeFiles.Count > 0) {
            suggestions.Add(
                $"Large file(s) found: " +
                string.Join(", ", largeFiles
                    .Select(f =>
                        $"{Path.GetFileName(f.FilePath)} ({f.MethodCount} methods)")) +
                ". Review for single responsibility.");
        }

        // Check for test files
        var hasTests = affectedFiles
            .Any(f => f.RelativePath.Contains("Test", 
                StringComparison.OrdinalIgnoreCase));
        if (!hasTests) {
            suggestions.Add(
                "No related test files found. " +
                "Consider adding unit/integration tests.");
        } else {
            suggestions.Add(
                "Related test files exist. " +
                "Update tests to cover the changes.");
        }

        // Dependencies analysis
        var allDeps = affectedFiles
            .SelectMany(f => f.Dependencies)
            .GroupBy(d => d)
            .OrderByDescending(g => g.Count())
            .Take(5)
            .ToList();
        if (allDeps.Count > 0) {
            suggestions.Add(
                "Key dependencies: " +
                string.Join(", ", allDeps.Select(d => d.Key)));
        }

        // Work item type specific suggestions
        if (workItem.WorkItemType.Equals(
            "Bug", StringComparison.OrdinalIgnoreCase)) {
            suggestions.Add(
                "Bug fix: Focus on root cause in the " +
                "most relevant files. Add regression test.");
        } else if (workItem.WorkItemType.Contains(
            "Story", StringComparison.OrdinalIgnoreCase)) {
            suggestions.Add(
                "User Story: Review acceptance criteria and " +
                "map each to specific code changes needed.");
        }

        return suggestions;
    }

    private string GenerateSummary(
        SprintWorkItem workItem,
        List<AffectedFile> affectedFiles) {
        if (affectedFiles.Count == 0)
            return "No matching codebase files identified.";

        var fileCount = affectedFiles.Count;
        var totalLines = affectedFiles.Sum(f => f.LineCount);
        var avgComplexity = affectedFiles
            .Average(f => f.ComplexityScore);

        return $"{fileCount} file(s) identified, " +
            $"{totalLines:N0} total lines, " +
            $"avg complexity: {avgComplexity:F1}";
    }

    private List<string> GetAllFiles() {
        if (_allFiles != null) return _allFiles;

        _allFiles = new List<string>();
        ScanDirectory(new DirectoryInfo(_rootPath));
        return _allFiles;
    }

    private void ScanDirectory(DirectoryInfo dir) {
        if (_excludeFolders.Contains(
            dir.Name, StringComparer.OrdinalIgnoreCase))
            return;

        try {
            foreach (var file in dir.GetFiles()) {
                if (_fileExtensions.Contains(
                    file.Extension, StringComparer.OrdinalIgnoreCase)) {
                    _allFiles!.Add(file.FullName);
                }
            }

            foreach (var subDir in dir.GetDirectories()) {
                ScanDirectory(subDir);
            }
        } catch {
            // Skip directories we can't access
        }
    }
}
