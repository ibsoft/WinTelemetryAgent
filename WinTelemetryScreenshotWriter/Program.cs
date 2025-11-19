using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace WinTelemetryScreenshotWriter
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                // Find the directory where THIS exe lives
                var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                string baseDir;
                if (!string.IsNullOrEmpty(exePath))
                {
                    baseDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
                }
                else
                {
                    baseDir = AppContext.BaseDirectory;
                }

                // Shared folder must be under the exe dir: <exe>\screenshot
                var sharedDir = Path.Combine(baseDir, "screenshot");
                var fileName = "last-screenshot.jpg";
                var outputPath = Path.Combine(sharedDir, fileName);

                if (!Directory.Exists(sharedDir))
                    Directory.CreateDirectory(sharedDir);

                // Optional simple log so you can see what the task is doing
                var logPath = Path.Combine(baseDir, "WinTelemetryScreenshotWriter.log");
                File.AppendAllText(logPath,
                    $"[{DateTime.Now:O}] BaseDir={baseDir}, ScreenshotDir={sharedDir}, Output={outputPath}{Environment.NewLine}");

                var screen = Screen.PrimaryScreen;
                if (screen == null)
                {
                    File.AppendAllText(logPath, $"[{DateTime.Now:O}] Primary screen is null (no interactive desktop).{Environment.NewLine}");
                    return 1;
                }

                var bounds = screen.Bounds;
                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    File.AppendAllText(logPath,
                        $"[{DateTime.Now:O}] Invalid screen bounds {bounds.Width}x{bounds.Height}.{Environment.NewLine}");
                    return 1;
                }

                using (var bmp = new Bitmap(bounds.Width, bounds.Height))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size);

                    var encoder = GetEncoder(ImageFormat.Jpeg);
                    var encParams = new EncoderParameters(1);
                    encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
                    bmp.Save(outputPath, encoder, encParams);
                }

                File.AppendAllText(logPath, $"[{DateTime.Now:O}] Screenshot saved to {outputPath}.{Environment.NewLine}");
                return 0;
            }
            catch (Exception ex)
            {
                try
                {
                    var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                    var baseDir = !string.IsNullOrEmpty(exePath)
                        ? (Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory)
                        : AppContext.BaseDirectory;
                    var logPath = Path.Combine(baseDir, "WinTelemetryScreenshotWriter.log");
                    File.AppendAllText(logPath,
                        $"[{DateTime.Now:O}] Screenshot capture failed: {ex}{Environment.NewLine}");
                }
                catch
                {
                    // last resort: stderr
                    Console.Error.WriteLine("Screenshot capture failed: " + ex);
                }

                return 1;
            }
        }

        private static ImageCodecInfo GetEncoder(ImageFormat format)
        {
            var codecs = ImageCodecInfo.GetImageDecoders();
            foreach (var c in codecs)
            {
                if (c.FormatID == format.Guid)
                    return c;
            }
            return codecs[0];
        }
    }
}
