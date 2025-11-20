#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTelemetryAgent.Extensions.LogUploader.Parsers;

internal sealed class DelimitedParser : ILogParser
{
    public async Task<List<Dictionary<string, object?>>> ReadNewRecordsAsync(
        string path,
        SourceConfig src,
        string machineId,
        CancellationToken ct)
    {
        var result = new List<Dictionary<string, object?>>();
        var cols = src.Columns;
        if (cols is null || cols.Length == 0)
            return result;

        var delimiter = src.Delimiter ?? ",";
        char sep = delimiter.Length > 0 ? delimiter[0] : ',';

        await foreach (var line in WinTelemetryAgent.Extensions.LogUploader.Runner.ReadNewLinesAsync(path, ct))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var parts = line.Split(sep);
            var ev = new Dictionary<string, object?>(System.StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < cols.Length && i < parts.Length; i++)
            {
                ev[cols[i]] = parts[i];
            }

            var rec = WinTelemetryAgent.Extensions.LogUploader.Runner.MapToFleetRecord(ev, src.Name, machineId);
            if (rec is not null)
                result.Add(rec);
        }

        return result;
    }
}
