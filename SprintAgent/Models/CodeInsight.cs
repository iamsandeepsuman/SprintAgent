namespace SprintAgent.Models;

public class CodeInsight {
    public SprintWorkItem WorkItem { get; set; } = new();
    public List<AffectedFile> AffectedFiles { get; set; } = new();
    public List<string> SuggestedApproach { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
}

public class AffectedFile {
    public string CodebaseName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public int LineCount { get; set; }
    public int MethodCount { get; set; }
    public int ClassCount { get; set; }
    public List<string> MatchedKeywords { get; set; } = new();
    public List<string> ClassNames { get; set; } = new();
    public List<string> MethodNames { get; set; } = new();
    public List<string> Dependencies { get; set; } = new();
    public double ComplexityScore { get; set; }
}

public class SprintSummary {
    public string SprintName { get; set; } = string.Empty;
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public int TotalWorkItems { get; set; }
    public int CompletedItems { get; set; }
    public int InProgressItems { get; set; }
    public int NewItems { get; set; }
    public int TotalStoryPoints { get; set; }
    public int CompletedStoryPoints { get; set; }
    public List<CodeInsight> Insights { get; set; } = new();
}
