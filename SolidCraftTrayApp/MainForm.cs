using Microsoft.Win32;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;

namespace SolidCraftTrayApp;

public sealed class MainForm : Form
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SolidCraftTrayApp";
    private readonly string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SolidCraftAutoPush");
    private readonly string configPath;
    private readonly string logPath;
    private readonly string scriptPath;
    private readonly bool startInTray;
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 800 };
    private readonly NotifyIcon tray = new();
    private readonly Icon appIcon = new(Path.Combine(AppContext.BaseDirectory, "app.ico"));
    private readonly Panel led = new();
    private readonly ProgressPill progress = new();
    private readonly Label statusLabel = new();
    private readonly Label detailLabel = new();
    private readonly Label repoLabel = new();
    private readonly Label branchLabel = new();
    private readonly Label remoteLabel = new();
    private readonly RichTextBox logView = new();
    private readonly Button startButton = new();
    private readonly Button stopButton = new();
    private readonly Button configureButton = new();
    private readonly CheckBox startupCheck = new();
    private readonly List<string> displayedLines = new();
    private Process? watcher;
    private string? lastLogText;
    private string currentState = "Stopped";
    private Color ledColor = Color.DimGray;
    private bool allowClose;
    private bool suppressStartupChange;
    private DateTime stateChangedAt = DateTime.UtcNow;

    public MainForm(bool background)
    {
        startInTray = background;
        configPath = Path.Combine(appData, "settings.json");
        logPath = Path.Combine(appData, "autopush.log");
        scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "SolidCraft-AutoPush.ps1");
        Directory.CreateDirectory(appData);
        BuildWindow();
        BuildTray();
        refreshTimer.Tick += (_, _) => RefreshStatus();
        refreshTimer.Start();
        Load += (_, _) => OnLoaded();
        FormClosing += OnFormClosing;
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) HideToTray(); };
    }

    private void BuildWindow()
    {
        Text = "SolidCraft Auto-Push";
        Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        // Keep the dashboard genuinely small, but allow a little resizing so
        // every control (especially the Windows startup option) remains visible.
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = true;
        ClientSize = new Size(380, 220);
        MinimumSize = new Size(360, 250);
        BackColor = Color.FromArgb(13, 18, 16);
        ForeColor = Color.FromArgb(225, 235, 230);
        Font = new Font("Segoe UI", 8.5f);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
            Padding = new Padding(12, 9, 12, 9), BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 13));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
        var title = new Label
        {
            Text = "SOLIDCRAFT  /  AUTO-PUSH", AutoSize = true,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(220, 237, 227), Location = new Point(0, 1)
        };
        var trayHint = new Label
        {
            Text = "●", AutoSize = true, ForeColor = Color.FromArgb(70, 190, 125),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, Location = new Point(Width - 48, 2)
        };
        header.Controls.Add(title); header.Controls.Add(trayHint); root.Controls.Add(header, 0, 0);

        var statusCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(23, 34, 29), Padding = new Padding(8, 4, 8, 3) };
        led.Size = new Size(12, 12); led.Location = new Point(7, 9); led.BackColor = statusCard.BackColor;
        led.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var glow = new SolidBrush(Color.FromArgb(45, ledColor));
            using var core = new SolidBrush(ledColor);
            e.Graphics.FillEllipse(glow, 0, 0, led.Width - 1, led.Height - 1);
            e.Graphics.FillEllipse(core, 2, 2, led.Width - 5, led.Height - 5);
        };
        statusLabel.Text = "STOPPED"; statusLabel.Location = new Point(27, 3); statusLabel.AutoSize = true;
        statusLabel.Font = new Font("Segoe UI Semibold", 9.2f, FontStyle.Bold); statusLabel.ForeColor = Color.FromArgb(229, 241, 233);
        detailLabel.Text = "Watcher is not running"; detailLabel.Location = new Point(27, 21); detailLabel.AutoSize = true;
        detailLabel.Font = new Font("Segoe UI", 7.5f); detailLabel.ForeColor = Color.FromArgb(145, 171, 155);
        statusCard.Controls.Add(led); statusCard.Controls.Add(statusLabel); statusCard.Controls.Add(detailLabel);
        root.Controls.Add(statusCard, 0, 1);

        progress.Dock = DockStyle.Fill;
        progress.Margin = new Padding(1, 3, 1, 1);
        root.Controls.Add(progress, 0, 2);

        logView.Dock = DockStyle.Fill; logView.ReadOnly = true;
        logView.BackColor = BackColor; logView.ForeColor = Color.FromArgb(145, 174, 157);
        logView.BorderStyle = BorderStyle.None; logView.Font = new Font("Segoe UI", 7.2f);
        logView.DetectUrls = false; logView.ScrollBars = RichTextBoxScrollBars.None;
        logView.Multiline = true; logView.WordWrap = true;
        root.Controls.Add(logView, 0, 3);

        startupCheck.Text = "Start automatically when I sign in to Windows";
        startupCheck.AutoSize = true;
        startupCheck.Dock = DockStyle.Left;
        startupCheck.Margin = new Padding(0, 2, 0, 0);
        startupCheck.BackColor = BackColor;
        startupCheck.ForeColor = Color.FromArgb(170, 190, 179);
        startupCheck.FlatStyle = FlatStyle.Flat;
        startupCheck.CheckedChanged += (_, _) =>
        {
            if (!suppressStartupChange) SetStartup(startupCheck.Checked);
        };
        root.Controls.Add(startupCheck, 0, 4);

        var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = BackColor, WrapContents = false, Margin = Padding.Empty };
        StyleButton(startButton, "Start", Color.FromArgb(25, 125, 75)); startButton.Width = 100; startButton.Height = 28; startButton.Click += (_, _) => StartWatcher();
        StyleButton(stopButton, "Stop", Color.FromArgb(58, 70, 64)); stopButton.Width = 92; stopButton.Height = 28; stopButton.Click += (_, _) => StopWatcher();
        StyleButton(configureButton, "", Color.FromArgb(39, 62, 51)); configureButton.Width = 34; configureButton.Height = 28;
        configureButton.AccessibleName = "Settings";
        configureButton.AccessibleDescription = "Configure the SolidCraft repository";
        configureButton.Click += (_, _) => ConfigureRepository();
        configureButton.Paint += (_, e) => DrawSettingsCog(e.Graphics, configureButton.ClientRectangle);
        var settingsTip = new ToolTip();
        settingsTip.SetToolTip(configureButton, "Settings");
        controls.Controls.Add(startButton); controls.Controls.Add(stopButton); controls.Controls.Add(configureButton);
        root.Controls.Add(controls, 0, 5);
        UpdateButtons();
    }

    private static void StyleButton(Button button, string text, Color color)
    {
        button.Text = text; button.Width = 132; button.Height = 34; button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0; button.BackColor = color; button.ForeColor = Color.White; button.Cursor = Cursors.Hand; button.Margin = new Padding(0, 2, 10, 2);
    }

    private static void DrawSettingsCog(Graphics graphics, Rectangle bounds)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var center = new PointF(bounds.Left + bounds.Width / 2f, bounds.Top + bounds.Height / 2f);
        const float innerRadius = 6.2f;
        const float toothRadius = 8.7f;
        var radii = new[] { innerRadius, toothRadius, toothRadius, innerRadius };
        var points = new PointF[32];
        for (var tooth = 0; tooth < 8; tooth++)
        {
            for (var corner = 0; corner < 4; corner++)
            {
                var angle = (tooth * 4 + corner) * (MathF.PI / 16f) - MathF.PI / 2f;
                points[tooth * 4 + corner] = new PointF(
                    center.X + MathF.Cos(angle) * radii[corner],
                    center.Y + MathF.Sin(angle) * radii[corner]);
            }
        }

        using var gear = new SolidBrush(Color.FromArgb(205, 230, 216));
        using var cutout = new SolidBrush(Color.FromArgb(39, 62, 51));
        graphics.FillPolygon(gear, points);
        graphics.FillEllipse(cutout, center.X - 3.1f, center.Y - 3.1f, 6.2f, 6.2f);
    }

    private void BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open dashboard", null, (_, _) => ShowWindow());
        menu.Items.Add("Start watcher", null, (_, _) => StartWatcher());
        menu.Items.Add("Stop watcher", null, (_, _) => StopWatcher());
        menu.Items.Add("Change repository…", null, (_, _) => { ShowWindow(); ConfigureRepository(); });
        var startupItem = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true };
        startupItem.Checked = IsStartupEnabled();
        startupItem.Click += (_, _) => SetStartup(startupItem.Checked);
        menu.Items.Add(startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());
        tray.Icon = (Icon)appIcon.Clone();
        tray.Text = "SolidCraft Auto-Push";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowWindow();
        tray.Visible = true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static Icon CreateTrayIcon(Color color)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
            using var outer = new SolidBrush(Color.FromArgb(35, 48, 41)); g.FillEllipse(outer, 2, 2, 28, 28);
            using var glow = new SolidBrush(Color.FromArgb(75, color)); g.FillEllipse(glow, 5, 5, 22, 22);
            using var core = new SolidBrush(color); g.FillEllipse(core, 9, 9, 14, 14);
        }
        IntPtr handle = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    private void OnLoaded()
    {
        RemoveLegacyScheduledTask();
        LoadRepositoryInfo();
        suppressStartupChange = true; startupCheck.Checked = IsStartupEnabled(); suppressStartupChange = false;
        if (!File.Exists(scriptPath)) { SetState("Missing script", "PowerShell watcher script was not found", Color.OrangeRed); }
        if (startInTray && HasValidConfig()) { StartWatcher(); HideToTray(); }
        else if (!HasValidConfig()) { ShowSetupMessage(); }
        else if (startInTray) HideToTray();
    }

    private bool HasValidConfig()
    {
        try { var c = JsonSerializer.Deserialize<WatcherConfig>(File.ReadAllText(configPath)); return c != null && Directory.Exists(c.RepositoryPath); }
        catch { return false; }
    }

    private static void RemoveLegacyScheduledTask()
    {
        // The previous package could register a second, independent watcher in Task Scheduler.
        // Remove that legacy task so the tray app is the single owner of the background process.
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", "/Delete /TN \"SolidCraft GitHub Auto-Push\" /F")
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi); p?.WaitForExit(3000);
        }
        catch { }
    }

    private void ShowSetupMessage()
    {
        var answer = MessageBox.Show(this, "SolidCraft Auto-Push has not been configured yet. Select your local SolidCraft Git repository now?", "First-time setup", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (answer == DialogResult.Yes) ConfigureRepository();
    }

    private void ConfigureRepository()
    {
        if (watcher is { HasExited: false }) StopWatcher();
        using var dialog = new FolderBrowserDialog { Description = "Select your local SolidCraft Git repository", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string repo = dialog.SelectedPath;
        var top = RunGit(repo, "rev-parse --show-toplevel");
        if (top.ExitCode != 0) { MessageBox.Show(this, "That folder is not a Git repository.\n\n" + top.Output, "Setup failed", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        repo = top.Output.Trim();
        var remote = RunGit(repo, "remote get-url origin");
        var branch = RunGit(repo, "branch --show-current");
        if (remote.ExitCode != 0 || branch.ExitCode != 0 || string.IsNullOrWhiteSpace(remote.Output) || string.IsNullOrWhiteSpace(branch.Output))
        { MessageBox.Show(this, "Could not read the GitHub origin or current branch. Check that the repository has an origin remote and a checked-out branch.", "Setup failed", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        var cfg = new WatcherConfig { RepositoryPath = repo, RemoteName = "origin", RemoteUrl = remote.Output.Trim(), Branch = branch.Output.Trim() };
        File.WriteAllText(configPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
        LoadRepositoryInfo(); StartWatcher();
    }

    private static (int ExitCode, string Output) RunGit(string repo, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("git", "-C " + Quote(repo) + " " + arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi)!; string stdout = p.StandardOutput.ReadToEnd(); string stderr = p.StandardError.ReadToEnd(); p.WaitForExit(); return (p.ExitCode, (stdout + stderr).Trim());
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    private static string Quote(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";

    private void LoadRepositoryInfo()
    {
        try
        {
            if (!File.Exists(configPath)) { repoLabel.Text = "Not configured"; branchLabel.Text = "—"; remoteLabel.Text = "—"; return; }
            var c = JsonSerializer.Deserialize<WatcherConfig>(File.ReadAllText(configPath));
            repoLabel.Text = c?.RepositoryPath ?? "Not configured"; branchLabel.Text = c?.Branch ?? "—"; remoteLabel.Text = c?.RemoteUrl ?? "—";
        }
        catch { repoLabel.Text = "Configuration unreadable"; }
    }

    private void StartWatcher()
    {
        if (watcher is { HasExited: false }) { SetState("Monitoring", "Watcher is already running", Color.LimeGreen); return; }
        if (!HasValidConfig()) { ConfigureRepository(); return; }
        if (!File.Exists(scriptPath)) { SetState("Missing script", scriptPath, Color.OrangeRed); return; }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell\\v1.0\\powershell.exe"),
                Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File " + Quote(scriptPath) + " -NoPrompt -ConfigPath " + Quote(configPath),
                WorkingDirectory = Directory.Exists(repoLabel.Text) ? repoLabel.Text : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            watcher = new Process { StartInfo = psi, EnableRaisingEvents = true };
            watcher.Exited += (_, _) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        if (currentState is not "Push / script error" and not "Attention needed")
                            SetState("Stopped", "Watcher process has exited", Color.DimGray);
                        UpdateButtons();
                    }));
                }
                catch (InvalidOperationException) { }
            };
            watcher.Start();
            SetState("Starting", "Launching hidden PowerShell watcher…", Color.Gold);
            UpdateButtons();
        }
        catch (Exception ex) { SetState("Start failed", ex.Message, Color.OrangeRed); }
    }

    private void StopWatcher()
    {
        try
        {
            File.WriteAllText(Path.Combine(appData, "stop.requested"), "stop");
            if (watcher is { HasExited: false }) watcher.WaitForExit(5000);
            if (watcher is { HasExited: false }) watcher.Kill(true);
            SetState("Stopping", "Stop request sent to watcher", Color.Gold);
        }
        catch (Exception ex) { SetState("Stop error", ex.Message, Color.OrangeRed); }
        UpdateButtons();
    }

    private void RefreshStatus()
    {
        if (File.Exists(logPath))
        {
            try
            {
                string content = File.ReadAllText(logPath);
                if (content != lastLogText)
                {
                    lastLogText = content;
                    var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    var recentLines = lines.Skip(Math.Max(0, lines.Length - 3)).ToArray();
                    foreach (var line in lines) InterpretLogLine(line);
                    logView.SuspendLayout(); logView.Clear();
                    foreach (var line in recentLines) logView.AppendText(CompactLogLine(line) + Environment.NewLine);
                    logView.ResumeLayout();
                }
            }
            catch { }
        }
        if (watcher is { HasExited: false } && currentState is "Starting" or "Stopped") SetState("Monitoring", "Watching .sc and .solidcraft files", Color.LimeGreen);
        if (watcher is { HasExited: false } && currentState == "Push complete" && DateTime.UtcNow - stateChangedAt > TimeSpan.FromSeconds(5))
            SetState("Monitoring", "Watching .sc and .solidcraft files", Color.LimeGreen);
        UpdateButtons();
    }

    private static string CompactLogLine(string line)
    {
        int close = line.IndexOf(']');
        string body = close >= 0 && close + 1 < line.Length ? line[(close + 1)..].Trim() : line.Trim();
        if (body.Length > 43) body = body[..40] + "…";
        return body;
    }

    private void InterpretLogLine(string line)
    {
        string s = line.ToLowerInvariant();
        if (s.Contains("push successful")) SetState("Push complete", line[(line.IndexOf(']') + 1)..].Trim(), Color.LimeGreen);
        else if (s.Contains("push attempt") || s.Contains("push retry failed") || s.Contains("background push retry failed") || s.Contains("error:")) SetState("Push / script error", line[(line.IndexOf(']') + 1)..].Trim(), Color.OrangeRed);
        else if (s.Contains("pushing commit") || s.Contains("retrying github push")) SetState("Pushing to GitHub", "Sending commit to the remote repository…", Color.DeepSkyBlue);
        else if (s.Contains("file change detected")) SetState("Change detected", "SolidCraft file changed; waiting for save activity to settle", Color.Gold);
        else if (s.Contains("committed solidcraft")) SetState("Commit created", "Local commit created — preparing GitHub push", Color.DeepSkyBlue);
        else if (s.Contains("watching .sc")) SetState("Monitoring", "Watching .sc and .solidcraft files", Color.LimeGreen);
        else if (s.Contains("started.")) SetState("Starting", "Watcher process started", Color.Gold);
        else if (s.Contains("stopped.")) SetState("Stopped", "Watcher stopped", Color.DimGray);
        else if (s.Contains("staging failed") || s.Contains("commit failed") || s.Contains("skipped automatic")) SetState("Attention needed", line[(line.IndexOf(']') + 1)..].Trim(), Color.Orange);
    }

    private void SetState(string state, string detail, Color color)
    {
        currentState = state; stateChangedAt = DateTime.UtcNow; ledColor = color; led.Invalidate(); statusLabel.Text = state.ToUpperInvariant(); detailLabel.Text = detail;
        int progressValue = state switch
        {
            "Change detected" => 22, "Commit created" => 48, "Pushing to GitHub" => 78,
            "Push complete" => 100, "Monitoring" => 0, "Starting" => 12, _ => 0
        };
        bool isProcessing = state is "Change detected" or "Commit created" or "Pushing to GitHub";
        progress.SetProgress(progressValue, color, isProcessing);
        tray.Text = "SolidCraft: " + state;
        var old = tray.Icon; tray.Icon = CreateTrayIcon(color); old?.Dispose();
    }

    private void UpdateButtons()
    {
        bool running = watcher is { HasExited: false };
        startButton.Enabled = !running; stopButton.Enabled = running;
    }

    private void SetStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (enabled)
            {
                string exe = Environment.ProcessPath ?? Application.ExecutablePath;
                key.SetValue(RunValue, Quote(exe) + " --background");
            }
            else key.DeleteValue(RunValue, false);
            suppressStartupChange = true;
            startupCheck.Checked = enabled;
            suppressStartupChange = false;
        }
        catch (Exception ex)
        {
            suppressStartupChange = true; startupCheck.Checked = IsStartupEnabled(); suppressStartupChange = false;
            MessageBox.Show(this, "Could not change Windows startup setting.\n" + ex.Message, "Startup setting", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool IsStartupEnabled()
    {
        try { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue(RunValue) is string; } catch { return false; }
    }

    private void HideToTray() { Hide(); ShowInTaskbar = false; }
    private void ShowWindow() { Show(); ShowInTaskbar = true; WindowState = FormWindowState.Normal; Activate(); }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!allowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideToTray(); tray.ShowBalloonTip(1800, "SolidCraft Auto-Push", "Still running in the system tray.", ToolTipIcon.Info); }
    }

    private void ExitApplication()
    {
        allowClose = true; StopWatcher(); refreshTimer.Stop(); tray.Visible = false; tray.Dispose(); Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { refreshTimer.Dispose(); tray.Dispose(); watcher?.Dispose(); appIcon.Dispose(); }
        base.Dispose(disposing);
    }

    private sealed class ProgressPill : Control
    {
        private readonly System.Windows.Forms.Timer animationTimer = new() { Interval = 40 };
        private int animationOffset;
        private bool isAnimating;

        public int Value { get; private set; }
        public Color FillColor { get; private set; } = Color.LimeGreen;

        public ProgressPill()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Height = 8;
            BackColor = Color.FromArgb(39, 51, 45);
            animationTimer.Tick += (_, _) =>
            {
                animationOffset += 2;
                Invalidate();
            };
        }

        public void SetProgress(int value, Color color, bool animate)
        {
            Value = Math.Clamp(value, 0, 100);
            FillColor = color;
            if (isAnimating != animate)
            {
                isAnimating = animate;
                if (animate) animationTimer.Start();
                else animationTimer.Stop();
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 1, Math.Max(1, Width - 1), Math.Max(4, Height - 2));
            using var track = Rounded(bounds, bounds.Height);
            using var trackBrush = new SolidBrush(Color.FromArgb(39, 51, 45));
            e.Graphics.FillPath(trackBrush, track);
            int fillWidth = (int)Math.Round(bounds.Width * Math.Clamp(Value, 0, 100) / 100.0);
            if (fillWidth > 0)
            {
                var fillBounds = new Rectangle(bounds.X, bounds.Y, Math.Max(bounds.Height, fillWidth), bounds.Height);
                fillBounds.Width = Math.Min(fillBounds.Width, bounds.Width);
                using var fill = Rounded(fillBounds, bounds.Height);
                using var fillBrush = new LinearGradientBrush(fillBounds, ControlPaint.Light(FillColor), FillColor, LinearGradientMode.Vertical);
                e.Graphics.FillPath(fillBrush, fill);
                if (isAnimating)
                {
                    var state = e.Graphics.Save();
                    e.Graphics.SetClip(fill);
                    int shimmerWidth = Math.Min(14, fillBounds.Width);
                    int shimmerPosition = animationOffset % (fillBounds.Width + shimmerWidth) - shimmerWidth;
                    using var shimmer = new SolidBrush(Color.FromArgb(95, Color.White));
                    e.Graphics.FillRectangle(shimmer, fillBounds.X + shimmerPosition, fillBounds.Y, shimmerWidth, fillBounds.Height);
                    e.Graphics.Restore(state);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) animationTimer.Dispose();
            base.Dispose(disposing);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = Math.Max(2, Math.Min(radius, r.Height));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 90, 180);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            p.CloseFigure();
            return p;
        }
    }

    private sealed class WatcherConfig
    {
        public string RepositoryPath { get; set; } = "";
        public string RemoteName { get; set; } = "origin";
        public string RemoteUrl { get; set; } = "";
        public string Branch { get; set; } = "master";
    }
}
