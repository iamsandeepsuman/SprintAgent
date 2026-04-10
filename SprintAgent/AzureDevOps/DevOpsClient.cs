using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SprintAgent.Models;

namespace SprintAgent.AzureDevOps;

public class DevOpsClient : IDisposable {
    private readonly HttpClient _httpClient;
    private readonly string _organization;
    private readonly string _project;
    private readonly string _team;
    private readonly string _userName;
    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNameCaseInsensitive = true
    };

    public DevOpsClient(string organizationUrl, string project,
        string team, string personalAccessToken, string userName) {
        _organization = organizationUrl.TrimEnd('/');
        _project = project;
        _team = team;
        _userName = userName;

        _httpClient = new HttpClient();
        var credentials = Convert.ToBase64String(
            Encoding.ASCII.GetBytes($":{personalAccessToken}"));
        _httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Basic", credentials);
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>
    /// Get the current sprint/iteration for the team
    /// </summary>
    public async Task<JsonElement?> GetCurrentIterationAsync() {
        var url = $"{_organization}/{_project}/{_team}/" +
            $"_apis/work/teamsettings/iterations?$timeframe=current&api-version=7.1";

        Console.WriteLine($"[DEBUG] GET {url}");
        var response = await _httpClient.GetAsync(url);
        if (!response.IsSuccessStatusCode) {
            var body = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException(
                $"GET {url} returned {(int)response.StatusCode} ({response.ReasonPhrase}). " +
                $"Response: {body}");
        }

        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        var iterations = doc.RootElement.GetProperty("value");

        if (iterations.GetArrayLength() > 0) {
            return iterations[0];
        }
        return null;
    }

    /// <summary>
    /// Get all work items in the current sprint
    /// </summary>
    public async Task<List<SprintWorkItem>> GetSprintWorkItemsAsync() {
        var iteration = await GetCurrentIterationAsync();
        if (iteration == null) {
            Console.WriteLine("No current iteration found.");
            return new List<SprintWorkItem>();
        }

        var iterationPath = iteration.Value.GetProperty("path").GetString();
        var iterationName = iteration.Value.GetProperty("name").GetString();

        Console.WriteLine($"Current Sprint: {iterationName}");
        Console.WriteLine($"[DEBUG] Iteration Path: {iterationPath}");
        Console.WriteLine($"[DEBUG] UserName: {_userName}");

        // First try: query without user filter to see if there are ANY items
        var debugWiql = new {
            query = $"SELECT [System.Id] FROM WorkItems " +
                $"WHERE [System.IterationPath] = '{iterationPath}' " +
                $"AND ([System.WorkItemType] = 'User Story' OR [System.WorkItemType] = 'Bug') " +
                $"ORDER BY [System.State] ASC"
        };

        var wiqlUrl = $"{_organization}/{_project}/" +
            $"_apis/wit/wiql?api-version=7.1";

        var debugContent = new StringContent(
            JsonSerializer.Serialize(debugWiql), Encoding.UTF8, "application/json");
        var debugResponse = await _httpClient.PostAsync(wiqlUrl, debugContent);
        debugResponse.EnsureSuccessStatusCode();
        var debugJson = await debugResponse.Content.ReadAsStringAsync();
        var debugDoc = JsonDocument.Parse(debugJson);
        var debugItems = debugDoc.RootElement.GetProperty("workItems");
        Console.WriteLine($"[DEBUG] Total Stories/Bugs in sprint (all users): {debugItems.GetArrayLength()}");

        // Use WIQL to query only Stories and Bugs assigned to the configured user
        var wiql = new {
            query = $"SELECT [System.Id] FROM WorkItems " +
                $"WHERE [System.IterationPath] = '{iterationPath}' " +
                $"AND [System.AssignedTo] = '{_userName}' " +
                $"AND ([System.WorkItemType] = 'Story' OR [System.WorkItemType] = 'Bug') " +
                $"ORDER BY [System.State] ASC, [Microsoft.VSTS.Common.Priority] ASC"
        };

        Console.WriteLine($"[DEBUG] WIQL: {wiql.query}");

        var wiqlContent = new StringContent(
            JsonSerializer.Serialize(wiql), Encoding.UTF8, "application/json");
        var wiqlResponse = await _httpClient.PostAsync(wiqlUrl, wiqlContent);
        wiqlResponse.EnsureSuccessStatusCode();

        var wiqlJson = await wiqlResponse.Content.ReadAsStringAsync();
        var wiqlDoc = JsonDocument.Parse(wiqlJson);
        var workItemRefs = wiqlDoc.RootElement.GetProperty("workItems");

        Console.WriteLine($"[DEBUG] Work items for '{_userName}': {workItemRefs.GetArrayLength()}");

        if (workItemRefs.GetArrayLength() == 0) {
            return new List<SprintWorkItem>();
        }

        // Fetch work item details in batches
        var ids = new List<int>();
        foreach (var item in workItemRefs.EnumerateArray()) {
            ids.Add(item.GetProperty("id").GetInt32());
        }

        return await GetWorkItemDetailsAsync(ids);
    }

    /// <summary>
    /// Fetch full details for a list of work item IDs
    /// </summary>
    private async Task<List<SprintWorkItem>> GetWorkItemDetailsAsync(
        List<int> ids) {
        var workItems = new List<SprintWorkItem>();
        var fields = string.Join(",", new[] {
            "System.Id",
            "System.Title",
            "System.State",
            "System.WorkItemType",
            "System.AssignedTo",
            "System.Description",
            "Microsoft.VSTS.Common.AcceptanceCriteria",
            "System.Tags",
            "Microsoft.VSTS.Scheduling.Size",
            "System.IterationPath"
        });

        // Azure DevOps limits batch requests to 200 IDs
        const int batchSize = 200;
        for (int i = 0; i < ids.Count; i += batchSize) {
            var batch = ids.Skip(i).Take(batchSize);
            var idsParam = string.Join(",", batch);
            var url = $"{_organization}/{_project}/" +
                $"_apis/wit/workitems?ids={idsParam}" +
                $"&fields={fields}&api-version=7.1";

            var response = await _httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var doc = JsonDocument.Parse(json);

            foreach (var item in doc.RootElement
                .GetProperty("value").EnumerateArray()) {
                var wi = ParseWorkItem(item);
                workItems.Add(wi);
            }
        }

        return workItems;
    }

    private static SprintWorkItem ParseWorkItem(JsonElement item) {
        var fields = item.GetProperty("fields");
        var wi = new SprintWorkItem {
            Id = item.GetProperty("id").GetInt32(),
            Title = GetStringField(fields, "System.Title"),
            State = GetStringField(fields, "System.State"),
            WorkItemType = GetStringField(fields, "System.WorkItemType"),
            Description = StripHtml(
                GetStringField(fields, "System.Description")),
            AcceptanceCriteria = StripHtml(
                GetStringField(fields,
                    "Microsoft.VSTS.Common.AcceptanceCriteria")),
            IterationPath = GetStringField(fields, "System.IterationPath")
        };

        // AssignedTo is an object with displayName
        if (fields.TryGetProperty("System.AssignedTo", out var assignedTo)
            && assignedTo.ValueKind == JsonValueKind.Object) {
            wi.AssignedTo = assignedTo.TryGetProperty(
                "displayName", out var name)
                ? name.GetString() ?? "" : "";
        }

        // Tags
        var tags = GetStringField(fields, "System.Tags");
        if (!string.IsNullOrEmpty(tags)) {
            wi.Tags = tags.Split(';')
                .Select(t => t.Trim())
                .Where(t => !string.IsNullOrEmpty(t))
                .ToList();
        }

        // Story Points
        if (fields.TryGetProperty(
            "Microsoft.VSTS.Scheduling.Size", out var sp)
            && sp.ValueKind == JsonValueKind.Number) {
            wi.Size = (int)sp.GetDouble();
        }

        return wi;
    }

    private static string GetStringField(
        JsonElement fields, string fieldName) {
        if (fields.TryGetProperty(fieldName, out var value)
            && value.ValueKind == JsonValueKind.String) {
            return value.GetString() ?? "";
        }
        return "";
    }

    private static string StripHtml(string html) {
        if (string.IsNullOrEmpty(html)) return "";
        // Simple HTML tag removal
        return System.Text.RegularExpressions.Regex
            .Replace(html, "<[^>]+>", " ")
            .Replace("&nbsp;", " ")
            .Replace("&amp;", "&")
            .Replace("&lt;", "<")
            .Replace("&gt;", ">")
            .Trim();
    }

    public void Dispose() {
        _httpClient.Dispose();
    }
}
