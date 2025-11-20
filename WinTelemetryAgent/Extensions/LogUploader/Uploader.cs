// Uploader aligned with tester: plain NDJSON, no gzip.
#nullable enable
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace WinTelemetryAgent.Extensions.LogUploader;

internal sealed class Uploader : IDisposable
{
    private readonly UploadConfig _cfg;
    private readonly HttpClient _http;

    public Uploader(UploadConfig cfg)
    {
        _cfg = cfg;
        _http = new HttpClient();

        if (!string.IsNullOrWhiteSpace(_cfg.ApiKey))
        {
            _http.DefaultRequestHeaders.Add("X-API-Key", _cfg.ApiKey);
            _http.DefaultRequestHeaders.Add("Authorization", $"ApiKey {_cfg.ApiKey}");
        }

        if (_cfg.Headers is not null)
        {
            foreach (var kv in _cfg.Headers)
            {
                if (!_http.DefaultRequestHeaders.Contains(kv.Key))
                    _http.DefaultRequestHeaders.Add(kv.Key, kv.Value);
            }
        }

        if (_cfg.TimeoutSeconds > 0)
            _http.Timeout = TimeSpan.FromSeconds(_cfg.TimeoutSeconds);
    }

    public Task<HttpResponseMessage> PostAsync(string ndjson, CancellationToken ct)
    {
        var content = new StringContent(ndjson, Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson");
        return _http.PostAsync(_cfg.Endpoint, content, ct);
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
