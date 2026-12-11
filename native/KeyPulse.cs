using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using FormsTimer = System.Windows.Forms.Timer;

internal static class KeyPulse
{
    internal const string WindowName = "KeyPulse.Native.MessageWindow";

    [STAThread]
    private static void Main()
    {
        try
        {
            int showSettings = NativeMethods.RegisterWindowMessage("KeyPulse_ShowSettings");
            if (showSettings == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            using (var mutex = new Mutex(false, @"Global\KeyPulse_SingleInstance_Mutex"))
            {
                if (!WaitForInstance(mutex, showSettings)) return;
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var context = new KeyPulseContext(showSettings))
                        Application.Run(context);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "KeyPulse", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static bool WaitForInstance(Mutex mutex, int showSettings)
    {
        var wait = Stopwatch.StartNew();
        do
        {
            try
            {
                if (mutex.WaitOne(0)) return true;
            }
            catch (AbandonedMutexException)
            {
                return true;
            }

            IntPtr window = NativeMethods.FindWindow(null, WindowName);
            if (window != IntPtr.Zero)
            {
                uint processId;
                NativeMethods.GetWindowThreadProcessId(window, out processId);
                NativeMethods.AllowSetForegroundWindow(processId);
                if (NativeMethods.PostMessage(window, showSettings, IntPtr.Zero, IntPtr.Zero))
                    return false;
            }
            Thread.Sleep(50);
        } while (wait.ElapsedMilliseconds < 2000);
        return false;
    }
}

internal sealed class ConfigStore
{
    private static readonly string[] Actions = {
        "copy", "cut", "paste", "undo", "redo", "save", "select_all", "find", "close", "screenshot",
        "clipboard_history", "switch_app", "lock", "function_keys", "other_combos"
    };

    private static readonly Dictionary<string, object> Defaults = new Dictionary<string, object> {
        { "enabled", true }, { "theme", "obsidian" }, { "position", "bottom-center" },
        { "offsetX", 0 }, { "offsetY", 0 }, { "scale", 1.0 }, { "opacity", 0.96 },
        { "borderRadius", 20 }, { "glassIntensity", 0.8 }, { "density", "comfortable" },
        { "showActionLabel", true }, { "showRepeatBadge", true }, { "durationMs", 1800.0 },
        { "clipboardConfirm", true }, { "showClipboardPreview", true }, { "soundEnabled", true },
        { "soundVolume", 0.35 }, { "soundStyle", "soft" }, { "showAllKeys", false },
        { "launchAtLogin", false }, { "shortcutFilters", DefaultFilters() }, { "ignoredCombos", new string[0] }
    };

    private static readonly Dictionary<string, string[]> Choices = new Dictionary<string, string[]> {
        { "theme", new[] { "obsidian", "porcelain", "neon", "minimal", "liquid-glass", "liquid-glass-dark" } },
        { "position", new[] { "top-left", "top-center", "top-right", "center-left", "center", "center-right",
                              "bottom-left", "bottom-center", "bottom-right" } },
        { "density", new[] { "compact", "comfortable", "spacious" } },
        { "soundStyle", new[] { "soft", "glass", "mechanical" } }
    };

    private static readonly Dictionary<string, double[]> Ranges = new Dictionary<string, double[]> {
        { "offsetX", new[] { -400.0, 400.0 } }, { "offsetY", new[] { -400.0, 400.0 } },
        { "scale", new[] { 0.7, 1.5 } }, { "opacity", new[] { 0.4, 1.0 } },
        { "borderRadius", new[] { 10.0, 28.0 } }, { "glassIntensity", new[] { 0.2, 1.0 } },
        { "durationMs", new[] { 600.0, 5000.0 } }, { "soundVolume", new[] { 0.0, 1.0 } }
    };

    private readonly JavaScriptSerializer json;
    private readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                                "KeyPulse", "config.json");

    internal ConfigStore(JavaScriptSerializer json)
    {
        this.json = json;
        var fallback = new Dictionary<string, object>(Defaults);
        try
        {
            Current = Merge(json.DeserializeObject(File.ReadAllText(file)) as Dictionary<string, object>, fallback);
        }
        catch (IOException) { Current = fallback; }
        catch (UnauthorizedAccessException) { Current = fallback; }
        catch (ArgumentException) { Current = fallback; }
        catch (InvalidOperationException) { Current = fallback; }
    }

    internal Dictionary<string, object> Current { get; private set; }

    internal void Save(Dictionary<string, object> partial, bool reset)
    {
        var next = reset ? new Dictionary<string, object>(Defaults) : Merge(partial, Current);
        string temporary = file + ".tmp";
        bool loginChanged = (bool)Current["launchAtLogin"] != (bool)next["launchAtLogin"];
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        try
        {
            File.WriteAllText(temporary, json.Serialize(next) + Environment.NewLine, new UTF8Encoding(false));
            if (loginChanged) SetLoginItem((bool)next["launchAtLogin"]);
            try
            {
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
            }
            catch
            {
                if (loginChanged) SetLoginItem((bool)Current["launchAtLogin"]);
                throw;
            }
            Current = next;
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static void SetLoginItem(bool enabled)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
        {
            if (enabled) key.SetValue("KeyPulse", "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
            else key.DeleteValue("KeyPulse", false);
        }
    }

    private static Dictionary<string, bool> DefaultFilters()
    {
        var filters = new Dictionary<string, bool>();
        foreach (string action in Actions) filters.Add(action, true);
        return filters;
    }

    private static Dictionary<string, object> Merge(Dictionary<string, object> partial, Dictionary<string, object> fallback)
    {
        var result = new Dictionary<string, object>(fallback);
        if (partial == null) return result;

        foreach (var field in partial)
        {
            string key = field.Key;
            object value = field.Value;
            object defaultValue;
            if (!Defaults.TryGetValue(key, out defaultValue)) continue;

            if (defaultValue is bool && value is bool)
                result[key] = value;
            else if (defaultValue is string && value is string)
            {
                string choice = (string)value;
                if (key == "position" && choice == "center-center") choice = "center";
                if (Array.IndexOf(Choices[key], choice) >= 0) result[key] = choice;
            }
            else if (Ranges.ContainsKey(key) && (value is int || value is long || value is decimal || value is double))
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (Double.IsNaN(number) || Double.IsInfinity(number)) continue;
                double[] range = Ranges[key];
                number = Math.Max(range[0], Math.Min(range[1], number));
                result[key] = defaultValue is int ? (object)(int)Math.Floor(number + 0.5) : number;
            }
            else if (key == "shortcutFilters" && value is Dictionary<string, object>)
            {
                var filters = new Dictionary<string, bool>((Dictionary<string, bool>)fallback[key]);
                foreach (var filter in (Dictionary<string, object>)value)
                    if (filters.ContainsKey(filter.Key) && filter.Value is bool) filters[filter.Key] = (bool)filter.Value;
                result[key] = filters;
            }
            else if (key == "ignoredCombos" && value is object[])
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var combos = new List<string>();
                foreach (object item in (object[])value)
                {
                    string combo = item as string;
                    if (combo == null) continue;
                    combo = combo.Trim();
                    if (combo.Length != 0 && seen.Add(combo)) combos.Add(combo);
                    if (combos.Count == 64) break;
                }
                result[key] = combos.ToArray();
            }
        }
        return result;
    }
}

internal sealed class BrowserPage
{
    private const string Host = "app.keypulse.local";
    private readonly Uri address;

    internal BrowserPage(string directory, Color background)
    {
        address = new Uri("https://" + Host + "/" + directory + "/index.html");
        View = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = background };
    }

    internal WebView2 View { get; private set; }
    internal bool Ready { get; private set; }

    internal async Task Initialize(CoreWebView2Environment environment, string sourceDirectory,
                                   Action<BrowserPage, string> receive, Action loaded)
    {
        await View.EnsureCoreWebView2Async(environment);
        if (View.IsDisposed) return;
        CoreWebView2 browser = View.CoreWebView2;
        browser.Settings.AreDefaultContextMenusEnabled = false;
        browser.Settings.AreDevToolsEnabled = false;
        browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
        browser.Settings.IsStatusBarEnabled = false;
        browser.SetVirtualHostNameToFolderMapping(Host, sourceDirectory, CoreWebView2HostResourceAccessKind.Allow);
        browser.NavigationStarting += (sender, args) => {
            args.Cancel = !IsPage(args.Uri);
            if (!args.Cancel) Ready = false;
        };
        browser.FrameNavigationStarting += (sender, args) => { args.Cancel = true; };
        browser.NewWindowRequested += (sender, args) => { args.Handled = true; };
        browser.WebMessageReceived += (sender, args) => {
            if (IsPage(args.Source)) receive(this, args.WebMessageAsJson);
        };
        browser.NavigationCompleted += (sender, args) => {
            Ready = args.IsSuccess;
            if (Ready) loaded();
        };
        browser.Navigate(address.AbsoluteUri);
    }

    private bool IsPage(string source)
    {
        return String.Equals(source, address.AbsoluteUri, StringComparison.Ordinal);
    }

    internal void Post(string json)
    {
        if (!View.IsDisposed && View.CoreWebView2 != null) View.CoreWebView2.PostWebMessageAsJson(json);
    }
}

internal sealed class HudForm : Form
{
    private const int HudWidth = 520;
    private const int HudHeight = 240;
    private const uint PositionOnly = 0x0010; // SWP_NOACTIVATE
    private const uint ShowWindowFlag = 0x0040; // SWP_SHOWWINDOW
    private static readonly IntPtr TopmostWindow = new IntPtr(-1);

