# Sprint Agent

A .NET console application that fetches your current Azure DevOps sprint board and provides codebase insights for each work item.

## Features

- **Sprint Overview** - Displays current sprint summary with work item counts, story points, and completion status
- **Work Item List** - Color-coded table showing all sprint items with type, state, assignee, and story points
- **Codebase Analysis** - For each active work item:
  - **Affected Files** - Identifies files related to the work item using keyword matching
  - **Code Complexity** - Cyclomatic complexity score per file using Roslyn
  - **Dependencies** - Lists using directives and namespace dependencies
  - **Key Classes & Methods** - Highlights relevant code structures
  - **Suggested Approach** - Actionable recommendations based on analysis

## Setup

### 1. Create a Personal Access Token (PAT)

1. Go to your Azure DevOps organization → User Settings → Personal Access Tokens
2. Click **New Token**
3. Give it a name (e.g. "Sprint Agent")
4. Set scope: **Work Items (Read)**
5. Copy the generated token

### 2. Configure `appsettings.json`

Edit `SprintAgent/appsettings.json`:

```json
{
  "AzureDevOps": {
    "OrganizationUrl": "https://dev.azure.com/YOUR_ORG",
    "Project": "YOUR_PROJECT",
    "Team": "YOUR_TEAM",
    "PersonalAccessToken": "YOUR_PAT_TOKEN"
  },
  "Codebase": {
    "RootPath": "C:\\MyCode\\ImsBackend",
    "FileExtensions": [ ".cs" ],
    "ExcludeFolders": [ "bin", "obj", ".git", ".vs", "TestResults", "packages" ]
  }
}
```

Alternatively, set the PAT as an environment variable:
```
set AZDO_PAT=your_pat_token_here
```

### 3. Build and Run

```bash
cd C:\MyCode\SprintAgent\SprintAgent
dotnet build
dotnet run
```

## Project Structure

```
SprintAgent/
├── Program.cs                    # Entry point and orchestration
├── appsettings.json              # Configuration
├── AzureDevOps/
│   └── DevOpsClient.cs           # Azure DevOps REST API client
├── Analysis/
│   └── CodebaseAnalyzer.cs       # Roslyn-based codebase analysis
├── Models/
│   ├── SprintWorkItem.cs         # Work item model
│   └── CodeInsight.cs            # Analysis result models
└── Output/
    └── ConsoleRenderer.cs        # Spectre.Console rich output
```

## How It Works

1. Fetches the **current sprint iteration** from Azure DevOps
2. Queries all **work items** in the sprint via WIQL
3. Displays a **sprint summary** and **work item table**
4. For each **non-completed** work item:
   - Extracts keywords from title, description, and acceptance criteria
   - Searches the codebase for matching files
   - Analyzes matched files with Roslyn (classes, methods, complexity, dependencies)
   - Generates actionable suggestions
5. Renders everything with **Spectre.Console** for rich terminal output
