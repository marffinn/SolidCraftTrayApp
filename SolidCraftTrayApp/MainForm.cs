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
    private const int MaxLogLines = 500;
    private readonly string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SolidCraftAutoPush");
    private readonly string configPath;
    private readonly string logPath;
    private readonly string pullAvailablePath;
    private readonly string pullResponsePath;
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
    private string? lastPromptedPullHead;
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
        pullAvailablePath = Path.Combine(appData, "pull.available.json");
        pullResponsePath = Path.Combine(appData, "pull.response.json");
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
        Text = "SolidCraft Auto-Sync";
        Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = true;
        ClientSize = new Size(520, 390);
        MinimumSize = new Size(500, 350);
        BackColor = Color.FromArgb(13, 18, 16);
        ForeColor = Color.FromArgb(225, 235, 230);
        Font = new Font("Segoe UI", 8.5f);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7,
            Padding = new Padding(12, 9, 12, 9), BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 13));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
        var title = new Label
        {
            Text = "SOLIDCRAFT  /  AUTO-SYNC", AutoSize = true,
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
        detailLabel.Text = "Sync watcher is not running"; detailLabel.Location = new Point(27, 21); detailLabel.AutoSize = true;
        detailLabel.Font = new Font("Segoe UI", 7.5f); detailLabel.ForeColor = Color.FromArgb(145, 171, 155);
        statusCard.Controls.Add(led); statusCard.Controls.Add(statusLabel); statusCard.Controls.Add(detailLabel);
        root.Controls.Add(statusCard, 0, 1);

        progress.Dock = DockStyle.Fill;
        progress.Margin = new Padding(1, 3, 1, 1);
        root.Controls.Add(progress, 0, 2);

        var logHeader = new Label
        {
            Text = "ACTIVITY LOG  /  TEST OUTPUT", Dock = DockStyle.Fill, AutoSize = false,
            ForeColor = Color.FromArgb(145, 174, 157), Font = new Font("Segoe UI Semibold", 7.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };
        root.Controls.Add(logHeader, 0, 3);

        logView.Dock = DockStyle.Fill; logView.ReadOnly = true;
        logView.BackColor = Color.FromArgb(17, 24, 21); logView.ForeColor = Color.FromArgb(170, 197, 180);
        logView.BorderStyle = BorderStyle.FixedSingle; logView.Font = new Font("Consolas", 8.5f);
        logView.DetectUrls = false; logView.ScrollBars = RichTextBoxScrollBars.Vertical;
        logView.Multiline = true; logView.WordWrap = false;
        root.Controls.Add(logView, 0, 4);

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
        root.Controls.Add(startupCheck, 0, 5);

        var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = BackColor, WrapContents = false, Margin = Padding.Empty };
        StyleButton(startButton, "Start", Color.FromArgb(25, 125, 75)); startButton.Width = 100; startButton.Height = 28; startButton.Click += (_, _) => StartWatcher();
        StyleButton(stopButton, "Stop", Color.FromArgb(58, 70, 64)); stopButton.Width = 92; stopButton.Height = 28; stopButton.Click += (_, _) => StopWatcher();
        StyleButton(configureButton, "Settings", Color.FromArgb(39, 62, 51)); configureButton.Width = 100; configureButton.Height = 28; configureButton.Click += (_, _) => ConfigureRepository();
        controls.Controls.Add(startButton); controls.Controls.Add(stopButton); controls.Controls.Add(configureButton);
        root.Controls.Add(controls, 0, 6);
        UpdateButtons();
    }

    private static void StyleButton(Button button, string text, Color color)
    {
        button.Text = text; button.Width = 132; button.Height = 34; button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0; button.BackColor = color; button.ForeColor = Color.White; button.Cursor = Cursors.Hand; button.Margin = new Padding(0, 2, 10, 2);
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
        tray.Icon = CreateTrayIcon(Color.LimeGreen);
        tray.Text = "SolidCraft Auto-Sync";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowWindow();
        tray.Visible = true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private Icon CreateTrayIcon(Color color)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            g.DrawIcon(appIcon, new Rectangle(0, 0, 32, 32));
            using var outline = new SolidBrush(Color.FromArgb(13, 18, 16));
            using var indicator = new SolidBrush(color);
            g.FillEllipse(outline, 19, 19, 13, 13);
            g.FillEllipse(indicator, 21, 21, 9, 9);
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
        var answer = MessageBox.Show(this, "SolidCraft Auto-Sync has not been configured yet. Select your local Git repository now?", "First-time setup", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (answer == DialogResult.Yes) ConfigureRepository();
    }

    private void ConfigureRepository()
    {
        if (watcher is { HasExited: false }) StopWatcher();
        using var dialog = new FolderBrowserDialog { Description = "Select your local Git repository", UseDescriptionForTitle = true };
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
                        if (currentState is not "Push error" and not "Attention needed")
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
                    bool logWasReplaced = lastLogText is null || !content.StartsWith(lastLogText, StringComparison.Ordinal);
                    string addedText = logWasReplaced ? content : content[lastLogText!.Length..];
                    var lines = addedText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    lastLogText = content;
                    if (logWasReplaced)
                    {
                        displayedLines.Clear();
                        logView.Clear();
                        AppendLogLines(content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).TakeLast(MaxLogLines));
                    }
                    else
                    {
                        AppendLogLines(lines);
                    }
                    foreach (var line in lines) InterpretLogLine(line);
                }
            }
            catch { }
        }
        if (watcher is { HasExited: false } && currentState is "Starting" or "Stopped") SetState("Monitoring", "Watching all non-ignored files; waiting for idle before sync", Color.LimeGreen);
        if (watcher is { HasExited: false } && currentState is "Push complete" or "Pull complete" && DateTime.UtcNow - stateChangedAt > TimeSpan.FromSeconds(5))
            SetState("Monitoring", "Watching files; incoming GitHub changes require your approval", Color.LimeGreen);
        CheckForPullApproval();
        UpdateButtons();
    }

    private void AppendLogLines(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            displayedLines.Add(line);
            logView.AppendText(line + Environment.NewLine);
            if (displayedLines.Count > MaxLogLines)
            {
                displayedLines.RemoveAt(0);
                logView.Lines = displayedLines.ToArray();
            }
        }
        logView.SelectionStart = logView.TextLength;
        logView.ScrollToCaret();
    }

    private void CheckForPullApproval()
    {
        if (watcher is not { HasExited: false } || !File.Exists(pullAvailablePath)) return;

        PullRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<PullRequest>(File.ReadAllText(pullAvailablePath));
        }
        catch (IOException)
        {
            return;
        }
        catch (JsonException ex)
        {
            SetState("Pull request error", ex.Message, Color.OrangeRed);
            return;
        }

        if (request is null || string.IsNullOrWhiteSpace(request.RemoteHead) || request.RemoteHead == lastPromptedPullHead) return;

        if (!Visible) ShowWindow();
        var answer = MessageBox.Show(
            this,
            $"GitHub has {request.IncomingCount} incoming commit(s) for {request.RemoteName}/{request.Branch}.\n\nPull these changes into the local repository now? The pull will only proceed when files are idle and Git can apply it as a fast-forward.",
            "Incoming GitHub changes",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        try
        {
            string temporaryPath = pullResponsePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new PullResponse
            {
                RemoteHead = request.RemoteHead,
                Approved = answer == DialogResult.Yes
            }));
            File.Move(temporaryPath, pullResponsePath, true);
            lastPromptedPullHead = request.RemoteHead;
            SetState(answer == DialogResult.Yes ? "Pull approved" : "Pull declined",
                answer == DialogResult.Yes ? "Waiting for a safe, idle fast-forward" : "No GitHub changes were applied",
                answer == DialogResult.Yes ? Color.DeepSkyBlue : Color.DimGray);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Could not save your pull decision. No remote changes were applied.\n\n" + ex.Message,
                "Pull decision", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void InterpretLogLine(string line)
    {
        string s = line.ToLowerInvariant();
        string message = line.Contains(']') ? line[(line.IndexOf(']') + 1)..].Trim() : line;
        if (s.Contains("pull successful")) SetState("Pull complete", message, Color.LimeGreen);
        else if (s.Contains("pull declined by user")) SetState("Pull declined", message, Color.DimGray);
        else if (s.Contains("pull could not be applied safely")) SetState("Pull needs attention", message, Color.Orange);
        else if (s.Contains("pulling approved updates")) SetState("Pulling from GitHub", message, Color.DeepSkyBlue);
        else if (s.Contains("push successful")) SetState("Push complete", message, Color.LimeGreen);
        else if (s.Contains("push attempt") || s.Contains("push failed") || s.Contains("error:")) SetState("Push error", message, Color.OrangeRed);
        else if (s.Contains("pushing commit") || s.Contains("pushing local commits")) SetState("Pushing to GitHub", message, Color.DeepSkyBlue);
        else if (s.Contains("diverged") || s.Contains("attention") || s.Contains("deferred") || s.Contains("staging failed") || s.Contains("commit failed") || s.Contains("skipped automatic")) SetState("Attention needed", message, Color.Orange);
        else if (s.Contains("repository file change detected")) SetState("Change detected", "Repository file changed; waiting for file activity to settle", Color.Gold);
        else if (s.Contains("committed repository")) SetState("Commit created", "Local commit created — preparing GitHub push", Color.DeepSkyBlue);
        else if (s.Contains("remote updates available")) SetState("Pull approval required", message, Color.Gold);
        else if (s.Contains("watching all non-ignored files")) SetState("Monitoring", "Watching all non-ignored repository files; remote pulls are disabled", Color.LimeGreen);
        else if (s.Contains("auto-push started")) SetState("Starting", "Starting local file monitoring (push only)", Color.Gold);
        else if (s.Contains("auto-push stopped")) SetState("Stopped", "Auto-push watcher stopped", Color.DimGray);
    }

    private void SetState(string state, string detail, Color color)
    {
        currentState = state; stateChangedAt = DateTime.UtcNow; ledColor = color; led.Invalidate(); statusLabel.Text = state.ToUpperInvariant(); detailLabel.Text = detail;
        progress.Value = state switch
        {
            "Change detected" => 22, "Commit created" => 48, "Pushing to GitHub" => 78,
            "Pulling from GitHub" => 78, "Push complete" => 100, "Pull complete" => 100,
            "Monitoring" => 0, "Starting" => 12, _ => 0
        };
        progress.FillColor = color;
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
        if (!allowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideToTray(); tray.ShowBalloonTip(1800, "SolidCraft Auto-Sync", "Still running in the system tray.", ToolTipIcon.Info); }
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
        public int Value { get; set; }
        public Color FillColor { get; set; } = Color.LimeGreen;
        public ProgressPill() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); Height = 8; BackColor = Color.FromArgb(39, 51, 45); }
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
            }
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

    private sealed class PullRequest
    {
        public string RemoteHead { get; set; } = "";
        public int IncomingCount { get; set; }
        public string RemoteName { get; set; } = "origin";
        public string Branch { get; set; } = "";
    }

    private sealed class PullResponse
    {
        public string RemoteHead { get; set; } = "";
        public bool Approved { get; set; }
    }

    private sealed class WatcherConfig
    {
        public string RepositoryPath { get; set; } = "";
        public string RemoteName { get; set; } = "origin";
        public string RemoteUrl { get; set; } = "";
        public string Branch { get; set; } = "master";
    }
}
