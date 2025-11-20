# Source-only Log Uploader (Same Project, Zero Behavior Change)

- Drop the `Extensions/LogUploader` folder into **your existing project**.
- No csproj edits needed (SDK-style defaults compile `*.cs` automatically). No NuGet deps.
- **Does nothing by default**. Enable only when you set `LOG_UPLOADER_ENABLED=true` or provide `LogUploader.settings.json` next to the exe.

## Enable (opt-in)
1. Place a `LogUploader.settings.json` beside your app, for example:
```json
{
  "Upload": {
    "Endpoint": "http://localhost:5180/ingest",
    "ApiKey": "",
    "BatchSize": 500,
    "Gzip": true,
    "TimeoutSeconds": 30,
    "Headers": { "X-Tenant": "demo" }
  },
  "Sources": [
    { "Name": "native-json", "Path": "./logs/*.ndjson", "IncludeSubdirectories": true, "Format": "json" },
    { "Name": "regex-app", "Path": "./logs/app-*.log", "Format": "regex",
      "RegexPattern": "^(\\d{{4}}-\\d{{2}}-\\d{{2}}T\\d{{2}}:\\d{{2}}:\\d{{2}}.\\d{{3}}Z)\\s+(INFO|WARN|ERROR)\\s+\\[(.+?)\\]\\s+-\\s+(.*)$",
      "RegexFields": ["timestamp","level","source","message"] },
    { "Name": "csv-ops", "Path": "./logs/ops/*.csv", "Format": "delimited",
      "Delimiter": ",", "Columns": ["timestamp","level","code","message"] }
  ]
}
```
2. Or set environment variable `LOG_UPLOADER_ENABLED=true` (will use defaults, do nothing without `Sources`).

## Guarantees
- No changes to your existing functionality or flow.
- Runs in the background only when enabled; otherwise it exits immediately.
- Uses only BCL APIs; no extra packages.
