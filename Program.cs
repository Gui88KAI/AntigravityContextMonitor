using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AntigravityContextMonitor
{
    public class AppConfig
    {
        // Position relative to Antigravity main window top-left.
        // RelX == int.MinValue means auto-center on Antigravity titlebar.
        public int RelX { get; set; }
        public int RelY { get; set; }
        public int InputRelX { get; set; }
        public int InputRelY { get; set; }
        public long MaxContextTokens { get; set; }
        public long YellowThreshold { get; set; }
        public long RedThreshold { get; set; }
        public bool AutoSendEnter { get; set; }
        public bool ConfirmOnGreen { get; set; }
        public bool OnlyWhenAntigravityActive { get; set; }
        public double Opacity { get; set; }
        public bool Expanded { get; set; }
        public string PinnedConversationId { get; set; }

        public AppConfig()
        {
            RelX = int.MinValue;
            RelY = 4;
            InputRelX = int.MinValue;
            InputRelY = int.MinValue;
            MaxContextTokens = 1000000;
            YellowThreshold = 100000;
            RedThreshold = 180000;
            AutoSendEnter = true;
            ConfirmOnGreen = true;
            OnlyWhenAntigravityActive = true;
            Opacity = 0.95;
            Expanded = false;
            PinnedConversationId = "";
        }
    }

    public class ConversationInfo
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string TranscriptPath { get; set; }
        public DateTime LastWriteUtc { get; set; }
        public DateTime LastUserViewUtc { get; set; }
        public DateTime AnnotationWriteUtc { get; set; }
        public long FileSize { get; set; }
        public bool HasTranscript { get; set; }
    }

    public class ContextSnapshot
    {
        public string ConversationId { get; set; }
        public string ConversationTitle { get; set; }
        public string TranscriptPath { get; set; }
        public string Model { get; set; }
        public int StepIndex { get; set; }
        public long InputTokens { get; set; }
        public long CacheReadTokens { get; set; }
        public long OutputTokens { get; set; }
        public DateTime LastEventUtc { get; set; }
        public DateTime FileWriteUtc { get; set; }
        public long LastCheckpointBeforeTokens { get; set; }
        public DateTime LastCheckpointUtc { get; set; }
        public bool HasData { get; set; }
        public bool IsEmptyNewConversation { get; set; }
        public string ErrorMessage { get; set; }

        public ContextSnapshot()
        {
            ConversationId = "";
            ConversationTitle = "";
            TranscriptPath = "";
            Model = "-";
            ErrorMessage = "";
        }

        public long TotalContextTokens
        {
            get { return InputTokens + CacheReadTokens; }
        }

        public double CacheHitRate
        {
            get
            {
                long tot = TotalContextTokens;
                return tot > 0 ? (double)CacheReadTokens / tot : 0.0;
            }
        }
    }

    internal static class JsonLite
    {
        private static int FindValueStart(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return -1;
            string pattern = "\"" + key + "\"";
            int idx = json.IndexOf(pattern, StringComparison.Ordinal);
            if (idx < 0) return -1;
            int i = idx + pattern.Length;
            int len = json.Length;
            while (i < len && (json[i] == ' ' || json[i] == '\t' || json[i] == '\r' || json[i] == '\n')) i++;
            if (i >= len || json[i] != ':') return -1;
            i++;
            while (i < len && (json[i] == ' ' || json[i] == '\t' || json[i] == '\r' || json[i] == '\n')) i++;
            return i < len ? i : -1;
        }

        public static string GetString(string json, string key, string fallback)
        {
            int i = FindValueStart(json, key);
            if (i < 0 || json[i] != '"') return fallback;
            i++;
            int len = json.Length;
            int start = i;
            bool hasEscape = false;
            while (i < len)
            {
                char c = json[i];
                if (c == '\\')
                {
                    hasEscape = true;
                    i += 2;
                    continue;
                }
                if (c == '"') break;
                i++;
            }
            if (i >= len) return fallback;
            if (!hasEscape) return json.Substring(start, i - start);

            StringBuilder sb = new StringBuilder(i - start);
            for (int j = start; j < i; j++)
            {
                char c = json[j];
                if (c == '\\' && j + 1 < i)
                {
                    j++;
                    char n = json[j];
                    if (n == 'n') sb.Append('\n');
                    else if (n == 'r') sb.Append('\r');
                    else if (n == 't') sb.Append('\t');
                    else sb.Append(n);
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        public static long GetLong(string json, string key, long fallback)
        {
            int i = FindValueStart(json, key);
            if (i < 0) return fallback;
            int len = json.Length;
            bool neg = false;
            if (json[i] == '-')
            {
                neg = true;
                i++;
            }
            if (i >= len || json[i] < '0' || json[i] > '9') return fallback;
            long val = 0;
            while (i < len && json[i] >= '0' && json[i] <= '9')
            {
                val = val * 10 + (json[i] - '0');
                i++;
            }
            return neg ? -val : val;
        }

        public static int GetInt(string json, string key, int fallback)
        {
            long v = GetLong(json, key, fallback);
            if (v < int.MinValue || v > int.MaxValue) return fallback;
            return (int)v;
        }

        public static bool GetBool(string json, string key, bool fallback)
        {
            int i = FindValueStart(json, key);
            if (i < 0) return fallback;
            if (i + 4 <= json.Length && string.Compare(json, i, "true", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)
                return true;
            if (i + 5 <= json.Length && string.Compare(json, i, "false", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
                return false;
            return fallback;
        }

        public static double GetDouble(string json, string key, double fallback)
        {
            int i = FindValueStart(json, key);
            if (i < 0) return fallback;
            int start = i;
            int len = json.Length;
            while (i < len)
            {
                char c = json[i];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                    i++;
                else
                    break;
            }
            if (i <= start) return fallback;
            double v;
            return double.TryParse(json.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        public static DateTime GetUtc(string json, string key, DateTime fallback)
        {
            string raw = GetString(json, key, "");
            if (string.IsNullOrEmpty(raw)) return fallback;
            DateTime dt;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out dt))
                return dt;
            return fallback;
        }

        public static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }

    internal static class NativeMethods
    {
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

        public const int WM_HOTKEY = 0x0312;
        public const int WM_MOUSEACTIVATE = 0x0021;
        public const int MA_NOACTIVATE = 3;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;

        public const int SW_RESTORE = 9;
        public const int LOGPIXELSX = 88;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        public const uint INPUT_MOUSE = 0;
        public const uint INPUT_KEYBOARD = 1;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_UNICODE = 0x0004;
        public const ushort VK_RETURN = 0x0D;

        private static IntPtr _cachedHwnd = IntPtr.Zero;
        private static uint _cachedPid = 0;
        private static bool _cachedIsAgy = false;

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("kernel32.dll")]
        public static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out Point lpPoint);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr handle);

        public static float GetSystemDpiScale()
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return 1.0f;
            try
            {
                int dpi = GetDeviceCaps(hdc, LOGPIXELSX);
                return dpi > 96 ? (dpi / 96.0f) : 1.0f;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }

        public static bool IsProcessAntigravity(uint pid)
        {
            if (pid == 0) return false;
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return false;
            try
            {
                StringBuilder sb = new StringBuilder(512);
                int size = sb.Capacity;
                if (!QueryFullProcessImageName(hProc, 0, sb, ref size) || size <= 0)
                    return false;
                string path = sb.ToString(0, size);
                int slash = path.LastIndexOf('\\');
                string fileName = (slash >= 0) ? path.Substring(slash + 1) : path;
                return string.Equals(fileName, "Antigravity.exe", StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        public static bool IsAntigravityWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            if (pid == 0) return false;
            if (hWnd == _cachedHwnd && pid == _cachedPid)
                return _cachedIsAgy;

            bool isAgy = IsProcessAntigravity(pid);
            _cachedHwnd = hWnd;
            _cachedPid = pid;
            _cachedIsAgy = isAgy;
            return isAgy;
        }

        public static bool IsAntigravityForeground()
        {
            return IsAntigravityWindow(GetForegroundWindow());
        }

        public static IntPtr GetActiveAntigravityWindow(out RECT rect)
        {
            rect = new RECT();
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && IsAntigravityWindow(fg))
            {
                if (!IsIconic(fg) && IsWindowVisible(fg) && GetWindowRect(fg, out rect))
                {
                    int w = rect.Right - rect.Left;
                    int h = rect.Bottom - rect.Top;
                    if (w >= 300 && h >= 200)
                        return fg;
                }
            }
            return IntPtr.Zero;
        }

        public static IntPtr FindAntigravityMainWindow(out RECT rect)
        {
            rect = new RECT();
            Dictionary<uint, bool> pidCache = new Dictionary<uint, bool>();
            IntPtr bestHwnd = IntPtr.Zero;
            RECT bestRect = new RECT();
            long bestArea = 0;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (pid == 0) return true;

                bool isAgy;
                if (!pidCache.TryGetValue(pid, out isAgy))
                {
                    isAgy = IsProcessAntigravity(pid);
                    pidCache[pid] = isAgy;
                }
                if (!isAgy) return true;

                RECT r;
                if (GetWindowRect(hWnd, out r))
                {
                    long w = Math.Max(0, r.Right - r.Left);
                    long h = Math.Max(0, r.Bottom - r.Top);
                    long area = w * h;
                    if (w >= 300 && h >= 200 && area > bestArea)
                    {
                        bestArea = area;
                        bestHwnd = hWnd;
                        bestRect = r;
                    }
                }
                return true;
            }, IntPtr.Zero);

            rect = bestRect;
            return bestHwnd;
        }

        public static uint ClickAtAndRestore(int x, int y)
        {
            Point oldPos;
            bool hasOld = GetCursorPos(out oldPos);
            SetCursorPos(x, y);
            Thread.Sleep(30);

            INPUT[] inputs = new INPUT[2];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
            inputs[1].type = INPUT_MOUSE;
            inputs[1].u.mi.dwFlags = MOUSEEVENTF_LEFTUP;

            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(40);
            if (hasOld) SetCursorPos(oldPos.X, oldPos.Y);
            return sent;
        }

        public static uint SendUnicodeChar(char ch)
        {
            INPUT[] inputs = new INPUT[2];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = 0;
            inputs[0].u.ki.wScan = (ushort)ch;
            inputs[0].u.ki.dwFlags = KEYEVENTF_UNICODE;

            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki.wVk = 0;
            inputs[1].u.ki.wScan = (ushort)ch;
            inputs[1].u.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;

            return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static uint SendUnicodeString(string text, int perCharDelayMs)
        {
            uint total = 0;
            for (int i = 0; i < text.Length; i++)
            {
                total += SendUnicodeChar(text[i]);
                if (perCharDelayMs > 0) Thread.Sleep(perCharDelayMs);
            }
            return total;
        }

        public static uint SendEnter()
        {
            INPUT[] inputs = new INPUT[2];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = VK_RETURN;
            inputs[0].u.ki.dwFlags = 0;
            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki.wVk = VK_RETURN;
            inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;
            return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }
    }

    public class TranscriptMonitor
    {
        private class AnnotationMeta
        {
            public DateTime FileWriteUtc;
            public DateTime LastUserViewUtc;
            public string Title;
        }

        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly string _brainRoot;
        private readonly string _annotationsRoot;
        private readonly Dictionary<string, AnnotationMeta> _annotationCache = new Dictionary<string, AnnotationMeta>(StringComparer.OrdinalIgnoreCase);

        private string _cachedPath = "";
        private string _cachedConvId = "";
        private string _cachedTitle = "";
        private DateTime _cachedWriteUtc = DateTime.MinValue;
        private long _cachedLength = -1;
        private bool _cachedHasCheckpointSearch = false;
        private ContextSnapshot _cachedSnapshot = new ContextSnapshot();

        public TranscriptMonitor()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string agyHome = Path.Combine(home, ".gemini", "antigravity");
            _brainRoot = Path.Combine(agyHome, "brain");
            _annotationsRoot = Path.Combine(agyHome, "annotations");
        }

        public string BrainRoot
        {
            get { return _brainRoot; }
        }

        public string AnnotationsRoot
        {
            get { return _annotationsRoot; }
        }

        private AnnotationMeta ReadAnnotationCached(string convId, string pbtxtPath, DateTime fileWriteUtc)
        {
            AnnotationMeta cached;
            if (_annotationCache.TryGetValue(convId, out cached) && cached.FileWriteUtc == fileWriteUtc)
                return cached;

            AnnotationMeta meta = new AnnotationMeta();
            meta.FileWriteUtc = fileWriteUtc;
            meta.LastUserViewUtc = fileWriteUtc;
            meta.Title = "";

            try
            {
                string text;
                using (FileStream fs = new FileStream(pbtxtPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                {
                    text = sr.ReadToEnd();
                }

                meta.Title = ParsePbtxtString(text, "title:");
                DateTime parsedView = ParsePbtxtTimestamp(text, "last_user_view_time:");
                if (parsedView > DateTime.MinValue)
                    meta.LastUserViewUtc = parsedView;
            }
            catch { }

            _annotationCache[convId] = meta;
            return meta;
        }

        private static string ParsePbtxtString(string text, string fieldPrefix)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int idx = text.IndexOf(fieldPrefix, StringComparison.Ordinal);
            if (idx < 0) return "";
            int i = idx + fieldPrefix.Length;
            int len = text.Length;
            while (i < len && (text[i] == ' ' || text[i] == '\t')) i++;
            if (i >= len || text[i] != '"') return "";
            i++;

            StringBuilder sb = new StringBuilder();
            List<byte> octalBytes = null;
            while (i < len)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < len)
                {
                    char next = text[i + 1];
                    if (next >= '0' && next <= '3' && i + 3 < len &&
                        text[i + 2] >= '0' && text[i + 2] <= '7' &&
                        text[i + 3] >= '0' && text[i + 3] <= '7')
                    {
                        if (octalBytes == null) octalBytes = new List<byte>();
                        int val = (next - '0') * 64 + (text[i + 2] - '0') * 8 + (text[i + 3] - '0');
                        octalBytes.Add((byte)val);
                        i += 4;
                        continue;
                    }
                    FlushOctalBytes(sb, ref octalBytes);
                    if (next == 'n') sb.Append(' ');
                    else if (next == 'r') { }
                    else if (next == 't') sb.Append(' ');
                    else sb.Append(next);
                    i += 2;
                    continue;
                }
                if (c == '"') break;
                FlushOctalBytes(sb, ref octalBytes);
                sb.Append(c);
                i++;
            }
            FlushOctalBytes(sb, ref octalBytes);
            return sb.ToString().Trim();
        }

        private static void FlushOctalBytes(StringBuilder sb, ref List<byte> octalBytes)
        {
            if (octalBytes != null && octalBytes.Count > 0)
            {
                sb.Append(Encoding.UTF8.GetString(octalBytes.ToArray()));
                octalBytes.Clear();
            }
        }

        private static DateTime ParsePbtxtTimestamp(string text, string fieldPrefix)
        {
            if (string.IsNullOrEmpty(text)) return DateTime.MinValue;
            int idx = text.IndexOf(fieldPrefix, StringComparison.Ordinal);
            if (idx < 0) return DateTime.MinValue;
            int braceOpen = text.IndexOf('{', idx + fieldPrefix.Length);
            if (braceOpen < 0) return DateTime.MinValue;
            int braceClose = text.IndexOf('}', braceOpen + 1);
            if (braceClose < 0) return DateTime.MinValue;

            string body = text.Substring(braceOpen + 1, braceClose - braceOpen - 1);
            long sec = ParsePbtxtLong(body, "seconds:");
            if (sec <= 0) return DateTime.MinValue;
            long nanos = ParsePbtxtLong(body, "nanos:");
            return UnixEpochUtc.AddSeconds(sec).AddTicks(nanos / 100);
        }

        private static long ParsePbtxtLong(string text, string key)
        {
            int idx = text.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return 0;
            int i = idx + key.Length;
            int len = text.Length;
            while (i < len && (text[i] == ' ' || text[i] == '\t')) i++;
            long val = 0;
            bool any = false;
            while (i < len && text[i] >= '0' && text[i] <= '9')
            {
                val = val * 10 + (text[i] - '0');
                any = true;
                i++;
            }
            return any ? val : 0;
        }

        private ConversationInfo BuildConversationInfo(string convId, AnnotationMeta meta)
        {
            string tPath = Path.Combine(_brainRoot, convId, ".system_generated", "logs", "transcript.jsonl");
            FileInfo tFi = new FileInfo(tPath);
            ConversationInfo info = new ConversationInfo();
            info.Id = convId;
            info.Title = (meta != null && !string.IsNullOrEmpty(meta.Title)) ? meta.Title : "";
            info.TranscriptPath = tPath;
            info.HasTranscript = tFi.Exists;
            info.LastWriteUtc = tFi.Exists ? tFi.LastWriteTimeUtc : DateTime.MinValue;
            info.FileSize = tFi.Exists ? tFi.Length : 0;
            info.LastUserViewUtc = (meta != null) ? meta.LastUserViewUtc : DateTime.MinValue;
            info.AnnotationWriteUtc = (meta != null) ? meta.FileWriteUtc : DateTime.MinValue;
            return info;
        }

        private static int CompareConversationPriority(ConversationInfo a, ConversationInfo b)
        {
            int cmp = b.LastUserViewUtc.CompareTo(a.LastUserViewUtc);
            if (cmp != 0) return cmp;
            cmp = b.AnnotationWriteUtc.CompareTo(a.AnnotationWriteUtc);
            if (cmp != 0) return cmp;
            return b.LastWriteUtc.CompareTo(a.LastWriteUtc);
        }

        public List<ConversationInfo> ListRecentConversations(int limit)
        {
            List<ConversationInfo> result = new List<ConversationInfo>();

            if (Directory.Exists(_annotationsRoot))
            {
                try
                {
                    string[] files = Directory.GetFiles(_annotationsRoot, "*.pbtxt");
                    for (int i = 0; i < files.Length; i++)
                    {
                        string f = files[i];
                        FileInfo fi = new FileInfo(f);
                        if (!fi.Exists) continue;
                        string convId = Path.GetFileNameWithoutExtension(f);
                        AnnotationMeta meta = ReadAnnotationCached(convId, f, fi.LastWriteTimeUtc);
                        result.Add(BuildConversationInfo(convId, meta));
                    }
                }
                catch { }
            }

            if (result.Count == 0 && Directory.Exists(_brainRoot))
            {
                try
                {
                    string[] dirs = Directory.GetDirectories(_brainRoot);
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string convId = Path.GetFileName(dirs[i]);
                        ConversationInfo info = BuildConversationInfo(convId, null);
                        if (info.HasTranscript) result.Add(info);
                    }
                }
                catch { }
            }

            result.Sort(CompareConversationPriority);
            if (result.Count > limit)
                result.RemoveRange(limit, result.Count - limit);

            return result;
        }

        private ConversationInfo ResolveTargetConversation(string pinnedConversationId)
        {
            if (!string.IsNullOrWhiteSpace(pinnedConversationId))
            {
                AnnotationMeta meta = null;
                string annPath = Path.Combine(_annotationsRoot, pinnedConversationId + ".pbtxt");
                FileInfo annFi = new FileInfo(annPath);
                if (annFi.Exists)
                    meta = ReadAnnotationCached(pinnedConversationId, annPath, annFi.LastWriteTimeUtc);
                ConversationInfo pinned = BuildConversationInfo(pinnedConversationId, meta);
                if (pinned.HasTranscript || annFi.Exists)
                    return pinned;
            }

            ConversationInfo best = null;
            if (Directory.Exists(_annotationsRoot))
            {
                try
                {
                    string[] files = Directory.GetFiles(_annotationsRoot, "*.pbtxt");
                    for (int i = 0; i < files.Length; i++)
                    {
                        string f = files[i];
                        FileInfo fi = new FileInfo(f);
                        if (!fi.Exists) continue;
                        string convId = Path.GetFileNameWithoutExtension(f);
                        AnnotationMeta meta = ReadAnnotationCached(convId, f, fi.LastWriteTimeUtc);

                        if (best == null)
                        {
                            best = BuildConversationInfo(convId, meta);
                        }
                        else
                        {
                            int cmp = meta.LastUserViewUtc.CompareTo(best.LastUserViewUtc);
                            if (cmp == 0) cmp = meta.FileWriteUtc.CompareTo(best.AnnotationWriteUtc);
                            if (cmp > 0)
                            {
                                best = BuildConversationInfo(convId, meta);
                            }
                            else if (cmp == 0)
                            {
                                ConversationInfo cand = BuildConversationInfo(convId, meta);
                                if (cand.LastWriteUtc > best.LastWriteUtc)
                                    best = cand;
                            }
                        }
                    }
                }
                catch { }
            }

            if (best != null) return best;

            if (!Directory.Exists(_brainRoot)) return null;
            try
            {
                string[] dirs = Directory.GetDirectories(_brainRoot);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string convId = Path.GetFileName(dirs[i]);
                    ConversationInfo cand = BuildConversationInfo(convId, null);
                    if (!cand.HasTranscript) continue;
                    if (best == null || cand.LastWriteUtc > best.LastWriteUtc)
                        best = cand;
                }
            }
            catch { }

            return best;
        }

        public ContextSnapshot Poll(string pinnedConversationId, bool forceRefresh, bool needCheckpoint)
        {
            ConversationInfo target = ResolveTargetConversation(pinnedConversationId);
            if (target == null)
            {
                ContextSnapshot empty = new ContextSnapshot();
                empty.HasData = false;
                empty.ErrorMessage = "未检测到活跃对话日志";
                return empty;
            }

            if (!target.HasTranscript)
            {
                ContextSnapshot newConv = new ContextSnapshot();
                newConv.ConversationId = target.Id;
                newConv.ConversationTitle = target.Title;
                newConv.TranscriptPath = target.TranscriptPath;
                newConv.HasData = false;
                newConv.IsEmptyNewConversation = true;
                _cachedPath = target.TranscriptPath;
                _cachedConvId = target.Id;
                _cachedTitle = target.Title;
                _cachedWriteUtc = DateTime.MinValue;
                _cachedLength = 0;
                _cachedHasCheckpointSearch = false;
                _cachedSnapshot = newConv;
                return newConv;
            }

            bool sameFile = string.Equals(_cachedPath, target.TranscriptPath, StringComparison.OrdinalIgnoreCase);
            if (!forceRefresh &&
                sameFile &&
                _cachedWriteUtc == target.LastWriteUtc &&
                _cachedLength == target.FileSize &&
                string.Equals(_cachedTitle, target.Title, StringComparison.Ordinal) &&
                (!needCheckpoint || _cachedHasCheckpointSearch))
            {
                return _cachedSnapshot;
            }

            ContextSnapshot snap = ParseTranscriptTail(target, needCheckpoint);
            snap.ConversationTitle = target.Title;
            if (sameFile && !needCheckpoint && snap.LastCheckpointBeforeTokens == 0 && _cachedSnapshot.LastCheckpointBeforeTokens > 0)
            {
                snap.LastCheckpointBeforeTokens = _cachedSnapshot.LastCheckpointBeforeTokens;
                snap.LastCheckpointUtc = _cachedSnapshot.LastCheckpointUtc;
            }

            _cachedPath = target.TranscriptPath;
            _cachedConvId = target.Id;
            _cachedTitle = target.Title;
            _cachedWriteUtc = target.LastWriteUtc;
            _cachedLength = target.FileSize;
            _cachedHasCheckpointSearch = needCheckpoint || snap.LastCheckpointBeforeTokens > 0;
            _cachedSnapshot = snap;
            return snap;
        }

        private ContextSnapshot ParseTranscriptTail(ConversationInfo conv, bool needCheckpoint)
        {
            ContextSnapshot snap = new ContextSnapshot();
            snap.ConversationId = conv.Id;
            snap.ConversationTitle = conv.Title;
            snap.TranscriptPath = conv.TranscriptPath;
            snap.FileWriteUtc = conv.LastWriteUtc;
            snap.HasData = false;

            int[] windows = new int[] { 32 * 1024, 128 * 1024, 512 * 1024, 2 * 1024 * 1024, int.MaxValue };
            for (int wIdx = 0; wIdx < windows.Length; wIdx++)
            {
                int win = windows[wIdx];
                try
                {
                    string chunk = ReadTailUtf8(conv.TranscriptPath, win);
                    if (string.IsNullOrEmpty(chunk)) break;

                    int end = chunk.Length;
                    while (end > 0)
                    {
                        int nl = chunk.LastIndexOf('\n', end - 1);
                        int start = (nl >= 0) ? (nl + 1) : 0;
                        int lineLen = end - start;
                        end = nl;

                        while (lineLen > 0 && (chunk[start + lineLen - 1] == '\r' || chunk[start + lineLen - 1] == ' '))
                            lineLen--;
                        while (lineLen > 0 && chunk[start] == ' ')
                        {
                            start++;
                            lineLen--;
                        }
                        if (lineLen < 40 || chunk[start] != '{') continue;

                        string header = ExtractHeader(chunk, start, lineLen);
                        if (header.IndexOf("\"input_tokens\"", StringComparison.Ordinal) < 0) continue;

                        string type = JsonLite.GetString(header, "type", "");
                        if (type == "PLANNER_RESPONSE" && !snap.HasData)
                        {
                            snap.HasData = true;
                            snap.StepIndex = JsonLite.GetInt(header, "step_index", 0);
                            snap.Model = JsonLite.GetString(header, "model", "Antigravity");
                            snap.InputTokens = JsonLite.GetLong(header, "input_tokens", 0);
                            snap.CacheReadTokens = JsonLite.GetLong(header, "cache_read_tokens", 0);
                            snap.OutputTokens = JsonLite.GetLong(header, "output_tokens", 0);
                            snap.LastEventUtc = JsonLite.GetUtc(header, "created_at", conv.LastWriteUtc);
                        }
                        else if (type == "CHECKPOINT" && snap.LastCheckpointBeforeTokens == 0)
                        {
                            long cIn = JsonLite.GetLong(header, "input_tokens", 0);
                            long cCache = JsonLite.GetLong(header, "cache_read_tokens", 0);
                            snap.LastCheckpointBeforeTokens = cIn + cCache;
                            snap.LastCheckpointUtc = JsonLite.GetUtc(header, "created_at", DateTime.MinValue);

                            if (!snap.HasData)
                            {
                                snap.HasData = true;
                                snap.StepIndex = JsonLite.GetInt(header, "step_index", 0);
                                snap.InputTokens = cIn;
                                snap.CacheReadTokens = cCache;
                                snap.OutputTokens = JsonLite.GetLong(header, "output_tokens", 0);
                                snap.LastEventUtc = snap.LastCheckpointUtc;
                            }
                        }

                        if (snap.HasData && (!needCheckpoint || snap.LastCheckpointBeforeTokens > 0))
                            break;
                    }

                    if (snap.HasData)
                    {
                        if (!needCheckpoint || snap.LastCheckpointBeforeTokens > 0 || win >= 2 * 1024 * 1024 || conv.FileSize <= win)
                            break;
                    }
                    else if (win == int.MaxValue || conv.FileSize <= win)
                    {
                        break;
                    }
                }
                catch (Exception ex)
                {
                    snap.ErrorMessage = ex.Message;
                    break;
                }
            }

            return snap;
        }

        private static string ExtractHeader(string chunk, int lineStart, int lineLen)
        {
            int maxLen = lineLen < 420 ? lineLen : 420;
            string prefix = chunk.Substring(lineStart, maxLen);

            int cut = prefix.Length;
            int idx = prefix.IndexOf("\"content\":", StringComparison.Ordinal);
            if (idx > 0 && idx < cut) cut = idx;
            idx = prefix.IndexOf("\"thinking\":", StringComparison.Ordinal);
            if (idx > 0 && idx < cut) cut = idx;
            idx = prefix.IndexOf("\"tool_calls\":", StringComparison.Ordinal);
            if (idx > 0 && idx < cut) cut = idx;

            return cut < prefix.Length ? prefix.Substring(0, cut) : prefix;
        }

        private static string ReadTailUtf8(string path, int maxBytes)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length;
                if (len == 0) return "";

                long start = (maxBytes == int.MaxValue || len <= maxBytes) ? 0 : len - maxBytes;
                fs.Seek(start, SeekOrigin.Begin);
                int toRead = (int)(len - start);
                byte[] buf = new byte[toRead];
                int read = 0;
                while (read < toRead)
                {
                    int n = fs.Read(buf, read, toRead - read);
                    if (n <= 0) break;
                    read += n;
                }

                string text = Encoding.UTF8.GetString(buf, 0, read);
                if (start > 0)
                {
                    int firstNl = text.IndexOf('\n');
                    if (firstNl >= 0 && firstNl + 1 < text.Length)
                        text = text.Substring(firstNl + 1);
                }
                return text;
            }
        }
    }

    public class MonitorForm : Form
    {
        private const int HOTKEY_ID = 0x5A11;
        private const string RUN_REG_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RUN_VALUE_NAME = "AntigravityContextMonitor";

        private readonly string _configPath;
        private readonly AppConfig _config;
        private readonly TranscriptMonitor _monitor;
        private ContextSnapshot _snapshot = new ContextSnapshot();

        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _dockTimer;
        private readonly System.Windows.Forms.Timer _toastTimer;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;

        private FileSystemWatcher _annotationsWatcher;
        private System.Threading.Timer _watcherDebounceTimer;

        private readonly Font _fNum;
        private readonly Font _fAdvReg;
        private readonly Font _fAdvBold;
        private readonly Font _fToast;
        private readonly Font _fBtnCode;
        private readonly Font _fBtnCn;
        private readonly Font _fMini;
        private readonly Font _fLbl;
        private readonly Font _fVal;
        private readonly Font _fTip;
        private readonly StringFormat _sfLeftMid;
        private readonly StringFormat _sfLeftEllip;
        private readonly StringFormat _sfCenter;
        private readonly StringFormat _sfValEllip;

        private bool _dragging = false;
        private Point _dragStartMouse;
        private Point _dragStartForm;

        private NativeMethods.RECT _lastAgyRect;
        private bool _hasAgyRect = false;

        private Rectangle _btnCompactRect;
        private Rectangle _btnExpandRect;
        private Rectangle _btnHideRect;

        private bool _hoverCompact = false;
        private bool _hoverExpand = false;
        private bool _hoverHide = false;

        private DateTime _pendingGreenConfirmUntil = DateTime.MinValue;
        private string _toastText = "";
        private Color _toastColor = Color.FromArgb(34, 197, 94);
        private DateTime _toastUntil = DateTime.MinValue;

        private bool _isCompactBusy = false;
        private bool _userHidden = false;
        private bool _hotkeyRegistered = false;
        private bool _initialShowHandled = false;
        private bool _initialPollStarted = false;
        private int _isPolling = 0;
        private float _scale = 1.0f;

        private Icon _currentTrayIcon = null;
        private int _lastTrayLevel = -1;

        public MonitorForm()
        {
            _configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            _config = LoadConfig(_configPath);
            _monitor = new TranscriptMonitor();
            _scale = NativeMethods.GetSystemDpiScale();

            _fNum = new Font("Consolas", 10.0f, FontStyle.Bold);
            _fAdvReg = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Regular);
            _fAdvBold = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Bold);
            _fToast = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
            _fBtnCode = new Font("Consolas", 8.6f, FontStyle.Bold);
            _fBtnCn = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold);
            _fMini = new Font("Consolas", 8.8f, FontStyle.Bold);
            _fLbl = new Font("Microsoft YaHei UI", 8.1f, FontStyle.Regular);
            _fVal = new Font("Consolas", 8.3f, FontStyle.Regular);
            _fTip = new Font("Microsoft YaHei UI", 7.4f, FontStyle.Regular);

            _sfLeftMid = new StringFormat();
            _sfLeftMid.LineAlignment = StringAlignment.Center;
            _sfLeftMid.FormatFlags = StringFormatFlags.NoWrap;

            _sfLeftEllip = new StringFormat();
            _sfLeftEllip.LineAlignment = StringAlignment.Center;
            _sfLeftEllip.Trimming = StringTrimming.EllipsisCharacter;
            _sfLeftEllip.FormatFlags = StringFormatFlags.NoWrap;

            _sfCenter = new StringFormat();
            _sfCenter.Alignment = StringAlignment.Center;
            _sfCenter.LineAlignment = StringAlignment.Center;

            _sfValEllip = new StringFormat();
            _sfValEllip.Trimming = StringTrimming.EllipsisCharacter;
            _sfValEllip.FormatFlags = StringFormatFlags.NoWrap;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(24, 24, 27);
            Opacity = Math.Max(0.45, Math.Min(1.0, _config.Opacity));
            Text = "Antigravity Context Monitor";

            ApplyWindowSizeAndRegion();

            NativeMethods.RECT initRect;
            IntPtr initWnd = NativeMethods.GetActiveAntigravityWindow(out initRect);
            if (initWnd == IntPtr.Zero) initWnd = NativeMethods.FindAntigravityMainWindow(out initRect);
            if (initWnd != IntPtr.Zero)
            {
                _lastAgyRect = initRect;
                _hasAgyRect = true;
                Location = ComputeDockedLocation(initRect);
            }
            else
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + S(4));
            }

            _menu = new ContextMenuStrip();
            _menu.Opening += delegate { RebuildContextMenu(); };
            ContextMenuStrip = _menu;

            _trayIcon = new NotifyIcon();
            _trayIcon.Visible = true;
            _trayIcon.Text = "Antigravity 上下文监控（仅客户端内显示）";
            _trayIcon.ContextMenuStrip = _menu;
            UpdateTrayIcon(0);
            _trayIcon.DoubleClick += delegate { ToggleVisibilityFromTray(); };

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = 1200;
            _pollTimer.Tick += delegate { RequestAsyncRefresh(false); };

            _dockTimer = new System.Windows.Forms.Timer();
            _dockTimer.Interval = 120;
            _dockTimer.Tick += delegate { SyncWithAntigravityWindow(); };

            _toastTimer = new System.Windows.Forms.Timer();
            _toastTimer.Interval = 220;
            _toastTimer.Tick += delegate
            {
                bool changed = false;
                if (_pendingGreenConfirmUntil != DateTime.MinValue && DateTime.Now > _pendingGreenConfirmUntil)
                {
                    _pendingGreenConfirmUntil = DateTime.MinValue;
                    changed = true;
                }
                if (_toastUntil != DateTime.MinValue && DateTime.Now > _toastUntil)
                {
                    _toastUntil = DateTime.MinValue;
                    _toastText = "";
                    changed = true;
                }
                if (changed) Invalidate();
            };

            MouseDown += OnFormMouseDown;
            MouseMove += OnFormMouseMove;
            MouseUp += OnFormMouseUp;
            MouseLeave += delegate
            {
                if (_hoverCompact || _hoverExpand || _hoverHide)
                {
                    _hoverCompact = _hoverExpand = _hoverHide = false;
                    Cursor = Cursors.Default;
                    Invalidate();
                }
            };

            _dockTimer.Start();
            _toastTimer.Start();
            _pollTimer.Start();

            FormClosing += delegate
            {
                SaveConfig();
            };
        }

        private void StartAnnotationsWatcher()
        {
            if (_annotationsWatcher != null) return;
            try
            {
                if (!Directory.Exists(_monitor.AnnotationsRoot)) return;
                _watcherDebounceTimer = new System.Threading.Timer(delegate
                {
                    if (!IsDisposed) RequestAsyncRefresh(false);
                }, null, Timeout.Infinite, Timeout.Infinite);

                FileSystemWatcher w = new FileSystemWatcher(_monitor.AnnotationsRoot, "*.pbtxt");
                w.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime;
                FileSystemEventHandler onEvt = delegate
                {
                    try
                    {
                        if (_watcherDebounceTimer != null)
                            _watcherDebounceTimer.Change(80, Timeout.Infinite);
                    }
                    catch { }
                };
                w.Changed += onEvt;
                w.Created += onEvt;
                w.Renamed += delegate { onEvt(null, null); };
                w.EnableRaisingEvents = true;
                _annotationsWatcher = w;
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    if (_annotationsWatcher != null)
                    {
                        _annotationsWatcher.EnableRaisingEvents = false;
                        _annotationsWatcher.Dispose();
                        _annotationsWatcher = null;
                    }
                    if (_watcherDebounceTimer != null)
                    {
                        _watcherDebounceTimer.Dispose();
                        _watcherDebounceTimer = null;
                    }
                    if (_pollTimer != null) { _pollTimer.Stop(); _pollTimer.Dispose(); }
                    if (_dockTimer != null) { _dockTimer.Stop(); _dockTimer.Dispose(); }
                    if (_toastTimer != null) { _toastTimer.Stop(); _toastTimer.Dispose(); }
                    if (_hotkeyRegistered && IsHandleCreated)
                    {
                        NativeMethods.UnregisterHotKey(Handle, HOTKEY_ID);
                        _hotkeyRegistered = false;
                    }
                    if (_trayIcon != null)
                    {
                        _trayIcon.Visible = false;
                        _trayIcon.Dispose();
                    }
                    if (_currentTrayIcon != null)
                    {
                        _currentTrayIcon.Dispose();
                        _currentTrayIcon = null;
                    }
                    if (_menu != null) _menu.Dispose();
                    if (_fNum != null) _fNum.Dispose();
                    if (_fAdvReg != null) _fAdvReg.Dispose();
                    if (_fAdvBold != null) _fAdvBold.Dispose();
                    if (_fToast != null) _fToast.Dispose();
                    if (_fBtnCode != null) _fBtnCode.Dispose();
                    if (_fBtnCn != null) _fBtnCn.Dispose();
                    if (_fMini != null) _fMini.Dispose();
                    if (_fLbl != null) _fLbl.Dispose();
                    if (_fVal != null) _fVal.Dispose();
                    if (_fTip != null) _fTip.Dispose();
                    if (_sfLeftMid != null) _sfLeftMid.Dispose();
                    if (_sfLeftEllip != null) _sfLeftEllip.Dispose();
                    if (_sfCenter != null) _sfCenter.Dispose();
                    if (_sfValEllip != null) _sfValEllip.Dispose();
                }
                catch { }
            }
            base.Dispose(disposing);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE
                            | NativeMethods.WS_EX_TOPMOST
                            | NativeMethods.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!_hotkeyRegistered)
            {
                _hotkeyRegistered = NativeMethods.RegisterHotKey(
                    Handle, HOTKEY_ID,
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                    (uint)Keys.K);
            }
            if (!_initialPollStarted)
            {
                _initialPollStarted = true;
                StartAnnotationsWatcher();
                RequestAsyncRefresh(true);
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!_initialShowHandled)
            {
                _initialShowHandled = true;
                if (!IsHandleCreated) CreateHandle();
                if (_config.OnlyWhenAntigravityActive)
                {
                    NativeMethods.RECT r;
                    IntPtr agy = NativeMethods.GetActiveAntigravityWindow(out r);
                    if (agy == IntPtr.Zero)
                    {
                        base.SetVisibleCore(false);
                        return;
                    }
                    _lastAgyRect = r;
                    _hasAgyRect = true;
                    Location = ComputeDockedLocation(r);
                }
            }
            base.SetVisibleCore(value);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)NativeMethods.MA_NOACTIVATE;
                return;
            }
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                if (!_config.OnlyWhenAntigravityActive || NativeMethods.IsAntigravityForeground())
                {
                    TriggerCompactAction();
                }
                return;
            }
            base.WndProc(ref m);
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _scale);
        }

        private void ApplyWindowSizeAndRegion()
        {
            int w = S(448);
            int h = _config.Expanded ? S(162) : S(32);
            Size = new Size(w, h);

            using (GraphicsPath path = CreateRoundedRectPath(new Rectangle(0, 0, w, h), S(8)))
            {
                Region = new Region(path);
            }
        }

        private void SyncWithAntigravityWindow()
        {
            if (_dragging) return;

            if (_userHidden)
            {
                if (Visible) Visible = false;
                return;
            }

            if (_menu != null && _menu.Visible)
                return;

            NativeMethods.RECT agyRect;
            IntPtr agyHwnd = NativeMethods.GetActiveAntigravityWindow(out agyRect);

            if (_config.OnlyWhenAntigravityActive)
            {
                if (agyHwnd == IntPtr.Zero)
                {
                    if (Visible) Visible = false;
                    return;
                }
            }
            else
            {
                if (agyHwnd == IntPtr.Zero)
                {
                    agyHwnd = NativeMethods.FindAntigravityMainWindow(out agyRect);
                }
            }

            if (agyHwnd != IntPtr.Zero)
            {
                _lastAgyRect = agyRect;
                _hasAgyRect = true;
                Point target = ComputeDockedLocation(agyRect);
                if (Location != target)
                {
                    Location = target;
                }
            }
            else if (!_hasAgyRect)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Point fallback = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + S(4));
                if (Location != fallback) Location = fallback;
            }

            if (!Visible)
            {
                Visible = true;
                Invalidate();
            }
        }

        private Point ComputeDockedLocation(NativeMethods.RECT agyRect)
        {
            int agyW = Math.Max(100, agyRect.Right - agyRect.Left);

            int x, y;
            if (_config.RelX == int.MinValue)
            {
                x = agyRect.Left + (agyW - Width) / 2;
                y = agyRect.Top + S(3);
            }
            else
            {
                x = agyRect.Left + _config.RelX;
                y = agyRect.Top + _config.RelY;
            }

            int minX = agyRect.Left + S(4);
            int maxX = Math.Max(minX, agyRect.Right - Width - S(4));
            int minY = agyRect.Top + S(2);
            int maxY = Math.Max(minY, agyRect.Bottom - Height - S(4));

            x = Math.Max(minX, Math.Min(maxX, x));
            y = Math.Max(minY, Math.Min(maxY, y));
            return new Point(x, y);
        }

        private void RequestAsyncRefresh(bool force)
        {
            if (Interlocked.CompareExchange(ref _isPolling, 1, 0) != 0)
                return;

            string pinned = _config.PinnedConversationId;
            bool needCheckpoint = _config.Expanded;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ContextSnapshot snap = _monitor.Poll(pinned, force, needCheckpoint);
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke(new Action(delegate()
                        {
                            if (!IsDisposed) ApplySnapshot(snap);
                        }));
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _isPolling, 0);
                }
            });
        }

        private void ApplySnapshot(ContextSnapshot snap)
        {
            _snapshot = snap;

            int level = GetAlertLevel(_snapshot);
            UpdateTrayIcon(level);

            string shortTok = _snapshot.HasData
                ? FormatTokens(_snapshot.TotalContextTokens)
                : (_snapshot.IsEmptyNewConversation ? "0 (新对话)" : "等待中");
            string tip = string.Format("Antigravity 上下文: {0} / {1}", shortTok, FormatTokens(_config.MaxContextTokens));
            _trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

            if (Visible) Invalidate();
        }

        private int GetAlertLevel(ContextSnapshot snap)
        {
            if (!snap.HasData) return 0;
            if (snap.TotalContextTokens >= _config.RedThreshold) return 2;
            if (snap.TotalContextTokens >= _config.YellowThreshold) return 1;
            return 0;
        }

        private void OnFormMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                _menu.Show(this, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            if (_btnCompactRect.Contains(e.Location) || _btnExpandRect.Contains(e.Location) || _btnHideRect.Contains(e.Location))
                return;

            _dragging = true;
            _dragStartMouse = Cursor.Position;
            _dragStartForm = Location;
        }

        private void OnFormMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(
                    _dragStartForm.X + (cur.X - _dragStartMouse.X),
                    _dragStartForm.Y + (cur.Y - _dragStartMouse.Y));
                return;
            }

            bool hc = _btnCompactRect.Contains(e.Location);
            bool he = _btnExpandRect.Contains(e.Location);
            bool hh = _btnHideRect.Contains(e.Location);

            if (hc != _hoverCompact || he != _hoverExpand || hh != _hoverHide)
            {
                _hoverCompact = hc;
                _hoverExpand = he;
                _hoverHide = hh;
                Cursor = (hc || he || hh) ? Cursors.Hand : Cursors.SizeAll;
                Invalidate();
            }
        }

        private void OnFormMouseUp(object sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                if (_hasAgyRect)
                {
                    _config.RelX = Location.X - _lastAgyRect.Left;
                    _config.RelY = Location.Y - _lastAgyRect.Top;
                    SaveConfig();
                }
                return;
            }

            if (e.Button != MouseButtons.Left) return;

            if (_btnCompactRect.Contains(e.Location))
            {
                TriggerCompactAction();
                return;
            }
            if (_btnExpandRect.Contains(e.Location))
            {
                _config.Expanded = !_config.Expanded;
                ApplyWindowSizeAndRegion();
                if (_hasAgyRect) Location = ComputeDockedLocation(_lastAgyRect);
                SaveConfig();
                Invalidate();
                if (_config.Expanded && _snapshot.LastCheckpointBeforeTokens == 0)
                    RequestAsyncRefresh(false);
                return;
            }
            if (_btnHideRect.Contains(e.Location))
            {
                _userHidden = true;
                Visible = false;
                _trayIcon.ShowBalloonTip(2000, "Antigravity 上下文监控", "已暂停显示（右下角托盘双击可恢复）。", ToolTipIcon.Info);
                return;
            }
        }

        private void TriggerCompactAction()
        {
            if (_isCompactBusy) return;

            int level = GetAlertLevel(_snapshot);
            if (_config.ConfirmOnGreen && level == 0 && _snapshot.HasData)
            {
                if (DateTime.Now > _pendingGreenConfirmUntil)
                {
                    _pendingGreenConfirmUntil = DateTime.Now.AddSeconds(3.5);
                    ShowToast(string.Format("当前仅 {0} 较轻，再点确认", FormatTokens(_snapshot.TotalContextTokens)),
                        Color.FromArgb(245, 158, 11), 3500);
                    return;
                }
                _pendingGreenConfirmUntil = DateTime.MinValue;
            }

            _isCompactBusy = true;
            ShowToast("正在发送 /compact ...", Color.FromArgb(96, 165, 250), 2200);

            Thread worker = new Thread(delegate()
            {
                bool ok = false;
                string err = "";
                try
                {
                    ok = ExecuteCompactSend(out err);
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }

                try
                {
                    BeginInvoke(new Action(delegate()
                    {
                        _isCompactBusy = false;
                        if (ok)
                        {
                            string msg = _config.AutoSendEnter ? "已发送 /compact" : "已填入 /compact（请按回车）";
                            ShowToast(msg, Color.FromArgb(34, 197, 94), 3000);
                        }
                        else
                        {
                            ShowToast(err, Color.FromArgb(239, 68, 68), 3500);
                        }
                    }));
                }
                catch { _isCompactBusy = false; }
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.IsBackground = true;
            worker.Start();
        }

        private bool ExecuteCompactSend(out string error)
        {
            error = "";
            Thread.Sleep(55);

            NativeMethods.RECT agyRect;
            IntPtr agyWnd = NativeMethods.GetActiveAntigravityWindow(out agyRect);
            if (agyWnd == IntPtr.Zero)
            {
                agyWnd = NativeMethods.FindAntigravityMainWindow(out agyRect);
                if (agyWnd == IntPtr.Zero)
                {
                    error = "未找到运行中的 Antigravity 窗口";
                    return false;
                }
                if (NativeMethods.IsIconic(agyWnd))
                {
                    NativeMethods.ShowWindow(agyWnd, NativeMethods.SW_RESTORE);
                    Thread.Sleep(110);
                }
                NativeMethods.SetForegroundWindow(agyWnd);
                Thread.Sleep(150);
                NativeMethods.GetWindowRect(agyWnd, out agyRect);
            }

            Point targetPt;
            string locMode;
            if (_config.InputRelX != int.MinValue && _config.InputRelY != int.MinValue)
            {
                targetPt = new Point(agyRect.Left + _config.InputRelX, agyRect.Top + _config.InputRelY);
                locMode = string.Format("calibrated({0},{1})", targetPt.X, targetPt.Y);
            }
            else
            {
                int agyW = Math.Max(400, agyRect.Right - agyRect.Left);
                int fallbackX = (Location.X > agyRect.Left && Location.X < agyRect.Left + agyW / 2)
                    ? Location.X + S(70)
                    : agyRect.Left + (int)(agyW * 0.24);
                int fallbackY = agyRect.Bottom - S(72);
                targetPt = new Point(fallbackX, fallbackY);
                locMode = string.Format("auto({0},{1})", fallbackX, fallbackY);
            }

            uint clickSent = NativeMethods.ClickAtAndRestore(targetPt.X, targetPt.Y);
            Thread.Sleep(110);

            uint slashSent = NativeMethods.SendUnicodeChar('/');
            Thread.Sleep(150);
            uint wordSent = NativeMethods.SendUnicodeString("compact", 16);

            uint enter1 = 0, enter2 = 0;
            if (_config.AutoSendEnter)
            {
                Thread.Sleep(240);
                enter1 = NativeMethods.SendEnter();
                Thread.Sleep(170);
                enter2 = NativeMethods.SendEnter();
            }

            try
            {
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "last_compact.log");
                string line = string.Format("{0:yyyy-MM-dd HH:mm:ss} | mode={1} | click={2} | slash={3} | word={4} | enter={5},{6}\r\n",
                    DateTime.Now, locMode, clickSent, slashSent, wordSent, enter1, enter2);
                File.AppendAllText(logPath, line, new UTF8Encoding(false));
            }
            catch { }

            if (slashSent == 0 || wordSent == 0)
            {
                error = "按键被系统拦截（若 Antigravity 为管理员运行请同样以管理员启动监控）";
                return false;
            }

            return true;
        }

        private void StartCalibrateInputBox()
        {
            ShowToast("3秒内把鼠标放到聊天输入框内...", Color.FromArgb(96, 165, 250), 3200);
            Thread t = new Thread(delegate()
            {
                Thread.Sleep(3000);
                Point pt;
                if (NativeMethods.GetCursorPos(out pt))
                {
                    NativeMethods.RECT r;
                    IntPtr wnd = NativeMethods.FindAntigravityMainWindow(out r);
                    if (wnd != IntPtr.Zero)
                    {
                        _config.InputRelX = pt.X - r.Left;
                        _config.InputRelY = pt.Y - r.Top;
                        SaveConfig();
                        try
                        {
                            BeginInvoke(new Action(delegate()
                            {
                                ShowToast(string.Format("已校准输入框 ({0},{1})", _config.InputRelX, _config.InputRelY),
                                    Color.FromArgb(34, 197, 94), 3000);
                            }));
                        }
                        catch { }
                    }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void ShowToast(string text, Color color, int ms)
        {
            _toastText = text;
            _toastColor = color;
            _toastUntil = DateTime.Now.AddMilliseconds(ms);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            int level = GetAlertLevel(_snapshot);
            Color dotColor = level == 2 ? Color.FromArgb(239, 68, 68)
                           : level == 1 ? Color.FromArgb(245, 158, 11)
                           : Color.FromArgb(34, 197, 94);

            Color borderColor = level == 2 ? Color.FromArgb(153, 27, 27)
                              : level == 1 ? Color.FromArgb(120, 83, 18)
                              : Color.FromArgb(52, 52, 62);

            using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(24, 24, 27)))
            using (GraphicsPath bgPath = CreateRoundedRectPath(new Rectangle(0, 0, Width - 1, Height - 1), S(8)))
            using (Pen borderPen = new Pen(borderColor, Math.Max(1f, _scale)))
            {
                g.FillPath(bgBrush, bgPath);
                g.DrawPath(borderPen, bgPath);
            }

            int topH = S(32);
            int padX = S(10);

            int btnCloseW = S(20);
            int btnExpandW = S(20);
            int btnCompactW = S(82);
            int btnH = S(22);
            int btnY = (topH - btnH) / 2;

            _btnHideRect = new Rectangle(Width - S(6) - btnCloseW, btnY, btnCloseW, btnH);
            _btnExpandRect = new Rectangle(_btnHideRect.Left - S(3) - btnExpandW, btnY, btnExpandW, btnH);
            _btnCompactRect = new Rectangle(_btnExpandRect.Left - S(5) - btnCompactW, btnY, btnCompactW, btnH);

            bool isPendingConfirm = _pendingGreenConfirmUntil != DateTime.MinValue && DateTime.Now <= _pendingGreenConfirmUntil;
            bool showToast = !string.IsNullOrEmpty(_toastText) && DateTime.Now <= _toastUntil;

            int dotSize = S(8);
            int dotY = (topH - dotSize) / 2;
            using (SolidBrush dotBrush = new SolidBrush(showToast ? _toastColor : dotColor))
            {
                g.FillEllipse(dotBrush, padX, dotY, dotSize, dotSize);
            }

            int leftAreaX = padX + dotSize + S(7);
            int leftAreaW = _btnCompactRect.Left - leftAreaX - S(6);

            if (showToast)
            {
                using (SolidBrush bToast = new SolidBrush(_toastColor))
                {
                    g.DrawString(_toastText, _fToast, bToast, new RectangleF(leftAreaX, 0, leftAreaW, topH), _sfLeftEllip);
                }
            }
            else if (_snapshot.IsEmptyNewConversation)
            {
                using (SolidBrush bNum = new SolidBrush(Color.FromArgb(244, 244, 245)))
                using (SolidBrush bWait = new SolidBrush(Color.FromArgb(161, 161, 170)))
                {
                    SizeF sz = g.MeasureString("0", _fNum);
                    g.DrawString("0", _fNum, bNum, new RectangleF(leftAreaX, 0, sz.Width + S(2), topH), _sfLeftMid);
                    int lblX = leftAreaX + (int)Math.Ceiling(sz.Width) + S(8);
                    g.DrawString("新对话 · 等待首轮回复", _fAdvReg, bWait, new RectangleF(lblX, 0, Math.Max(10, _btnCompactRect.Left - lblX - S(6)), topH), _sfLeftEllip);
                }
            }
            else if (!_snapshot.HasData)
            {
                using (SolidBrush bWait = new SolidBrush(Color.FromArgb(161, 161, 170)))
                {
                    g.DrawString("读取对话中...", _fAdvReg, bWait, new RectangleF(leftAreaX, 0, leftAreaW, topH), _sfLeftMid);
                }
            }
            else
            {
                string tokStr = FormatTokens(_snapshot.TotalContextTokens);
                double pct = Math.Min(100.0, (_snapshot.TotalContextTokens * 100.0) / Math.Max(1, _config.MaxContextTokens));

                using (SolidBrush bNum = new SolidBrush(Color.FromArgb(244, 244, 245)))
                {
                    SizeF sz = g.MeasureString(tokStr, _fNum);
                    g.DrawString(tokStr, _fNum, bNum, new RectangleF(leftAreaX, 0, sz.Width + S(2), topH), _sfLeftMid);

                    int barX = leftAreaX + (int)Math.Ceiling(sz.Width) + S(6);
                    int barW = S(74);
                    int barH = S(6);
                    int barY = (topH - barH) / 2;

                    using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(39, 39, 42)))
                    using (GraphicsPath trackPath = CreateRoundedRectPath(new Rectangle(barX, barY, barW, barH), S(3)))
                    {
                        g.FillPath(trackBrush, trackPath);
                    }

                    double fillRatio = Math.Min(1.0, (double)_snapshot.TotalContextTokens / Math.Max(1, _config.MaxContextTokens));
                    int fillW = Math.Max(S(4), (int)Math.Round(barW * fillRatio));
                    using (SolidBrush fillBrush = new SolidBrush(dotColor))
                    using (GraphicsPath fillPath = CreateRoundedRectPath(new Rectangle(barX, barY, Math.Min(barW, fillW), barH), S(3)))
                    {
                        g.FillPath(fillBrush, fillPath);
                    }

                    int labelX = barX + barW + S(8);
                    int labelW = Math.Max(10, _btnCompactRect.Left - labelX - S(6));
                    string advice = level == 2 ? "红灯 · 快压/新对话"
                                  : level == 1 ? "黄灯 · 建议压缩"
                                  : string.Format(CultureInfo.InvariantCulture, "{0:0.0}% · 放心聊", pct);

                    using (SolidBrush bAdv = new SolidBrush(level == 0 ? Color.FromArgb(161, 161, 170) : dotColor))
                    {
                        g.DrawString(advice, level > 0 ? _fAdvBold : _fAdvReg, bAdv, new RectangleF(labelX, 0, labelW, topH), _sfLeftEllip);
                    }
                }
            }

            Color btnBg, btnBorder, btnText;
            string btnLabel;
            if (isPendingConfirm)
            {
                btnBg = _hoverCompact ? Color.FromArgb(217, 119, 6) : Color.FromArgb(180, 83, 9);
                btnBorder = Color.FromArgb(245, 158, 11);
                btnText = Color.White;
                btnLabel = "确认压缩?";
            }
            else if (level == 2)
            {
                btnBg = _hoverCompact ? Color.FromArgb(239, 68, 68) : Color.FromArgb(185, 28, 28);
                btnBorder = Color.FromArgb(248, 113, 113);
                btnText = Color.White;
                btnLabel = "/compact";
            }
            else if (level == 1)
            {
                btnBg = _hoverCompact ? Color.FromArgb(146, 64, 14) : Color.FromArgb(92, 45, 12);
                btnBorder = Color.FromArgb(245, 158, 11);
                btnText = Color.FromArgb(254, 243, 199);
                btnLabel = "/compact";
            }
            else
            {
                btnBg = _hoverCompact ? Color.FromArgb(63, 63, 70) : Color.FromArgb(39, 39, 42);
                btnBorder = _hoverCompact ? Color.FromArgb(113, 113, 122) : Color.FromArgb(63, 63, 70);
                btnText = Color.FromArgb(228, 228, 231);
                btnLabel = "/compact";
            }

            using (GraphicsPath p = CreateRoundedRectPath(_btnCompactRect, S(5)))
            using (SolidBrush br = new SolidBrush(btnBg))
            using (Pen pen = new Pen(btnBorder, 1f))
            using (SolidBrush tBr = new SolidBrush(btnText))
            {
                g.FillPath(br, p);
                g.DrawPath(pen, p);
                g.DrawString(btnLabel, isPendingConfirm ? _fBtnCn : _fBtnCode, tBr, _btnCompactRect, _sfCenter);
            }

            DrawMiniIconBtn(g, _btnExpandRect, _config.Expanded ? "^" : "v", _hoverExpand);
            DrawMiniIconBtn(g, _btnHideRect, "x", _hoverHide);

            if (_config.Expanded)
            {
                using (Pen divPen = new Pen(Color.FromArgb(39, 39, 42), 1f))
                {
                    g.DrawLine(divPen, S(10), topH, Width - S(10), topH);
                }

                int y = topH + S(8);
                int lh = S(21);
                string convLabel = !string.IsNullOrEmpty(_snapshot.ConversationTitle)
                    ? TruncateText(_snapshot.ConversationTitle, 24)
                    : (string.IsNullOrEmpty(_snapshot.ConversationId)
                        ? "-"
                        : _snapshot.ConversationId.Substring(0, Math.Min(8, _snapshot.ConversationId.Length)));
                string pinTag = string.IsNullOrEmpty(_config.PinnedConversationId) ? "自动" : "锁定";
                string model = string.IsNullOrEmpty(_snapshot.Model) ? "-" : _snapshot.Model;

                DrawDetailRow(g, padX, y, "对话 / 模型", string.Format("{0} ({1}) | {2}", convLabel, pinTag, model), Color.FromArgb(228, 228, 231));
                y += lh;

                string exactTok = _snapshot.HasData
                    ? string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}  ({2:0.0}%)", _snapshot.TotalContextTokens, _config.MaxContextTokens, (_snapshot.TotalContextTokens * 100.0 / Math.Max(1, _config.MaxContextTokens)))
                    : (_snapshot.IsEmptyNewConversation ? "0（新对话）" : "暂无数据");
                DrawDetailRow(g, padX, y, "实时上下文", exactTok, dotColor);
                y += lh;

                string cacheInfo = _snapshot.HasData
                    ? string.Format(CultureInfo.InvariantCulture, "缓存 {0:N0} ({1:0.0}%) | 新增 {2:N0} | 输出 {3:N0}", _snapshot.CacheReadTokens, _snapshot.CacheHitRate * 100.0, _snapshot.InputTokens, _snapshot.OutputTokens)
                    : "-";
                DrawDetailRow(g, padX, y, "本步拆解", cacheInfo, Color.FromArgb(161, 161, 170));
                y += lh;

                string cpInfo = _snapshot.LastCheckpointBeforeTokens > 0
                    ? string.Format("压缩前峰值 {0}  ({1:HH:mm})", FormatTokens(_snapshot.LastCheckpointBeforeTokens), _snapshot.LastCheckpointUtc.ToLocalTime())
                    : "本对话暂无历史压缩记录";
                DrawDetailRow(g, padX, y, "上次压缩", cpInfo, Color.FromArgb(161, 161, 170));
                y += lh;

                string guide = "切换对话自动秒跟 | <100K绿 | 100-180K黄 | >180K红 | Ctrl+Alt+K";
                using (SolidBrush bTip = new SolidBrush(Color.FromArgb(113, 113, 122)))
                {
                    g.DrawString(guide, _fTip, bTip, new RectangleF(padX, y + S(3), Width - padX * 2, S(18)));
                }
            }
        }

        private static string TruncateText(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text;
            return text.Substring(0, maxChars - 1) + "…";
        }

        private void DrawMiniIconBtn(Graphics g, Rectangle rect, string symbol, bool hover)
        {
            if (hover)
            {
                using (GraphicsPath p = CreateRoundedRectPath(rect, S(4)))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(52, 52, 60)))
                {
                    g.FillPath(br, p);
                }
            }
            using (SolidBrush br = new SolidBrush(hover ? Color.White : Color.FromArgb(161, 161, 170)))
            {
                g.DrawString(symbol, _fMini, br, rect, _sfCenter);
            }
        }

        private void DrawDetailRow(Graphics g, int x, int y, string label, string value, Color valueColor)
        {
            using (SolidBrush bLbl = new SolidBrush(Color.FromArgb(113, 113, 122)))
            using (SolidBrush bVal = new SolidBrush(valueColor))
            {
                int lblW = S(76);
                g.DrawString(label, _fLbl, bLbl, new RectangleF(x, y, lblW, S(18)));
                g.DrawString(value, _fVal, bVal, new RectangleF(x + lblW, y, Width - x - lblW - S(10), S(18)), _sfValEllip);
            }
        }

        private void RebuildContextMenu()
        {
            _menu.Items.Clear();

            ToolStripMenuItem miShow = new ToolStripMenuItem(_userHidden ? "恢复浮窗显示" : "暂停隐藏浮窗");
            miShow.Click += delegate { ToggleVisibilityFromTray(); };
            _menu.Items.Add(miShow);

            ToolStripMenuItem miResetPos = new ToolStripMenuItem("归位到 Antigravity 顶栏居中");
            miResetPos.Click += delegate
            {
                _config.RelX = int.MinValue;
                _config.RelY = 3;
                SaveConfig();
                SyncWithAntigravityWindow();
            };
            _menu.Items.Add(miResetPos);

            ToolStripMenuItem miCompact = new ToolStripMenuItem("立即执行 /compact  (Ctrl+Alt+K)");
            miCompact.Click += delegate { TriggerCompactAction(); };
            _menu.Items.Add(miCompact);

            string calText = (_config.InputRelX != int.MinValue)
                ? "重新校准聊天输入框位置（3秒）"
                : "校准聊天输入框位置（3秒，可选）";
            ToolStripMenuItem miCal = new ToolStripMenuItem(calText);
            miCal.Click += delegate { StartCalibrateInputBox(); };
            _menu.Items.Add(miCal);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miOnlyAgy = new ToolStripMenuItem("仅在 Antigravity 客户端内显示（推荐）");
            miOnlyAgy.Checked = _config.OnlyWhenAntigravityActive;
            miOnlyAgy.Click += delegate { _config.OnlyWhenAntigravityActive = !_config.OnlyWhenAntigravityActive; SaveConfig(); SyncWithAntigravityWindow(); };
            _menu.Items.Add(miOnlyAgy);

            ToolStripMenuItem miAutoEnter = new ToolStripMenuItem("一键直发模式（自动回车发送）");
            miAutoEnter.Checked = _config.AutoSendEnter;
            miAutoEnter.Click += delegate { _config.AutoSendEnter = !_config.AutoSendEnter; SaveConfig(); };
            _menu.Items.Add(miAutoEnter);

            ToolStripMenuItem miGreenConfirm = new ToolStripMenuItem("绿灯防误触（<100K 点两次确认）");
            miGreenConfirm.Checked = _config.ConfirmOnGreen;
            miGreenConfirm.Click += delegate { _config.ConfirmOnGreen = !_config.ConfirmOnGreen; SaveConfig(); };
            _menu.Items.Add(miGreenConfirm);

            ToolStripMenuItem miConvRoot = new ToolStripMenuItem("切换监控对话");
            ToolStripMenuItem miAutoFollow = new ToolStripMenuItem("自动跟随当前查看对话（推荐）");
            miAutoFollow.Checked = string.IsNullOrEmpty(_config.PinnedConversationId);
            miAutoFollow.Click += delegate { _config.PinnedConversationId = ""; SaveConfig(); RequestAsyncRefresh(true); };
            miConvRoot.DropDownItems.Add(miAutoFollow);
            miConvRoot.DropDownItems.Add(new ToolStripSeparator());

            List<ConversationInfo> recents = _monitor.ListRecentConversations(8);
            for (int i = 0; i < recents.Count; i++)
            {
                ConversationInfo c = recents[i];
                string display = !string.IsNullOrEmpty(c.Title)
                    ? TruncateText(c.Title, 28)
                    : c.Id.Substring(0, Math.Min(8, c.Id.Length));
                DateTime ts = c.LastUserViewUtc > DateTime.MinValue ? c.LastUserViewUtc : c.LastWriteUtc;
                ToolStripMenuItem mi = new ToolStripMenuItem(
                    string.Format("{0}  ({1:MM-dd HH:mm})", display, ts.ToLocalTime()));
                mi.Checked = string.Equals(_config.PinnedConversationId, c.Id, StringComparison.OrdinalIgnoreCase);
                string cid = c.Id;
                mi.Click += delegate { _config.PinnedConversationId = cid; SaveConfig(); RequestAsyncRefresh(true); };
                miConvRoot.DropDownItems.Add(mi);
            }
            _menu.Items.Add(miConvRoot);

            ToolStripMenuItem miMaxRoot = new ToolStripMenuItem(string.Format("上下文窗口上限（当前 {0}）", FormatTokens(_config.MaxContextTokens)));
            long[] caps = new long[] { 200000, 1000000, 2000000 };
            for (int i = 0; i < caps.Length; i++)
            {
                long cap = caps[i];
                ToolStripMenuItem mi = new ToolStripMenuItem(FormatTokens(cap));
                mi.Checked = (_config.MaxContextTokens == cap);
                mi.Click += delegate { _config.MaxContextTokens = cap; SaveConfig(); Invalidate(); };
                miMaxRoot.DropDownItems.Add(mi);
            }
            _menu.Items.Add(miMaxRoot);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miStartup = new ToolStripMenuItem("随 Windows 开机自启");
            miStartup.Checked = IsStartupEnabled();
            miStartup.Click += delegate { ToggleStartup(); };
            _menu.Items.Add(miStartup);

            ToolStripMenuItem miOpenLog = new ToolStripMenuItem("打开当前对话日志目录");
            miOpenLog.Click += delegate
            {
                string dir = !string.IsNullOrEmpty(_snapshot.TranscriptPath) && File.Exists(_snapshot.TranscriptPath)
                    ? Path.GetDirectoryName(_snapshot.TranscriptPath)
                    : _monitor.BrainRoot;
                if (Directory.Exists(dir)) Process.Start("explorer.exe", dir);
            };
            _menu.Items.Add(miOpenLog);

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出监控程序");
            miExit.Click += delegate { Close(); };
            _menu.Items.Add(miExit);
        }

        private void ToggleVisibilityFromTray()
        {
            _userHidden = !_userHidden;
            if (_userHidden)
            {
                Visible = false;
            }
            else
            {
                SyncWithAntigravityWindow();
            }
        }

        private bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RUN_REG_KEY, false))
                {
                    return key != null && key.GetValue(RUN_VALUE_NAME) != null;
                }
            }
            catch { return false; }
        }

        private void ToggleStartup()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RUN_REG_KEY, true))
                {
                    if (key == null) return;
                    if (key.GetValue(RUN_VALUE_NAME) != null)
                    {
                        key.DeleteValue(RUN_VALUE_NAME, false);
                        ShowToast("已关闭开机自启", Color.FromArgb(161, 161, 170), 2000);
                    }
                    else
                    {
                        key.SetValue(RUN_VALUE_NAME, "\"" + Application.ExecutablePath + "\"");
                        ShowToast("已开启开机自启", Color.FromArgb(34, 197, 94), 2000);
                    }
                }
            }
            catch (Exception ex)
            {
                ShowToast("自启设置失败: " + ex.Message, Color.FromArgb(239, 68, 68), 3000);
            }
        }

        private void UpdateTrayIcon(int level)
        {
            if (level == _lastTrayLevel && _currentTrayIcon != null) return;
            _lastTrayLevel = level;

            Color c = level == 2 ? Color.FromArgb(239, 68, 68)
                    : level == 1 ? Color.FromArgb(245, 158, 11)
                    : Color.FromArgb(34, 197, 94);

            using (Bitmap bmp = new Bitmap(16, 16))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 24, 27)))
                    g.FillEllipse(bg, 1, 1, 14, 14);
                using (Pen pen = new Pen(c, 2f))
                    g.DrawEllipse(pen, 2, 2, 12, 12);
                using (SolidBrush dot = new SolidBrush(c))
                    g.FillEllipse(dot, 5, 5, 6, 6);

                IntPtr hIcon = bmp.GetHicon();
                Icon newIcon = (Icon)Icon.FromHandle(hIcon).Clone();
                NativeMethods.DestroyIcon(hIcon);

                Icon old = _currentTrayIcon;
                _currentTrayIcon = newIcon;
                _trayIcon.Icon = newIcon;
                if (old != null) old.Dispose();
            }
        }

        private static GraphicsPath CreateRoundedRectPath(Rectangle rect, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static string FormatTokens(long tokens)
        {
            if (tokens >= 1000000) return string.Format(CultureInfo.InvariantCulture, "{0:0.##}M", tokens / 1000000.0);
            if (tokens >= 1000) return string.Format(CultureInfo.InvariantCulture, "{0:0.0}K", tokens / 1000.0);
            return tokens.ToString();
        }

        private static AppConfig LoadConfig(string path)
        {
            AppConfig cfg = new AppConfig();
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    cfg.RelX = JsonLite.GetInt(json, "RelX", cfg.RelX);
                    cfg.RelY = JsonLite.GetInt(json, "RelY", cfg.RelY);
                    cfg.InputRelX = JsonLite.GetInt(json, "InputRelX", cfg.InputRelX);
                    cfg.InputRelY = JsonLite.GetInt(json, "InputRelY", cfg.InputRelY);
                    cfg.MaxContextTokens = JsonLite.GetLong(json, "MaxContextTokens", cfg.MaxContextTokens);
                    cfg.YellowThreshold = JsonLite.GetLong(json, "YellowThreshold", cfg.YellowThreshold);
                    cfg.RedThreshold = JsonLite.GetLong(json, "RedThreshold", cfg.RedThreshold);
                    cfg.AutoSendEnter = JsonLite.GetBool(json, "AutoSendEnter", cfg.AutoSendEnter);
                    cfg.ConfirmOnGreen = JsonLite.GetBool(json, "ConfirmOnGreen", cfg.ConfirmOnGreen);
                    cfg.OnlyWhenAntigravityActive = JsonLite.GetBool(json, "OnlyWhenAntigravityActive", cfg.OnlyWhenAntigravityActive);
                    cfg.Opacity = JsonLite.GetDouble(json, "Opacity", cfg.Opacity);
                    cfg.Expanded = JsonLite.GetBool(json, "Expanded", cfg.Expanded);
                    cfg.PinnedConversationId = JsonLite.GetString(json, "PinnedConversationId", cfg.PinnedConversationId);
                }
            }
            catch { }
            return cfg;
        }

        private void SaveConfig()
        {
            try
            {
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"RelX\":{0},\"RelY\":{1},\"InputRelX\":{2},\"InputRelY\":{3},\"MaxContextTokens\":{4},\"YellowThreshold\":{5},\"RedThreshold\":{6},\"AutoSendEnter\":{7},\"ConfirmOnGreen\":{8},\"OnlyWhenAntigravityActive\":{9},\"Opacity\":{10:0.##},\"Expanded\":{11},\"PinnedConversationId\":\"{12}\"}}",
                    _config.RelX,
                    _config.RelY,
                    _config.InputRelX,
                    _config.InputRelY,
                    _config.MaxContextTokens,
                    _config.YellowThreshold,
                    _config.RedThreshold,
                    _config.AutoSendEnter ? "true" : "false",
                    _config.ConfirmOnGreen ? "true" : "false",
                    _config.OnlyWhenAntigravityActive ? "true" : "false",
                    _config.Opacity,
                    _config.Expanded ? "true" : "false",
                    JsonLite.Escape(_config.PinnedConversationId));
                File.WriteAllText(_configPath, json, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    internal static class Program
    {
        private static Mutex _singleInstanceMutex;

        private static bool HasArg(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string GetArgPrefix(string[] args, string prefix)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] != null && args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length);
            }
            return null;
        }

        [STAThread]
        private static int Main(string[] args)
        {
            if (HasArg(args, "--self-test"))
            {
                Stopwatch sw = Stopwatch.StartNew();
                TranscriptMonitor mon = new TranscriptMonitor();
                ContextSnapshot snap = mon.Poll("", true, true);
                sw.Stop();

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("HasData=" + snap.HasData);
                sb.AppendLine("ConversationId=" + snap.ConversationId);
                sb.AppendLine("ConversationTitle=" + snap.ConversationTitle);
                sb.AppendLine(string.Format("TotalContextTokens={0} ({1})", snap.TotalContextTokens, MonitorForm.FormatTokens(snap.TotalContextTokens)));
                sb.AppendLine("PollMs=" + sw.ElapsedMilliseconds);

                string outPath = GetArgPrefix(args, "--out=");
                if (!string.IsNullOrEmpty(outPath))
                {
                    File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
                }
                else
                {
                    NativeMethods.AttachConsole(-1);
                    Console.Write(sb.ToString());
                }
                return snap.HasData ? 0 : 2;
            }

            NativeMethods.SetProcessDPIAware();

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "Local\\AntigravityContextMonitor_SingleInstance_Gui", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("Antigravity 上下文监控已经在运行中（切换回 Antigravity 客户端即可在顶部看到，或查看右下角系统托盘）。",
                    "Antigravity Context Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MonitorForm());
            return 0;
        }
    }
}
