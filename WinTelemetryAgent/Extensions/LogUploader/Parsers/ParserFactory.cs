#nullable enable
using System;

namespace WinTelemetryAgent.Extensions.LogUploader.Parsers;

internal static class ParserFactory
{
    public static ILogParser Create(SourceConfig src)
    {
        var fmt = (src.Format ?? "regex").ToLowerInvariant();

        return fmt switch
        {
            "json" => new JsonLineParser(),
            "csv" or "delimited" => new DelimitedParser(),
            _ => new RegexParser()
        };
    }
}