    internal HudForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(HudWidth, HudHeight);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        Page = new BrowserPage("hud", Color.Transparent);
        Controls.Add(Page.View);
    }

    internal BrowserPage Page { get; private set; }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            // Layered, click-through, nonactivating, tool window, topmost.
            parameters.ExStyle |= 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080 | 0x00000008;
            return parameters;
        }
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        NativeMethods.SetLayeredWindowAttributes(Handle, 0, 255, 0x02);
        ExtendGlass();
    }

    private void ExtendGlass()
    {
        var margins = new NativeMethods.Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        NativeMethods.DwmExtendFrameIntoClientArea(Handle, ref margins);
    }

    protected override void OnPaintBackground(PaintEventArgs args)
    {
        args.Graphics.Clear(Color.Transparent);
    }

    protected override void WndProc(ref Message message)
    {
        switch (message.Msg)
        {
            case 0x0021: // WM_MOUSEACTIVATE
                message.Result = new IntPtr(3);
                return;
            case 0x0084: // WM_NCHITTEST
                message.Result = new IntPtr(-1);
                return;
            case 0x031E: // WM_DWMCOMPOSITIONCHANGED
                ExtendGlass();
                break;
        }
        base.WndProc(ref message);
    }

    internal void Position(Dictionary<string, object> config, bool show)
    {
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int width = Math.Min(HudWidth, area.Width);
        int height = Math.Min(HudHeight, area.Height);
        string[] anchor = ((string)config["position"]).Split('-');
        string horizontal = anchor.Length == 2 ? anchor[1] : "center";
        int x = area.Left + Offset(horizontal, area.Width - width, (int)config["offsetX"]);
        int y = area.Top + Offset(anchor[0], area.Height - height, (int)config["offsetY"]);
        NativeMethods.SetWindowPos(Handle, TopmostWindow, x, y, width, height, PositionOnly);
        if (show)
        {
            // Keep the WinForms and WebView2 visibility state in sync with the HWND.
            if (!Visible) Show();
            NativeMethods.ShowWindow(Handle, 4);
            NativeMethods.SetWindowPos(Handle, TopmostWindow, x, y, width, height, PositionOnly | ShowWindowFlag);
        }
    }

    private static int Offset(string anchor, int space, int shift)
    {
        int offset = (space + 1) / 2;
        if (anchor == "left" || anchor == "top") offset = Math.Min(16, space);
        if (anchor == "right" || anchor == "bottom") offset = Math.Max(0, space - 16);
        return Math.Min(space, Math.Max(0, offset + shift));
    }
}

