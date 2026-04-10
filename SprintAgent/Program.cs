using Microsoft.Extensions.Configuration;
using Spectre.Console;
using SprintAgent.Analysis;
using SprintAgent.AzureDevOps;
using SprintAgent.Models;
using SprintAgent.Output;

// Build configuration
var config = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false)
    .AddEnvironmentVariables()
    .Build();

var orgUrl = config["AzureDevOps:OrganizationUrl"] ?? "";
var project = config["AzureDevOps:Project"] ?? "";
var team = config["AzureDevOps:Team"] ?? "";
var pat = config["AzureDevOps:PersonalAccessToken"] ?? "";
var userName = config["AzureDevOps:UserName"] ?? "";
var codebases = config.GetSection("Codebases")
    .Get<CodebaseConfig[]>() ?? Array.Empty<CodebaseConfig>();

// Validate config
if (string.IsNullOrEmpty(pat)) {
    // Check environment variable as fallback
    pat = Environment.GetEnvironmentVariable("AZDO_PAT") ?? "";
}

if (string.IsNullOrEmpty(orgUrl) || string.IsNullOrEmpty(project)
    || string.IsNullOrEmpty(pat) || string.IsNullOrEmpty(userName)) {
    AnsiConsole.MarkupLine(
        "[red]Missing configuration. Please set values in appsettings.json:[/]");
    AnsiConsole.MarkupLine(
        "  - AzureDevOps:OrganizationUrl (e.g. https://dev.azure.com/myorg)");
    AnsiConsole.MarkupLine("  - AzureDevOps:Project");
    AnsiConsole.MarkupLine("  - AzureDevOps:Team");
    AnsiConsole.MarkupLine(
        "  - AzureDevOps:PersonalAccessToken (or set AZDO_PAT env variable)");
    AnsiConsole.MarkupLine("  - AzureDevOps:UserName (your display name in Azure DevOps)");
    return 1;
}

AnsiConsole.Write(new FigletText("Sprint Agent")
    .Color(Color.Blue));
AnsiConsole.WriteLine();

