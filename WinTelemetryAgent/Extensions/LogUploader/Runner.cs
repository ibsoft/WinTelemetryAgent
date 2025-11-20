// Runner aligned with tester's mapping & NDJSON, but with polling + dedup + Serilog
#nullable enable
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Serilog;
using WinTelemetryAgent.Extensions.LogUploader.Parsers;

namespace WinTelemetryAgent.Extensions.LogUploader;

internal static class Runner
{
    private static readonly ConcurrentDictionary<string, long> FileOffsets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> RecentKeys = new(StringComparer.Ordinal);
    private const int MaxRecentKeys = 100_000;

    public static Task RunAsync(string cfgPath, CancellationToken cancellationToken = default)
    {
        Log.Information("[LogUploader] Runner starting with config path {ConfigPath}", cfgPath);
        _ = Task.Run(() => RunLoopAsync(cfgPath, cancellationToken), cancellationToken);
        return Task.CompletedTask;
    }

    private static async Task RunLoopAsync(string cfgPath, CancellationToken externalCt)
    {
        Config cfg;
        try
        {
            cfg = Config.Load(cfgPath);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[LogUploader] Failed to load config from {ConfigPath}", cfgPath);
            return;
        }

        Log.Information(
            "[LogUploader] Loaded config. MachineId={MachineId}, Endpoint={Endpoint}, Sources={Sources}",
            cfg.MachineId,
            cfg.Upload.Endpoint,
            cfg.Sources.Count);

        using var uploader = new Uploader(cfg.Upload);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var ct = linkedCts.Token;

        var pollSeconds =  cfg.Upload.TimeoutSeconds > 0 ? cfg.Upload.TimeoutSeconds : 30; // reuse TimeoutSeconds as polling if PollInterval not present
        var pollDelay = TimeSpan.FromSeconds(pollSeconds);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ProcessOnceAsync(cfg, uploader, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[LogUploader] Unhandled exception in processing loop");
            }

            try
            {
                await Task.Delay(pollDelay, ct);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }

        Log.Information("[LogUploader] Runner loop exiting");
    }

    private static async Task ProcessOnceAsync(Config cfg, Uploader uploader, CancellationToken ct)
    {
        foreach (var src in cfg.Sources)
        {
            ct.ThrowIfCancellationRequested();

            var dir = Path.GetDirectoryName(src.Path);
            var pattern = Path.GetFileName(src.Path);
            if (string.IsNullOrEmpty(dir))
                dir = AppContext.BaseDirectory;

            var option = src.IncludeSubdirectories
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            string[] files;
            try
            {
                files = Directory.GetFiles(dir, pattern, option);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[LogUploader] Error enumerating files for source {Source} path={Path}", src.Name, src.Path);
                continue;
            }

            Log.Debug("[LogUploader] Source {Source} resolved path={Path}, filesFound={Count}", src.Name, src.Path, files.Length);

            var parser = ParserFactory.Create(src);

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();

                List<Dictionary<string, object?>> records;
                try
                {
                    records = await parser.ReadNewRecordsAsync(file, src, cfg.MachineId, ct);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "[LogUploader] Error reading records from file {File} for source {Source}", file, src.Name);
                    continue;
                }

                if (records.Count == 0)
                {
                    Log.Debug("[LogUploader] No new records for source {Source} file={File}", src.Name, file);
                    continue;
                }

                Log.Debug("[LogUploader] Collected {Count} records for source {Source} file={File}", records.Count, src.Name, file);
                await SendInBatchesAsync(records, cfg.Upload, uploader, ct);
            }
        }
    }

    private static async Task SendInBatchesAsync(
        List<Dictionary<string, object?>> records,
        UploadConfig upload,
        Uploader uploader,
        CancellationToken ct)
    {
        var batchSize = upload.BatchSize > 0 ? upload.BatchSize : 500;
        for (int i = 0; i < records.Count; i += batchSize)
        {
            ct.ThrowIfCancellationRequested();

            var batch = records.Skip(i).Take(batchSize).ToList();
            var ndjson = BuildNdjson(batch);
            Log.Debug("[LogUploader] Sending batch size={Count} to {Endpoint}", batch.Count, upload.Endpoint);

            try
            {
                using var resp = await uploader.PostAsync(ndjson, ct);
                Log.Information("[LogUploader] Batch POST {StatusCode} size={Count}", (int)resp.StatusCode, batch.Count);
                if (!resp.IsSuccessStatusCode)
                {
                    break;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[LogUploader] Error posting batch to {Endpoint}", upload.Endpoint);
                break;
            }
        }
    }

    internal static Dictionary<string, object?> MapToFleetRecord(
        Dictionary<string, object?> ev,
        string sourceName,
        string machineId)
    {
        string tsStr = ev.TryGetValue("ts", out var tsVal) && tsVal is string sTs ? sTs :
                       ev.TryGetValue("timestamp", out var ts2Val) && ts2Val is string sTs2 ? sTs2 : "";
        string levelStr = ev.TryGetValue("level", out var lVal) && lVal is string sLevel ? sLevel : "info";
        string loggerStr = ev.TryGetValue("logger", out var lgVal) && lgVal is string sLogger ? sLogger : "";
        string messageStr = ev.TryGetValue("message", out var msgVal) && msgVal is string sMsg ? sMsg : "";

        string tsIso;
        if (!string.IsNullOrWhiteSpace(tsStr) &&
            DateTimeOffset.TryParse(tsStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
        {
            tsIso = dto.ToUniversalTime().ToString("o");
        }
        else
        {
            tsIso = DateTimeOffset.UtcNow.ToString("o");
        }

        var effectiveMachine = string.IsNullOrWhiteSpace(machineId) ? Environment.MachineName : machineId;

        var dedupKey = string.Join("|", effectiveMachine, sourceName, tsIso, levelStr.ToLowerInvariant(), loggerStr, messageStr);
        if (!RecentKeys.TryAdd(dedupKey, 0))
        {
            Log.Debug("[LogUploader] Duplicate event skipped for key={Key}", dedupKey);
            return null!;
        }

        if (RecentKeys.Count > MaxRecentKeys)
        {
            Log.Debug("[LogUploader] RecentKeys reached {Count}, clearing dedup cache", RecentKeys.Count);
            RecentKeys.Clear();
        }

        var rec = new Dictionary<string, object?>
        {
            ["ts"] = tsIso,
            ["machine"] = effectiveMachine,
            ["category"] = "log",
            ["subtype"] = sourceName,
            ["level"] = levelStr.ToLowerInvariant(),
            ["payload"] = new Dictionary<string, object?>
            {
                ["logger"] = loggerStr,
                ["message"] = messageStr
            }
        };

        return rec;
    }

    private static string BuildNdjson(List<Dictionary<string, object?>> records)
    {
        var opts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };

        var lines = records.Select(r => JsonSerializer.Serialize(r, opts));
        var ndjson = string.Join('\n', lines);
        return ndjson;
    }

    internal static async IAsyncEnumerable<string> ReadNewLinesAsync(
        string path,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        long offset = 0;
        if (!FileOffsets.TryGetValue(path, out offset))
            offset = 0;

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (offset > 0 && offset <= fs.Length)
        {
            fs.Seek(offset, SeekOrigin.Begin);
        }

        using var sr = new StreamReader(fs);

        while (!sr.EndOfStream)
        {
            ct.ThrowIfCancellationRequested();
            var line = await sr.ReadLineAsync();
            if (line is not null)
                yield return line;
        }

        FileOffsets[path] = fs.Position;
    }
}
