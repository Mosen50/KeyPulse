using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

internal sealed class KeyHook
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmClipboardUpdate = 0x031D;
    private const int WmStop = 0x8001;
    private const long UnixEpochTicks = 621355968000000000L;

    private readonly bool allKeys;
    private readonly HookProc keyboardProc;
    private readonly HashSet<uint> pressed = new HashSet<uint>();
    private readonly BlockingCollection<string> output = new BlockingCollection<string>();

    private KeyHook(bool allKeys)
    {
        this.allKeys = allKeys;
        keyboardProc = OnKeyboard;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            new KeyHook(Array.IndexOf(args, "--all-keys") >= 0).Run();
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private void Run()
    {
        using (var window = new ClipboardWindow(output))
        {
            IntPtr hook = SetWindowsHookEx(WhKeyboardLl, keyboardProc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not install the keyboard hook.");

            try
            {
                using (Process process = Process.GetCurrentProcess())
                    WriteLine("{\"type\":\"ready\",\"pid\":" + Number(process.Id) + "}");

                IntPtr windowHandle = window.Handle;
                new Thread(() => WriteOutput(windowHandle)) { IsBackground = true }.Start();
                new Thread(() => WatchInput(windowHandle)) { IsBackground = true }.Start();
                Application.Run();
            }
            finally
            {
                UnhookWindowsHookEx(hook);
                output.CompleteAdding();
            }
        }
    }

    private void WriteOutput(IntPtr windowHandle)
    {
        try
        {
            foreach (string line in output.GetConsumingEnumerable())
                WriteLine(line);
        }
        catch (IOException)
        {
            PostMessage(windowHandle, WmStop, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static void WriteLine(string line)
    {
        Console.Out.WriteLine(line);
        Console.Out.Flush();
    }

    private static void WatchInput(IntPtr windowHandle)
    {
        try
        {
            using (Stream input = Console.OpenStandardInput())
            {
                var buffer = new byte[256];
                while (input.Read(buffer, 0, buffer.Length) != 0)
                {
                }
            }
        }
        catch (IOException)
        {
            // A broken pipe also means the parent has disconnected.
        }
        PostMessage(windowHandle, WmStop, IntPtr.Zero, IntPtr.Zero);
    }

    private IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int message = wParam.ToInt32();
            if (message == WmKeyDown || message == WmSysKeyDown ||
                message == WmKeyUp || message == WmSysKeyUp)
            {
                var key = (KeyboardData)Marshal.PtrToStructure(lParam, typeof(KeyboardData));
                // The extended bit distinguishes keys that share a scan code, such as Enter.
                uint identity = key.ScanCode == 0
                    ? key.VirtualKey
                    : 0x100u + (key.ScanCode << 1) + (key.Flags & 1u);

                if (message == WmKeyUp || message == WmSysKeyUp)
                    pressed.Remove(identity);
                else if (!IsModifier(key.VirtualKey))
                    ReportShortcut(key.VirtualKey, !pressed.Add(identity));
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private void ReportShortcut(uint virtualKey, bool isRepeat)
    {
        bool ctrl = IsDown(0xA2) || IsDown(0xA3);
        bool alt = IsDown(0xA4) || IsDown(0xA5);
        bool win = IsDown(0x5B) || IsDown(0x5C);
        if (!allKeys && !ctrl && !alt && !win && !IsStandaloneShortcut(virtualKey))
            return;

        bool shift = IsDown(0xA0) || IsDown(0xA1);
        var keys = new List<string>(5);
        if (ctrl) keys.Add("Ctrl");
        if (shift) keys.Add("Shift");
        if (alt) keys.Add("Alt");
        if (win) keys.Add("Win");
        keys.Add(KeyName(virtualKey, shift));

        string combo = String.Join("+", keys);
        var line = new StringBuilder("{\"type\":\"shortcut\",\"keys\":[");
        for (int index = 0; index < keys.Count; index++)
        {
            if (index > 0) line.Append(',');
            AppendJsonString(line, keys[index]);
        }
        line.Append("],\"combo\":");
        AppendJsonString(line, combo);
        line.Append(",\"action\":");
        AppendJsonString(line, ActionFor(combo));
        line.Append(",\"timestamp\":").Append(Number(Timestamp()));
        line.Append(",\"isRepeat\":").Append(isRepeat ? "true" : "false").Append('}');
        output.Add(line.ToString());
    }

    private static bool IsDown(int virtualKey)
    {
        return (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }

    private static bool IsModifier(uint virtualKey)
    {
        return (virtualKey >= 0x10 && virtualKey <= 0x12) ||
               (virtualKey >= 0xA0 && virtualKey <= 0xA5) ||
               virtualKey == 0x5B || virtualKey == 0x5C;
    }

    private static bool IsStandaloneShortcut(uint virtualKey)
    {
        return (virtualKey >= 0x70 && virtualKey <= 0x7B) ||
               virtualKey == 0x2C || virtualKey == 0x13 || virtualKey == 0x2D;
    }

    private static string KeyName(uint virtualKey, bool shift)
    {
        if ((virtualKey >= 0x30 && virtualKey <= 0x39) || (virtualKey >= 0x41 && virtualKey <= 0x5A))
            return ((char)virtualKey).ToString();
        if (virtualKey >= 0x60 && virtualKey <= 0x69)
            return Number(virtualKey - 0x60);
        if (virtualKey >= 0x70 && virtualKey <= 0x87)
            return "F" + Number(virtualKey - 0x6F);

        switch (virtualKey)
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
            default: return ((Keys)virtualKey).ToString();
        }
    }

    private static string ActionFor(string combo)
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

    private static long Timestamp()
    {
        return (DateTime.UtcNow.Ticks - UnixEpochTicks) / TimeSpan.TicksPerMillisecond;
    }

    private static string Number(long value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static void AppendJsonString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (char character in value)
        {
            switch (character)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                default:
                    if (character < ' ')
                        builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(character);
                    break;
            }
        }
        builder.Append('"');
    }

    private sealed class ClipboardWindow : NativeWindow, IDisposable
    {
        private const int MaxAttempts = 3;
        private const int DuplicateWindowMs = 60;
        private readonly BlockingCollection<string> output;
        private readonly System.Windows.Forms.Timer retry = new System.Windows.Forms.Timer { Interval = 15 };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private ClipboardContent lastContent;
        private uint lastSequence;
        private long lastReportTime;
        private long eventTime;
        private long eventTimestamp;
        private int attempts;

        public ClipboardWindow(BlockingCollection<string> output)
        {
            this.output = output;
            retry.Tick += (sender, args) => ReadClipboard();
            CreateHandle(new CreateParams());
            if (!AddClipboardFormatListener(Handle))
            {
                int error = Marshal.GetLastWin32Error();
                retry.Dispose();
                DestroyHandle();
                throw new Win32Exception(error, "Could not register the clipboard listener.");
            }
        }

        protected override void WndProc(ref Message message)
        {
            switch (message.Msg)
            {
                case WmClipboardUpdate:
                    eventTime = clock.ElapsedMilliseconds;
                    eventTimestamp = Timestamp();
                    attempts = 0;
                    ReadClipboard();
                    return;
                case WmStop:
                    Application.ExitThread();
                    return;
                default:
                    base.WndProc(ref message);
                    return;
            }
        }

        private void ReadClipboard()
        {
            retry.Stop();
            attempts++;
            uint sequence = GetClipboardSequenceNumber();
            bool withinDuplicateWindow = lastContent != null && eventTime - lastReportTime <= DuplicateWindowMs;
            if (withinDuplicateWindow && sequence != 0 && sequence == lastSequence)
                return;

            ClipboardContent content = null;
            try
            {
                content = ClipboardContent.Read(Clipboard.GetDataObject());
                if (GetClipboardSequenceNumber() != sequence)
                    content = null;
            }
            catch (ExternalException)
            {
                // A different process may still own the open clipboard.
            }

            if (content == null)
            {
                if (attempts < MaxAttempts)
                {
                    retry.Start();
                    return;
                }
                sequence = GetClipboardSequenceNumber();
                content = ClipboardContent.Other();
            }

            if (withinDuplicateWindow && content.Matches(lastContent))
            {
                lastSequence = sequence;
                return;
            }

            lastContent = content;
            lastSequence = sequence;
            lastReportTime = eventTime;
            output.Add(content.ToJson(eventTimestamp));
        }

        public void Dispose()
        {
            retry.Dispose();
            RemoveClipboardFormatListener(Handle);
            DestroyHandle();
        }
    }

    private sealed class ClipboardContent
    {
        private readonly string kind;
        private readonly string summary;
        private readonly string preview;
        private readonly string identity;

        private ClipboardContent(string kind, string summary, string preview, string identity)
        {
            this.kind = kind;
            this.summary = summary;
            this.preview = preview;
            this.identity = identity;
        }

        public static ClipboardContent Read(IDataObject data)
        {
            // Use a single data object to query all formats in priority order.
            if (data == null)
                return Other();

            string value = data.GetData(DataFormats.UnicodeText, false) as string;
            if (value == null)
                value = data.GetData(DataFormats.Text, false) as string;
            if (value != null)
            {
                string summary = Number(new StringInfo(value).LengthInTextElements) + " 字";
                string normalized = Regex.Replace(value.Trim(), @"\s+", " ");
                TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(normalized);
                for (int index = 0; elements.MoveNext(); index++)
                {
                    if (index == 28)
                        return new ClipboardContent("text", summary, normalized.Substring(0, elements.ElementIndex) + "…", value);
                }
                return new ClipboardContent("text", summary, normalized, value);
            }

            using (var picture = data.GetData(DataFormats.Bitmap, true) as Image)
            {
                if (picture != null)
                {
                    string dimensions = Number(picture.Width) + "×" + Number(picture.Height);
                    return new ClipboardContent("image", dimensions + " 图片", "", dimensions + ":" + HashPixels(picture));
                }
            }

            var files = data.GetData(DataFormats.FileDrop, false) as string[];
            if (files != null)
                return new ClipboardContent("files", Number(files.Length) + " 个文件", "", String.Join("\0", files));

            return Other();
        }

        public static ClipboardContent Other()
        {
            return new ClipboardContent("other", "已更新", "", null);
        }

        public bool Matches(ClipboardContent previous)
        {
            return identity != null && kind == previous.kind && String.Equals(identity, previous.identity, StringComparison.Ordinal);
        }

        public string ToJson(long timestamp)
        {
            var line = new StringBuilder("{\"type\":\"clipboard\",\"kind\":");
            AppendJsonString(line, kind);
            line.Append(",\"summary\":");
            AppendJsonString(line, summary);
            line.Append(",\"preview\":");
            AppendJsonString(line, preview);
            line.Append(",\"timestamp\":").Append(Number(timestamp)).Append('}');
            return line.ToString();
        }

        private static string HashPixels(Image picture)
        {
            using (var bitmap = new Bitmap(picture))
            using (SHA256 hash = SHA256.Create())
            {
                var bounds = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
                BitmapData pixels = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new byte[bitmap.Width * 4];
                    for (int y = 0; y < bitmap.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), row, 0, row.Length);
                        hash.TransformBlock(row, 0, row.Length, row, 0);
                    }
                    hash.TransformFinalBlock(row, 0, 0);
                    return Convert.ToBase64String(hash.Hash);
                }
                finally
                {
                    bitmap.UnlockBits(pixels);
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardData
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool RemoveClipboardFormatListener(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string moduleName);
}
