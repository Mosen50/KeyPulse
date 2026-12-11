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
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using W = System.Windows;
using Media = System.Windows.Media;
using Color = System.Drawing.Color;
using Pen = System.Drawing.Pen;
using Orientation = System.Windows.Controls.Orientation;
using FormsTimer = System.Windows.Forms.Timer;

internal static class KeyPulse
{
    internal const string WindowName = "KeyPulse.Native.MessageWindow";

    [STAThread]
    private static void Main(string[] args)
    {
        try
        {
            try { NativeMethods.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch (EntryPointNotFoundException) { }

            bool demoCopy = Array.IndexOf(args, "--demo-copy") >= 0;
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
                    using (var context = new KeyPulseContext(showSettings, demoCopy))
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

internal sealed class HudWindow : W.Window
{
    private const double HudWidth = 540;
    private const double HudHeight = 260;
    private const uint NoActivate = 0x0010;
    private const uint NoSize = 0x0001;
    private static readonly IntPtr TopmostWindow = new IntPtr(-1);
    private readonly Grid root = new Grid();
    private readonly StackPanel stack = new StackPanel();
    private readonly List<HudCapsule> entries = new List<HudCapsule>(2);
    private readonly DispatcherTimer timer = new DispatcherTimer();
    private Dictionary<string, object> config;
    private HudPalette palette;
    private string vertical, horizontal;

    internal HudWindow(Dictionary<string, object> config)
    {
        WindowStyle = W.WindowStyle.None;
        AllowsTransparency = true;
        Background = Media.Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = W.ResizeMode.NoResize;
        Width = HudWidth;
        Height = HudHeight;
        UseLayoutRounding = true;
        IsHitTestVisible = false;
        Focusable = false;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);

        stack.Margin = new W.Thickness(18, 14, 18, 20);
        root.Children.Add(stack);
        Content = root;
        SourceInitialized += (sender, args) => {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            const int extendedStyle = -20;
            const long transparent = 0x20, noActivate = 0x08000000, toolWindow = 0x80, topmost = 0x08;
            long styles = NativeMethods.GetWindowLongPtr(handle, extendedStyle).ToInt64();
            NativeMethods.SetWindowLongPtr(handle, extendedStyle,
                new IntPtr(styles | transparent | noActivate | toolWindow | topmost));
            HwndSource.FromHwnd(handle).AddHook(HitTest);
        };
        timer.Tick += (sender, args) => ExpireCapsules();
        UpdateConfig(config);
    }

    private static IntPtr HitTest(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0021 || message == 0x0084) // WM_MOUSEACTIVATE, WM_NCHITTEST
        {
            handled = true;
            return new IntPtr(message == 0x0021 ? 3 : -1); // MA_NOACTIVATE, HTTRANSPARENT
        }
        return IntPtr.Zero;
    }

    internal void UpdateConfig(Dictionary<string, object> next)
    {
        config = next;
        palette = HudPalette.For((string)config["theme"]);
        string[] anchor = ((string)config["position"]).Split('-');
        vertical = anchor[0];
        horizontal = anchor.Length == 2 ? anchor[1] : "center";
        stack.HorizontalAlignment = horizontal == "left" ? W.HorizontalAlignment.Left :
                                    horizontal == "right" ? W.HorizontalAlignment.Right : W.HorizontalAlignment.Center;
        stack.VerticalAlignment = vertical == "top" ? W.VerticalAlignment.Top :
                                  vertical == "bottom" ? W.VerticalAlignment.Bottom : W.VerticalAlignment.Center;
        double scale = Convert.ToDouble(config["scale"], CultureInfo.InvariantCulture);
        stack.LayoutTransform = new ScaleTransform(scale, scale);
        root.Opacity = Convert.ToDouble(config["opacity"], CultureInfo.InvariantCulture);

        foreach (HudCapsule entry in entries)
        {
            if (entry.State == ClipboardFeedback.Pending && !(bool)config["clipboardConfirm"] && !entry.Demo)
                entry.State = ClipboardFeedback.None;
            entry.Paint(config, palette, false);
        }
        UpdateStack();
        if (IsVisible) Position();
        ExpireCapsules();
    }

    internal void Push(long id, string[] keys, string combo, string action, int repeatCount, bool pending, bool demo)
    {
        HudCapsule entry = entries.Count == 0 ? null : entries[entries.Count - 1];
        bool repeat = entry != null && !entry.Leaving && entry.Combo == combo && repeatCount > 1;
        if (!repeat)
        {
            if (entries.Count == 2)
            {
                int index = entries.FindIndex(item => item.Leaving);
                entries.RemoveAt(index < 0 ? 0 : index);
            }
            entry = new HudCapsule(keys, combo, action);
            entries.Add(entry);
        }

        entry.Id = id;
        entry.Demo = demo;
        entry.RepeatCount = repeatCount;
        entry.State = pending ? ClipboardFeedback.Pending : ClipboardFeedback.None;
        entry.Clipboard = null;
        entry.RefreshDeadline(0);
        entry.Paint(config, palette, false);
        UpdateStack();
        Position();
        if (!IsVisible) Show();
        double direction = vertical == "top" ? -1 : 1;
        if (repeat) entry.Bounce(direction);
        else entry.Enter(direction);
        ScheduleExpiry();
    }

    internal bool SetClipboardFeedback(long id, ClipboardFeedback state, ClipboardContent content)
    {
        HudCapsule entry = entries.Find(item => item.Id == id && !item.Leaving);
        if (entry == null) return false;
        entry.State = state;
        entry.Clipboard = content;
        entry.RefreshDeadline(state == ClipboardFeedback.Confirmed ? 450 : 250);
        entry.Paint(config, palette, state == ClipboardFeedback.Confirmed);
        ScheduleExpiry();
        return true;
    }

    private void UpdateStack()
    {
        stack.Children.Clear();
        for (int index = 0; index < entries.Count; index++)
        {
            HudCapsule entry = entries[vertical == "top" ? entries.Count - index - 1 : index];
            entry.HorizontalAlignment = stack.HorizontalAlignment;
            entry.Margin = new W.Thickness(0, index == 0 ? 0 : 7, 0, 0);
            entry.SetSecondary(entry != entries[entries.Count - 1]);
            stack.Children.Add(entry);
        }
    }

    private long Deadline(HudCapsule entry)
    {
        int duration = Convert.ToInt32(config["durationMs"], CultureInfo.InvariantCulture);
        return entry.Leaving ? entry.ExitAt : entry.RefreshedAt + duration + entry.ExtraDuration;
    }

    private void ScheduleExpiry()
    {
        timer.Stop();
        if (entries.Count == 0)
        {
            Hide();
            return;
        }

        long deadline = Int64.MaxValue;
        foreach (HudCapsule entry in entries) deadline = Math.Min(deadline, Deadline(entry));
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, deadline - KeyPulseContext.ElapsedMilliseconds));
        timer.Start();
    }

