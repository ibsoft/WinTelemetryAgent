#nullable enable
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace WinTelemetryAgent.Extensions.LogUploader.Parsers;

internal sealed class JsonLineParser : ILogParser
{
    public async Task<List<Dictionary<string, object?>>> ReadNewRecordsAsync(
        string path,
        SourceConfig src,
        string machineId,
        CancellationToken ct)
    {
        var result = new List<Dictionary<string, object?>>();

        await foreach (var line in WinTelemetryAgent.Extensions.LogUploader.Runner.ReadNewLinesAsync(path, ct))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                var doc = JsonSerializer.Deserialize<Dictionary<string, object?>>(line);
                if (doc is null)
                    continue;

                var rec = WinTelemetryAgent.Extensions.LogUploader.Runner.MapToFleetRecord(doc, src.Name, machineId);
                if (rec is not null)
                    result.Add(rec);
            }
            catch (System.Exception ex)
            {
                Log.Debug(ex, "[LogUploader] Failed to parse JSON line from {File}", path);
            }
        }

        return result;
    }
}
