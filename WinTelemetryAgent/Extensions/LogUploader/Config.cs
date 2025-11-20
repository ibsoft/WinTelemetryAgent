// LogUploader configuration models (aligned with tester)
#nullable enable
using System.Text.Json;

namespace WinTelemetryAgent.Extensions.LogUploader;

internal sealed record UploadConfig
{
    public string Endpoint { get; init; } = "";
    public string? ApiKey { get; init; }
    public int BatchSize { get; init; } = 500;
    public bool Gzip { get; init; } = true; // kept for compatibility, currently ignored by uploader
    public int TimeoutSeconds { get; init; } = 30;
    public Dictionary<string, string>? Headers { get; init; }
}

internal sealed record SourceConfig
{
    public string Name { get; init; } = "app";
    public string Path { get; init; } = "./logs/*.log";
    public bool IncludeSubdirectories { get; init; } = false;
    public string Format { get; init; } = "regex";    // regex or json
    public string? RegexPattern { get; init; }
    public string[]? RegexFields { get; init; }

    // Optional, for future CSV support
    public string? Delimiter { get; init; }
    public string[]? Columns { get; init; }
}

internal sealed record Config
{
    public string MachineId { get; init; } = Environment.MachineName;
    public UploadConfig Upload { get; init; } = new UploadConfig();
    public List<SourceConfig> Sources { get; init; } = new List<SourceConfig>();

    public static Config Load(string path)
    {
        var json = File.ReadAllText(path);
        var cfg = JsonSerializer.Deserialize<Config>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
        if (cfg is null)
            throw new InvalidOperationException($"Failed to deserialize config from {path}");
        return cfg;
    }
}