    private void ExpireCapsules()
    {
        long now = KeyPulseContext.ElapsedMilliseconds;
        bool removed = false;
        for (int index = entries.Count - 1; index >= 0; index--)
        {
            HudCapsule entry = entries[index];
            if (now < Deadline(entry)) continue;
            if (entry.Leaving)
            {
                entries.RemoveAt(index);
                removed = true;
            }
            else entry.Exit(now, vertical == "top" ? -1 : 1);
        }
        if (removed) UpdateStack();
        ScheduleExpiry();
    }

    internal void Clear()
    {
        timer.Stop();
        entries.Clear();
        stack.Children.Clear();
        Hide();
    }

    protected override void OnClosed(EventArgs args)
    {
        timer.Stop();
        base.OnClosed(args);
    }

    private void Position()
    {
        Screen screen = Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        Rectangle area = screen.WorkingArea;
        IntPtr handle = new WindowInteropHelper(this).EnsureHandle();

        // Cross onto the target monitor first so WPF's transform uses that monitor's DPI.
        if (Screen.FromHandle(handle).DeviceName != screen.DeviceName)
            NativeMethods.SetWindowPos(handle, TopmostWindow, area.Left, area.Top, 0, 0, NoActivate | NoSize);

        W.PresentationSource source = W.PresentationSource.FromVisual(this);
        Media.Matrix fromDevice;
        if (source != null && source.CompositionTarget != null)
        {
            fromDevice = source.CompositionTarget.TransformFromDevice;
        }
        else
        {
            double dpiScale = 1.0;
            using (Graphics g = Graphics.FromHwnd(handle))
                if (g.DpiX > 0) dpiScale = g.DpiX / 96.0;
            fromDevice = new Media.Matrix(1.0 / dpiScale, 0, 0, 1.0 / dpiScale, 0, 0);
        }
        W.Point origin = fromDevice.Transform(new W.Point(area.Left, area.Top));
        W.Point end = fromDevice.Transform(new W.Point(area.Right, area.Bottom));
        double width = Math.Min(HudWidth, end.X - origin.X);
        double height = Math.Min(HudHeight, end.Y - origin.Y);
        double x = origin.X + Anchor(horizontal, end.X - origin.X - width, (int)config["offsetX"]);
        double y = origin.Y + Anchor(vertical, end.Y - origin.Y - height, (int)config["offsetY"]);

        Media.Matrix toDevice = fromDevice;
        toDevice.Invert();
        W.Point pixel = toDevice.Transform(new W.Point(x, y));
        W.Vector size = toDevice.Transform(new W.Vector(width, height));
        int pixelWidth = Math.Min(area.Width, (int)Math.Round(size.X));
        int pixelHeight = Math.Min(area.Height, (int)Math.Round(size.Y));
        int left = Math.Max(area.Left, Math.Min(area.Right - pixelWidth, (int)Math.Round(pixel.X)));
        int top = Math.Max(area.Top, Math.Min(area.Bottom - pixelHeight, (int)Math.Round(pixel.Y)));
        NativeMethods.SetWindowPos(handle, TopmostWindow, left, top, pixelWidth, pixelHeight, NoActivate);
    }

