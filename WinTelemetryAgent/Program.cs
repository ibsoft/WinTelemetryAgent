using System;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net.Http;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.WindowsServices;
using Serilog;
using Serilog.Events;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using WinTelemetryAgent.Extensions.ScreenShot;

namespace WinTelemetryAgent
{
    public class Program
    {
        [STAThread]
        public static async Task Main(string[] args)
        {
            bool isService = !(Environment.UserInteractive ||
                               args.Any(a => string.Equals(a, "--console", StringComparison.OrdinalIgnoreCase)));

            // Αν τρέχει ως service, φέρνουμε το CurrentDirectory στο φάκελο του exe
            if (isService)
            {
                var processPath = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(processPath))
                {
                    var baseDir = Path.GetDirectoryName(processPath);
                    if (!string.IsNullOrWhiteSpace(baseDir))
                        Directory.SetCurrentDirectory(baseDir);
                }
            }

            // Φόρτωση config
            var cfgPath = Path.Combine(AppContext.BaseDirectory, "FleetAgent.settings.json");
            var cfg = AgentConfig.Load(cfgPath);

            // Logs -> ./logs/WinTelemetryAgent-YYYYMMDD.log
            var logDir = Path.Combine(AppContext.BaseDirectory, "logs");
            Directory.CreateDirectory(logDir);
            var today = DateTime.UtcNow.ToString("yyyyMMdd");
            var logFile = Path.Combine(logDir, $"WinTelemetryAgent-{today}.log");

            var logLevel = LogLevelParser.Parse(cfg.LogLevel);
            var tzId = string.IsNullOrWhiteSpace(cfg.TimeZoneId) ? "Europe/Athens" : cfg.TimeZoneId;

            
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Is(logLevel)
                .Enrich.WithProperty("TimeZone", tzId)
                .WriteTo.Console(outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3} TZ={TimeZone}] {Message:lj}{NewLine}{Exception}")
                .WriteTo.File(
                    logFile,
                    outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3} TZ={TimeZone}] {Message:lj}{NewLine}{Exception}")
                .CreateLogger();
