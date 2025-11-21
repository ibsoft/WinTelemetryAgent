using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using System.ServiceProcess;

namespace FleetRadarConfigurator
{
    public class MainForm : Form
    {
        private const string ServiceNameFleetRadar = "WinTelemetryAgent";

        private static readonly string BaseDir = AppContext.BaseDirectory;
        private static readonly string AgentConfigPath = Path.Combine(BaseDir, "FleetAgent.settings.json");
        private static readonly string TerminalConfigPath = Path.Combine(BaseDir, "FleetTerminal.settings.json");
        private static readonly string LogUploaderConfigPath = Path.Combine(BaseDir, "FleetLogUploader.settings.json");

        private TabControl tabControl = null!;
        private TabPage tabAgent = null!;
        private TabPage tabTerminal = null!;
        private TabPage tabLogUploader = null!;
        private TabPage tabService = null!;

        private TextBox txtAgentJson = null!;
        private Button btnLoadAgent = null!;
        private Button btnSaveAgent = null!;
        private Label lblAgentPath = null!;

        private TextBox txtTerminalJson = null!;
        private Button btnLoadTerminal = null!;
        private Button btnSaveTerminal = null!;
        private Label lblTerminalPath = null!;

        private TextBox txtLogUploaderJson = null!;
        private Button btnLoadLogUploader = null!;
        private Button btnSaveLogUploader = null!;
        private Label lblLogUploaderPath = null!;

        private Label lblServiceStatus = null!;
        private Button btnServiceStart = null!;
        private Button btnServiceStop = null!;
        private Button btnServiceRefresh = null!;
        private System.Windows.Forms.Timer statusTimer = null!;

        public MainForm()
        {
            Text = "FleetRadar Configurator";
            StartPosition = FormStartPosition.CenterScreen;
            Width = 1000;
            Height = 700;
            MinimumSize = new Size(900, 600);
            BackColor = Color.WhiteSmoke;

            InitializeComponents();

            LoadAgentConfig();
            LoadTerminalConfig();
            LoadLogUploaderConfig();
            RefreshServiceStatusSafe();
        }

        private void InitializeComponents()
        {
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 80,
                BackColor = Color.FromArgb(0, 120, 215)
            };

            var lblTitle = new Label
            {
                Text = "FleetRadar Configuration",
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 16, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(20, 12)
            };

            var lblSubtitle = new Label
            {
                Text = "Edit JSON from the current directory (FleetAgent.settings.json / FleetTerminal.settings.json / FleetLogUploader.settings.json)",
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(22, 44)
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSubtitle);

            tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 10, FontStyle.Regular)
            };

            tabAgent = new TabPage("Agent JSON");
            tabTerminal = new TabPage("Terminal JSON");
            tabLogUploader = new TabPage("Log Uploader JSON");
            tabService = new TabPage("Service control");

            InitializeAgentTab();
            InitializeTerminalTab();
            InitializeLogUploaderTab();
            InitializeServiceTab();

            tabControl.TabPages.Add(tabAgent);
            tabControl.TabPages.Add(tabTerminal);
            tabControl.TabPages.Add(tabLogUploader);
            tabControl.TabPages.Add(tabService);

            Controls.Add(tabControl);
            Controls.Add(header);
        }

        private void InitializeAgentTab()
        {
            tabAgent.BackColor = Color.White;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

            var topPanel = new Panel { Dock = DockStyle.Fill };

            var lbl = new Label
            {
                Text = "FleetAgent.settings.json",
                ForeColor = Color.Black,
                AutoSize = true,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                Location = new Point(10, 8)
            };

            var lblHint = new Label
            {
                Text = "Loaded from current directory. File name must be exactly: FleetAgent.settings.json",
                ForeColor = Color.DimGray,
                AutoSize = true,
                Font = new Font("Segoe UI", 9, FontStyle.Regular),
                Location = new Point(12, 36)
            };

            btnLoadAgent = new Button
            {
                Text = "Reload from disk",
                Width = 150,
                Height = 32,
                Location = new Point(600, 14)
            };
            btnLoadAgent.Click += (s, e) => LoadAgentConfig();

            btnSaveAgent = new Button
            {
                Text = "Save to disk",
                Width = 150,
                Height = 32,
                Location = new Point(760, 14)
            };
            btnSaveAgent.Click += (s, e) => SaveAgentConfig();

            StylePrimaryButton(btnLoadAgent);
            StylePrimaryButton(btnSaveAgent);

            topPanel.Controls.Add(lbl);
            topPanel.Controls.Add(lblHint);
            topPanel.Controls.Add(btnLoadAgent);
            topPanel.Controls.Add(btnSaveAgent);

            txtAgentJson = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 10),
                BackColor = Color.White,
                ForeColor = Color.Black,
                BorderStyle = BorderStyle.FixedSingle,
                AcceptsTab = true,
                WordWrap = false
            };

            lblAgentPath = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8, FontStyle.Italic),
                ForeColor = Color.DimGray
            };

            layout.Controls.Add(topPanel, 0, 0);
            layout.Controls.Add(txtAgentJson, 0, 1);
            layout.Controls.Add(lblAgentPath, 0, 2);

            tabAgent.Controls.Add(layout);
        }

        private void InitializeTerminalTab()
        {
            tabTerminal.BackColor = Color.White;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

            var topPanel = new Panel { Dock = DockStyle.Fill };

            var lbl = new Label
            {
                Text = "FleetTerminal.settings.json",
                ForeColor = Color.Black,
                AutoSize = true,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                Location = new Point(10, 8)
            };

            var lblHint = new Label
            {
                Text = "Loaded from current directory. File name must be exactly: FleetTerminal.settings.json",
                ForeColor = Color.DimGray,
                AutoSize = true,
                Font = new Font("Segoe UI", 9, FontStyle.Regular),
                Location = new Point(12, 36)
            };

            btnLoadTerminal = new Button
            {
                Text = "Reload from disk",
                Width = 150,
                Height = 32,
                Location = new Point(600, 14)
            };
            btnLoadTerminal.Click += (s, e) => LoadTerminalConfig();

            btnSaveTerminal = new Button
            {
                Text = "Save to disk",
                Width = 150,
                Height = 32,
                Location = new Point(760, 14)
            };
            btnSaveTerminal.Click += (s, e) => SaveTerminalConfig();

            StylePrimaryButton(btnLoadTerminal);
            StylePrimaryButton(btnSaveTerminal);

            topPanel.Controls.Add(lbl);
            topPanel.Controls.Add(lblHint);
            topPanel.Controls.Add(btnLoadTerminal);
            topPanel.Controls.Add(btnSaveTerminal);

            txtTerminalJson = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 10),
                BackColor = Color.White,
                ForeColor = Color.Black,
                BorderStyle = BorderStyle.FixedSingle,
                AcceptsTab = true,
                WordWrap = false
            };

            lblTerminalPath = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8, FontStyle.Italic),
                ForeColor = Color.DimGray
            };

            layout.Controls.Add(topPanel, 0, 0);
            layout.Controls.Add(txtTerminalJson, 0, 1);
            layout.Controls.Add(lblTerminalPath, 0, 2);

            tabTerminal.Controls.Add(layout);
        }

        private void InitializeLogUploaderTab()
        {
            tabLogUploader.BackColor = Color.White;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

            var topPanel = new Panel { Dock = DockStyle.Fill };

            var lbl = new Label
            {
                Text = "FleetLogUploader.settings.json",
                ForeColor = Color.Black,
                AutoSize = true,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                Location = new Point(10, 8)
            };

            var lblHint = new Label
            {
                Text = "Loaded from current directory. File name must be exactly: FleetLogUploader.settings.json",
                ForeColor = Color.DimGray,
                AutoSize = true,
                Font = new Font("Segoe UI", 9, FontStyle.Regular),
                Location = new Point(12, 36)
            };

            btnLoadLogUploader = new Button
            {
                Text = "Reload from disk",
                Width = 150,
                Height = 32,
                Location = new Point(600, 14)
            };
            btnLoadLogUploader.Click += (s, e) => LoadLogUploaderConfig();

            btnSaveLogUploader = new Button
            {
                Text = "Save to disk",
                Width = 150,
                Height = 32,
                Location = new Point(760, 14)
            };
            btnSaveLogUploader.Click += (s, e) => SaveLogUploaderConfig();

            StylePrimaryButton(btnLoadLogUploader);
            StylePrimaryButton(btnSaveLogUploader);

            topPanel.Controls.Add(lbl);
            topPanel.Controls.Add(lblHint);
            topPanel.Controls.Add(btnLoadLogUploader);
            topPanel.Controls.Add(btnSaveLogUploader);

            txtLogUploaderJson = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 10),
                BackColor = Color.White,
                ForeColor = Color.Black,
                BorderStyle = BorderStyle.FixedSingle,
                AcceptsTab = true,
                WordWrap = false
            };

            lblLogUploaderPath = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8, FontStyle.Italic),
                ForeColor = Color.DimGray
            };

            layout.Controls.Add(topPanel, 0, 0);
            layout.Controls.Add(txtLogUploaderJson, 0, 1);
            layout.Controls.Add(lblLogUploaderPath, 0, 2);

            tabLogUploader.Controls.Add(layout);
        }

        private void InitializeServiceTab()
        {
            tabService.BackColor = Color.White;

            var lblTitle = new Label
            {
                Text = "FleetRadar Windows Service",
                ForeColor = Color.Black,
                AutoSize = true,
                Font = new Font("Segoe UI", 14, FontStyle.Bold),
                Location = new Point(20, 20)
            };

            lblServiceStatus = new Label
            {
                Text = "Status: Unknown",
                ForeColor = Color.Black,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 11, FontStyle.Bold),
                Location = new Point(20, 60),
                Width = 450,
                Height = 30
            };

            btnServiceRefresh = new Button
            {
                Text = "Refresh status",
                Width = 140,
                Height = 36,
                Location = new Point(20, 110)
            };
            btnServiceRefresh.Click += (s, e) => RefreshServiceStatusSafe();

            btnServiceStart = new Button
            {
                Text = "Start service",
                Width = 140,
                Height = 36,
                Location = new Point(170, 110)
            };
            btnServiceStart.Click += (s, e) => StartServiceSafe();

            btnServiceStop = new Button
            {
                Text = "Stop service",
                Width = 140,
                Height = 36,
                Location = new Point(320, 110)
            };
            btnServiceStop.Click += (s, e) => StopServiceSafe();

            StylePrimaryButton(btnServiceRefresh);
            StyleSecondaryButton(btnServiceStart);
            StyleDangerButton(btnServiceStop);

            var infoLabel = new Label
            {
                Text = "Tip: Run this tool as Administrator to control the service.",
                ForeColor = Color.DimGray,
                AutoSize = true,
                Font = new Font("Segoe UI", 9, FontStyle.Italic),
                Location = new Point(20, 160)
            };

            tabService.Controls.Add(lblTitle);
            tabService.Controls.Add(lblServiceStatus);
            tabService.Controls.Add(btnServiceRefresh);
            tabService.Controls.Add(btnServiceStart);
            tabService.Controls.Add(btnServiceStop);
            tabService.Controls.Add(infoLabel);

            statusTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            statusTimer.Tick += (s, e) => RefreshServiceStatusSafe();
            statusTimer.Start();
        }

        private void StylePrimaryButton(Button btn)
        {
            btn.BackColor = Color.FromArgb(0, 120, 215);
            btn.ForeColor = Color.White;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = Color.FromArgb(0, 99, 177);
            btn.FlatAppearance.BorderSize = 1;
        }

        private void StyleSecondaryButton(Button btn)
        {
            btn.BackColor = Color.FromArgb(32, 160, 72);
            btn.ForeColor = Color.White;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = Color.FromArgb(24, 130, 60);
            btn.FlatAppearance.BorderSize = 1;
        }

        private void StyleDangerButton(Button btn)
        {
            btn.BackColor = Color.FromArgb(192, 48, 48);
            btn.ForeColor = Color.White;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = Color.FromArgb(160, 32, 32);
            btn.FlatAppearance.BorderSize = 1;
        }

        private static string TryFormatJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return json;

            try
            {
                using var doc = JsonDocument.Parse(json);
                var options = new JsonWriterOptions
                {
                    Indented = true
                };

                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream, options))
                {
                    doc.WriteTo(writer);
                }

                return Encoding.UTF8.GetString(stream.ToArray());
            }
            catch
            {
                return json;
            }
        }

        private static bool IsValidJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                using var doc = JsonDocument.Parse(json);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void LoadAgentConfig()
        {
            try
            {
                if (!File.Exists(AgentConfigPath))
                {
                    txtAgentJson.Text = string.Empty;
                    lblAgentPath.Text = $"File not found: {AgentConfigPath}";
                    return;
                }

                var json = File.ReadAllText(AgentConfigPath);
                txtAgentJson.Text = TryFormatJson(json);
                lblAgentPath.Text = $"Loaded from: {AgentConfigPath}";
            }
            catch (Exception ex)
            {
                txtAgentJson.Text = string.Empty;
                lblAgentPath.Text = $"Error loading: {AgentConfigPath}";
                MessageBox.Show($"Error loading FleetAgent.settings.json:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SaveAgentConfig()
        {
            try
            {
                var json = txtAgentJson.Text;

                if (!IsValidJson(json))
                {
                    var result = MessageBox.Show(
                        "Text is not valid JSON. Save anyway?",
                        "Invalid JSON",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);

                    if (result != DialogResult.Yes)
                        return;
                }

                File.WriteAllText(AgentConfigPath, json);
                lblAgentPath.Text = $"Saved to: {AgentConfigPath}";
                MessageBox.Show("FleetAgent.settings.json saved successfully.", "Saved",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving FleetAgent.settings.json:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadTerminalConfig()
        {
            try
            {
                if (!File.Exists(TerminalConfigPath))
                {
                    txtTerminalJson.Text = string.Empty;
                    lblTerminalPath.Text = $"File not found: {TerminalConfigPath}";
                    return;
                }

                var json = File.ReadAllText(TerminalConfigPath);
                txtTerminalJson.Text = TryFormatJson(json);
                lblTerminalPath.Text = $"Loaded from: {TerminalConfigPath}";
            }
            catch (Exception ex)
            {
                txtTerminalJson.Text = string.Empty;
                lblTerminalPath.Text = $"Error loading: {TerminalConfigPath}";
                MessageBox.Show($"Error loading FleetTerminal.settings.json:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SaveTerminalConfig()
        {
            try
            {
                var json = txtTerminalJson.Text;

                if (!IsValidJson(json))
                {
                    var result = MessageBox.Show(
                        "Text is not valid JSON. Save anyway?",
                        "Invalid JSON",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);

                    if (result != DialogResult.Yes)
                        return;
                }

                File.WriteAllText(TerminalConfigPath, json);
                lblTerminalPath.Text = $"Saved to: {TerminalConfigPath}";
                MessageBox.Show("FleetTerminal.settings.json saved successfully.", "Saved",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving FleetTerminal.settings.json:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadLogUploaderConfig()
        {
            try
            {
                if (!File.Exists(LogUploaderConfigPath))
                {
                    txtLogUploaderJson.Text = string.Empty;
                    lblLogUploaderPath.Text = $"File not found: {LogUploaderConfigPath}";
                    return;
                }

                var json = File.ReadAllText(LogUploaderConfigPath);
                txtLogUploaderJson.Text = TryFormatJson(json);
                lblLogUploaderPath.Text = $"Loaded from: {LogUploaderConfigPath}";
            }
            catch (Exception ex)
            {
                txtLogUploaderJson.Text = string.Empty;
                lblLogUploaderPath.Text = $"Error loading: {LogUploaderConfigPath}";
                MessageBox.Show($"Error loading FleetLogUploader.settings.json:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SaveLogUploaderConfig()
        {
            try
            {
                var json = txtLogUploaderJson.Text;

                if (!IsValidJson(json))
                {
                    var result = MessageBox.Show(
                        "Text is not valid JSON. Save anyway?",
                        "Invalid JSON",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);

                    if (result != DialogResult.Yes)
                        return;
                }

                File.WriteAllText(LogUploaderConfigPath, json);
                lblLogUploaderPath.Text = $"Saved to: {LogUploaderConfigPath}";
                MessageBox.Show("FleetLogUploader.settings.json saved successfully.", "Saved",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving FleetLogUploader.settings.json:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RefreshServiceStatusSafe()
        {
            try
            {
                using var sc = new ServiceController(ServiceNameFleetRadar);
                var status = sc.Status;

                lblServiceStatus.Text = $"Status: {status}";
                switch (status)
                {
                    case ServiceControllerStatus.Running:
                        lblServiceStatus.ForeColor = Color.ForestGreen;
                        break;
                    case ServiceControllerStatus.Stopped:
                        lblServiceStatus.ForeColor = Color.Red;
                        break;
                    default:
                        lblServiceStatus.ForeColor = Color.DarkOrange;
                        break;
                }
            }
            catch (InvalidOperationException)
            {
                lblServiceStatus.Text = "Status: Service not found";
                lblServiceStatus.ForeColor = Color.Red;
            }
            catch (Exception ex)
            {
                lblServiceStatus.Text = "Status: Error";
                lblServiceStatus.ForeColor = Color.Red;
                Console.WriteLine(ex);
            }
        }

        private void StartServiceSafe()
        {
            try
            {
                using var sc = new ServiceController(ServiceNameFleetRadar);
                if (sc.Status == ServiceControllerStatus.Running ||
                    sc.Status == ServiceControllerStatus.StartPending)
                {
                    RefreshServiceStatusSafe();
                    return;
                }

                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error starting service:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                RefreshServiceStatusSafe();
            }
        }

        private void StopServiceSafe()
        {
            try
            {
                using var sc = new ServiceController(ServiceNameFleetRadar);
                if (sc.Status == ServiceControllerStatus.Stopped ||
                    sc.Status == ServiceControllerStatus.StopPending)
                {
                    RefreshServiceStatusSafe();
                    return;
                }

                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error stopping service:\n{ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                RefreshServiceStatusSafe();
            }
        }
    }
}