    private static double Anchor(string anchor, double space, int offset)
    {
        double position = space / 2;
        if (anchor == "left" || anchor == "top") position = 0;
        if (anchor == "right" || anchor == "bottom") position = space;
        return Math.Max(0, Math.Min(space, position + offset));
    }
}

internal enum ClipboardFeedback { None, Pending, Confirmed, Unchanged }

internal sealed class HudCapsule : Grid
{
    private const int ExitDuration = 230;
    private static readonly Media.FontFamily HudFont = new Media.FontFamily("Segoe UI Variable Display, Segoe UI");
    private static readonly Media.Geometry CheckMark = Media.Geometry.Parse("M 2 7 L 5 10 L 11 3");
    private static readonly Dictionary<string, string> ActionLabels = new Dictionary<string, string> {
        { "copy", "复制" }, { "cut", "剪切" }, { "paste", "粘贴" }, { "undo", "撤销" },
        { "redo", "重做" }, { "save", "保存" }, { "select_all", "全选" }, { "find", "查找" },
        { "close", "关闭" }, { "screenshot", "截图" }, { "clipboard_history", "剪贴板" },
        { "switch_app", "切换窗口" }, { "lock", "锁屏" }
    };
    private readonly Grid face = new Grid();
    private readonly ScaleTransform scale = new ScaleTransform(1, 1);
    private readonly TranslateTransform shift = new TranslateTransform();
    private readonly string[] keys;
    private readonly string action;
    private Border badge;

    internal HudCapsule(string[] keys, string combo, string action)
    {
        this.keys = keys;
        this.action = action;
        Combo = combo;
        MaxWidth = 440;
        RenderTransformOrigin = new W.Point(0.5, 0.5);
        RenderTransform = new TransformGroup { Children = { scale, shift } };
        Children.Add(face);
    }

    internal readonly string Combo;
    internal long Id, RefreshedAt, ExitAt;
    internal int RepeatCount, ExtraDuration;
    internal bool Demo;
    internal ClipboardFeedback State;
    internal ClipboardContent Clipboard;
    internal bool Leaving { get { return ExitAt != 0; } }

    internal void RefreshDeadline(int extra)
    {
        RefreshedAt = KeyPulseContext.ElapsedMilliseconds;
        ExtraDuration = extra;
    }

    internal void SetSecondary(bool secondary) { face.Opacity = secondary ? 0.72 : 1; }

