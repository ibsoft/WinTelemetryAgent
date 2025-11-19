# WinTelemetryAgent (NDJSON -> Flask)

- Sends newline-delimited JSON to `SiemUrl` with `Content-Type: application/x-ndjson`.
- Optional header `X-API-Key` if `ApiKey` is set in `appsettings.json` or env `WINTELEMETRY_ApiKey`.

## Run
1) Start your Flask app on port 8443.
2) `dotnet run` from this folder.
3) Browse `http://localhost:8443/` to see ingested events.


## FleetTerminal extension (PowerShell + file pickup)

1. Configure `FleetTerminal.settings.json` next to `WinTelemetryAgent.exe`:

```json
{
  "Server": {
    "BaseUrl": "https://fleet.example.com",
    "ApiKey": "<YOUR_API_KEY>",
    "AgentId": "<YOUR_AGENT_ID>",
    "HttpTimeoutSeconds": 120
  },
  "Terminal": {
    "TasksNextPath": "/terminal/tasks/next",
    "TasksResultPath": "/terminal/tasks/result",
    "PollIntervalSeconds": 15,
    "TimeoutSeconds": 120,
    "MaxOutputBytes": 65536,
    "TempDirectory": "C:\\ProgramData\\FleetRadar\\Scripts"
  },
  "Uploads": {
    "PickupPathTemplate": "/fleet/hosts/{agentId}/uploads",
    "DownloadPathTemplate": "/ingest/uploads/{fileId}",
    "AckPath": "/uploads/ack",
    "LocalFolder": "C:\\ProgramData\\FleetRadar\\Uploads",
    "PollIntervalSeconds": 60,
    "MaxRetries": 3
  }
}
```

2. Set `FLEET_TERMINAL_ENABLED=true` (system environment variable) and restart the agent.
3. The agent will:
   * Poll `/terminal/tasks/next` and execute `run_ps_script` tasks via `powershell.exe -ExecutionPolicy Bypass -File <temp>`.
   * POST results to `/terminal/tasks/result` including `status`, `exitCode`, `stdout`, `stderr`, and timestamps.
   * Poll `/fleet/hosts/<agentId>/uploads?api_key=...`, download files from `/ingest/uploads/<fileId>` into `LocalFolder`, and acknowledge via `/uploads/ack` with filename, size, and checksum.
4. Security notes:
   * PowerShell output is truncated to `MaxOutputBytes` and control characters are stripped.
   * Files are stored in a folder with restrictive ACLs (Administrators + SYSTEM only where supported).
   * Secrets (API key, agent id) are never written to result payloads or logs.
