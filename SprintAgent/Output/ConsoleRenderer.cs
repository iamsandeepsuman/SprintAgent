using Spectre.Console;
using SprintAgent.Models;

namespace SprintAgent.Output;

public static class ConsoleRenderer {

    public static void RenderSprintSummary(SprintSummary summary) {
        AnsiConsole.Write(new Rule($"[bold blue]Sprint: {summary.SprintName}[/]")
            .RuleStyle("blue"));
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn("Metric")
            .AddColumn("Value");

        if (summary.StartDate.HasValue && summary.EndDate.HasValue) {
            table.AddRow("Duration",
                $"{summary.StartDate:MMM dd} - {summary.EndDate:MMM dd, yyyy}");
        }
        table.AddRow("Total Work Items", summary.TotalWorkItems.ToString());
        table.AddRow("[green]Completed[/]", summary.CompletedItems.ToString());
        table.AddRow("[yellow]In Progress[/]", summary.InProgressItems.ToString());
        table.AddRow("[blue]New/Active[/]", summary.NewItems.ToString());
        table.AddRow("Total Story Points", summary.TotalStoryPoints.ToString());
        table.AddRow("[green]Completed Points[/]",
            summary.CompletedStoryPoints.ToString());

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
    }

    public static void RenderWorkItemList(List<SprintWorkItem> workItems) {
        AnsiConsole.Write(new Rule("[bold]Work Items[/]").RuleStyle("grey"));
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn("ID")
            .AddColumn("Type")
            .AddColumn("State")
            .AddColumn("Title")
            .AddColumn("Assigned To")
            .AddColumn("SP");

        foreach (var wi in workItems) {
            var stateColor = wi.State switch {
                "Done" or "Closed" => "green",
                "Active" or "In Progress" => "yellow",
                "New" => "blue",
                _ => "white"
            };
            var typeIcon = wi.WorkItemType switch {
                "Bug" => "[red]Bug[/]",
                "User Story" => "[green]Story[/]",
                "Task" => "[yellow]Task[/]",
                "Feature" => "[magenta]Feature[/]",
                _ => wi.WorkItemType
            };

            table.AddRow(
                wi.Id.ToString(),
                typeIcon,
                $"[{stateColor}]{wi.State}[/]",
                Markup.Escape(wi.Title.Length > 50
                    ? wi.Title[..47] + "..." : wi.Title),
                Markup.Escape(wi.AssignedTo.Length > 20
                    ? wi.AssignedTo[..17] + "..." : wi.AssignedTo),
                wi.Size?.ToString() ?? "-"
            );
        }

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
    }

    public static void RenderInsight(CodeInsight insight) {
        var wi = insight.WorkItem;
        AnsiConsole.Write(new Rule(
            $"[bold yellow]#{wi.Id} - {Markup.Escape(wi.Title)}[/]")
            .RuleStyle("yellow"));
        AnsiConsole.WriteLine();

        // Work item details
        var panel = new Panel(
            new Rows(
                new Markup($"[bold]Type:[/] {Markup.Escape(wi.WorkItemType)}  " +
                    $"[bold]State:[/] {Markup.Escape(wi.State)}  " +
                    $"[bold]Assigned:[/] {Markup.Escape(wi.AssignedTo)}"),
                new Markup($"[bold]Points:[/] {wi.Size?.ToString() ?? "N/A"}"),
                new Markup(""),
                new Markup($"[bold]Description:[/]"),
                new Markup(Markup.Escape(TruncateText(wi.Description, 300))),
                new Markup(""),
                new Markup($"[bold]Acceptance Criteria:[/]"),
                new Markup(Markup.Escape(TruncateText(wi.AcceptanceCriteria, 300)))
            ))
            .Header("[bold]Work Item Details[/]")
            .Border(BoxBorder.Rounded);
        AnsiConsole.Write(panel);
        AnsiConsole.WriteLine();

        // Summary
        AnsiConsole.MarkupLine(
            $"[bold]Analysis Summary:[/] {Markup.Escape(insight.Summary)}");
        AnsiConsole.WriteLine();

        // Affected files
        if (insight.AffectedFiles.Count > 0) {
            var fileTable = new Table()
                .Border(TableBorder.Simple)
                .AddColumn("Codebase")
                .AddColumn("File")
                .AddColumn("Lines")
                .AddColumn("Classes")
                .AddColumn("Methods")
                .AddColumn("Complexity")
                .AddColumn("Keywords Matched");

            foreach (var file in insight.AffectedFiles) {
                var complexityColor = file.ComplexityScore switch {
                    > 30 => "red",
                    > 15 => "yellow",
                    _ => "green"
                };

                fileTable.AddRow(
                    $"[cyan]{Markup.Escape(file.CodebaseName)}[/]",
                    Markup.Escape(file.RelativePath.Length > 55
                        ? "..." + file.RelativePath[^52..]
                        : file.RelativePath),
                    file.LineCount.ToString(),
                    file.ClassCount.ToString(),
                    file.MethodCount.ToString(),
                    $"[{complexityColor}]{file.ComplexityScore:F0}[/]",
                    Markup.Escape(string.Join(", ",
                        file.MatchedKeywords.Take(5)))
                );
            }

            AnsiConsole.Write(fileTable);
            AnsiConsole.WriteLine();

            // Show key classes and methods
            var topFile = insight.AffectedFiles.First();
            if (topFile.ClassNames.Count > 0) {
                AnsiConsole.MarkupLine("[bold]Key Classes:[/] " +
                    Markup.Escape(string.Join(", ",
                        insight.AffectedFiles
                            .SelectMany(f => f.ClassNames)
                            .Distinct()
                            .Take(10))));
            }
            if (topFile.MethodNames.Count > 0) {
                AnsiConsole.MarkupLine("[bold]Key Methods:[/] " +
                    Markup.Escape(string.Join(", ",
                        insight.AffectedFiles
                            .SelectMany(f => f.MethodNames)
                            .Distinct()
                            .Take(15))));
            }
            AnsiConsole.WriteLine();
        }

        // Suggestions
        if (insight.SuggestedApproach.Count > 0) {
            var suggestPanel = new Panel(
                new Rows(insight.SuggestedApproach
                    .Select(s => new Markup($"  - {Markup.Escape(s)}"))
                    .ToArray()))
                .Header("[bold green]Suggested Approach[/]")
                .Border(BoxBorder.Rounded)
                .BorderStyle(new Style(Color.Green));
            AnsiConsole.Write(suggestPanel);
            AnsiConsole.WriteLine();
        }
    }

    private static string TruncateText(string text, int maxLength) {
        if (string.IsNullOrEmpty(text)) return "(none)";
        return text.Length > maxLength
            ? text[..maxLength] + "..." : text;
    }
}