    internal void Paint(Dictionary<string, object> config, HudPalette palette, bool expandPreview)
    {
        face.Children.Clear();
        badge = null;
        double radius = (int)config["borderRadius"];
        double intensity = Convert.ToDouble(config["glassIntensity"], CultureInfo.InvariantCulture);
        string density = (string)config["density"];
        double padding = density == "compact" ? 6 : density == "spacious" ? 9 : 8;
        var corners = new W.CornerRadius(radius);

        Media.Brush fill = palette.Fill;
        if (palette.Liquid)
            fill = HudPalette.Gradient(new W.Point(0.1, 0), new W.Point(0.8, 1),
                HudPalette.Fade(palette.SurfaceTop, 0.80 + intensity * 0.20),
                HudPalette.Fade(palette.SurfaceMiddle, 0.82 + intensity * 0.18), palette.SurfaceBottom);
        var shadow = new Border {
            CornerRadius = corners, Background = fill,
            Effect = new DropShadowEffect {
                Color = HudPalette.Hex(0xff0a1324), BlurRadius = 26, ShadowDepth = 8,
                Direction = 270, Opacity = palette.Light ? 0.38 : 0.54,
                RenderingBias = RenderingBias.Performance
            }
        };
        face.Children.Add(shadow);
        face.Children.Add(new Border { CornerRadius = corners, Background = fill });

        if (palette.Liquid)
        {
            // Seamless single-layer convex optical dome sheen + subtle caustic glow (no mid-capsule seam)
            var dome = new Border {
                CornerRadius = corners,
                Margin = new W.Thickness(1.4),
                Background = HudPalette.Gradient(new W.Point(0.2, 0), new W.Point(0.8, 1),
                    HudPalette.Fade(HudPalette.Hex(palette.Light ? 0x99ffffffu : 0x42ffffffu), intensity),
                    HudPalette.Fade(HudPalette.Hex(palette.Light ? 0x26ffffffu : 0x10ffffffu), intensity),
                    HudPalette.Hex(0x00ffffffu),
                    HudPalette.Fade(HudPalette.Hex(palette.Light ? 0x247dd3fcu : 0x227dd3fcu), intensity))
            };
            face.Children.Add(dome);
        }

        Media.Brush outline = palette.Outline;
        if (palette.Liquid)
            outline = HudPalette.Gradient(new W.Point(0, 0), new W.Point(1, 1),
                HudPalette.Fade(HudPalette.Hex(0xffffffff), intensity),
                HudPalette.Fade(HudPalette.Hex(0xff7dd3fc), intensity),
                HudPalette.Fade(HudPalette.Hex(0x75ffffff), intensity),
                HudPalette.Fade(HudPalette.Hex(0xffc4b5fd), intensity),
                HudPalette.Fade(HudPalette.Hex(0xfff5fbff), intensity));
        if (State == ClipboardFeedback.Confirmed)
            outline = HudPalette.Gradient(new W.Point(0, 0), new W.Point(1, 1),
                HudPalette.Hex(0xff34d399), HudPalette.Hex(0xff059669), HudPalette.Hex(0xff34d399));
        if (State == ClipboardFeedback.Unchanged) outline = HudPalette.Solid(0xc9e7a858);
        face.Children.Add(new Border {
            CornerRadius = corners, BorderBrush = outline,
            BorderThickness = new W.Thickness(palette.Liquid ? 1.5 : 1)
        });

        var body = new StackPanel { Margin = new W.Thickness(padding + 3, padding, padding + 3, padding) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = W.HorizontalAlignment.Center };
        for (int index = 0; index < keys.Length; index++)
        {
            if (index != 0) row.Children.Add(new Border {
                Margin = new W.Thickness(3, 0, 3, 0),
                VerticalAlignment = W.VerticalAlignment.Center,
                Child = Text("+", 11, palette.Muted)
            });
            row.Children.Add(Keycap(keys[index], index < keys.Length - 1, density, palette));
        }

        string actionLabel;
        ActionLabels.TryGetValue(action, out actionLabel);
        if (State != ClipboardFeedback.None || ((bool)config["showActionLabel"] && actionLabel != null))
            row.Children.Add(StatusPill(actionLabel, (bool)config["showActionLabel"], palette));
        if ((bool)config["showRepeatBadge"] && RepeatCount > 1)
        {
            badge = Pill(Text("×" + RepeatCount.ToString(CultureInfo.InvariantCulture), 11.5, HudPalette.Solid(0xffffffff)),
                         HudPalette.Gradient(new W.Point(0, 0), new W.Point(1, 1), HudPalette.Hex(0xff6366f1), HudPalette.Hex(0xff8b5cf6)),
                         HudPalette.Solid(0x66a5b4fc));
            row.Children.Add(badge);
        }
        body.Children.Add(row);

        if ((bool)config["showClipboardPreview"] && Clipboard != null && !String.IsNullOrEmpty(Clipboard.Preview))
        {
            var preview = Text("“" + Clipboard.Preview + "”", 11.5, palette.Muted);
            preview.TextTrimming = W.TextTrimming.CharacterEllipsis;
            var reveal = new Border {
                Height = 20, ClipToBounds = true, Padding = new W.Thickness(2, 4, 2, 0),
                Child = preview
            };
            body.Children.Add(reveal);
            if (expandPreview)
            {
                reveal.BeginAnimation(HeightProperty, new DoubleAnimation(0, 20, TimeSpan.FromMilliseconds(180)) {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
                reveal.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            }
        }
        face.Children.Add(body);
    }

    private static Border Keycap(string key, bool modifier, string density, HudPalette palette)
    {
        double height = density == "compact" ? 26 : 30;
        var keyText = Text(key, modifier ? 11.5 : 13, modifier ? palette.ModifierText : palette.Text);
        keyText.HorizontalAlignment = W.HorizontalAlignment.Center;
        var keyFace = new Border {
            CornerRadius = new W.CornerRadius(9),
            Margin = new W.Thickness(0, 0, 0, 2),
            Padding = new W.Thickness(density == "spacious" ? 7 : 5, 0, density == "spacious" ? 7 : 5, 0),
            Background = modifier ? palette.ModifierFace : palette.KeyFace,
            BorderBrush = palette.KeyEdge, BorderThickness = new W.Thickness(1, 1, 1, 0.5),
            Child = keyText
        };
        return new Border {
            CornerRadius = new W.CornerRadius(9),
            Height = height, MinWidth = height + 1, Background = palette.KeyDepth, Child = keyFace
        };
    }

    private Border StatusPill(string actionLabel, bool showActionLabel, HudPalette palette)
    {
        var status = new StackPanel { Orientation = Orientation.Horizontal };
        string label = actionLabel;
        Media.Brush text = palette.Text;
        Media.Brush fill = palette.Pill;
        Media.Brush border = palette.Outline;
        if (State == ClipboardFeedback.Pending)
        {
            var dot = new System.Windows.Shapes.Ellipse {
                Width = 6, Height = 6, Fill = palette.Accent,
                VerticalAlignment = W.VerticalAlignment.Center,
                Margin = new W.Thickness(0, 0, showActionLabel ? 5 : 0, 0)
            };
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(440)) {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            status.Children.Add(dot);
            if (!showActionLabel) label = null;
        }
        else if (State == ClipboardFeedback.Confirmed)
        {
            label = action == "cut" ? "已剪切" : "已复制";
            if (Clipboard != null && !String.IsNullOrEmpty(Clipboard.Summary))
                label += " · " + Clipboard.Summary;
            text = HudPalette.Solid(palette.Light ? 0xff065f46 : 0xffa7f3d0);
            fill = HudPalette.Solid(palette.Light ? 0x88c2f7e2 : 0xa022574b);
            border = HudPalette.Solid(0xbc34d399);
            status.Children.Add(new System.Windows.Shapes.Path {
                Data = CheckMark, Stroke = text, StrokeThickness = 1.7,
                StrokeStartLineCap = Media.PenLineCap.Round, StrokeEndLineCap = Media.PenLineCap.Round,
                StrokeLineJoin = Media.PenLineJoin.Round, Stretch = Stretch.Uniform,
                Width = 12, Height = 12, Margin = new W.Thickness(0, 0, 5, 0),
                VerticalAlignment = W.VerticalAlignment.Center
            });
        }
        else if (State == ClipboardFeedback.Unchanged)
        {
            label = "剪贴板未变化";
            text = HudPalette.Solid(palette.Light ? 0xff784316 : 0xffffdba9);
            fill = HudPalette.Solid(palette.Light ? 0xc5ffedca : 0xc0573b22);
            border = HudPalette.Solid(0xbbe7a858);
        }
        else if (action == "paste" || action == "screenshot" || action == "clipboard_history" || action == "save")
            text = palette.Accent;
        else if (action == "undo" || action == "redo")
            text = HudPalette.Solid(palette.Light ? 0xff784316 : 0xffffdba9);

        if (label != null) status.Children.Add(Text(label, 11.5, text));
        return Pill(status, fill, border);
    }

    private static Border Pill(W.UIElement content, Media.Brush fill, Media.Brush border)
    {
        return new Border {
            VerticalAlignment = W.VerticalAlignment.Center,
            CornerRadius = new W.CornerRadius(12), Padding = new W.Thickness(7, 3, 7, 3),
            Margin = new W.Thickness(6, 0, 0, 0), BorderThickness = new W.Thickness(1),
            BorderBrush = border, Background = fill, Child = content
        };
    }

    private static TextBlock Text(string value, double size, Media.Brush foreground)
    {
        return new TextBlock {
            Text = value, FontFamily = HudFont, FontSize = size, FontWeight = W.FontWeights.SemiBold,
            Foreground = foreground, VerticalAlignment = W.VerticalAlignment.Center
        };
    }

    internal void Enter(double direction)
    {
        var spring = new BackEase { Amplitude = 0.43, EasingMode = EasingMode.EaseOut };
        AnimateScale(0.91, 1, 275, spring);
        shift.BeginAnimation(TranslateTransform.YProperty, Motion(direction * 11, 0, 275, spring));
        BeginAnimation(OpacityProperty, Motion(0, 1, 145, null));
    }

    internal void Bounce(double direction)
    {
        var spring = new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut };
        AnimateScale(0.945, 1, 230, spring);
        shift.BeginAnimation(TranslateTransform.YProperty, Motion(direction * 2, 0, 230, spring));
        if (badge != null)
        {
            var pop = new ScaleTransform(1, 1);
            badge.RenderTransformOrigin = new W.Point(0.5, 0.5);
            badge.RenderTransform = pop;
            pop.BeginAnimation(ScaleTransform.ScaleXProperty, Motion(0.78, 1, 270, spring));
            pop.BeginAnimation(ScaleTransform.ScaleYProperty, Motion(0.78, 1, 270, spring));
        }
    }

    internal void Exit(long now, double direction)
    {
        ExitAt = now + ExitDuration;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        AnimateScale(scale.ScaleX, 0.96, ExitDuration, ease);
        shift.BeginAnimation(TranslateTransform.YProperty, Motion(shift.Y, direction * 8, ExitDuration, ease));
        BeginAnimation(OpacityProperty, Motion(Opacity, 0, ExitDuration, ease));
    }

    private void AnimateScale(double from, double to, int milliseconds, IEasingFunction easing)
    {
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion(from, to, milliseconds, easing));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion(from, to, milliseconds, easing));
    }

    private static DoubleAnimation Motion(double from, double to, int milliseconds, IEasingFunction easing)
    {
        return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = easing };
    }
}

