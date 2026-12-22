// ============================================================================
//  Settings - comprehensive key=value configuration next to the executable.
//  Human-readable, resilient to missing/unknown keys, live-reloadable by the
//  island and Dynamic Island Studio.
// ============================================================================
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace DynamicIsland
{
    internal enum ThemePreset
    {
        Dynamic = 0,
        Oled = 1,
        Glass = 2,
        Lavender = 3,
        Emerald = 4,
        Sunset = 5,
        Ocean = 6,
        Custom = 7
    }

    internal enum FullscreenBehavior
    {
        FlatBar = 0,
        Hide = 1,
        Keep = 2
    }

    internal enum CornerStyle
    {
        Pill = 0,
        Rounded = 1,
        Compact = 2
    }

    internal enum SpringPreset
    {
        Smooth = 0,
        Standard = 1,
        Snappy = 2
    }

    internal sealed class Settings
    {
        // ---- Layout & Display ----
        /// <summary>Collapsed pill width in design pixels (96 dpi). 16 = a fat dot.</summary>
        public int IdleWidth = 62;

        /// <summary>Expanded panel width in design pixels. Up to the full screen width.</summary>
        public int OpenWidth = 420;

        /// <summary>Horizontal offset along the top edge: negative = left, positive = right.</summary>
        public int OffsetX = 0;

        /// <summary>Target monitor index: -1 = primary screen, 0..N = specific screen.</summary>
        public int MonitorIndex = -1;

        /// <summary>Behavior when a fullscreen app is active on the island's monitor.</summary>
        public FullscreenBehavior FullscreenMode = FullscreenBehavior.FlatBar;

        // ---- Appearance & Material You ----
        public ThemePreset Theme = ThemePreset.Dynamic;
        public string CustomAccentHex = "#A8C7FA";
        public bool StudioDark = true;
        public int Opacity = 97;            // 65..100
        public CornerStyle Corners = CornerStyle.Pill;
        public SpringPreset Spring = SpringPreset.Standard;
        public bool ShowSeconds = false;
        public bool Use12HourClock = false;

        // ---- Modules & Sensors ----
        public bool EnableMedia = true;
        public bool EnableMic = true;
        public bool EnableCharge = true;
        public bool EnableDevices = true;
        public bool EnableLanguage = true;
        public bool EnableRadio = true;
        public bool EnableDownloads = true;
        public bool EnableAppLaunch = true;
        public bool EnableSystemMonitor = true;
        public bool EnableWeather = true;
        public bool EnableShelf = true;
        public bool EnableClipboard = true;

        // ---- Weather ----
        public string WeatherCity = "Kyiv";
        public bool WeatherFahrenheit = false;

        // ---- Focus, DND, Pomodoro & Audio ----
        public bool DndEnabled = false;
        public bool DndScheduleEnabled = false;
        public int DndStartHour = 23;
        public int DndStartMinute = 0;
        public int DndEndHour = 8;
        public int DndEndMinute = 0;
        public bool DndAllowAlarms = true;

        public bool SoundsEnabled = true;
        public int PomodoroWorkMin = 25;
        public int PomodoroBreakMin = 5;

        // ---- Global Hotkeys ----
        public bool HotkeysEnabled = true;
        public string HotkeyToggleIsland = "Alt+I";
        public string HotkeyToggleDnd = "Alt+Shift+D";
        public string HotkeyPomodoro = "Alt+Shift+P";
        public string HotkeyOpenStudio = "Alt+Shift+S";

        // ---- Allowed ranges ----
        public const int MinIdleWidth = 16;
        public const int MaxIdleWidth = 220;
        public const int MinOpenWidth = 360;
        public const int MaxOpenWidth = 4000;
        public const int MaxOffset = 2000;
        public const int MinOpacity = 65;
        public const int MaxOpacity = 100;

        public static string FilePath
        {
            get
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                return Path.Combine(dir, "settings.ini");
            }
        }

        public Settings Clone()
        {
            return (Settings)MemberwiseClone();
        }

        public void CopyFrom(Settings other)
        {
            if (other == null) return;
            IdleWidth = Clamp(other.IdleWidth);
            OpenWidth = ClampOpen(other.OpenWidth);
            OffsetX = ClampOffset(other.OffsetX);
            MonitorIndex = other.MonitorIndex;
            FullscreenMode = other.FullscreenMode;
            Theme = other.Theme;
            CustomAccentHex = NormalizeHex(other.CustomAccentHex);
            StudioDark = other.StudioDark;
            Opacity = ClampOpacity(other.Opacity);
            Corners = other.Corners;
            Spring = other.Spring;
            ShowSeconds = other.ShowSeconds;
            Use12HourClock = other.Use12HourClock;
            EnableMedia = other.EnableMedia;
            EnableMic = other.EnableMic;
            EnableCharge = other.EnableCharge;
            EnableDevices = other.EnableDevices;
            EnableLanguage = other.EnableLanguage;
            EnableRadio = other.EnableRadio;
            EnableDownloads = other.EnableDownloads;
            EnableAppLaunch = other.EnableAppLaunch;
            EnableSystemMonitor = other.EnableSystemMonitor;
            EnableWeather = other.EnableWeather;
            EnableShelf = other.EnableShelf;
            EnableClipboard = other.EnableClipboard;
            WeatherCity = string.IsNullOrEmpty(other.WeatherCity) ? "Kyiv" : other.WeatherCity.Trim();
            WeatherFahrenheit = other.WeatherFahrenheit;
            DndEnabled = other.DndEnabled;
            DndScheduleEnabled = other.DndScheduleEnabled;
            DndStartHour = ClampHour(other.DndStartHour);
            DndStartMinute = ClampMinute(other.DndStartMinute);
            DndEndHour = ClampHour(other.DndEndHour);
            DndEndMinute = ClampMinute(other.DndEndMinute);
            DndAllowAlarms = other.DndAllowAlarms;
            SoundsEnabled = other.SoundsEnabled;
            PomodoroWorkMin = ClampRange(other.PomodoroWorkMin, 5, 90);
            PomodoroBreakMin = ClampRange(other.PomodoroBreakMin, 1, 30);
            HotkeysEnabled = other.HotkeysEnabled;
            HotkeyToggleIsland = string.IsNullOrEmpty(other.HotkeyToggleIsland) ? "Alt+I" : other.HotkeyToggleIsland.Trim();
            HotkeyToggleDnd = string.IsNullOrEmpty(other.HotkeyToggleDnd) ? "Alt+Shift+D" : other.HotkeyToggleDnd.Trim();
            HotkeyPomodoro = string.IsNullOrEmpty(other.HotkeyPomodoro) ? "Alt+Shift+P" : other.HotkeyPomodoro.Trim();
            HotkeyOpenStudio = string.IsNullOrEmpty(other.HotkeyOpenStudio) ? "Alt+Shift+S" : other.HotkeyOpenStudio.Trim();
        }

        public bool IsDndActiveNow(DateTime now)
        {
            if (DndEnabled) return true;
            if (!DndScheduleEnabled) return false;
            int cur = now.Hour * 60 + now.Minute;
            int start = DndStartHour * 60 + DndStartMinute;
            int end = DndEndHour * 60 + DndEndMinute;
            if (start == end) return false;
            if (start < end) return cur >= start && cur < end;
            return cur >= start || cur < end;
        }

        public Color GetCustomAccentColor()
        {
            return ParseHexColor(CustomAccentHex, Color.FromArgb(168, 199, 250));
        }

        public static Color ParseHexColor(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            string s = hex.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length != 6) return fallback;
            int rgb;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
                return fallback;
            return Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }

        public static string NormalizeHex(string hex)
        {
            Color c = ParseHexColor(hex, Color.FromArgb(168, 199, 250));
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        public static Settings Load()
        {
            return LoadFrom(FilePath, true);
        }

        public static Settings LoadFrom(string path, bool createDefaultIfMissing)
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(path))
                {
                    if (createDefaultIfMissing) s.SaveTo(path);
                    return s;
                }
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();
                    ApplyKey(s, key, val);
                }
            }
            catch { }
            return s;
        }

        private static void ApplyKey(Settings s, string key, string val)
        {
            int n;
            bool b;
            switch (key)
            {
                case "idlewidth":
                    if (TryInt(val, out n)) s.IdleWidth = Clamp(n);
                    break;
                case "openwidth":
                    if (TryInt(val, out n)) s.OpenWidth = ClampOpen(n);
                    break;
                case "offsetx":
                    if (TryInt(val, out n)) s.OffsetX = ClampOffset(n);
                    break;
                case "monitor":
                case "monitorindex":
                    if (TryInt(val, out n)) s.MonitorIndex = ClampRange(n, -1, 15);
                    break;
                case "fullscreen":
                case "fullscreenmode":
                    s.FullscreenMode = ParseEnum(val, FullscreenBehavior.FlatBar);
                    break;
                case "theme":
                    s.Theme = ParseEnum(val, ThemePreset.Dynamic);
                    break;
                case "customaccent":
                case "accent":
                    s.CustomAccentHex = NormalizeHex(val);
                    break;
                case "studiodark":
                    if (TryBool(val, out b)) s.StudioDark = b;
                    break;
                case "opacity":
                    if (TryInt(val, out n)) s.Opacity = ClampOpacity(n);
                    break;
                case "corners":
                    s.Corners = ParseEnum(val, CornerStyle.Pill);
                    break;
                case "spring":
                    s.Spring = ParseEnum(val, SpringPreset.Standard);
                    break;
                case "showseconds":
                    if (TryBool(val, out b)) s.ShowSeconds = b;
                    break;
                case "clock12h":
                    if (TryBool(val, out b)) s.Use12HourClock = b;
                    break;
                case "enablemedia":
                    if (TryBool(val, out b)) s.EnableMedia = b;
                    break;
                case "enablemic":
                    if (TryBool(val, out b)) s.EnableMic = b;
                    break;
                case "enablecharge":
                    if (TryBool(val, out b)) s.EnableCharge = b;
                    break;
                case "enabledevices":
                    if (TryBool(val, out b)) s.EnableDevices = b;
                    break;
                case "enablelanguage":
                    if (TryBool(val, out b)) s.EnableLanguage = b;
                    break;
                case "enableradio":
                    if (TryBool(val, out b)) s.EnableRadio = b;
                    break;
                case "enabledownloads":
                    if (TryBool(val, out b)) s.EnableDownloads = b;
                    break;
                case "enableapplaunch":
                    if (TryBool(val, out b)) s.EnableAppLaunch = b;
                    break;
                case "enablesystemmonitor":
                    if (TryBool(val, out b)) s.EnableSystemMonitor = b;
                    break;
                case "enableweather":
                    if (TryBool(val, out b)) s.EnableWeather = b;
                    break;
                case "enableshelf":
                    if (TryBool(val, out b)) s.EnableShelf = b;
                    break;
                case "enableclipboard":
                    if (TryBool(val, out b)) s.EnableClipboard = b;
                    break;
                case "weathercity":
                    if (val.Length > 0) s.WeatherCity = val;
                    break;
                case "weatherfahrenheit":
                    if (TryBool(val, out b)) s.WeatherFahrenheit = b;
                    break;
                case "dnd":
                case "dndenabled":
                    if (TryBool(val, out b)) s.DndEnabled = b;
                    break;
                case "dndschedule":
                    if (TryBool(val, out b)) s.DndScheduleEnabled = b;
                    break;
                case "dndstart":
                    ParseHm(val, ref s.DndStartHour, ref s.DndStartMinute);
                    break;
                case "dndend":
                    ParseHm(val, ref s.DndEndHour, ref s.DndEndMinute);
                    break;
                case "dndallowalarms":
                    if (TryBool(val, out b)) s.DndAllowAlarms = b;
                    break;
                case "sounds":
                case "soundsenabled":
                    if (TryBool(val, out b)) s.SoundsEnabled = b;
                    break;
                case "pomodorowork":
                    if (TryInt(val, out n)) s.PomodoroWorkMin = ClampRange(n, 5, 90);
                    break;
                case "pomodorobreak":
                    if (TryInt(val, out n)) s.PomodoroBreakMin = ClampRange(n, 1, 30);
                    break;
                case "hotkeys":
                case "hotkeysenabled":
                    if (TryBool(val, out b)) s.HotkeysEnabled = b;
                    break;
                case "hotkeytoggle":
                    if (val.Length > 0) s.HotkeyToggleIsland = val;
                    break;
                case "hotkeydnd":
                    if (val.Length > 0) s.HotkeyToggleDnd = val;
                    break;
                case "hotkeypomodoro":
                    if (val.Length > 0) s.HotkeyPomodoro = val;
                    break;
                case "hotkeystudio":
                    if (val.Length > 0) s.HotkeyOpenStudio = val;
                    break;
            }
        }

        public void Save()
        {
            SaveTo(FilePath);
        }

        public void SaveTo(string path)
        {
            try
            {
                using (StreamWriter w = new StreamWriter(path, false))
                {
                    w.WriteLine("# Dynamic Island & Studio settings");
                    w.WriteLine("# Layout & Display");
                    w.WriteLine("idlewidth=" + IdleWidth.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("openwidth=" + OpenWidth.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("offsetx=" + OffsetX.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("monitor=" + MonitorIndex.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("fullscreen=" + FullscreenMode.ToString());
                    w.WriteLine("");
                    w.WriteLine("# Appearance & Material You");
                    w.WriteLine("theme=" + Theme.ToString());
                    w.WriteLine("customaccent=" + NormalizeHex(CustomAccentHex));
                    w.WriteLine("studiodark=" + (StudioDark ? "true" : "false"));
                    w.WriteLine("opacity=" + Opacity.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("corners=" + Corners.ToString());
                    w.WriteLine("spring=" + Spring.ToString());
                    w.WriteLine("showseconds=" + (ShowSeconds ? "true" : "false"));
                    w.WriteLine("clock12h=" + (Use12HourClock ? "true" : "false"));
                    w.WriteLine("");
                    w.WriteLine("# Modules & Sensors");
                    w.WriteLine("enablemedia=" + (EnableMedia ? "true" : "false"));
                    w.WriteLine("enablemic=" + (EnableMic ? "true" : "false"));
                    w.WriteLine("enablecharge=" + (EnableCharge ? "true" : "false"));
                    w.WriteLine("enabledevices=" + (EnableDevices ? "true" : "false"));
                    w.WriteLine("enablelanguage=" + (EnableLanguage ? "true" : "false"));
                    w.WriteLine("enableradio=" + (EnableRadio ? "true" : "false"));
                    w.WriteLine("enabledownloads=" + (EnableDownloads ? "true" : "false"));
                    w.WriteLine("enableapplaunch=" + (EnableAppLaunch ? "true" : "false"));
                    w.WriteLine("enablesystemmonitor=" + (EnableSystemMonitor ? "true" : "false"));
                    w.WriteLine("enableweather=" + (EnableWeather ? "true" : "false"));
                    w.WriteLine("enableshelf=" + (EnableShelf ? "true" : "false"));
                    w.WriteLine("enableclipboard=" + (EnableClipboard ? "true" : "false"));
                    w.WriteLine("");
                    w.WriteLine("# Weather");
                    w.WriteLine("weathercity=" + (WeatherCity ?? "Kyiv"));
                    w.WriteLine("weatherfahrenheit=" + (WeatherFahrenheit ? "true" : "false"));
                    w.WriteLine("");
                    w.WriteLine("# Focus, DND, Pomodoro & Audio");
                    w.WriteLine("dnd=" + (DndEnabled ? "true" : "false"));
                    w.WriteLine("dndschedule=" + (DndScheduleEnabled ? "true" : "false"));
                    w.WriteLine(string.Format(CultureInfo.InvariantCulture, "dndstart={0:00}:{1:00}", DndStartHour, DndStartMinute));
                    w.WriteLine(string.Format(CultureInfo.InvariantCulture, "dndend={0:00}:{1:00}", DndEndHour, DndEndMinute));
                    w.WriteLine("dndallowalarms=" + (DndAllowAlarms ? "true" : "false"));
                    w.WriteLine("sounds=" + (SoundsEnabled ? "true" : "false"));
                    w.WriteLine("pomodorowork=" + PomodoroWorkMin.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("pomodorobreak=" + PomodoroBreakMin.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("");
                    w.WriteLine("# Global Hotkeys");
                    w.WriteLine("hotkeys=" + (HotkeysEnabled ? "true" : "false"));
                    w.WriteLine("hotkeytoggle=" + (HotkeyToggleIsland ?? "Alt+I"));
                    w.WriteLine("hotkeydnd=" + (HotkeyToggleDnd ?? "Alt+Shift+D"));
                    w.WriteLine("hotkeypomodoro=" + (HotkeyPomodoro ?? "Alt+Shift+P"));
                    w.WriteLine("hotkeystudio=" + (HotkeyOpenStudio ?? "Alt+Shift+S"));
                }
            }
            catch { }
        }

        private static bool TryInt(string s, out int v)
        {
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }

        private static bool TryBool(string s, out bool v)
        {
            string l = s.Trim().ToLowerInvariant();
            if (l == "1" || l == "true" || l == "yes" || l == "on") { v = true; return true; }
            if (l == "0" || l == "false" || l == "no" || l == "off") { v = false; return true; }
            v = false;
            return false;
        }

        private static T ParseEnum<T>(string s, T fallback) where T : struct
        {
            try
            {
                return (T)Enum.Parse(typeof(T), s, true);
            }
            catch { return fallback; }
        }

        private static void ParseHm(string s, ref int hour, ref int minute)
        {
            string[] p = s.Split(':');
            if (p.Length != 2) return;
            int h, m;
            if (TryInt(p[0], out h) && TryInt(p[1], out m))
            {
                hour = ClampHour(h);
                minute = ClampMinute(m);
            }
        }

        public static int Clamp(int w) { return ClampRange(w, MinIdleWidth, MaxIdleWidth); }
        public static int ClampOpen(int w) { return ClampRange(w, MinOpenWidth, MaxOpenWidth); }
        public static int ClampOffset(int w) { return ClampRange(w, -MaxOffset, MaxOffset); }
        public static int ClampOpacity(int v) { return ClampRange(v, MinOpacity, MaxOpacity); }
        public static int ClampHour(int h) { return ClampRange(h, 0, 23); }
        public static int ClampMinute(int m) { return ClampRange(m, 0, 59); }

        public static int ClampRange(int v, int lo, int hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }
    }
}