try {
    // Fetch sprint data
    List<SprintWorkItem> workItems;
    using (var devOps = new DevOpsClient(orgUrl, project, team, pat, userName)) {
        workItems = await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse("blue"))
            .StartAsync("Fetching sprint board from Azure DevOps...",
                async _ => await devOps.GetSprintWorkItemsAsync());
    }

    if (workItems.Count == 0) {
        AnsiConsole.MarkupLine(
            "[yellow]No work items found in the current sprint.[/]");
        return 0;
    }

    // Build sprint summary
    var summary = new SprintSummary {
        SprintName = workItems.FirstOrDefault()?.IterationPath ?? "Unknown",
        TotalWorkItems = workItems.Count,
        CompletedItems = workItems
            .Count(w => w.State is "Done" or "Closed"),
        InProgressItems = workItems
            .Count(w => w.State is "Active" or "In Progress"),
        NewItems = workItems.Count(w => w.State == "New"),
        TotalStoryPoints = workItems
            .Sum(w => w.Size ?? 0),
        CompletedStoryPoints = workItems
            .Where(w => w.State is "Done" or "Closed")
            .Sum(w => w.Size ?? 0)
    };

    // Render sprint overview
    ConsoleRenderer.RenderSprintSummary(summary);
    ConsoleRenderer.RenderWorkItemList(workItems);

    // Build analyzers for all valid codebases
    var codebaseEntries = new List<(CodebaseConfig Config, CodebaseAnalyzer Analyzer)>();
    foreach (var cb in codebases) {
        if (!string.IsNullOrEmpty(cb.RootPath)
            && Directory.Exists(cb.RootPath)) {
            codebaseEntries.Add((cb, new CodebaseAnalyzer(
                cb.Name, cb.RootPath,
                cb.FileExtensions, cb.ExcludeFolders)));
        } else {
            AnsiConsole.MarkupLine(
                $"[yellow]Codebase '{Markup.Escape(cb.Name)}' " +
                $"path not found: {Markup.Escape(cb.RootPath)}. Skipping.[/]");
        }
    }

    // Filter to non-completed work items
    var activeItems = workItems
        .Where(w => w.State is not "Done" and not "Closed")
        .ToList();

    if (activeItems.Count == 0 || codebaseEntries.Count == 0) {
        if (codebaseEntries.Count == 0)
            AnsiConsole.MarkupLine(
                "[yellow]No valid codebase paths configured. " +
                "Skipping code analysis.[/]");
    } else {
        // Let user pick which work items to analyze
        List<SprintWorkItem> selectedItems;
        if (activeItems.Count == 1) {
            selectedItems = activeItems;
        } else {
            var choices = activeItems
                .Select(w => $"#{w.Id} [{w.WorkItemType}] {w.Title}")
                .ToList();

            var selected = AnsiConsole.Prompt(
                new MultiSelectionPrompt<string>()
                    .Title("[bold]Select work items to analyze:[/]")
                    .PageSize(15)
                    .InstructionsText(
                        "[grey](Press [blue]<space>[/] to toggle, " +
                        "[green]<enter>[/] to accept)[/]")
                    .AddChoices(choices));

            selectedItems = activeItems
                .Where(w => selected.Any(s =>
                    s.StartsWith($"#{w.Id} ")))
                .ToList();
        }

        AnsiConsole.Write(new Rule(
            "[bold magenta]Codebase Analysis[/]")
            .RuleStyle("magenta"));
        AnsiConsole.WriteLine();

        foreach (var wi in selectedItems) {
            // Match codebase by title keywords only
            var titleLower = wi.Title.ToLowerInvariant();

            var matched = codebaseEntries
                .Where(e => e.Config.MatchKeywords
                    .Any(k => titleLower.Contains(k.ToLowerInvariant())))
                .ToList();

            // If no keywords matched, search all codebases
            var toSearch = matched.Count > 0 ? matched : codebaseEntries;
            var matchedNames = matched.Count > 0
                ? string.Join(", ", matched.Select(m => m.Config.Name))
                : "All (no keyword match in title)";

            AnsiConsole.MarkupLine(
                $"[grey]#{wi.Id} → Codebases: [cyan]{Markup.Escape(matchedNames)}[/][/]");

            // Collect results from selected codebases
            var allAffectedFiles = new List<AffectedFile>();
            var allSuggestions = new List<string>();
            var allSummaries = new List<string>();
            foreach (var (cfg, analyzer) in toSearch) {
                var partial = AnsiConsole.Status()
                    .Spinner(Spinner.Known.Dots)
                    .SpinnerStyle(Style.Parse("yellow"))
                    .Start(
                        $"Analyzing #{wi.Id} in {cfg.Name}...",
                        _ => analyzer.Analyze(wi));
                allAffectedFiles.AddRange(partial.AffectedFiles);
                allSuggestions.AddRange(partial.SuggestedApproach);
                if (!string.IsNullOrEmpty(partial.Summary))
                    allSummaries.Add($"[{cfg.Name}] {partial.Summary}");
            }

            // Merge into a single insight per work item
            var insight = new CodeInsight {
                WorkItem = wi,
                AffectedFiles = allAffectedFiles
                    .OrderByDescending(f => f.MatchedKeywords.Count)
                    .ThenByDescending(f => f.ComplexityScore)
                    .Take(20)
                    .ToList(),
                SuggestedApproach = allSuggestions.Distinct().ToList(),
                Summary = string.Join(" | ", allSummaries)
            };

            ConsoleRenderer.RenderInsight(insight);
            summary.Insights.Add(insight);
        }
    }

    AnsiConsole.Write(new Rule("[bold green]Analysis Complete[/]")
        .RuleStyle("green"));

    return 0;
} catch (HttpRequestException ex) {
    AnsiConsole.MarkupLine(
        $"[red]Azure DevOps API error: {Markup.Escape(ex.Message)}[/]");
    AnsiConsole.MarkupLine(
        "[yellow]Check your PAT token and organization URL.[/]");
    return 1;
} catch (Exception ex) {
    AnsiConsole.WriteException(ex);
    return 1;
}