internal sealed class HudPalette
{
    internal readonly bool Light, Liquid;
    internal readonly Media.Color SurfaceTop, SurfaceMiddle, SurfaceBottom;
    internal readonly Media.Brush Fill, Outline, Text, ModifierText, Muted, Accent, KeyFace, ModifierFace, KeyEdge, KeyDepth, Pill;

    private HudPalette(bool light, bool liquid, uint top, uint middle, uint bottom, uint rim, uint accent)
    {
        Light = light;
        Liquid = liquid;
        SurfaceTop = Hex(top);
        SurfaceMiddle = Hex(middle);
        SurfaceBottom = Hex(bottom);
        Fill = Gradient(new W.Point(0, 0), new W.Point(0.7, 1), SurfaceTop, SurfaceMiddle, SurfaceBottom);
        Outline = Solid(rim);
        Accent = Solid(accent);
        Text = Solid(light ? 0xff152336 : 0xfff3f7ff);
        ModifierText = Solid(light ? 0xff394c65 : 0xffcbd8e9);
        Muted = Solid(light ? 0xff45586e : 0xffbccbdf);
        KeyFace = Gradient(new W.Point(0, 0), new W.Point(0, 1),
            Hex(light ? 0xf8ffffff : 0xff425068), Hex(light ? 0xebe1ecfb : 0xff283247));
        ModifierFace = Gradient(new W.Point(0, 0), new W.Point(0, 1),
            Hex(light ? 0xc3f3f8ff : 0xeb2e394e), Hex(light ? 0xc8d4e3f5 : 0xeb202939));
        KeyEdge = Solid(light ? 0xdbffffff : 0x556f8fb4);
        KeyDepth = Solid(light ? 0xb87d92ae : 0xff101724);
        Pill = Solid(light ? 0xbde7effc : 0xa31c293b);
    }

