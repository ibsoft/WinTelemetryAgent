// Startup hook to activate the LogUploader extension and log via Serilog.
#nullable enable
using System;
using System.IO;
using System.Runtime.CompilerServices;
using Serilog;

namespace WinTelemetryAgent.Extensions.LogUploader;

internal static class StartupHook
{
    [ModuleInitializer]
    internal static void Init()
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            var cfgPath = Path.Combine(baseDir, "FleetLogUploader.settings.json");

            var enabled = string.Equals(
                Environment.GetEnvironmentVariable("LOG_UPLOADER_ENABLED"),
                "true",
                StringComparison.OrdinalIgnoreCase);

            var cfgExists = File.Exists(cfgPath);

            Log.Information(
                "[LogUploader] StartupHook.Init called. EnabledEnv={EnabledEnv}, CfgExists={CfgExists}, BaseDir={BaseDir}, CfgPath={CfgPath}",
                enabled, cfgExists, baseDir, cfgPath);

            if (!enabled && !cfgExists)
            {
                Log.Information("[LogUploader] Disabled: no LOG_UPLOADER_ENABLED=true and no FleetLogUploader.settings.json");
                return;
            }

            _ = Runner.RunAsync(cfgPath);
        }
        catch (Exception ex)
        {
            try
            {
                Log.Error(ex, "[LogUploader] StartupHook.Init failed");
            }
            catch
            {
            }
        }
    }
}