// Αν LogLevel=Debug -> πλήρη exceptions, αλλιώς μόνο message
            LogEx.DetailedExceptions = (logLevel == LogEventLevel.Debug);

            try
            {
                Log.Information("WinTelemetryAgent starting with log level {Level}", logLevel);

                if (!string.IsNullOrWhiteSpace(cfg.MachineId))
                    TelemetryEmitter.Machine = cfg.MachineId!;

                // Scheduled task για ScreenshotWriter μόνο όταν τρέχουμε interactive (όχι ως service)
                if (!isService)
                {
                    try
                    {
                        var screenshotWriterPath = Path.Combine(AppContext.BaseDirectory, "WinTelemetryScreenshotWriter.exe");
                        EnsureScreenshotTaskForCurrentUser(screenshotWriterPath);
                    }
                    catch (Exception ex)
                    {
                        LogEx.Warning(ex, "Failed to ensure WinTelemetryScreenshotWriter scheduled task");
                    }
                }

                var builder = Host.CreateDefaultBuilder(args)
                    .UseSerilog()
                    .ConfigureServices(s =>
                    {
                        s.AddSingleton(cfg);
                        s.AddSingleton(Channel.CreateBounded<string>(
                            new BoundedChannelOptions(Math.Max(1, cfg.MaxQueueItems))
                            {
                                FullMode = BoundedChannelFullMode.DropOldest,
                                SingleReader = true,
                                SingleWriter = false
                            }));

                        s.AddHttpClient("siem").SetHandlerLifetime(TimeSpan.FromMinutes(30));

                        s.AddHostedService<NdjsonSenderService>();
                        s.AddHostedService<HostSnapshotPoller>();
                        s.AddHostedService<ServiceStatusPoller>();
                        s.AddHostedService<DeviceInventoryPoller>();
                        s.AddHostedService<WindowsUpdatePoller>();
                        s.AddHostedService<NetworkStatusPoller>();
                        s.AddHostedService<SecurityStatusPoller>();
                        s.AddHostedService<EventLogPoller>();
                    });

                if (isService)
                {
                    builder = builder.UseWindowsService();
                }
                else
                {
                    builder = builder.UseConsoleLifetime();
                }

                var host = builder.Build();
                await host.RunAsync();
            }
            catch (Exception ex)
            {
                LogEx.Fatal(ex, "Fatal error in WinTelemetryAgent");
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }

        /// <summary>
        /// Creates/ensures a scheduled task for WinTelemetryScreenshotWriter
        /// running as the current user with highest privileges (Run as administrator).
        /// </summary>
        private static void EnsureScreenshotTaskForCurrentUser(string screenshotExePath)
        {
            const string taskName = "WinTelemetryScreenshotWriter";

            if (!File.Exists(screenshotExePath))
            {
                Log.Warning("EnsureScreenshotTask: Screenshot writer exe not found at {Path}. Skipping task creation.", screenshotExePath);
                return;
            }

            try
            {
                var psiQuery = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = $"/Query /TN \"{taskName}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var p = Process.Start(psiQuery))
                {
                    if (p == null)
                    {
                        Log.Warning("EnsureScreenshotTask: Failed to start schtasks.exe for query.");
                    }
                    else
                    {
                        p.WaitForExit(5000);
                        if (p.ExitCode == 0)
                        {
                            Log.Information("EnsureScreenshotTask: Scheduled task {TaskName} already exists. No action taken.", taskName);
                            return;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogEx.Warning(ex, "EnsureScreenshotTask: schtasks query failed; will attempt to create task anyway");
            }

            try
            {
                // We must double-quote the EXE so Task Scheduler treats it as a single command:
                // /TR "\"C:\Path With Spaces\WinTelemetryScreenshotWriter.exe\""
                //
                // This C# string results in: "\"C:\Path With Spaces\WinTelemetryScreenshotWriter.exe\""
                string taskCommand = $"\"\\\"{screenshotExePath}\\\"\"";

                var psiCreate = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments =
                        $"/Create " +
                        $"/SC MINUTE /MO 15 " +
                        $"/RL HIGHEST " +
                        $"/TN \"{taskName}\" " +
                        $"/TR {taskCommand} " +
                        $"/F",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using var pCreate = Process.Start(psiCreate);
                if (pCreate == null)
                {
                    Log.Warning("EnsureScreenshotTask: Failed to start schtasks.exe for create.");
                    return;
                }

                string stdOut = pCreate.StandardOutput.ReadToEnd();
                string stdErr = pCreate.StandardError.ReadToEnd();
                pCreate.WaitForExit(10000);

                if (pCreate.ExitCode == 0)
                {
                    Log.Information(
                        "EnsureScreenshotTask: Created scheduled task {TaskName} for {Exe} (Run with highest privileges). Output: {Out}",
                        taskName, screenshotExePath, stdOut.Trim());
                }
                else
                {
                    Log.Warning(
                        "EnsureScreenshotTask: Failed to create task {TaskName}. ExitCode={Code}, StdOut={Out}, StdErr={Err}",
                        taskName, pCreate.ExitCode, stdOut.Trim(), stdErr.Trim());
                }
            }
            catch (Exception ex)
            {
                LogEx.Error(ex, "EnsureScreenshotTask: unexpected error while creating scheduled task");
            }
        }


        public sealed record AgentConfig
        {
            public string SiemUrl { get; init; } = "http://192.168.1.218:8449/ingest";
            public string? ApiKey { get; init; }
            public string? MachineId { get; init; } = Environment.MachineName;
            public int BatchSize { get; init; } = 1;
            public int FlushSeconds { get; init; } = 1;
            public int MaxQueueItems { get; init; } = 5000;

            public int SnapshotMinutes { get; init; } = 2;
            public int ServicesMinutes { get; init; } = 10;
            public int DevicesMinutes { get; init; } = 60;
            public int UpdatesMinutes { get; init; } = 60;
            public int NetworkMinutes { get; init; } = 10;
            public int SecurityMinutes { get; init; } = 30;
            public int EventsMinutes { get; init; } = 10;

            public int RetryBaseSeconds { get; init; } = 2;
            public int RetryMaxSeconds { get; init; } = 60;
            public int RetryMaxAttempts { get; init; } = 0;
            public bool RetryJitter { get; init; } = true;

            public string TimeZoneId { get; init; } = "Europe/Athens";


            public string LogLevel { get; init; } = "Information";

            public static AgentConfig Load(string p)
            {
                try
                {
                    return JsonSerializer.Deserialize<AgentConfig>(
                               File.ReadAllText(p),
                               new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
                           ) ?? new AgentConfig();
                }
                catch
                {
                    return new AgentConfig();
                }
            }
        }

        public static class LogLevelParser
        {
            public static LogEventLevel Parse(string? level)
            {
                if (string.IsNullOrWhiteSpace(level)) return LogEventLevel.Information;
                switch (level.Trim().ToUpperInvariant())
                {
                    case "VERBOSE": return LogEventLevel.Verbose;
                    case "DEBUG": return LogEventLevel.Debug;
                    case "INFORMATION":
                    case "INFO": return LogEventLevel.Information;
                    case "WARNING":
                    case "WARN": return LogEventLevel.Warning;
                    case "ERROR": return LogEventLevel.Error;
                    case "FATAL":
                    case "CRITICAL": return LogEventLevel.Fatal;
                    default: return LogEventLevel.Information;
                }
            }
        }

        public static class LogEx
        {
            public static bool DetailedExceptions { get; set; } = false;

            private static object[] Append(object[] args, object extra)
            {
                var arr = new object[args.Length + 1];
                Array.Copy(args, arr, args.Length);
                arr[^1] = extra;
                return arr;
            }

            public static void Warning(Exception ex, string messageTemplate, params object[] args)
            {
                if (DetailedExceptions)
                {
                    Log.Warning(ex, messageTemplate, args);
                }
                else
                {
                    Log.Warning(messageTemplate + " | ex: {ErrorMessage}", Append(args, ex.Message));
                }
            }

            public static void Error(Exception ex, string messageTemplate, params object[] args)
            {
                if (DetailedExceptions)
                {
                    Log.Error(ex, messageTemplate, args);
                }
                else
                {
                    Log.Error(messageTemplate + " | ex: {ErrorMessage}", Append(args, ex.Message));
                }
            }

            public static void Fatal(Exception ex, string messageTemplate, params object[] args)
            {
                if (DetailedExceptions)
                {
                    Log.Fatal(ex, messageTemplate, args);
                }
                else
                {
                    Log.Fatal(messageTemplate + " | ex: {ErrorMessage}", Append(args, ex.Message));
                }
            }
        }

        public static class TelemetryEmitter
        {
            public static string Machine = Environment.MachineName;

            public static ValueTask EmitAsync(Channel<string> ch, string category, string subtype, string level, object payload, CancellationToken ct)
            {
                string dk = ComputeKey($"{Machine}|{category}|{subtype}");
                var doc = JsonSerializer.Serialize(new
                {
                    ts = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                    machine = Machine,
                    category,
                    subtype,
                    level,
                    payload,
                    doc_key = dk
                });
                return ch.Writer.WriteAsync(doc + "\n", ct);
            }

            public static ValueTask EmitWithKeyAsync(Channel<string> ch, string category, string subtype, string level, string docKey, object payload, CancellationToken ct)
            {
                var doc = JsonSerializer.Serialize(new
                {
                    ts = DateTime.UtcNow.ToString("o"),
                    machine = Machine,
                    category,
                    subtype,
                    level,
                    payload,
                    doc_key = docKey
                });
                return ch.Writer.WriteAsync(doc + "\n", ct);
            }

            public static string ComputeKey(string s)
            {
                using var sha = SHA256.Create();
                return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(s)));
            }
        }

        public sealed class FirewallStatus
        {
            [JsonPropertyName("domain")]
            public bool? Domain { get; init; }

            [JsonPropertyName("privateProfile")]
            public bool? PrivateProfile { get; init; }

            [JsonPropertyName("publicProfile")]
            public bool? PublicProfile { get; init; }

            [JsonPropertyName("anyProfileEnabled")]
            public bool AnyProfileEnabled { get; init; }
        }

        public sealed class NdjsonSenderService : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly IHttpClientFactory _http;
            private readonly AgentConfig _cfg;

            public NdjsonSenderService(Channel<string> ch, IHttpClientFactory http, AgentConfig cfg)
            {
                _ch = ch;
                _http = http;
                _cfg = cfg;
            }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                var client = _http.CreateClient("siem");
                client.Timeout = TimeSpan.FromSeconds(15);
                Log.Information("NDJSON sender -> {Url}", _cfg.SiemUrl);

                try
                {
                    var hreq = new HttpRequestMessage(HttpMethod.Get, _cfg.SiemUrl.Replace("/ingest", "/health"));
                    if (!string.IsNullOrWhiteSpace(_cfg.ApiKey))
                    {
                        hreq.Headers.TryAddWithoutValidation("X-API-Key", _cfg.ApiKey);
                        hreq.Headers.TryAddWithoutValidation("Authorization", $"ApiKey {_cfg.ApiKey}");
                    }
                    using var hresp = await client.SendAsync(hreq, stoppingToken);
                    Log.Information("Health GET {Status}", (int)hresp.StatusCode);
                }
                catch (Exception ex)
                {
                    LogEx.Warning(ex, "Health GET failed");
                }

                var buf = new List<string>(_cfg.BatchSize);
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, _cfg.FlushSeconds)));
                Task<string>? readTask = null;
                Task<bool>? tickTask = null;

                while (!stoppingToken.IsCancellationRequested)
                {
                    readTask ??= _ch.Reader.ReadAsync(stoppingToken).AsTask();
                    tickTask ??= timer.WaitForNextTickAsync(stoppingToken).AsTask();

                    var completed = await Task.WhenAny(readTask, tickTask);
                    if (completed == readTask)
                    {
                        if (readTask!.IsCompletedSuccessfully)
                        {
                            buf.Add(readTask.Result);
                            if (buf.Count >= _cfg.BatchSize)
                            {
                                await FlushWithRetryAsync(client, buf, stoppingToken);
                            }
                        }
                        readTask = null;
                    }
                    else
                    {
                        if (tickTask!.IsCompletedSuccessfully && buf.Count > 0)
                            await FlushWithRetryAsync(client, buf, stoppingToken);
                        tickTask = null;
                    }
                }
            }

            private async Task FlushWithRetryAsync(HttpClient client, List<string> buf, CancellationToken ct)
            {
                if (buf.Count == 0) return;

                var payload = string.Concat(buf);

                // Serilog debug log with preview of the NDJSON batch
                Log.Debug(
                    "NDJSON batch ({Count} docs) preview: {PayloadPreview}",
                    buf.Count,
                    payload.Length > 4000 ? payload.Substring(0, 4000) + " ..." : payload
                );

                try
                {
                    var dbgDir = Path.Combine(AppContext.BaseDirectory, "logs");
                    Directory.CreateDirectory(dbgDir);
                    var logPath = Path.Combine(dbgDir, "telemetry-debug.ndjson");
                    File.AppendAllText(logPath, payload);
                }
                catch (Exception ex)
                {
                    LogEx.Warning(ex, "Failed to write telemetry-debug.ndjson");
                }

                int attempt = 0;
                while (!ct.IsCancellationRequested)
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, _cfg.SiemUrl)
                    {
                        Content = new StringContent(payload, Encoding.UTF8, "application/x-ndjson")
                    };
                    if (!string.IsNullOrWhiteSpace(_cfg.ApiKey))
                    {
                        req.Headers.TryAddWithoutValidation("X-API-Key", _cfg.ApiKey);
                        req.Headers.TryAddWithoutValidation("Authorization", $"ApiKey {_cfg.ApiKey}");
                    }

                    try
                    {
                        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                        var status = (int)resp.StatusCode;
                        Log.Information("POST {Status}", status);

                        if (status == 401 || status == 403)
                        {
                            Log.Warning("Auth/Forbidden ({Status}). Dropping batch (check API key).", status);
                            buf.Clear();
                            return;
                        }

                        if (status >= 200 && status < 300)
                        {
                            buf.Clear();
                            return;
                        }

                        if (status == 408 || status == 429 || status >= 500)
                        {
                            attempt++;
                            if (_cfg.RetryMaxAttempts > 0 && attempt > _cfg.RetryMaxAttempts)
                            {
                                LogEx.Error(new Exception($"HTTP {status}"), "Max retry attempts reached. Keeping unsent items in buffer (size={Size}).", buf.Count);
                                return;
                            }
                            var delay = ComputeBackoff(attempt, _cfg);
                            Log.Warning("Transient HTTP {Status}. Retrying in {Delay}s (attempt {Attempt})", status, delay.TotalSeconds, attempt);
                            await Task.Delay(delay, ct);
                            continue;
                        }

                        Log.Error("Non-success HTTP {Status}. Dropping batch to continue.", status);
                        buf.Clear();
                        return;
                    }
                    catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
                    {
                        attempt++;
                        if (_cfg.RetryMaxAttempts > 0 && attempt > _cfg.RetryMaxAttempts)
                        {
                            LogEx.Error(ex, "Max retry attempts reached. Keeping unsent items in buffer (size={Size}).", buf.Count);
                            return;
                        }
                        var delay = ComputeBackoff(attempt, _cfg);
                        LogEx.Warning(ex, "Network error. Retrying in {Delay}s (attempt {Attempt})", delay.TotalSeconds, attempt);
                        await Task.Delay(delay, ct);
                    }
                }
            }

            private static TimeSpan ComputeBackoff(int attempt, AgentConfig cfg)
            {
                double baseSec = Math.Max(1, cfg.RetryBaseSeconds);
                double cap = Math.Max(baseSec, cfg.RetryMaxSeconds);
                double exp = Math.Min(cap, baseSec * Math.Pow(2, attempt - 1));
                if (cfg.RetryJitter)
                {
                    var rnd = new Random();
                    var jitter = rnd.NextDouble() * Math.Min(0.5 * exp, 1.0 * cap * 0.1);
                    exp += jitter;
                }
                return TimeSpan.FromSeconds(exp);
            }
        }

        public sealed class HostSnapshotPoller : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly AgentConfig _cfg;

            public HostSnapshotPoller(Channel<string> ch, AgentConfig cfg)
            {
                _ch = ch;
                _cfg = cfg;
            }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                await EmitSnapshot(stoppingToken);
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _cfg.SnapshotMinutes)));
                while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
                    await EmitSnapshot(stoppingToken);
            }

            private async Task EmitSnapshot(CancellationToken ct)
            {
                try
                {
                    var fw = GetFirewall();
                    var av = GetAntivirus();
                    var events = GetEventErrors24h();
                    var updates = GetUpdateSummary();

                    var payload = new
                    {
                        performance = new
                        {
                            cpuPct = GetCpuPct(),
                            ram = GetRam()
                        },
                        storage = new
                        {
                            disk = GetDisk()
                        },
                        network = GetNetworkSummary(),
                        security = new
                        {
                            firewall = fw,
                            antivirus = av
                        },
                        events = events,
                        updates = updates,
                        // Screenshot is now loaded from the EXE folder / screenshot directory via ScreenshotHelper
                        screenshotB64 = ScreenshotHelper.CaptureScreenshotBase64()
                    };

                    await TelemetryEmitter.EmitAsync(_ch, "host", "snapshot", "info", payload, ct);
                    Log.Information("Snapshot queued");
                }
                catch (Exception ex)
                {
                    LogEx.Error(ex, "Snapshot failed");
                }
            }

            private static double GetCpuPct()
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor");
                    double total = 0; int n = 0;
                    foreach (ManagementObject mo in s.Get())
                    {
                        total += Convert.ToDouble(mo["LoadPercentage"] ?? 0);
                        n++;
                    }
                    return n > 0 ? total / n : 0;
                }
                catch
                {
                    return 0;
                }
            }

            private static object GetRam()
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT FreePhysicalMemory, TotalVisibleMemorySize FROM Win32_OperatingSystem");
                    foreach (ManagementObject mo in s.Get())
                    {
                        double totalMB = Convert.ToDouble(mo["TotalVisibleMemorySize"] ?? 0) / 1024.0;
                        double freeMB = Convert.ToDouble(mo["FreePhysicalMemory"] ?? 0) / 1024.0;
                        return new
                        {
                            totalMB = Math.Round(totalMB, 1),
                            usedMB = Math.Round(Math.Max(0, totalMB - freeMB), 1)
                        };
                    }
                }
                catch
                {
                }
                return new { totalMB = 0.0, usedMB = 0.0 };
            }

            private static object GetDisk()
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT Name, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType=3");
                    double maxUsedPct = 0;
                    var vols = new List<object>();
                    foreach (ManagementObject d in s.Get())
                    {
                        double size = Convert.ToDouble(d["Size"] ?? 0);
                        double free = Convert.ToDouble(d["FreeSpace"] ?? 0);
                        double usedPct = size > 0 ? (1.0 - (free / size)) * 100.0 : 0;
                        if (usedPct > maxUsedPct) maxUsedPct = usedPct;
                        vols.Add(new { name = d["Name"]?.ToString(), usedPct = Math.Round(usedPct, 1) });
                    }
                    return new { maxUsedPct = Math.Round(maxUsedPct, 1), volumes = vols };
                }
                catch
                {
                    return new { maxUsedPct = 0.0, volumes = new object[] { } };
                }
            }

            private static object GetNetworkSummary()
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT Description, IPAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=True");
                    string? primaryIP = null; int count = 0;
                    foreach (ManagementObject nic in s.Get())
                    {
                        count++;
                        var ips = nic["IPAddress"] as string[];
                        if (primaryIP == null && ips != null && ips.Length > 0) primaryIP = ips[0];
                    }
                    return new { adapterCount = count, primaryIP = primaryIP };
                }
                catch
                {
                    return new { adapterCount = 0, primaryIP = (string?)null };
                }
            }

            private static FirewallStatus GetFirewall()
            {
                bool? domain = null;
                bool? priv = null;
                bool? pub = null;

                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "netsh",
                        Arguments = "advfirewall show allprofiles",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    using var p = Process.Start(psi);
                    if (p != null)
                    {
                        string output = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(3000);

                        domain = ParseProfileState(output, "Domain Profile Settings");
                        priv = ParseProfileState(output, "Private Profile Settings");
                        pub = ParseProfileState(output, "Public Profile Settings");
                    }
                }
                catch
                {
                }

                if (domain is null && priv is null && pub is null)
                {
                    try
                    {
                        Type? t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                        if (t != null)
                        {
                            dynamic fw = Activator.CreateInstance(t)!;
                            try { domain = (bool)fw.FirewallEnabled(0); } catch { }
                            try { priv = (bool)fw.FirewallEnabled(1); } catch { }
                            try { pub = (bool)fw.FirewallEnabled(2); } catch { }
                        }
                    }
                    catch
                    {
                    }
                }

                bool anyEnabled = (domain ?? false) || (priv ?? false) || (pub ?? false);

                return new FirewallStatus
                {
                    Domain = domain,
                    PrivateProfile = priv,
                    PublicProfile = pub,
                    AnyProfileEnabled = anyEnabled
                };
            }

            private static bool? ParseProfileState(string output, string profileHeader)
            {
                if (string.IsNullOrEmpty(output)) return null;

                int idx = output.IndexOf(profileHeader, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return null;

                var slice = output.Substring(idx);
                var lines = slice.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                foreach (var line in lines)
                {
                    if (line.IndexOf("State", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (line.IndexOf("ON", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                        if (line.IndexOf("OFF", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                    }
                }
                return null;
            }

            private static object GetAntivirus()
            {
                try
                {
                    var scope = new ManagementScope(@"\\.\root\SecurityCenter2");
                    scope.Connect();
                    var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT displayName,productState FROM AntiVirusProduct"));
                    var products = new List<object>();
                    bool anyProduct = false;
                    bool allUpToDate = true;

                    foreach (ManagementObject av in searcher.Get())
                    {
                        string name = av["displayName"]?.ToString() ?? "Unknown";
                        anyProduct = true;

                        uint state = 0;
                        try { state = (uint)(int)(av["productState"] ?? 0); } catch { }

                        bool enabled = true;
                        bool upToDate = (state & 0x00F0) == 0x0000;

                        if (!upToDate)
                            allUpToDate = false;

                        products.Add(new
                        {
                            name,
                            enabled,
                            upToDate
                        });
                    }

                    bool? globalUpToDate = null;
                    if (anyProduct)
                        globalUpToDate = allUpToDate;

                    return new
                    {
                        enabled = anyProduct,
                        upToDate = globalUpToDate,
                        products = products.ToArray(),
                        error = (string?)null
                    };
                }
                catch (Exception ex)
                {
                    return new
                    {
                        enabled = false,
                        upToDate = (bool?)null,
                        products = Array.Empty<object>(),
                        error = ex.Message
                    };
                }
            }

            private static object GetEventErrors24h()
            {
                try
                {
                    int count = 0;
                    var since = DateTime.Now.AddHours(-24);
                    var errors = new List<object>();

                    foreach (var logName in new[] { "Application", "System", "Security" })
                    {
                        using var log = new EventLog(logName);
                        foreach (EventLogEntry e in log.Entries)
                        {
                            if (e.EntryType == EventLogEntryType.Error && e.TimeGenerated >= since)
                            {
                                count++;
                                if (errors.Count < 50)
                                {
                                    errors.Add(new
                                    {
                                        log = logName,
                                        index = e.Index,
                                        source = e.Source,
                                        message = e.Message,
                                        time = e.TimeGenerated.ToString("o")
                                    });
                                }
                            }
                        }
                    }

                    return new
                    {
                        errors24h = count,
                        errors = errors.ToArray(),
                        error = (string?)null
                    };
                }
                catch (Exception ex)
                {
                    return new
                    {
                        errors24h = 0,
                        errors = Array.Empty<object>(),
                        error = ex.Message
                    };
                }
            }

            private static object GetUpdateSummary()
            {
                try
                {
                    var t = Type.GetTypeFromProgID("Microsoft.Update.Session");
                    if (t == null) return new { pending = 0, lastCheck = (DateTime?)null };
                    dynamic session = Activator.CreateInstance(t)!;
                    dynamic searcher = session.CreateUpdateSearcher();
                    dynamic result = searcher.Search("IsInstalled=0 and Type='Software'");
                    int pending = result.Updates.Count;
                    return new { pending = pending, lastCheck = (DateTime?)null };
                }
                catch (Exception ex)
                {
                    return new { pending = 0, lastCheck = (DateTime?)null, error = ex.Message };
                }
            }
        }

        public sealed class ServiceStatusPoller : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly AgentConfig _cfg;

            public ServiceStatusPoller(Channel<string> ch, AgentConfig cfg) { _ch = ch; _cfg = cfg; }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _cfg.ServicesMinutes)));
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Emit(stoppingToken);
                    await timer.WaitForNextTickAsync(stoppingToken);
                }
            }

            private async Task Emit(CancellationToken ct)
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT Name, DisplayName, State, StartMode FROM Win32_Service");
                    foreach (ManagementObject svc in s.Get())
                    {
                        string name = svc["Name"]?.ToString() ?? "";
                        var payload = new
                        {
                            name = name,
                            displayName = svc["DisplayName"]?.ToString(),
                            state = svc["State"]?.ToString(),
                            startMode = svc["StartMode"]?.ToString()
                        };
                        string key = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|service|{name}");
                        await TelemetryEmitter.EmitWithKeyAsync(_ch, "service", "status", "info", key, payload, ct);
                    }
                    Log.Information("Services snapshot posted");
                }
                catch (Exception ex) { LogEx.Error(ex, "Services poll failed"); }
            }
        }

        public sealed class DeviceInventoryPoller : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly AgentConfig _cfg;

            public DeviceInventoryPoller(Channel<string> ch, AgentConfig cfg) { _ch = ch; _cfg = cfg; }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(5, _cfg.DevicesMinutes)));
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Emit(stoppingToken);
                    await timer.WaitForNextTickAsync(stoppingToken);
                }
            }

            private async Task Emit(CancellationToken ct)
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT PNPDeviceID, Name, Manufacturer, PNPClass, Status FROM Win32_PnPEntity");
                    foreach (ManagementObject d in s.Get())
                    {
                        string id = d["PNPDeviceID"]?.ToString() ?? "";
                        var payload = new
                        {
                            pnpId = id,
                            name = d["Name"]?.ToString(),
                            manufacturer = d["Manufacturer"]?.ToString(),
                            cls = d["PNPClass"]?.ToString(),
                            status = d["Status"]?.ToString()
                        };
                        string key = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|device|{id}");
                        await TelemetryEmitter.EmitWithKeyAsync(_ch, "device", "pnp", "info", key, payload, ct);
                    }
                    Log.Information("Devices snapshot posted");
                }
                catch (Exception ex) { LogEx.Error(ex, "Devices poll failed"); }
            }
        }

        public sealed class WindowsUpdatePoller : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly AgentConfig _cfg;

            public WindowsUpdatePoller(Channel<string> ch, AgentConfig cfg) { _ch = ch; _cfg = cfg; }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(10, _cfg.UpdatesMinutes)));
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Emit(stoppingToken);
                    await timer.WaitForNextTickAsync(stoppingToken);
                }
            }

            private async Task Emit(CancellationToken ct)
            {
                try
                {
                    var t = Type.GetTypeFromProgID("Microsoft.Update.Session");
                    if (t == null) return;
                    dynamic session = Activator.CreateInstance(t)!;
                    dynamic searcher = session.CreateUpdateSearcher();
                    dynamic result = searcher.Search("IsInstalled=0 and Type='Software'");
                    int count = result.Updates.Count;
                    string keySummary = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|update|summary");
                    await TelemetryEmitter.EmitWithKeyAsync(_ch, "update", "summary", "info", keySummary, new { pending = count }, ct);

                    for (int i = 0; i < count; i++)
                    {
                        dynamic u = result.Updates.Item(i);
                        string title = (string)u.Title;
                        string key = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|update|{title}");
                        await TelemetryEmitter.EmitWithKeyAsync(_ch, "update", "pending", "info", key, new { title = title }, ct);
                    }
                    Log.Information("Updates snapshot posted: {Count}", count);
                }
                catch (Exception ex) { LogEx.Error(ex, "Updates poll failed"); }
            }
        }

        public sealed class NetworkStatusPoller : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly AgentConfig _cfg;

            public NetworkStatusPoller(Channel<string> ch, AgentConfig cfg) { _ch = ch; _cfg = cfg; }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _cfg.NetworkMinutes)));
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Emit(stoppingToken);
                    await timer.WaitForNextTickAsync(stoppingToken);
                }
            }

            private async Task Emit(CancellationToken ct)
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT SettingID, Description, MACAddress, IPAddress, DefaultIPGateway FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=True");
                    foreach (ManagementObject nic in s.Get())
                    {
                        string id = nic["SettingID"]?.ToString() ?? "";
                        var payload = new
                        {
                            id = id,
                            name = nic["Description"]?.ToString(),
                            mac = nic["MACAddress"]?.ToString(),
                            ip = (nic["IPAddress"] as string[] ?? Array.Empty<string>()),
                            gateway = (nic["DefaultIPGateway"] as string[] ?? Array.Empty<string>())
                        };
                        string key = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|network|{id}");
                        await TelemetryEmitter.EmitWithKeyAsync(_ch, "network", "adapter", "info", key, payload, ct);
                    }
                    Log.Information("Network snapshot posted");
                }
                catch (Exception ex) { LogEx.Error(ex, "Network poll failed"); }
            }
        }

        public sealed class SecurityStatusPoller : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly AgentConfig _cfg;

            public SecurityStatusPoller(Channel<string> ch, AgentConfig cfg) { _ch = ch; _cfg = cfg; }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(5, _cfg.SecurityMinutes)));
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Emit(stoppingToken);
                    await timer.WaitForNextTickAsync(stoppingToken);
                }
            }

            private async Task Emit(CancellationToken ct)
            {
                try
                {
                    var avNames = new List<string>();
                    bool anyProduct = false;
                    bool allUpToDate = true;
                    string? avError = null;

                    try
                    {
                        var scope = new ManagementScope(@"\\.\root\SecurityCenter2");
                        scope.Connect();
                        var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT displayName,productState FROM AntiVirusProduct"));
                        foreach (ManagementObject av in searcher.Get())
                        {
                            string name = av["displayName"]?.ToString() ?? "Unknown";
                            avNames.Add(name);
                            anyProduct = true;

                            uint state = 0;
                            try { state = (uint)(int)(av["productState"] ?? 0); } catch { }

                            bool upToDate = (state & 0x00F0) == 0x0000;
                            if (!upToDate) allUpToDate = false;
                        }
                    }
                    catch (Exception exInner)
                    {
                        avError = exInner.Message;
                    }

                    bool? globalUpToDate = null;
                    if (anyProduct)
                        globalUpToDate = allUpToDate;

                    string keyAV = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|security|antivirus");
                    await TelemetryEmitter.EmitWithKeyAsync(
                        _ch,
                        "security",
                        "antivirus",
                        avError == null ? "info" : "warning",
                        keyAV,
                        new { enabled = anyProduct, upToDate = globalUpToDate, products = avNames.ToArray(), error = avError },
                        ct);

                    bool? domain = null, priv = null, pub = null;
                    try
                    {
                        Type? t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                        if (t != null)
                        {
                            dynamic fw = Activator.CreateInstance(t)!;
                            try { domain = (bool)fw.FirewallEnabled(0); } catch { }
                            try { priv = (bool)fw.FirewallEnabled(1); } catch { }
                            try { pub = (bool)fw.FirewallEnabled(2); } catch { }
                        }
                    }
                    catch
                    {
                    }

                    bool anyEnabledFw = (domain ?? false) || (priv ?? false) || (pub ?? false);

                    string keyFW = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|security|firewall");
                    await TelemetryEmitter.EmitWithKeyAsync(
                        _ch,
                        "security",
                        "firewall",
                        "info",
                        keyFW,
                        new
                        {
                            domain,
                            privateProfile = priv,
                            publicProfile = pub,
                            anyProfileEnabled = anyEnabledFw
                        },
                        ct);

                    Log.Information("Security snapshot posted");
                }
                catch (Exception ex) { LogEx.Error(ex, "Security poll failed"); }
            }
        }

        public sealed class EventLogPoller : BackgroundService
        {
            private readonly Channel<string> _ch;
            private readonly AgentConfig _cfg;

            public EventLogPoller(Channel<string> ch, AgentConfig cfg) { _ch = ch; _cfg = cfg; }

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(5, _cfg.EventsMinutes)));
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Emit(stoppingToken);
                    await timer.WaitForNextTickAsync(stoppingToken);
                }
            }

            private async Task Emit(CancellationToken ct)
            {
                try
                {
                    var since = DateTime.Now.AddMinutes(-_cfg.EventsMinutes);
                    foreach (var logName in new[] { "Application", "System", "Security" })
                    {
                        using var log = new EventLog(logName);
                        foreach (EventLogEntry e in log.Entries.Cast<EventLogEntry>().Where(x =>
                                     x.TimeGenerated >= since &&
                                     (x.EntryType == EventLogEntryType.Error || x.EntryType == EventLogEntryType.Warning)))
                        {
                            string key = TelemetryEmitter.ComputeKey($"{TelemetryEmitter.Machine}|event|{logName}|{e.Index}");
                            var payload = new
                            {
                                log = logName,
                                index = e.Index,
                                type = e.EntryType.ToString(),
                                source = e.Source,
                                message = e.Message,
                                time = e.TimeGenerated.ToString("o")
                            };
                            await TelemetryEmitter.EmitWithKeyAsync(
                                _ch,
                                "event",
                                "record",
                                e.EntryType == EventLogEntryType.Error ? "error" : "warning",
                                key,
                                payload,
                                ct);
                        }
                    }
                    Log.Information("EventLog snapshot posted");
                }
                catch (Exception ex) { LogEx.Error(ex, "EventLog poll failed"); }
            }
        }
    }
}