    private static readonly Dictionary<string, HudPalette> Palettes = new Dictionary<string, HudPalette> {
        { "liquid-glass", new HudPalette(true, true, 0xa8f6fbff, 0x90dbeaff, 0xb7eff4ff, 0xc4eef9ff, 0xff075985) },
        { "liquid-glass-dark", new HudPalette(false, true, 0xc14b566f, 0xb3222e45, 0xe51b2137, 0xc48ca4d5, 0xffbae6fd) },
        { "obsidian", new HudPalette(false, false, 0xf12c3746, 0xf0212a38, 0xf6181f2b, 0x748fa7c6, 0xffb6dbff) },
        { "porcelain", new HudPalette(true, false, 0xfffcfdff, 0xf7edf3f6, 0xf7dae6ef, 0xebffffff, 0xff245a7a) },
        { "neon", new HudPalette(false, false, 0xf42e2452, 0xef172840, 0xfb101222, 0xe973dafa, 0xff84f4e8) },
        { "minimal", new HudPalette(false, false, 0xf4202125, 0xf41c1d20, 0xf416171a, 0x70686970, 0xffdbdee4) }
    };

    internal static HudPalette For(string theme) { return Palettes[theme]; }

    internal static Media.Color Hex(uint argb)
    {
        return Media.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    internal static Media.Color Fade(Media.Color color, double opacity)
    {
        color.A = (byte)Math.Round(color.A * opacity);
        return color;
    }

    internal static Media.Brush Solid(uint argb)
    {
        var brush = new SolidColorBrush(Hex(argb));
        brush.Freeze();
        return brush;
    }

    internal static Media.Brush Gradient(W.Point start, W.Point end, params Media.Color[] colors)
    {
        var brush = new Media.LinearGradientBrush { StartPoint = start, EndPoint = end };
        for (int index = 0; index < colors.Length; index++)
            brush.GradientStops.Add(new GradientStop(colors[index], (double)index / (colors.Length - 1)));
        brush.Freeze();
        return brush;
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
    private readonly HudWindow hud;
    private readonly SoundEngine sound = new SoundEngine();
    private readonly InputWindow input;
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

    internal KeyPulseContext(int showSettingsMessage, bool demoCopy)
    {
        sourceDirectory = FindSource();
        store = new ConfigStore(json);
        hud = new HudWindow(store.Current);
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

            clipboardTimeout.Tick += (sender, args) => ClipboardTimedOut();
            clipboardRetry.Tick += (sender, args) => ReadClipboard();
            demoTimer.Tick += (sender, args) => FinishDemo();
            SetInputOptions();
            sound.Configure(store.Current);
            try { ConfigStore.SetLoginItem(Flag("launchAtLogin")); }
            catch { }

            if (demoCopy)
            {
                var startupDemo = new FormsTimer { Interval = 700 };
                startupDemo.Tick += (sender, args) => {
                    startupDemo.Stop();
                    startupDemo.Dispose();
                    if (!closing) TestShortcut("copy");
                };
                startupDemo.Start();
            }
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
            if (File.Exists(Path.Combine(candidate, "settings", "index.html")) &&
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
        store.Save(partial, reset);
        SetInputOptions();
        sound.Configure(store.Current);
        if (!Flag("enabled") || !Flag("clipboardConfirm")) CancelClipboard();
        if (!Flag("enabled")) hud.Clear();
        hud.UpdateConfig(store.Current);

        RefreshTray();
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
        if (!Flag("enabled")) return;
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
        long id = EmitShortcut(keys, combo, action, press.Time, expectClipboard, false);
        if (!expectClipboard) return;

        CancelClipboard();
        pendingId = id;
        clipboardBaseline = press.ClipboardSequence;
        clipboardDeadline = press.Time + ClipboardWindowMs;
        clipboardTimeout.Interval = (int)Math.Max(1, clipboardDeadline - Clock.ElapsedMilliseconds);
        clipboardTimeout.Start();
    }

    private long EmitShortcut(string[] keys, string combo, string action, long time, bool expectClipboard, bool demo)
    {
        long elapsed = time - lastPress;
        repeatCount = lastCombo == combo && elapsed >= 0 && elapsed <= RepeatWindowMs ? repeatCount + 1 : 1;
        lastCombo = combo;
        lastPress = time;
        long id = ++shortcutId;
        sound.PlayShortcut(action);
        hud.Push(id, keys, combo, action, repeatCount, expectClipboard, demo);
        return id;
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
        ConfirmClipboard(id, content ?? ClipboardContent.Other());
    }

    private void ConfirmClipboard(long id, ClipboardContent content)
    {
        if (hud.SetClipboardFeedback(id, ClipboardFeedback.Confirmed, content))
            sound.PlayCopyConfirmed();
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
        if (id != 0 && hud.SetClipboardFeedback(id, ClipboardFeedback.Unchanged, null))
            sound.PlayCopyUnchanged();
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
        long id = EmitShortcut(keys, combo, KeyPress.ActionFor(combo), Clock.ElapsedMilliseconds, copy, true);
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
        ConfirmClipboard(demoId, new ClipboardContent("text", "28 字", "KeyPulse 实时快捷键反馈已就绪 ✨"));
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
        try
        {
            var patch = new Dictionary<string, object> { { key, value } };
            if (key == "soundVolume")
            {
                double vol = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                patch["soundEnabled"] = vol > 0.001;
            }
            ApplyConfig(patch, false);
        }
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
        using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(1, 1, 30, 30), Color.FromArgb(29, 39, 49),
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
            clipboardTimeout.Dispose();
            clipboardRetry.Dispose();
            demoTimer.Dispose();
            sound.Dispose();
            if (input != null) input.Dispose();
            if (settings != null) settings.Dispose();
            hud.Close();
        }
        base.Dispose(disposing);
    }
}

internal sealed class SoundEngine : IDisposable
{
    private const int SampleRate = 44100;
    private bool enabled = true;
    private double volume = 0.35;
    private string style = "soft";
    private GCHandle pinnedBuffer;

    internal void Configure(Dictionary<string, object> config)
    {
        enabled = (bool)config["soundEnabled"];
        volume = Math.Max(0.0, Math.Min(1.0, Convert.ToDouble(config["soundVolume"], CultureInfo.InvariantCulture)));
        style = (string)config["soundStyle"];
    }

    internal void PlayShortcut(string action)
    {
        if (!enabled || volume <= 0.001) return;
        double gain = volume * 0.28;
        if (style == "mechanical") PlayWav(SynthesizeMechanical(gain));
        else if (style == "glass") PlayWav(SynthesizeTone(action == "undo" ? 660 : 784, action == "undo" ? 693 : 823, 0.075, gain * 0.48, true));
        else PlayWav(SynthesizeTone(action == "undo" ? 392 : 466, action == "undo" ? 462 : 550, 0.07, gain * 0.65, false));
    }

    internal void PlayCopyConfirmed()
    {
        if (!enabled || volume <= 0.001) return;
        double gain = volume * 0.26;
        if (style == "glass") PlayWav(SynthesizeChime(783.99, 1174.66, 0.055, 0.24, gain * 0.58));
        else if (style == "mechanical") PlayWav(SynthesizeChime(587.33, 880.0, 0.048, 0.18, gain * 0.62));
        else PlayWav(SynthesizeChime(659.25, 987.77, 0.055, 0.23, gain * 0.6));
    }

    internal void PlayCopyUnchanged()
    {
        if (!enabled || volume <= 0.001) return;
        PlayWav(SynthesizeTone(280, 210, 0.085, volume * 0.14, false));
    }

    private void PlayWav(byte[] wav)
    {
        NativeMethods.PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
        if (pinnedBuffer.IsAllocated) pinnedBuffer.Free();
        pinnedBuffer = GCHandle.Alloc(wav, GCHandleType.Pinned);
        NativeMethods.PlaySound(pinnedBuffer.AddrOfPinnedObject(), IntPtr.Zero, 0x0004 | 0x0001 | 0x0002); // SND_MEMORY | SND_ASYNC | SND_NODEFAULT
    }

    private static byte[] SynthesizeTone(double startFreq, double endFreq, double durationSec, double gain, bool triangle)
    {
        int count = (int)(SampleRate * durationSec);
        short[] samples = new short[count];
        double phase = 0;
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double progress = (double)i / count;
            double freq = startFreq + (endFreq - startFreq) * progress;
            phase += 2.0 * Math.PI * freq / SampleRate;
            double wave = triangle ? (2.0 / Math.PI) * Math.Asin(Math.Sin(phase)) : Math.Sin(phase);
            double env = Math.Min(1.0, t / 0.005) * Math.Exp(-progress * 5.2);
            samples[i] = ClampSample(wave * env * gain);
        }
        return BuildWav(samples);
    }

    private static byte[] SynthesizeChime(double freq1, double freq2, double offsetSec, double totalSec, double gain)
    {
        int count = (int)(SampleRate * totalSec);
        short[] samples = new short[count];
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double s = 0;
            if (t < 0.13)
            {
                double env1 = Math.Min(1.0, t / 0.006) * Math.Exp(-t * 28.0);
                s += Math.Sin(2.0 * Math.PI * freq1 * t) * env1 * 0.85;
            }
            if (t >= offsetSec)
            {
                double t2 = t - offsetSec;
                double env2 = Math.Min(1.0, t2 / 0.007) * Math.Exp(-t2 * 18.0);
                s += Math.Sin(2.0 * Math.PI * freq2 * t2) * env2;
            }
            samples[i] = ClampSample(s * gain);
        }
        return BuildWav(samples);
    }

