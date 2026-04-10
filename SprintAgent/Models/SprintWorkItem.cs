namespace SprintAgent.Models;

public class SprintWorkItem {
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string WorkItemType { get; set; } = string.Empty;
    public string AssignedTo { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string AcceptanceCriteria { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();
    public int? Size { get; set; }
    public string IterationPath { get; set; } = string.Empty;
}
