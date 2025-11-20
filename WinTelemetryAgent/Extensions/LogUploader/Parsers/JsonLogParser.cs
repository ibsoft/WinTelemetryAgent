// JSON-lines log parser
#nullable enable
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using WinTelemetryAgent.Extensions.LogUploader;

namespace WinTelemetryAgent.Extensions.LogUploader.Parsers;

internal sealed class JsonLogParser : ILogParser
{
    public async Task<List<Dictionary<string, object?>>> ReadNewRecordsAsync(
        string path,
        SourceConfig src,
        string machineId,
        CancellationToken ct)
    {
        var result = new List<Dictionary<string, object?>>();

        await foreach (var line in Runner.ReadNewLinesAsync(path, ct))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                var doc = JsonSerializer.Deserialize<Dictionary<string, object?>>(line);
                if (doc is null)
                    continue;

                var rec = Runner.MapToFleetRecord(doc, src.Name, machineId);
                if (rec is not null)
                    result.Add(rec);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "[LogUploader] Failed to parse JSON line from {File}", path);
            }
        }

        return result;
    }
}