internal sealed class SettingsForm : Form
{
    internal SettingsForm()
    {
        Text = "KeyPulse 偏好设置";
        Size = new Size(520, 720);
        MinimumSize = new Size(460, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(14, 16, 22);
        Page = new BrowserPage("settings", BackColor);
        Controls.Add(Page.View);
    }

    internal BrowserPage Page { get; private set; }

    protected override void OnFormClosing(FormClosingEventArgs args)
    {
        base.OnFormClosing(args);
        if (args.CloseReason == CloseReason.UserClosing)
        {
            args.Cancel = true;
            Hide();
        }
    }
}

internal sealed class KeyPulseContext : ApplicationContext
{
    private const int ClipboardWindowMs = 420;
    private const int RepeatWindowMs = 1100;
    private const int DemoDelayMs = 180;
    private const int ClipboardRetryLimit = 3;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private readonly ConfigStore store;
    private readonly HudForm hud;
    private readonly InputWindow input;
    private readonly FormsTimer hideHud = new FormsTimer();
    private readonly FormsTimer clipboardTimeout = new FormsTimer();
    private readonly FormsTimer clipboardRetry = new FormsTimer { Interval = 15 };
    private readonly FormsTimer demoTimer = new FormsTimer { Interval = DemoDelayMs };
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly ToolStripMenuItem enabledItem;
    private readonly ToolStripMenuItem loginItem;
    private readonly Icon icon;
    private Task<CoreWebView2Environment> environment;
    private SettingsForm settings;
    private bool settingsLoading;
    private bool closing;
    private readonly string sourceDirectory;
    private long shortcutId;
    private string lastCombo;
    private long lastPress;
    private int repeatCount;
    private long demoId;
    private long pendingId;
    private uint clipboardBaseline;
    private long clipboardDeadline;
    private long clipboardTimestamp;
    private int clipboardAttempts;
    private bool readingClipboard;
    private long hudHideDeadline;

