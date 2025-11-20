#nullable enable
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WinTelemetryAgent.Extensions.LogUploader.Parsers;

internal sealed class RegexParser : ILogParser
{
    public async Task<List<Dictionary<string, object?>>> ReadNewRecordsAsync(
        string path,
        SourceConfig src,
        string machineId,
        CancellationToken ct)
    {
        var result = new List<Dictionary<string, object?>>();
        if (string.IsNullOrWhiteSpace(src.RegexPattern) || src.RegexFields is null || src.RegexFields.Length == 0)
            return result;

        var regex = new Regex(src.RegexPattern, RegexOptions.Compiled);

        await foreach (var line in WinTelemetryAgent.Extensions.LogUploader.Runner.ReadNewLinesAsync(path, ct))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var m = regex.Match(line);
            if (!m.Success)
                continue;

            var ev = new Dictionary<string, object?>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var f in src.RegexFields)
            {
                ev[f] = m.Groups[f].Value;
            }

            var rec = WinTelemetryAgent.Extensions.LogUploader.Runner.MapToFleetRecord(ev, src.Name, machineId);
            if (rec is not null)
                result.Add(rec);
        }

        return result;
    }
}