    private static byte[] SynthesizeMechanical(double gain)
    {
        int count = (int)(SampleRate * 0.048);
        short[] samples = new short[count];
        double phase = 0;
        var rng = new Random(42);
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double progress = (double)i / count;
            double freq = 210.0 - 115.0 * progress;
            phase += 2.0 * Math.PI * freq / SampleRate;
            double thock = (2.0 / Math.PI) * Math.Asin(Math.Sin(phase)) * Math.Min(1.0, t / 0.0025) * Math.Exp(-progress * 6.5);
            double click = t < 0.012 ? (rng.NextDouble() * 2.0 - 1.0) * Math.Exp(-t * 260.0) * 0.45 : 0.0;
            samples[i] = ClampSample((thock * 0.9 + click) * gain);
        }
        return BuildWav(samples);
    }

    private static short ClampSample(double value)
    {
        double clamped = Math.Max(-0.98, Math.Min(0.98, value));
        return (short)(clamped * 32767.0);
    }

    private static byte[] BuildWav(short[] samples)
    {
        int dataBytes = samples.Length * 2;
        byte[] wav = new byte[44 + dataBytes];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0);
        BitConverter.GetBytes(36 + dataBytes).CopyTo(wav, 4);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wav, 8);
        BitConverter.GetBytes(16).CopyTo(wav, 16);
        BitConverter.GetBytes((short)1).CopyTo(wav, 20);
        BitConverter.GetBytes((short)1).CopyTo(wav, 22);
        BitConverter.GetBytes(SampleRate).CopyTo(wav, 24);
        BitConverter.GetBytes(SampleRate * 2).CopyTo(wav, 28);
        BitConverter.GetBytes((short)2).CopyTo(wav, 32);
        BitConverter.GetBytes((short)16).CopyTo(wav, 34);
        Encoding.ASCII.GetBytes("data").CopyTo(wav, 36);
        BitConverter.GetBytes(dataBytes).CopyTo(wav, 40);
        Buffer.BlockCopy(samples, 0, wav, 44, dataBytes);
        return wav;
    }

    public void Dispose()
    {
        NativeMethods.PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
        if (pinnedBuffer.IsAllocated) pinnedBuffer.Free();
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
    [DllImport("user32.dll")]
    internal static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    internal static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    internal static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr newLong);
    [DllImport("winmm.dll")]
    internal static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
    [DllImport("kernel32.dll")]
    internal static extern UIntPtr GlobalSize(IntPtr handle);
}