    internal KeyPulseContext(int showSettingsMessage)
    {
        sourceDirectory = FindSource();
        store = new ConfigStore(json);
        hud = new HudForm();
        try
        {
            input = new InputWindow(showSettingsMessage, ShowSettings, HandleShortcut, ClipboardUpdated);
            icon = CreateTrayIcon();
            enabledItem = new ToolStripMenuItem("开启/暂停显示", null, (sender, args) => ChangeFromTray("enabled", !Flag("enabled")));
            loginItem = new ToolStripMenuItem("开机自动启动", null, (sender, args) => ChangeFromTray("launchAtLogin", !Flag("launchAtLogin")));
            menu.Items.AddRange(new ToolStripItem[] {
                enabledItem,
                new ToolStripMenuItem("偏好设置...", null, (sender, args) => ShowSettings()),
                new ToolStripMenuItem("测试 Ctrl+C 反馈", null, (sender, args) => TestShortcut("copy")),
                new ToolStripSeparator(),
                PresetMenu("大小调节", "scale", new[] { "小 (80%)", "标准 (100%)", "偏大 (120%)", "特大 (140%)" },
                           new[] { 0.8, 1.0, 1.2, 1.4 }),
                PresetMenu("音量调节", "soundVolume", new[] { "静音 (0%)", "轻柔 (25%)", "适中 (50%)", "清晰 (80%)" },
                           new[] { 0.0, 0.25, 0.5, 0.8 }),
                new ToolStripSeparator(),
                loginItem,
                new ToolStripMenuItem("退出 KeyPulse", null, (sender, args) => ExitThread())
            });
            menu.Opening += (sender, args) => RefreshTray();
            tray.Icon = icon;
            tray.Text = "KeyPulse — 实时快捷键反馈";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (sender, args) => { if (args.Button == MouseButtons.Left) ShowSettings(); };
            tray.Visible = true;

            hideHud.Tick += (sender, args) => {
                hideHud.Stop();
                hudHideDeadline = 0;
                hud.Hide();
            };
            clipboardTimeout.Tick += (sender, args) => ClipboardTimedOut();
            clipboardRetry.Tick += (sender, args) => ReadClipboard();
            demoTimer.Tick += (sender, args) => FinishDemo();
            SetInputOptions();
            hud.Position(store.Current, false);
            hud.BeginInvoke((Action)Start);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static string FindSource()
    {
        string executableDirectory = Path.GetDirectoryName(Application.ExecutablePath);
        string[] candidates = { Path.Combine(executableDirectory, "src"), Path.GetFullPath(Path.Combine(executableDirectory, "..", "src")) };
        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "hud", "index.html")) &&
                File.Exists(Path.Combine(candidate, "settings", "index.html")) &&
                File.Exists(Path.Combine(candidate, "bridge.js"))) return candidate;
        }
        throw new DirectoryNotFoundException("找不到 KeyPulse 的 src 界面文件。");
    }

    private Task<CoreWebView2Environment> GetEnvironment()
    {
        if (environment == null)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyPulse", "WebView2");
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            environment = CoreWebView2Environment.CreateAsync(null, path, options);
        }
        return environment;
    }

    private async void Start()
    {
        try
        {
            var sharedEnvironment = await GetEnvironment();
            if (closing) return;
            await LoadPage(hud.Page, sharedEnvironment);
        }
        catch (Exception error)
        {
            if (closing) return;
            ReportError("HUD 启动失败", error);
            ExitThread();
            return;
        }

        if (closing) return;
        try { ConfigStore.SetLoginItem(Flag("launchAtLogin")); }
        catch (Exception error) { ReportError("无法同步开机启动设置", error); }
    }

    private Task LoadPage(BrowserPage page, CoreWebView2Environment sharedEnvironment)
    {
        return page.Initialize(sharedEnvironment, sourceDirectory, ReceiveMessage,
                               () => Publish(page, "config-changed", store.Current));
    }

    private async void ShowSettings()
    {
        if (closing) return;
        if (settings == null) settings = new SettingsForm();
        SettingsForm window = settings;
        window.Show();
        if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
        window.Activate();
        if (settingsLoading || window.Page.View.CoreWebView2 != null) return;
        settingsLoading = true;
        try
        {
            var sharedEnvironment = await GetEnvironment();
            if (!closing) await LoadPage(window.Page, sharedEnvironment);
        }
        catch (Exception error)
        {
            if (closing) return;
            settings = null;
            window.Dispose();
            ReportError("无法打开偏好设置", error);
        }
        finally
        {
            settingsLoading = false;
        }
    }

    private void ReceiveMessage(BrowserPage page, string rawJson)
    {
        if (closing) return;
        Dictionary<string, object> message;
        try
        {
            object payload = json.DeserializeObject(rawJson);
            // bridge.js posts a JSON string; WebMessageAsJson wraps it in a JSON string literal.
            if (payload is string) payload = json.DeserializeObject((string)payload);
            message = payload as Dictionary<string, object>;
        }
        catch (ArgumentException) { return; }
        catch (InvalidOperationException) { return; }
        if (message == null) return;

        object methodValue, type, id, list;
        if (!message.TryGetValue("method", out methodValue) || !message.TryGetValue("type", out type)) return;
        string method = methodValue as string;
        object[] args = message.TryGetValue("args", out list) ? list as object[] : null;
        object first = args != null && args.Length > 0 ? args[0] : null;
        if (Object.Equals(type, "send") && method == "testShortcut") TestShortcut(first as string);
        if (!Object.Equals(type, "invoke") || !message.TryGetValue("id", out id) || !(id is int || id is long)) return;

        try
        {
            switch (method)
            {
                case "getConfig": break;
                case "updateConfig":
                    ApplyConfig(first as Dictionary<string, object>, false);
                    break;
                case "resetConfig":
                    ApplyConfig(null, true);
                    break;
                default: throw new ArgumentException("未知的 KeyPulse 调用。");
            }
            page.Post(json.Serialize(new { type = "response", id = id, result = store.Current }));
        }
        catch (Exception error)
        {
            page.Post(json.Serialize(new { type = "response", id = id, error = error.Message }));
        }
    }

    private void ApplyConfig(Dictionary<string, object> partial, bool reset)
    {
        Dictionary<string, object> before = store.Current;
        store.Save(partial, reset);
        SetInputOptions();
        if (!Flag("enabled") || !Flag("clipboardConfirm")) CancelClipboard();
        if (!Flag("enabled"))
        {
            hideHud.Stop();
            hudHideDeadline = 0;
            hud.Hide();
        }
        if (!Equals(before["position"], store.Current["position"]) ||
            !Equals(before["offsetX"], store.Current["offsetX"]) || !Equals(before["offsetY"], store.Current["offsetY"]))
            hud.Position(store.Current, false);

        RefreshTray();
        Publish(hud.Page, "config-changed", store.Current);
        if (settings != null) Publish(settings.Page, "config-changed", store.Current);
    }

    private void SetInputOptions()
    {
        input.Enabled = Flag("enabled");
        input.ShowAllKeys = Flag("showAllKeys");
    }

    private bool Flag(string key) { return (bool)store.Current[key]; }

    private void Publish(BrowserPage page, string channel, object payload)
    {
        if (page.Ready) page.Post(json.Serialize(new { type = "event", channel = channel, payload = payload }));
    }

    private void HandleShortcut(KeyPress press)
    {
        if (!Flag("enabled") || !hud.Page.Ready) return;
        string[] keys = press.Names();
        string combo = String.Join("+", keys);
        string action = KeyPress.ActionFor(combo);
        foreach (string ignored in (string[])store.Current["ignoredCombos"])
            if (String.Equals(ignored, combo, StringComparison.OrdinalIgnoreCase)) return;

        var filters = (Dictionary<string, bool>)store.Current["shortcutFilters"];
        bool allowed;
        if (!filters.TryGetValue(action, out allowed))
            allowed = keys.Length == 1 ? !KeyPress.IsStandalone(press.VirtualKey) || filters["function_keys"] : filters["other_combos"];
        if (!allowed) return;

        bool expectClipboard = Flag("clipboardConfirm") && (action == "copy" || action == "cut");
        long id = EmitShortcut(keys, combo, action, press.Timestamp, press.Time, expectClipboard);
        if (!expectClipboard) return;

        CancelClipboard();
        pendingId = id;
        clipboardBaseline = press.ClipboardSequence;
        clipboardDeadline = press.Time + ClipboardWindowMs;
        clipboardTimeout.Interval = (int)Math.Max(1, clipboardDeadline - Clock.ElapsedMilliseconds);
        clipboardTimeout.Start();
    }

    private long EmitShortcut(string[] keys, string combo, string action, long timestamp, long time, bool expectClipboard)
    {
        long elapsed = time - lastPress;
        repeatCount = lastCombo == combo && elapsed >= 0 && elapsed <= RepeatWindowMs ? repeatCount + 1 : 1;
        lastCombo = combo;
        lastPress = time;
        long id = ++shortcutId;
        hud.Position(store.Current, true);
        Publish(hud.Page, "shortcut", new { id = id, keys = keys, combo = combo, action = action,
                                         repeatCount = repeatCount, timestamp = timestamp, expectClipboard = expectClipboard });
        KeepHudVisible(0);
        return id;
    }

    private void KeepHudVisible(int extra)
    {
        if (!hud.Visible) return;
        int duration = (int)Convert.ToDouble(store.Current["durationMs"], CultureInfo.InvariantCulture);
        long now = Clock.ElapsedMilliseconds;
        // Leave time for the renderer's 260 ms exit animation and message delivery.
        hudHideDeadline = Math.Max(hudHideDeadline, now + duration + extra + 350);
        hideHud.Stop();
        hideHud.Interval = (int)(hudHideDeadline - now);
        hideHud.Start();
    }

    private void ClipboardUpdated()
    {
        if (pendingId == 0 || Clock.ElapsedMilliseconds > clipboardDeadline) return;
        clipboardTimestamp = Timestamp();
        ReadClipboard();
    }

    private async void ReadClipboard()
    {
        clipboardRetry.Stop();
        if (closing || readingClipboard || pendingId == 0 || Clock.ElapsedMilliseconds > clipboardDeadline) return;
        long id = pendingId;
        long timestamp = clipboardTimestamp;
        bool showPreview = Flag("showClipboardPreview");
        uint sequence = 0;
        ClipboardContent content;
        readingClipboard = true;
        try
        {
            // A delayed clipboard owner can block GetClipboardData. Keep that work off the UI thread.
            content = await Task.Run(() => ClipboardContent.Read(showPreview, out sequence));
        }
        catch (ArgumentException) { content = null; }
        catch (ExternalException) { content = null; }
        finally { readingClipboard = false; }

        if (closing || pendingId == 0 || Clock.ElapsedMilliseconds > clipboardDeadline) return;
        if (id != pendingId)
        {
            if (clipboardTimestamp != 0) ReadClipboard();
            return;
        }
        if (content == null && ++clipboardAttempts < ClipboardRetryLimit)
        {
            clipboardRetry.Start();
            return;
        }
        // The sequence can advance during the read when an owner renders data on demand.
        if (sequence == 0 || sequence == clipboardBaseline)
        {
            if (timestamp != clipboardTimestamp) ReadClipboard();
            return;
        }
        CancelClipboard();
        ConfirmClipboard(id, content ?? ClipboardContent.Other(), timestamp);
    }

    private void ConfirmClipboard(long id, ClipboardContent content, long timestamp)
    {
        Publish(hud.Page, "clipboard-confirmed", new {
            shortcutId = id, kind = content.Kind, summary = content.Summary,
            preview = Flag("showClipboardPreview") ? content.Preview : "", timestamp = timestamp
        });
        KeepHudVisible(450);
    }

    private void ClipboardTimedOut()
    {
        // Timer delivery is coarse; a tick can occur just before the deadline.
        long remaining = clipboardDeadline - Clock.ElapsedMilliseconds;
        if (pendingId != 0 && remaining > 0)
        {
            clipboardTimeout.Interval = (int)remaining;
            return;
        }
        long id = pendingId;
        CancelClipboard();
        if (id != 0)
        {
            Publish(hud.Page, "clipboard-unchanged", new { shortcutId = id });
            KeepHudVisible(250);
        }
    }

    private void CancelClipboard()
    {
        pendingId = 0;
        clipboardAttempts = 0;
        clipboardTimestamp = 0;
        clipboardTimeout.Stop();
        clipboardRetry.Stop();
    }

    private void TestShortcut(string kind)
    {
        if (!hud.Page.Ready) return;
        string[] keys;
        switch (kind)
        {
            case "copy": keys = new[] { "Ctrl", "C" }; break;
            case "save": keys = new[] { "Ctrl", "S" }; break;
            case "undo": keys = new[] { "Ctrl", "Z" }; break;
            case "combo": keys = new[] { "Ctrl", "Shift", "P" }; break;
            default: return;
        }
        string combo = String.Join("+", keys);
        bool copy = kind == "copy";
        long id = EmitShortcut(keys, combo, KeyPress.ActionFor(combo), Timestamp(), Clock.ElapsedMilliseconds, copy);
        demoTimer.Stop();
        if (copy)
        {
            demoId = id;
            demoTimer.Start();
        }
    }

    private void FinishDemo()
    {
        demoTimer.Stop();
        ConfirmClipboard(demoId, new ClipboardContent("text", "28 字", "KeyPulse 实时快捷键反馈已就绪 ✨"), Timestamp());
    }

    internal static long Timestamp()
    {
        return (DateTime.UtcNow.Ticks - 621355968000000000L) / TimeSpan.TicksPerMillisecond;
    }

    internal static long ElapsedMilliseconds { get { return Clock.ElapsedMilliseconds; } }

    private ToolStripMenuItem PresetMenu(string title, string field, string[] labels, double[] values)
    {
        var category = new ToolStripMenuItem(title) { Tag = field };
        for (int index = 0; index < labels.Length; index++)
        {
            double value = values[index];
            category.DropDownItems.Add(new ToolStripMenuItem(labels[index], null,
                (sender, args) => ChangeFromTray(field, value)) { Tag = value });
        }
        return category;
    }

    private void RefreshTray()
    {
        enabledItem.Checked = Flag("enabled");
        loginItem.Checked = Flag("launchAtLogin");
        foreach (ToolStripItem item in menu.Items)
        {
            var category = item as ToolStripMenuItem;
            if (category == null || !(category.Tag is string)) continue;
            double value = Convert.ToDouble(store.Current[(string)category.Tag], CultureInfo.InvariantCulture);
            foreach (ToolStripMenuItem preset in category.DropDownItems)
                preset.Checked = Math.Abs((double)preset.Tag - value) < 0.0001;
        }
    }

    private void ChangeFromTray(string key, object value)
    {
        try { ApplyConfig(new Dictionary<string, object> { { key, value } }, false); }
        catch (Exception error) { ReportError("无法保存偏好设置", error); }
    }

    private static void ReportError(string title, Exception error)
    {
        MessageBox.Show(title + Environment.NewLine + error.Message, "KeyPulse", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static Icon CreateTrayIcon()
    {
        using (var bitmap = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (var outline = new GraphicsPath())
        using (var fill = new LinearGradientBrush(new Rectangle(1, 1, 30, 30), Color.FromArgb(29, 39, 49),
                                                  Color.FromArgb(15, 20, 27), LinearGradientMode.Vertical))
        using (var pulse = new Pen(Color.FromArgb(109, 225, 175), 2.7f))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            outline.AddArc(1, 1, 14, 14, 180, 90);
            outline.AddArc(17, 1, 14, 14, 270, 90);
            outline.AddArc(17, 17, 14, 14, 0, 90);
            outline.AddArc(1, 17, 14, 14, 90, 90);
            outline.CloseFigure();
            graphics.FillPath(fill, outline);
            pulse.StartCap = LineCap.Round;
            pulse.EndCap = LineCap.Round;
            pulse.LineJoin = LineJoin.Round;
            graphics.DrawLines(pulse, new[] { new Point(6, 17), new Point(10, 17), new Point(14, 10),
                                              new Point(18, 22), new Point(21, 15), new Point(26, 15) });
            IntPtr handle = bitmap.GetHicon();
            try
            {
                using (Icon borrowed = Icon.FromHandle(handle)) return (Icon)borrowed.Clone();
            }
            finally { NativeMethods.DestroyIcon(handle); }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closing)
        {
            closing = true;
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            if (icon != null) icon.Dispose();
            hideHud.Dispose();
            clipboardTimeout.Dispose();
            clipboardRetry.Dispose();
            demoTimer.Dispose();
            if (input != null) input.Dispose();
            if (settings != null) settings.Dispose();
            hud.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class InputWindow : NativeWindow, IDisposable
{
    private const int KeyboardHook = 13;
    private const int ClipboardUpdate = 0x031D;
    private const int DispatchShortcut = 0x8001;
    private readonly int showSettingsMessage;
    private readonly Action showSettings;
    private readonly Action<KeyPress> shortcut;
    private readonly Action clipboardUpdated;
    private readonly NativeMethods.HookProc callback;
    private readonly HashSet<uint> pressed = new HashSet<uint>();
    private readonly Queue<KeyPress> queue = new Queue<KeyPress>();
    private readonly IntPtr hook;

    internal InputWindow(int showSettingsMessage, Action showSettings, Action<KeyPress> shortcut, Action clipboardUpdated)
    {
        this.showSettingsMessage = showSettingsMessage;
        this.showSettings = showSettings;
        this.shortcut = shortcut;
        this.clipboardUpdated = clipboardUpdated;
        callback = OnKeyboard;
        CreateHandle(new CreateParams { Caption = KeyPulse.WindowName });
        if (!NativeMethods.AddClipboardFormatListener(Handle))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error(), "无法注册剪贴板监听。");
            DestroyHandle();
            throw error;
        }
        hook = NativeMethods.SetWindowsHookEx(KeyboardHook, callback, NativeMethods.GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero)
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error(), "无法安装键盘钩子。");
            Dispose();
            throw error;
        }
    }

    internal bool Enabled { get; set; }
    internal bool ShowAllKeys { get; set; }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == showSettingsMessage)
        {
            showSettings();
            return;
        }
        if (message.Msg == ClipboardUpdate)
        {
            clipboardUpdated();
            return;
        }
        if (message.Msg == DispatchShortcut)
        {
            if (queue.Count != 0) shortcut(queue.Dequeue());
            return;
        }
        base.WndProc(ref message);
    }

    private IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == 0)
        {
            int message = wParam.ToInt32();
            var key = (NativeMethods.KeyboardData)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KeyboardData));
            if (!KeyPress.IsModifier(key.VirtualKey))
            {
                // Scan code plus the extended bit distinguishes the keypad from navigation keys.
                uint identity = key.ScanCode == 0 ? key.VirtualKey : 0x100u + (key.ScanCode << 1) + (key.Flags & 1u);
                if (message == 0x0101 || message == 0x0105) pressed.Remove(identity);
                if ((message == 0x0100 || message == 0x0104) && pressed.Add(identity) && Enabled)
                    QueueShortcut(key.VirtualKey);
            }
        }
        return NativeMethods.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private void QueueShortcut(uint key)
    {
        bool ctrl = IsDown(0xA2) || IsDown(0xA3);
        bool alt = IsDown(0xA4) || IsDown(0xA5);
        bool win = IsDown(0x5B) || IsDown(0x5C);
        if (!ShowAllKeys && !ctrl && !alt && !win && !KeyPress.IsStandalone(key)) return;

        bool shift = IsDown(0xA0) || IsDown(0xA1);
        uint sequence = ctrl && !shift && !alt && !win && (key == 'C' || key == 'X')
            ? NativeMethods.GetClipboardSequenceNumber() : 0;
        // Dispatch UI work and clipboard reads outside the low-level hook callback.
        if (NativeMethods.PostMessage(Handle, DispatchShortcut, IntPtr.Zero, IntPtr.Zero))
            queue.Enqueue(new KeyPress {
                VirtualKey = key, Ctrl = ctrl, Shift = shift, Alt = alt, Win = win,
                Timestamp = KeyPulseContext.Timestamp(), Time = KeyPulseContext.ElapsedMilliseconds, ClipboardSequence = sequence
            });
    }

    private static bool IsDown(int key) { return (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0; }

    public void Dispose()
    {
        if (Handle == IntPtr.Zero) return;
        if (hook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(hook);
        NativeMethods.RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }
}

internal struct KeyPress
{
    internal uint VirtualKey;
    internal bool Ctrl, Shift, Alt, Win;
    internal long Timestamp, Time;
    internal uint ClipboardSequence;

    internal string[] Names()
    {
        var keys = new List<string>(5);
        if (Ctrl) keys.Add("Ctrl");
        if (Shift) keys.Add("Shift");
        if (Alt) keys.Add("Alt");
        if (Win) keys.Add("Win");
        keys.Add(Name(VirtualKey, Shift));
        return keys.ToArray();
    }

    internal static bool IsModifier(uint key)
    {
        return (key >= 0x10 && key <= 0x12) || (key >= 0xA0 && key <= 0xA5) || key == 0x5B || key == 0x5C;
    }

    internal static bool IsStandalone(uint key)
    {
        return (key >= 0x70 && key <= 0x7B) || key == 0x2C || key == 0x13 || key == 0x2D;
    }

    private static string Name(uint key, bool shift)
    {
        if ((key >= '0' && key <= '9') || (key >= 'A' && key <= 'Z')) return ((char)key).ToString();
        if (key >= 0x60 && key <= 0x69) return (key - 0x60).ToString(CultureInfo.InvariantCulture);
        if (key >= 0x70 && key <= 0x87) return "F" + (key - 0x6F).ToString(CultureInfo.InvariantCulture);

        switch (key)
        {
            case 0x08: return "Backspace";
            case 0x09: return "Tab";
            case 0x0D: return "Enter";
            case 0x13: return "Pause";
            case 0x14: return "CapsLock";
            case 0x1B: return "Esc";
            case 0x20: return "Space";
            case 0x21: return "PageUp";
            case 0x22: return "PageDown";
            case 0x23: return "End";
            case 0x24: return "Home";
            case 0x25: return "←";
            case 0x26: return "↑";
            case 0x27: return "→";
            case 0x28: return "↓";
            case 0x2C: return "PrtSc";
            case 0x2D: return "Insert";
            case 0x2E: return "Delete";
            case 0x5D: return "Menu";
            case 0x6A: return "*";
            case 0x6B: return "+";
            case 0x6C: return ",";
            case 0x6D: return "-";
            case 0x6E: return ".";
            case 0x6F: return "/";
            case 0x90: return "NumLock";
            case 0x91: return "ScrollLock";
            case 0xBA: return ";";
            case 0xBB: return shift ? "+" : "=";
            case 0xBC: return ",";
            case 0xBD: return "-";
            case 0xBE: return ".";
            case 0xBF: return "/";
            case 0xC0: return "`";
            case 0xDB: return "[";
            case 0xDC:
            case 0xE2: return "\\";
            case 0xDD: return "]";
            case 0xDE: return "'";
            default: return ((Keys)key).ToString();
        }
    }

    internal static string ActionFor(string combo)
    {
        switch (combo)
        {
            case "Ctrl+C": return "copy";
            case "Ctrl+X": return "cut";
            case "Ctrl+V": return "paste";
            case "Ctrl+Z": return "undo";
            case "Ctrl+Y":
            case "Ctrl+Shift+Z": return "redo";
            case "Ctrl+S":
            case "Ctrl+Shift+S": return "save";
            case "Ctrl+A": return "select_all";
            case "Ctrl+F": return "find";
            case "Ctrl+W":
            case "Alt+F4": return "close";
            case "Shift+Win+S":
            case "PrtSc": return "screenshot";
            case "Win+V": return "clipboard_history";
            case "Alt+Tab": return "switch_app";
            case "Win+L": return "lock";
            default: return "default";
        }
    }
}

internal sealed class ClipboardContent
{
    internal readonly string Kind, Summary, Preview;

    internal ClipboardContent(string kind, string summary, string preview)
    {
        Kind = kind;
        Summary = summary;
        Preview = preview;
    }

    internal static ClipboardContent Read(bool showPreview, out uint sequence)
    {
        sequence = NativeMethods.GetClipboardSequenceNumber();
        if (!NativeMethods.OpenClipboard(IntPtr.Zero)) return null;
        string text = null;
        Size image = Size.Empty;
        uint? files = null;
        try
        {
            // Windows synthesizes CF_UNICODETEXT for legacy CF_TEXT clipboard owners.
            text = ReadText(NativeMethods.GetClipboardData(13));
            if (text == null)
            {
                image = ReadDib(NativeMethods.GetClipboardData(17)); // CF_DIBV5
                if (image.IsEmpty) image = ReadDib(NativeMethods.GetClipboardData(8)); // CF_DIB
                if (image.IsEmpty)
                {
                    IntPtr handle = NativeMethods.GetClipboardData(2); // CF_BITMAP
                    NativeMethods.BitmapObject bitmap;
                    if (handle != IntPtr.Zero && NativeMethods.GetObject(handle, Marshal.SizeOf(typeof(NativeMethods.BitmapObject)), out bitmap) != 0)
                        image = new Size(bitmap.Width, bitmap.Height);
                }
                if (image.IsEmpty)
                {
                    IntPtr drop = NativeMethods.GetClipboardData(15); // CF_HDROP
                    if (drop != IntPtr.Zero) files = NativeMethods.DragQueryFile(drop, UInt32.MaxValue, IntPtr.Zero, 0);
                }
            }
        }
        finally
        {
            sequence = NativeMethods.GetClipboardSequenceNumber();
            NativeMethods.CloseClipboard();
        }

        if (text != null)
            return new ClipboardContent("text", Number(new StringInfo(text).LengthInTextElements) + " 字", showPreview ? ShortPreview(text) : "");
        if (!image.IsEmpty) return new ClipboardContent("image", Number(image.Width) + "×" + Number(image.Height) + " 图片", "");
        if (files.HasValue) return new ClipboardContent("files", Number(files.Value) + " 个文件", "");
        return Other();
    }

    private static string ReadText(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return null;
        IntPtr address = NativeMethods.GlobalLock(handle);
        if (address == IntPtr.Zero) return null;
        try
        {
            ulong length = NativeMethods.GlobalSize(handle).ToUInt64() / sizeof(char);
            if (length > Int32.MaxValue) return null;
            string text = Marshal.PtrToStringUni(address, (int)length);
            int terminator = text.IndexOf('\0');
            return terminator < 0 ? text : text.Substring(0, terminator);
        }
        finally { NativeMethods.GlobalUnlock(handle); }
    }

    private static Size ReadDib(IntPtr handle)
    {
        if (handle == IntPtr.Zero || NativeMethods.GlobalSize(handle).ToUInt64() < 12) return Size.Empty;
        IntPtr address = NativeMethods.GlobalLock(handle);
        if (address == IntPtr.Zero) return Size.Empty;
        try
        {
            int header = Marshal.ReadInt32(address);
            if (header == 12)
                return new Size((ushort)Marshal.ReadInt16(address, 4), (ushort)Marshal.ReadInt16(address, 6));
            if (header < 40) return Size.Empty;
            int width = Marshal.ReadInt32(address, 4);
            int height = Marshal.ReadInt32(address, 8);
            return width > 0 && height != Int32.MinValue && height != 0 ? new Size(width, Math.Abs(height)) : Size.Empty;
        }
        finally { NativeMethods.GlobalUnlock(handle); }
    }

    private static string ShortPreview(string text)
    {
        string normalized = Regex.Replace(text.Trim(), @"\s+", " ");
        TextElementEnumerator characters = StringInfo.GetTextElementEnumerator(normalized);
        for (int index = 0; characters.MoveNext(); index++)
            if (index == 28) return normalized.Substring(0, characters.ElementIndex) + "…";
        return normalized;
    }

    private static string Number(long number) { return number.ToString(CultureInfo.InvariantCulture); }

    internal static ClipboardContent Other() { return new ClipboardContent("other", "已更新", ""); }
}

internal static class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Margins { internal int Left, Right, Top, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardData
    {
        internal uint VirtualKey, ScanCode, Flags, Time;
        internal UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapObject
    {
        internal int Type, Width, Height, WidthBytes;
        internal ushort Planes, BitsPixel;
        internal IntPtr Bits;
    }

    internal delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr FindWindow(string className, string windowName);
    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")]
    internal static extern bool AllowSetForegroundWindow(uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    internal static extern bool SetLayeredWindowAttributes(IntPtr window, uint color, byte alpha, uint flags);
    [DllImport("dwmapi.dll")]
    internal static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
    [DllImport("user32.dll")]
    internal static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")]
    internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    internal static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll")]
    internal static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    internal static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")]
    internal static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")]
    internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")]
    internal static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")]
    internal static extern bool CloseClipboard();
    [DllImport("user32.dll")]
    internal static extern IntPtr GetClipboardData(uint format);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint DragQueryFile(IntPtr drop, uint index, IntPtr fileName, uint length);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetObject(IntPtr handle, int length, out BitmapObject bitmap);
    [DllImport("kernel32.dll")]
    internal static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")]
    internal static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")]
    internal static extern UIntPtr GlobalSize(IntPtr handle);
}
