#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTelemetryAgent.Extensions.LogUploader.Parsers;

internal interface ILogParser
{
    Task<List<Dictionary<string, object?>>> ReadNewRecordsAsync(
        string path,
        SourceConfig src,
        string machineId,
        CancellationToken ct);
}
