// ============================================================================
//  Settings - comprehensive key=value configuration next to the executable.
//  Covers layout, edge anchoring, idle display styles, themes, custom surface
//  colours, borders, shadows, visualizers, hover/click triggers, modules,
//  weather, DND schedule, Pomodoro, sounds, hotkeys, and 1-click profiles.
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
        Custom = 7,
        Sakura = 8,
        Amber = 9,
        Crimson = 10,
        Cyberpunk = 11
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

    internal enum ScreenEdge
    {
        Top = 0,
        Bottom = 1
    }

    internal enum IdlePillStyle
    {
        AccentDot = 0,
        Clock = 1,
        ClockWeather = 2,
        CpuRam = 3,
        PureBlank = 4
    }

    internal enum RimStyle
    {
        Tonal = 0,
        Glow = 1,
        Neon = 2,
        None = 3
    }

    internal enum VisualizerStyle
    {
        Bars = 0,
        Wave = 1,
        Dots = 2,
        Spectrum = 3
    }

    internal enum OpenTriggerMode
    {
        Hover = 0,
        Click = 1
    }

    internal sealed class Settings
    {
        // ---- Layout & Display ----
        public int IdleWidth = 62;
        public int IdleHeight = 38;          // 24..52 dp
        public int OpenWidth = 440;          // 360..4000 dp
        public int OpenHeight = 278;         // 252..340 dp
        public int OffsetX = 0;
        public int MarginY = 7;              // 0..40 dp distance from screen edge
        public ScreenEdge Edge = ScreenEdge.Top;
        public int MonitorIndex = -1;
        public FullscreenBehavior FullscreenMode = FullscreenBehavior.FlatBar;

        // ---- Behavior & Triggers ----
        public OpenTriggerMode OpenTrigger = OpenTriggerMode.Hover;
        public int HoverDelayMs = 80;        // 0..600 ms
        public int CloseDelayMs = 220;       // 0..1500 ms
        public int DefaultTab = -1;          // -1 = last used, 0..4 = fixed tab
        public bool ShowQuickDock = true;

        // ---- Appearance & Material You ----
        public ThemePreset Theme = ThemePreset.Dynamic;
        public string CustomAccentHex = "#A8C7FA";
        public bool UseCustomSurface = false;
        public string CustomSurfaceHex = "#1A1C24";
        public bool StudioDark = true;
        public int Opacity = 97;             // 65..100
        public int ShadowStrength = 70;      // 0..100
        public int FontScale = 100;          // 85..120 (%)
        public CornerStyle Corners = CornerStyle.Pill;
        public RimStyle Border = RimStyle.Tonal;
        public VisualizerStyle Visualizer = VisualizerStyle.Bars;
        public IdlePillStyle IdleStyle = IdlePillStyle.AccentDot;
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
        public bool EnableNotes = true;
        public bool EnableAudioReactive = true;

        // ---- Weather ----
        public string WeatherCity = "Kyiv";
        public bool WeatherFahrenheit = false;

        // ---- Focus, DND, Pomodoro, Caffeine & Audio ----
        public bool DndEnabled = false;
        public bool DndScheduleEnabled = false;
        public int DndStartHour = 23;
        public int DndStartMinute = 0;
        public int DndEndHour = 8;
        public int DndEndMinute = 0;
        public bool DndAllowAlarms = true;

        public bool KeepAwakeEnabled = false;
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
        public const int MaxIdleWidth = 260;
        public const int MinIdleHeight = 24;
        public const int MaxIdleHeight = 52;
        public const int MinOpenWidth = 360;
        public const int MaxOpenWidth = 4000;
        public const int MinOpenHeight = 252;
        public const int MaxOpenHeight = 340;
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
            IdleHeight = ClampRange(other.IdleHeight, MinIdleHeight, MaxIdleHeight);
            OpenWidth = ClampOpen(other.OpenWidth);
            OpenHeight = ClampRange(other.OpenHeight, MinOpenHeight, MaxOpenHeight);
            OffsetX = ClampOffset(other.OffsetX);
            MarginY = ClampRange(other.MarginY, 0, 40);
            Edge = other.Edge;
            MonitorIndex = ClampRange(other.MonitorIndex, -1, 15);
            FullscreenMode = other.FullscreenMode;

            OpenTrigger = other.OpenTrigger;
            HoverDelayMs = ClampRange(other.HoverDelayMs, 0, 600);
            CloseDelayMs = ClampRange(other.CloseDelayMs, 0, 1500);
            DefaultTab = ClampRange(other.DefaultTab, -1, 4);
            ShowQuickDock = other.ShowQuickDock;

            Theme = other.Theme;
            CustomAccentHex = NormalizeHex(other.CustomAccentHex);
            UseCustomSurface = other.UseCustomSurface;
            CustomSurfaceHex = NormalizeHex(other.CustomSurfaceHex);
            StudioDark = other.StudioDark;
            Opacity = ClampOpacity(other.Opacity);
            ShadowStrength = ClampRange(other.ShadowStrength, 0, 100);
            FontScale = ClampRange(other.FontScale, 85, 120);
            Corners = other.Corners;
            Border = other.Border;
            Visualizer = other.Visualizer;
            IdleStyle = other.IdleStyle;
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
            EnableNotes = other.EnableNotes;
            EnableAudioReactive = other.EnableAudioReactive;

            WeatherCity = string.IsNullOrEmpty(other.WeatherCity) ? "Kyiv" : other.WeatherCity.Trim();
            WeatherFahrenheit = other.WeatherFahrenheit;
            DndEnabled = other.DndEnabled;
            DndScheduleEnabled = other.DndScheduleEnabled;
            DndStartHour = ClampHour(other.DndStartHour);
            DndStartMinute = ClampMinute(other.DndStartMinute);
            DndEndHour = ClampHour(other.DndEndHour);
            DndEndMinute = ClampMinute(other.DndEndMinute);
            DndAllowAlarms = other.DndAllowAlarms;
            KeepAwakeEnabled = other.KeepAwakeEnabled;
            SoundsEnabled = other.SoundsEnabled;
            PomodoroWorkMin = ClampRange(other.PomodoroWorkMin, 5, 90);
            PomodoroBreakMin = ClampRange(other.PomodoroBreakMin, 1, 30);
            HotkeysEnabled = other.HotkeysEnabled;
            HotkeyToggleIsland = string.IsNullOrEmpty(other.HotkeyToggleIsland) ? "Alt+I" : other.HotkeyToggleIsland.Trim();
            HotkeyToggleDnd = string.IsNullOrEmpty(other.HotkeyToggleDnd) ? "Alt+Shift+D" : other.HotkeyToggleDnd.Trim();
            HotkeyPomodoro = string.IsNullOrEmpty(other.HotkeyPomodoro) ? "Alt+Shift+P" : other.HotkeyPomodoro.Trim();
            HotkeyOpenStudio = string.IsNullOrEmpty(other.HotkeyOpenStudio) ? "Alt+Shift+S" : other.HotkeyOpenStudio.Trim();
        }

        /// <summary>Applies one of the built-in 1-click customization profiles.</summary>
        public void ApplyProfile(string profileName)
        {
            string k = (profileName ?? "").Trim().ToLowerInvariant();
            if (k == "stealth")
            {
                Theme = ThemePreset.Oled;
                UseCustomSurface = false;
                Border = RimStyle.None;
                IdleStyle = IdlePillStyle.PureBlank;
                IdleWidth = 54;
                IdleHeight = 32;
                MarginY = 4;
                Edge = ScreenEdge.Top;
                Corners = CornerStyle.Pill;
                Opacity = 98;
                ShadowStrength = 35;
                OpenTrigger = OpenTriggerMode.Click;
                Visualizer = VisualizerStyle.Dots;
            }
            else if (k == "cyber" || k == "neon")
            {
                Theme = ThemePreset.Cyberpunk;
                UseCustomSurface = false;
                Border = RimStyle.Glow;
                IdleStyle = IdlePillStyle.ClockWeather;
                IdleWidth = 158;
                IdleHeight = 38;
                MarginY = 8;
                Edge = ScreenEdge.Top;
                Corners = CornerStyle.Rounded;
                Opacity = 95;
                ShadowStrength = 90;
                OpenTrigger = OpenTriggerMode.Hover;
                Visualizer = VisualizerStyle.Wave;
                Spring = SpringPreset.Snappy;
            }
            else if (k == "pro" || k == "productivity")
            {
                Theme = ThemePreset.Ocean;
                UseCustomSurface = false;
                Border = RimStyle.Tonal;
                IdleStyle = IdlePillStyle.CpuRam;
                IdleWidth = 178;
                IdleHeight = 36;
                OpenWidth = 480;
                OpenHeight = 292;
                MarginY = 6;
                Edge = ScreenEdge.Top;
                HoverDelayMs = 200;
                CloseDelayMs = 350;
                ShowSeconds = true;
                Visualizer = VisualizerStyle.Spectrum;
            }
            else if (k == "bottom" || k == "dock")
            {
                Theme = ThemePreset.Emerald;
                UseCustomSurface = false;
                Border = RimStyle.Tonal;
                IdleStyle = IdlePillStyle.ClockWeather;
                IdleWidth = 154;
                IdleHeight = 38;
                MarginY = 10;
                Edge = ScreenEdge.Bottom;
                Corners = CornerStyle.Pill;
                Opacity = 94;
                ShadowStrength = 80;
                OpenTrigger = OpenTriggerMode.Hover;
                Visualizer = VisualizerStyle.Bars;
            }
            else
            {
                // Material You Classic
                Theme = ThemePreset.Dynamic;
                UseCustomSurface = false;
                Border = RimStyle.Tonal;
                IdleStyle = IdlePillStyle.AccentDot;
                IdleWidth = 62;
                IdleHeight = 38;
                OpenWidth = 440;
                OpenHeight = 278;
                MarginY = 7;
                Edge = ScreenEdge.Top;
                Corners = CornerStyle.Pill;
                Opacity = 97;
                ShadowStrength = 70;
                OpenTrigger = OpenTriggerMode.Hover;
                HoverDelayMs = 80;
                CloseDelayMs = 220;
                Visualizer = VisualizerStyle.Bars;
                Spring = SpringPreset.Standard;
                ShowSeconds = false;
            }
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

        public Color GetCustomSurfaceColor()
        {
            return ParseHexColor(CustomSurfaceHex, Color.FromArgb(26, 28, 36));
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
                case "idlewidth": if (TryInt(val, out n)) s.IdleWidth = Clamp(n); break;
                case "idleheight": if (TryInt(val, out n)) s.IdleHeight = ClampRange(n, MinIdleHeight, MaxIdleHeight); break;
                case "openwidth": if (TryInt(val, out n)) s.OpenWidth = ClampOpen(n); break;
                case "openheight": if (TryInt(val, out n)) s.OpenHeight = ClampRange(n, MinOpenHeight, MaxOpenHeight); break;
                case "offsetx": if (TryInt(val, out n)) s.OffsetX = ClampOffset(n); break;
                case "marginy": if (TryInt(val, out n)) s.MarginY = ClampRange(n, 0, 40); break;
                case "edge": s.Edge = ParseEnum(val, ScreenEdge.Top); break;
                case "monitor":
                case "monitorindex": if (TryInt(val, out n)) s.MonitorIndex = ClampRange(n, -1, 15); break;
                case "fullscreen":
                case "fullscreenmode": s.FullscreenMode = ParseEnum(val, FullscreenBehavior.FlatBar); break;
                case "opentrigger": s.OpenTrigger = ParseEnum(val, OpenTriggerMode.Hover); break;
                case "hoverdelay": if (TryInt(val, out n)) s.HoverDelayMs = ClampRange(n, 0, 600); break;
                case "closedelay": if (TryInt(val, out n)) s.CloseDelayMs = ClampRange(n, 0, 1500); break;
                case "defaulttab": if (TryInt(val, out n)) s.DefaultTab = ClampRange(n, -1, 4); break;
                case "showquickdock": if (TryBool(val, out b)) s.ShowQuickDock = b; break;
                case "theme": s.Theme = ParseEnum(val, ThemePreset.Dynamic); break;
                case "customaccent":
                case "accent": s.CustomAccentHex = NormalizeHex(val); break;
                case "usecustomsurface": if (TryBool(val, out b)) s.UseCustomSurface = b; break;
                case "customsurface": s.CustomSurfaceHex = NormalizeHex(val); break;
                case "studiodark": if (TryBool(val, out b)) s.StudioDark = b; break;
                case "opacity": if (TryInt(val, out n)) s.Opacity = ClampOpacity(n); break;
                case "shadow": if (TryInt(val, out n)) s.ShadowStrength = ClampRange(n, 0, 100); break;
                case "fontscale": if (TryInt(val, out n)) s.FontScale = ClampRange(n, 85, 120); break;
                case "corners": s.Corners = ParseEnum(val, CornerStyle.Pill); break;
                case "border": s.Border = ParseEnum(val, RimStyle.Tonal); break;
                case "visualizer": s.Visualizer = ParseEnum(val, VisualizerStyle.Bars); break;
                case "idlestyle": s.IdleStyle = ParseEnum(val, IdlePillStyle.AccentDot); break;
                case "spring": s.Spring = ParseEnum(val, SpringPreset.Standard); break;
                case "showseconds": if (TryBool(val, out b)) s.ShowSeconds = b; break;
                case "clock12h": if (TryBool(val, out b)) s.Use12HourClock = b; break;
                case "enablemedia": if (TryBool(val, out b)) s.EnableMedia = b; break;
                case "enablemic": if (TryBool(val, out b)) s.EnableMic = b; break;
                case "enablecharge": if (TryBool(val, out b)) s.EnableCharge = b; break;
                case "enabledevices": if (TryBool(val, out b)) s.EnableDevices = b; break;
                case "enablelanguage": if (TryBool(val, out b)) s.EnableLanguage = b; break;
                case "enableradio": if (TryBool(val, out b)) s.EnableRadio = b; break;
                case "enabledownloads": if (TryBool(val, out b)) s.EnableDownloads = b; break;
                case "enableapplaunch": if (TryBool(val, out b)) s.EnableAppLaunch = b; break;
                case "enablesystemmonitor": if (TryBool(val, out b)) s.EnableSystemMonitor = b; break;
                case "enableweather": if (TryBool(val, out b)) s.EnableWeather = b; break;
                case "enableshelf": if (TryBool(val, out b)) s.EnableShelf = b; break;
                case "enableclipboard": if (TryBool(val, out b)) s.EnableClipboard = b; break;
                case "enablenotes": if (TryBool(val, out b)) s.EnableNotes = b; break;
                case "enableaudioreactive": if (TryBool(val, out b)) s.EnableAudioReactive = b; break;
                case "weathercity": if (val.Length > 0) s.WeatherCity = val; break;
                case "weatherfahrenheit": if (TryBool(val, out b)) s.WeatherFahrenheit = b; break;
                case "dnd":
                case "dndenabled": if (TryBool(val, out b)) s.DndEnabled = b; break;
                case "dndschedule": if (TryBool(val, out b)) s.DndScheduleEnabled = b; break;
                case "dndstart": ParseHm(val, ref s.DndStartHour, ref s.DndStartMinute); break;
                case "dndend": ParseHm(val, ref s.DndEndHour, ref s.DndEndMinute); break;
                case "dndallowalarms": if (TryBool(val, out b)) s.DndAllowAlarms = b; break;
                case "keepawake": if (TryBool(val, out b)) s.KeepAwakeEnabled = b; break;
                case "sounds":
                case "soundsenabled": if (TryBool(val, out b)) s.SoundsEnabled = b; break;
                case "pomodorowork": if (TryInt(val, out n)) s.PomodoroWorkMin = ClampRange(n, 5, 90); break;
                case "pomodorobreak": if (TryInt(val, out n)) s.PomodoroBreakMin = ClampRange(n, 1, 30); break;
                case "hotkeys":
                case "hotkeysenabled": if (TryBool(val, out b)) s.HotkeysEnabled = b; break;
                case "hotkeytoggle": if (val.Length > 0) s.HotkeyToggleIsland = val; break;
                case "hotkeydnd": if (val.Length > 0) s.HotkeyToggleDnd = val; break;
                case "hotkeypomodoro": if (val.Length > 0) s.HotkeyPomodoro = val; break;
                case "hotkeystudio": if (val.Length > 0) s.HotkeyOpenStudio = val; break;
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
                    w.WriteLine("idleheight=" + IdleHeight.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("openwidth=" + OpenWidth.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("openheight=" + OpenHeight.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("offsetx=" + OffsetX.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("marginy=" + MarginY.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("edge=" + Edge.ToString());
                    w.WriteLine("monitor=" + MonitorIndex.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("fullscreen=" + FullscreenMode.ToString());
                    w.WriteLine("");
                    w.WriteLine("# Behavior");
                    w.WriteLine("opentrigger=" + OpenTrigger.ToString());
                    w.WriteLine("hoverdelay=" + HoverDelayMs.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("closedelay=" + CloseDelayMs.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("defaulttab=" + DefaultTab.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("showquickdock=" + BoolStr(ShowQuickDock));
                    w.WriteLine("");
                    w.WriteLine("# Appearance & Material You");
                    w.WriteLine("theme=" + Theme.ToString());
                    w.WriteLine("customaccent=" + NormalizeHex(CustomAccentHex));
                    w.WriteLine("usecustomsurface=" + BoolStr(UseCustomSurface));
                    w.WriteLine("customsurface=" + NormalizeHex(CustomSurfaceHex));
                    w.WriteLine("studiodark=" + BoolStr(StudioDark));
                    w.WriteLine("opacity=" + Opacity.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("shadow=" + ShadowStrength.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("fontscale=" + FontScale.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("corners=" + Corners.ToString());
                    w.WriteLine("border=" + Border.ToString());
                    w.WriteLine("visualizer=" + Visualizer.ToString());
                    w.WriteLine("idlestyle=" + IdleStyle.ToString());
                    w.WriteLine("spring=" + Spring.ToString());
                    w.WriteLine("showseconds=" + BoolStr(ShowSeconds));
                    w.WriteLine("clock12h=" + BoolStr(Use12HourClock));
                    w.WriteLine("");
                    w.WriteLine("# Modules & Sensors");
                    w.WriteLine("enablemedia=" + BoolStr(EnableMedia));
                    w.WriteLine("enablemic=" + BoolStr(EnableMic));
                    w.WriteLine("enablecharge=" + BoolStr(EnableCharge));
                    w.WriteLine("enabledevices=" + BoolStr(EnableDevices));
                    w.WriteLine("enablelanguage=" + BoolStr(EnableLanguage));
                    w.WriteLine("enableradio=" + BoolStr(EnableRadio));
                    w.WriteLine("enabledownloads=" + BoolStr(EnableDownloads));
                    w.WriteLine("enableapplaunch=" + BoolStr(EnableAppLaunch));
                    w.WriteLine("enablesystemmonitor=" + BoolStr(EnableSystemMonitor));
                    w.WriteLine("enableweather=" + BoolStr(EnableWeather));
                    w.WriteLine("enableshelf=" + BoolStr(EnableShelf));
                    w.WriteLine("enableclipboard=" + BoolStr(EnableClipboard));
                    w.WriteLine("enablenotes=" + BoolStr(EnableNotes));
                    w.WriteLine("enableaudioreactive=" + BoolStr(EnableAudioReactive));
                    w.WriteLine("");
                    w.WriteLine("# Weather");
                    w.WriteLine("weathercity=" + (WeatherCity ?? "Kyiv"));
                    w.WriteLine("weatherfahrenheit=" + BoolStr(WeatherFahrenheit));
                    w.WriteLine("");
                    w.WriteLine("# Focus, DND, Caffeine, Pomodoro & Audio");
                    w.WriteLine("dnd=" + BoolStr(DndEnabled));
                    w.WriteLine("dndschedule=" + BoolStr(DndScheduleEnabled));
                    w.WriteLine(string.Format(CultureInfo.InvariantCulture, "dndstart={0:00}:{1:00}", DndStartHour, DndStartMinute));
                    w.WriteLine(string.Format(CultureInfo.InvariantCulture, "dndend={0:00}:{1:00}", DndEndHour, DndEndMinute));
                    w.WriteLine("dndallowalarms=" + BoolStr(DndAllowAlarms));
                    w.WriteLine("keepawake=" + BoolStr(KeepAwakeEnabled));
                    w.WriteLine("sounds=" + BoolStr(SoundsEnabled));
                    w.WriteLine("pomodorowork=" + PomodoroWorkMin.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("pomodorobreak=" + PomodoroBreakMin.ToString(CultureInfo.InvariantCulture));
                    w.WriteLine("");
                    w.WriteLine("# Global Hotkeys");
                    w.WriteLine("hotkeys=" + BoolStr(HotkeysEnabled));
                    w.WriteLine("hotkeytoggle=" + (HotkeyToggleIsland ?? "Alt+I"));
                    w.WriteLine("hotkeydnd=" + (HotkeyToggleDnd ?? "Alt+Shift+D"));
                    w.WriteLine("hotkeypomodoro=" + (HotkeyPomodoro ?? "Alt+Shift+P"));
                    w.WriteLine("hotkeystudio=" + (HotkeyOpenStudio ?? "Alt+Shift+S"));
                }
            }
            catch { }
        }

        private static string BoolStr(bool v) { return v ? "true" : "false"; }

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
            try { return (T)Enum.Parse(typeof(T), s, true); }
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
