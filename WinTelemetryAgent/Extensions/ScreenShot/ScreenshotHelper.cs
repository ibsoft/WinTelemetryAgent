using Serilog;
using System;
using System.IO;
using WinTelemetryAgent;
using static WinTelemetryAgent.Program;

namespace WinTelemetryAgent.Extensions.ScreenShot
{
    public static class ScreenshotHelper
    {
        // Subfolder under the agent EXE folder where the screenshot writer saves images
        private const string ScreenshotFolderName = "screenshot";
        private const string SharedFileName = "last-screenshot.jpg";
        private const string DefaultImageFileName = "default.png";

        // Optional "freshness" check for the screenshot
        private static readonly TimeSpan MaxScreenshotAge = TimeSpan.FromMinutes(10);

        /// <summary>
        /// Διαβάζει το τελευταίο screenshot από τον φάκελο όπου βρίσκεται το exe (subfolder "screenshot")
        /// και το επιστρέφει ως Base64. Αν δεν υπάρχει / είναι παλιό / αποτυγχάνει η ανάγνωση,
        /// γίνεται fallback σε default.png. Αν ούτε αυτό υπάρχει, επιστρέφει null.
        /// </summary>
        public static string? CaptureScreenshotBase64()
        {
            try
            {
                var baseDir = GetExeBaseDirectory();
                var screenshotDir = Path.Combine(baseDir, ScreenshotFolderName);
                var screenshotPath = Path.Combine(screenshotDir, SharedFileName);

                // 1) Try the real screenshot
                if (File.Exists(screenshotPath))
                {
                    var info = new FileInfo(screenshotPath);

                    if (info.LastWriteTimeUtc < DateTime.UtcNow - MaxScreenshotAge)
                    {
                        Log.Warning("ScreenshotHelper: screenshot file at {Path} is too old ({LastWrite}).",
                            screenshotPath, info.LastWriteTimeUtc);
                    }
                    else
                    {
                        var bytes = SafeReadAllBytes(screenshotPath);
                        if (bytes != null && bytes.Length > 0)
                        {
                            return Convert.ToBase64String(bytes);
                        }

                        Log.Warning("ScreenshotHelper: screenshot file at {Path} is empty or unreadable.",
                            screenshotPath);
                    }
                }
                else
                {
                    Log.Warning("ScreenshotHelper: screenshot file not found at {Path}. Falling back to default.",
                        screenshotPath);
                }

                // 2) Fallback to default.png
                var defaultCandidate1 = Path.Combine(screenshotDir, DefaultImageFileName); // <exe>\screenshot\default.png
                var defaultCandidate2 = Path.Combine(baseDir, DefaultImageFileName);      // <exe>\default.png

                string? defaultPath = null;
                if (File.Exists(defaultCandidate1))
                    defaultPath = defaultCandidate1;
                else if (File.Exists(defaultCandidate2))
                    defaultPath = defaultCandidate2;

                if (defaultPath == null)
                {
                    Log.Warning("ScreenshotHelper: default image not found (searched {P1} and {P2}).",
                        defaultCandidate1, defaultCandidate2);
                    return null;
                }

                var defaultBytes = SafeReadAllBytes(defaultPath);
                if (defaultBytes == null || defaultBytes.Length == 0)
                {
                    Log.Warning("ScreenshotHelper: default image at {Path} is empty or unreadable.", defaultPath);
                    return null;
                }

                Log.Information("ScreenshotHelper: using default image at {Path}.", defaultPath);
                return Convert.ToBase64String(defaultBytes);
            }
            catch (Exception ex)
            {
                LogEx.Error(ex, "ScreenshotHelper: failed to read screenshot/default image from disk");
                return null;
            }
        }

        /// <summary>
        /// Επιστρέφει τον φάκελο όπου βρίσκεται το τρέχον exe.
        /// </summary>
        private static string GetExeBaseDirectory()
        {
            try
            {
                var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    var dir = Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrEmpty(dir))
                        return dir;
                }
            }
            catch
            {
                // ignore and fallback
            }

            return AppContext.BaseDirectory;
        }

        private static byte[]? SafeReadAllBytes(string path)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (Exception ex)
            {
                LogEx.Warning(ex, "ScreenshotHelper: failed to read file {Path}", path);
                return null;
            }
        }
    }
}
