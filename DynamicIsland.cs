// ============================================================================
//  Dynamic Island for Windows 11
//  ---------------------------------------------------------------------------
//  A per-pixel-alpha layered window (WS_EX_LAYERED + UpdateLayeredWindow) that
//  imitates the iPhone Dynamic Island: a seamless black pill fused to the top
//  edge of the screen that springs open when the pointer approaches.
//
//  Collapsed : time + battery, 127 x 37 dp
//  Hover     : springs to 371 x 196 dp, bottom edge unfurls downward
//  Content   : decorative waveform tied to the real volume level, date/time,
//              battery, live volume row and screen-brightness row
//  Sliders   : drag to set. Volume via CoreAudio (IAudioEndpointVolume),
//              brightness via Dxva2 Get/SetMonitorBrightness.
//
//  Why not WinRT: this machine has no System.Runtime.WindowsRuntime facade and
//  no Windows SDK, so the SMTC now-playing projection cannot be compiled here.
//  Everything below is plain Win32/GDI+/COM, which is why it builds and runs.
//
//  Build: csc.exe (in-box .NET Framework compiler, C# 5 language level)
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DynamicIsland
{
    // ================================================================= interop
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int CX, CY; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public int bmiColors; }
        [StructLayout(LayoutKind.Sequential)]
        public struct NOTIFYICONDATA
        {
            public int cbSize; public IntPtr hWnd; public int uID; public int uFlags;
            public int uCallbackMessage; public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public int uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags;
        }
        [StructLayout(LayoutKind.Sequential)] public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags;
        }

        // window styles
        public const int WS_POPUP = unchecked((int)0x80000000);
        public const int WS_EX_LAYERED = 0x00080000, WS_EX_TOOLWINDOW = 0x00000080,
                         WS_EX_TOPMOST = 0x00000008, WS_EX_NOACTIVATE = 0x08000000,
                         WS_EX_ACCEPTFILES = 0x00000010;
        public const int ULW_ALPHA = 2, AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
        public const int DIB_RGB_COLORS = 0, BI_RGB = 0;

        // tray / menu / input / drop / hotkey / clipboard
        public const int WM_APP = 0x8000, WM_TRAYICON = WM_APP + 1;
        public const int WM_RBUTTONUP = 0x0205, WM_LBUTTONUP = 0x0202;
        public const int WM_MOUSEWHEEL = 0x020A;
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_DROPFILES = 0x0233;
        public const int WM_HOTKEY = 0x0312;
        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public const int HTTRANSPARENT = -1, HTCLIENT = 1;
        public const int NIM_ADD = 0, NIM_DELETE = 2;
        public const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
        public const int MF_STRING = 0, MF_SEPARATOR = 0x800, MF_CHECKED = 8, MF_POPUP = 0x10;
        public const int TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100, TPM_NONOTIFY = 0x80;

        // cursors
        public const int IDC_ARROW = 32512, IDC_HAND = 32649, IDC_SIZEWE = 32644;

        // misc
        public const int MDT_EFFECTIVE_DPI = 0, MONITOR_DEFAULTTONEAREST = 2;
        public const int MONITORINFOF_PRIMARY = 1;
        public const int QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;
        public const int MB_ICONINFORMATION = 0x40;

        [DllImport("user32.dll")] public static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool CloseDesktop(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SwitchDesktop(IntPtr h);
        public const int DESKTOP_SWITCHDESKTOP = 0x0100;
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetCursor();
        [DllImport("user32.dll")] public static extern IntPtr SetCursor(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr LoadCursor(IntPtr h, int name);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc, ref POINT dst,
            ref SIZE size, IntPtr srcDc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll")] public static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] public static extern bool DestroyMenu(IntPtr m);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool AppendMenu(IntPtr m, int flags, UIntPtr id, string text);
        public static bool AppendMenu(IntPtr m, int flags, int id, string text)
        {
            return AppendMenu(m, flags, new UIntPtr(unchecked((uint)id)), text);
        }
        public static bool AppendSubMenu(IntPtr m, IntPtr subMenu, string text)
        {
            return AppendMenu(m, MF_POPUP, new UIntPtr(unchecked((ulong)subMenu.ToInt64())), text);
        }
        [DllImport("user32.dll")] public static extern int TrackPopupMenu(IntPtr m, int flags, int x, int y, int res, IntPtr h, IntPtr rect);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern int MessageBox(IntPtr h, string text, string caption, int type);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("shell32.dll")] public static extern void DragAcceptFiles(IntPtr hwnd, bool fAccept);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, StringBuilder lpszFile, uint cch);
        [DllImport("shell32.dll")] public static extern void DragFinish(IntPtr hDrop);
        [DllImport("user32.dll", EntryPoint = "SetProcessDpiAwarenessContext")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
        [DllImport("shcore.dll")] public static extern int SetProcessDpiAwareness(int value);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);
        [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        [DllImport("dwmapi.dll")] public static extern int DwmGetColorizationColor(out uint color, out bool opaqueBlend);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, int usage,
            out IntPtr bits, IntPtr section, int offset);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

        public static void EnablePerMonitorDpi()
        {
            // -4 = DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { }
            try { SetProcessDpiAwareness(2); } catch { }
        }
    }

    // =========================================================== CoreAudio volume
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        int GetDevice(string id, out IMMDevice device);
        int RegisterEndpointNotificationCallback(IntPtr client);
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr props,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        int OpenPropertyStore(int access, out IntPtr store);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out int state);
    }

    /// <summary>Vtable order matters: it must match IAudioEndpointVolume exactly.</summary>
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr p);
        int UnregisterControlChangeNotify(IntPtr p);
        int GetChannelCount(out int count);
        int SetMasterVolumeLevel(float level, ref Guid ctx);
        int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        int GetMasterVolumeLevel(out float level);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(int ch, float level, ref Guid ctx);
        int SetChannelVolumeLevelScalar(int ch, float level, ref Guid ctx);
        int GetChannelVolumeLevel(int ch, out float level);
        int GetChannelVolumeLevelScalar(int ch, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        int GetVolumeStepInfo(out int step, out int count);
        int VolumeStepUp(ref Guid ctx);
        int VolumeStepDown(ref Guid ctx);
        int QueryHardwareSupport(out int mask);
        int GetVolumeRange(out float min, out float max, out float inc);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        int GetPeakValue(out float peak);
        int GetMeteringChannelCount(out int count);
        int GetChannelsPeakValues(int count, IntPtr peaks);
        int QueryHardwareSupport(out int mask);
    }

    internal static class Audio
    {
        private static IAudioEndpointVolume endpoint;
        private static IAudioMeterInformation meter;
        private static IAudioEndpointVolume micEndpoint;

        /// <summary>EDataFlow.eCapture - recording endpoints.</summary>
        internal const int Capture = 1;
        /// <summary>ERole.eMultimedia.</summary>
        internal const int Multimedia = 1;
        /// <summary>CLSCTX_INPROC_SERVER.</summary>
        internal const int InProcServer = 1;

        private static void ReleaseCom(object o)
        {
            try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { }
        }

        private static void ResetEndpoint()
        {
            IAudioEndpointVolume old = endpoint; endpoint = null; ReleaseCom(old);
            IAudioMeterInformation oldM = meter; meter = null; ReleaseCom(oldM);
        }

        private static void ResetMicEndpoint()
        {
            IAudioEndpointVolume old = micEndpoint; micEndpoint = null; ReleaseCom(old);
        }

        /// <summary>
        /// Opens the default recording device. Used by PrivacyMonitor to enumerate
        /// capture sessions (who is holding the microphone).
        /// </summary>
        internal static object OpenCaptureEndpoint()
        {
            IMMDeviceEnumerator en = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(Capture, Multimedia, out dev) != 0 || dev == null) return null;
                return dev;
            }
            catch { return null; }
            finally { ReleaseCom(en); }
        }

        /// <summary>Activates a CoreAudio interface on the default recording device.</summary>
        internal static object ActivateCapture(Type iface)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (en.GetDefaultAudioEndpoint(Capture, Multimedia, out dev) != 0 || dev == null) return null;
                Guid iid = iface.GUID;
                object o;
                if (dev.Activate(ref iid, InProcServer, IntPtr.Zero, out o) != 0) return null;
                return o;
            }
            catch { return null; }
            finally
            {
                ReleaseCom(dev);
                ReleaseCom(en);
            }
        }

        private static IAudioEndpointVolume Endpoint()
        {
            if (endpoint != null) return endpoint;
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out dev) != 0 || dev == null)
                    return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                if (dev.Activate(ref iid, 1 /*CLSCTX_INPROC_SERVER*/, IntPtr.Zero, out o) != 0 || o == null)
                    return null;
                endpoint = (IAudioEndpointVolume)o;

                Guid mIid = typeof(IAudioMeterInformation).GUID;
                object mo;
                if (dev.Activate(ref mIid, 1, IntPtr.Zero, out mo) == 0 && mo != null)
                    meter = (IAudioMeterInformation)mo;
            }
            catch { ResetEndpoint(); }
            finally
            {
                ReleaseCom(dev);
                ReleaseCom(en);
            }
            return endpoint;
        }

        private static IAudioEndpointVolume MicEndpoint()
        {
            if (micEndpoint != null) return micEndpoint;
            try
            {
                object o = ActivateCapture(typeof(IAudioEndpointVolume));
                if (o != null) micEndpoint = (IAudioEndpointVolume)o;
            }
            catch { ResetMicEndpoint(); }
            return micEndpoint;
        }

        public static float GetVolume()
        {
            try
            {
                IAudioEndpointVolume v = Endpoint();
                if (v == null) return -1f;
                float f;
                if (v.GetMasterVolumeLevelScalar(out f) == 0) return f;
            }
            catch { ResetEndpoint(); }
            return -1f;
        }

        /// <summary>Live output peak meter (0..1) for audio-reactive visualizer.</summary>
        public static float GetPeakLevel()
        {
            try
            {
                if (meter == null) Endpoint();
                if (meter == null) return -1f;
                float pk;
                if (meter.GetPeakValue(out pk) == 0) return Math.Max(0f, Math.Min(1f, pk));
            }
            catch { ResetEndpoint(); }
            return -1f;
        }

        public static bool GetMute()
        {
            try
            {
                IAudioEndpointVolume v = Endpoint();
                if (v == null) return false;
                bool m;
                if (v.GetMute(out m) == 0) return m;
            }
            catch { ResetEndpoint(); }
            return false;
        }

        public static bool SetVolume(float level)
        {
            try
            {
                IAudioEndpointVolume v = Endpoint();
                if (v == null) return false;
                Guid g = Guid.Empty;
                if (level > 0.001f) { bool m; if (v.GetMute(out m) == 0 && m) v.SetMute(false, ref g); }
                return v.SetMasterVolumeLevelScalar(Math.Max(0f, Math.Min(1f, level)), ref g) == 0;
            }
            catch { ResetEndpoint(); return false; }
        }

        public static bool SetMute(bool mute)
        {
            try
            {
                IAudioEndpointVolume v = Endpoint();
                if (v == null) return false;
                Guid g = Guid.Empty;
                return v.SetMute(mute, ref g) == 0;
            }
            catch { ResetEndpoint(); return false; }
        }

        public static bool GetMicMute()
        {
            try
            {
                IAudioEndpointVolume v = MicEndpoint();
                if (v == null) return false;
                bool m;
                if (v.GetMute(out m) == 0) return m;
            }
            catch { ResetMicEndpoint(); }
            return false;
        }

        public static bool SetMicMute(bool mute)
        {
            try
            {
                IAudioEndpointVolume v = MicEndpoint();
                if (v == null) return false;
                Guid g = Guid.Empty;
                return v.SetMute(mute, ref g) == 0;
            }
            catch { ResetMicEndpoint(); return false; }
        }
    }

    // ============================================================== brightness
    [StructLayout(LayoutKind.Sequential)]
    internal struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    internal static class Brightness
    {
        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out uint count);
        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, uint count, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetMonitorBrightness(IntPtr h, uint value);
        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint count, [In] PHYSICAL_MONITOR[] arr);

        private static readonly object gate = new object();
        private static IntPtr handle = IntPtr.Zero;
        private static uint bMin, bMax = 100;
        private static volatile bool available;
        private static volatile bool probed;
        private static DateTime lastProbe = DateTime.MinValue;

        public static int Min { get { return (int)bMin; } }
        public static int Max { get { return (int)bMax; } }

        public static bool Available
        {
            get
            {
                // Do not re-probe DDC/CI when already working; only retry periodically if unavailable
                if (!probed || (!available && (DateTime.Now - lastProbe).TotalSeconds > 60)) { Probe(); }
                return available;
            }
        }

        public static void Probe()
        {
            lock (gate)
            {
                probed = true;
                lastProbe = DateTime.Now;
                ReleaseLocked();
                available = false;
                try
                {
                    IntPtr mon = Native.MonitorFromWindow(IntPtr.Zero, Native.MONITOR_DEFAULTTONEAREST);
                    if (mon == IntPtr.Zero) return;
                    uint count;
                    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(mon, out count) || count == 0) return;
                    if (count > 16) count = 16;
                    PHYSICAL_MONITOR[] all = new PHYSICAL_MONITOR[count];
                    if (!GetPhysicalMonitorsFromHMONITOR(mon, count, all)) return;

                    // keep the first monitor, release the rest immediately
                    for (uint i = 1; i < count; i++)
                    {
                        PHYSICAL_MONITOR[] one = new PHYSICAL_MONITOR[1];
                        one[0] = all[i];
                        DestroyPhysicalMonitors(1, one);
                    }
                    handle = all[0].hPhysicalMonitor;

                    uint cur;
                    if (!GetMonitorBrightness(handle, out bMin, out cur, out bMax) || bMax <= bMin)
                    {
                        ReleaseLocked();
                        return;
                    }
                    available = true;
                }
                catch { available = false; }
            }
        }

        public static void Release()
        {
            lock (gate) ReleaseLocked();
        }

        private static void ReleaseLocked()
        {
            if (handle != IntPtr.Zero)
            {
                try
                {
                    PHYSICAL_MONITOR[] one = new PHYSICAL_MONITOR[1];
                    one[0].hPhysicalMonitor = handle;
                    DestroyPhysicalMonitors(1, one);
                }
                catch { }
                handle = IntPtr.Zero;
            }
        }

        public static int Get()
        {
            lock (gate)
            {
                if (!available || handle == IntPtr.Zero) return -1;
                try
                {
                    uint min, cur, max;
                    if (GetMonitorBrightness(handle, out min, out cur, out max)) return (int)cur;
                }
                catch { available = false; }
                return -1;
            }
        }

        public static bool Set(int value)
        {
            lock (gate)
            {
                if (!available || handle == IntPtr.Zero) return false;
                try
                {
                    uint v = (uint)Math.Max((int)bMin, Math.Min((int)bMax, value));
                    if (SetMonitorBrightness(handle, v)) return true;
                    available = false;
                    return false;
                }
                catch { available = false; return false; }
            }
        }

        /// <summary>Applies brightness on a worker thread so DDC/CI latency never stalls dragging.</summary>
        public static void SetAsync(int value)
        {
            if (!available) return;
            ThreadPool.QueueUserWorkItem(delegate { Set(value); });
        }
    }

    // ============================================================== animation
    internal static class Anim
    {
        /// <summary>Critically damped spring: frame-rate independent, no overshoot.</summary>
        public static void Spring(ref double value, ref double velocity, double target, double dt, double freq)
        {
            Spring(ref value, ref velocity, target, dt, freq, 1.0);
        }

        /// <summary>
        /// Damped spring with an adjustable damping ratio. 1.0 is critically damped (no
        /// overshoot). The pill geometry uses ~0.72 for the small, controlled bounce that
        /// makes the island feel alive instead of robotic; the opacity springs stay
        /// critically damped because overshoot there is invisible anyway.
        /// </summary>
        public static void Spring(ref double value, ref double velocity, double target, double dt, double freq, double damping)
        {
            double w = 2 * Math.PI * freq;
            double steps = Math.Ceiling(dt / 0.002);
            if (steps < 1) steps = 1;
            if (steps > 64) steps = 64;
            double h = dt / steps;
            for (int i = 0; i < (int)steps; i++)
            {
                double a = -w * w * (value - target) - 2 * damping * w * velocity;
                velocity += a * h;
                value += velocity * h;
            }
            if (Math.Abs(value - target) < 0.0005 && Math.Abs(velocity) < 0.005) { value = target; velocity = 0; }
        }

        public static double Clamp01(double t) { return t < 0 ? 0 : (t > 1 ? 1 : t); }
        public static double Smooth(double t) { t = Clamp01(t); return t * t * (3 - 2 * t); }
        public static double Lerp(double a, double b, double t) { return a + (b - a) * Clamp01(t); }

        /// <summary>Cubic ease-out for short timed pops, given elapsed seconds.</summary>
        public static double EaseOut(double elapsed, double duration)
        {
            double t = Clamp01(elapsed / Math.Max(0.001, duration));
            double u = 1 - t;
            return 1 - u * u * u;
        }
    }

    internal static class Fonts
    {
        private static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();
        private static readonly Dictionary<string, string> resolved = new Dictionary<string, string>();

        public static Font Get(string family, float pixelSize, FontStyle style)
        {
            string key = family + "|" + pixelSize.ToString("0.##") + "|" + (int)style;
            Font f;
            if (cache.TryGetValue(key, out f)) return f;

            string use;
            if (!resolved.TryGetValue(family, out use))
            {
                use = ResolveFamily(family);
                resolved[family] = use;
            }
            try
            {
                if (use.Length > 0) f = new Font(use, pixelSize, style, GraphicsUnit.Pixel);
                else f = new Font(FontFamily.GenericSansSerif, pixelSize, style, GraphicsUnit.Pixel);
            }
            catch
            {
                f = new Font(FontFamily.GenericSansSerif, pixelSize, style, GraphicsUnit.Pixel);
            }
            cache[key] = f;
            return f;
        }

        private static string ResolveFamily(string family)
        {
            string[] candidates = new string[] { family, "Segoe UI Variable Text", "Segoe UI", "DejaVu Sans", "Liberation Sans" };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (string.IsNullOrEmpty(candidates[i])) continue;
                try { using (FontFamily probe = new FontFamily(candidates[i])) return candidates[i]; }
                catch { }
            }
            return "";
        }
    }

    // ==================================================== Material You palette
    internal struct M3Palette
    {
        public Color SurfaceLowest;
        public Color SurfaceContainer;
        public Color SurfaceHigh;
        public Color SurfaceHighest;
        public Color Primary;
        public Color OnPrimary;
        public Color PrimaryContainer;
        public Color OnPrimaryContainer;
        public Color SecondaryContainer;
        public Color OnSecondaryContainer;
        public Color Tertiary;
        public Color OnTertiary;
        public Color OnSurface;
        public Color OnSurfaceVariant;
        public Color OutlineVariant;
    }

    /// <summary>
    /// Material Design 3 / Material You dark tonal palette generator.
    /// Derives all surface, container, and accent tokens from a single seed colour
    /// (Windows system accent or dominant album artwork colour).
    /// </summary>
    internal static class M3Theme
    {
        public static readonly Color DefaultSeed = Color.FromArgb(255, 118, 148, 255); // Material You Dynamic Periwinkle

        // Semantic M3 dark containers for status indicators
        public static readonly Color ChargePrimary = Color.FromArgb(255, 124, 234, 160);
        public static readonly Color ChargeContainer = Color.FromArgb(255, 18, 56, 33);
        public static readonly Color ChargeOnContainer = Color.FromArgb(255, 198, 250, 214);
        public static readonly Color ChargeRim = Color.FromArgb(190, 90, 214, 132);

        public static readonly Color MicPrimary = Color.FromArgb(255, 255, 186, 98);
        public static readonly Color MicContainer = Color.FromArgb(255, 68, 41, 10);
        public static readonly Color MicOnContainer = Color.FromArgb(255, 255, 224, 184);
        public static readonly Color MicRim = Color.FromArgb(200, 240, 162, 68);

        public static readonly Color AlarmPrimary = Color.FromArgb(255, 255, 180, 171);
        public static readonly Color AlarmContainer = Color.FromArgb(255, 92, 26, 22);
        public static readonly Color AlarmOnContainer = Color.FromArgb(255, 255, 218, 214);

        public static readonly Color TimerPrimary = Color.FromArgb(255, 255, 208, 110);
        public static readonly Color TimerContainer = Color.FromArgb(255, 68, 48, 12);
        public static readonly Color TimerOnContainer = Color.FromArgb(255, 255, 236, 188);

        public static readonly Color DownloadPrimary = Color.FromArgb(255, 122, 215, 255);
        public static readonly Color DownloadContainer = Color.FromArgb(255, 16, 54, 74);
        public static readonly Color DownloadOnContainer = Color.FromArgb(255, 200, 238, 255);

        public static readonly Color RadioPrimary = Color.FromArgb(255, 168, 199, 250);
        public static readonly Color RadioContainer = Color.FromArgb(255, 24, 52, 92);
        public static readonly Color RadioOnContainer = Color.FromArgb(255, 211, 227, 253);

        public static Color ReadSystemAccent()
        {
            try
            {
                uint argb;
                bool opaque;
                if (Native.DwmGetColorizationColor(out argb, out opaque) == 0)
                {
                    int r = (int)((argb >> 16) & 0xFF);
                    int g = (int)((argb >> 8) & 0xFF);
                    int b = (int)(argb & 0xFF);
                    Color c = Color.FromArgb(255, r, g, b);
                    double h, s, l;
                    RgbToHsl(c, out h, out s, out l);
                    if (s >= 0.14 && l >= 0.12 && l <= 0.90) return c;
                }
            }
            catch { }
            return DefaultSeed;
        }

        /// <summary>Extracts a vibrant Material You seed colour from album artwork.</summary>
        public static Color ExtractSeed(Bitmap bmp)
        {
            if (bmp == null) return DefaultSeed;
            try
            {
                int w = bmp.Width, h = bmp.Height;
                if (w <= 0 || h <= 0) return DefaultSeed;
                int stepX = Math.Max(1, w / 20);
                int stepY = Math.Max(1, h / 20);

                // 12 hue buckets weighted by saturation & mid-lightness vibrancy
                double[] bucketScore = new double[12];
                double[] bucketR = new double[12];
                double[] bucketG = new double[12];
                double[] bucketB = new double[12];

                for (int y = 0; y < h; y += stepY)
                {
                    for (int x = 0; x < w; x += stepX)
                    {
                        Color px = bmp.GetPixel(x, y);
                        if (px.A < 128) continue;
                        double hue, sat, light;
                        RgbToHsl(px, out hue, out sat, out light);
                        if (sat < 0.18 || light < 0.12 || light > 0.88) continue;
                        double weight = sat * (1.0 - Math.Abs(light - 0.52) * 1.4);
                        if (weight <= 0.01) continue;
                        int idx = (int)(hue * 12.0) % 12;
                        if (idx < 0) idx += 12;
                        bucketScore[idx] += weight;
                        bucketR[idx] += px.R * weight;
                        bucketG[idx] += px.G * weight;
                        bucketB[idx] += px.B * weight;
                    }
                }

                int best = -1;
                double bestScore = 0;
                for (int i = 0; i < 12; i++)
                {
                    if (bucketScore[i] > bestScore) { bestScore = bucketScore[i]; best = i; }
                }
                if (best < 0 || bestScore <= 0.05) return DefaultSeed;

                int rr = ClampByte(bucketR[best] / bestScore);
                int gg = ClampByte(bucketG[best] / bestScore);
                int bb = ClampByte(bucketB[best] / bestScore);
                return Color.FromArgb(255, rr, gg, bb);
            }
            catch { return DefaultSeed; }
        }

        public static Color SeedForPreset(ThemePreset preset, Color systemSeed, Color? artworkSeed, Color customColor)
        {
            switch (preset)
            {
                case ThemePreset.Lavender: return Color.FromArgb(255, 168, 132, 255);
                case ThemePreset.Emerald: return Color.FromArgb(255, 62, 212, 138);
                case ThemePreset.Sunset: return Color.FromArgb(255, 255, 146, 86);
                case ThemePreset.Ocean: return Color.FromArgb(255, 68, 194, 248);
                case ThemePreset.Sakura: return Color.FromArgb(255, 255, 136, 186);
                case ThemePreset.Amber: return Color.FromArgb(255, 255, 200, 74);
                case ThemePreset.Crimson: return Color.FromArgb(255, 248, 96, 114);
                case ThemePreset.Cyberpunk: return Color.FromArgb(255, 0, 238, 255);
                case ThemePreset.Custom: return customColor;
                case ThemePreset.Oled:
                case ThemePreset.Glass:
                default:
                    return artworkSeed.HasValue ? artworkSeed.Value : systemSeed;
            }
        }

        public static M3Palette FromSettings(Settings s, Color systemSeed, Color? artworkSeed)
        {
            ThemePreset preset = s != null ? s.Theme : ThemePreset.Dynamic;
            Color custom = s != null ? s.GetCustomAccentColor() : DefaultSeed;
            Color seed = SeedForPreset(preset, systemSeed, artworkSeed, custom);
            M3Palette p = FromSeed(seed);
            if (preset == ThemePreset.Oled)
            {
                p.SurfaceLowest = Color.FromArgb(255, 2, 2, 4);
                p.SurfaceContainer = Color.FromArgb(255, 10, 11, 15);
                p.SurfaceHigh = Color.FromArgb(255, 20, 22, 28);
                p.SurfaceHighest = Color.FromArgb(255, 34, 37, 46);
                p.OutlineVariant = Color.FromArgb(255, 58, 62, 74);
            }
            else if (preset == ThemePreset.Glass)
            {
                p.SurfaceLowest = Color.FromArgb(228, 18, 22, 32);
                p.SurfaceContainer = Color.FromArgb(214, 28, 34, 48);
                p.SurfaceHigh = Color.FromArgb(220, 40, 48, 66);
                p.SurfaceHighest = Color.FromArgb(230, 56, 66, 88);
                p.OutlineVariant = Color.FromArgb(255, 128, 154, 196);
            }
            else if (preset == ThemePreset.Cyberpunk)
            {
                p.SurfaceLowest = Color.FromArgb(255, 10, 8, 20);
                p.SurfaceContainer = Color.FromArgb(255, 17, 14, 34);
                p.SurfaceHigh = Color.FromArgb(255, 28, 22, 52);
                p.SurfaceHighest = Color.FromArgb(255, 42, 34, 72);
                p.Primary = Color.FromArgb(255, 56, 238, 255);
                p.OnPrimary = Color.FromArgb(255, 6, 26, 36);
                p.PrimaryContainer = Color.FromArgb(255, 14, 76, 98);
                p.OnPrimaryContainer = Color.FromArgb(255, 196, 248, 255);
                p.Tertiary = Color.FromArgb(255, 255, 82, 196);
                p.OnTertiary = Color.FromArgb(255, 42, 6, 30);
                p.OutlineVariant = Color.FromArgb(255, 92, 76, 156);
            }

            if (s != null && s.UseCustomSurface)
            {
                Color baseCol = s.GetCustomSurfaceColor();
                p.SurfaceContainer = baseCol;
                p.SurfaceLowest = LerpColor(baseCol, Color.Black, 0.34);
                p.SurfaceHigh = LerpColor(baseCol, Color.White, 0.08);
                p.SurfaceHighest = LerpColor(baseCol, Color.White, 0.16);
                p.OutlineVariant = LerpColor(baseCol, p.Primary, 0.32);
            }
            return p;
        }

        public static M3Palette FromLightSeed(Color seed)
        {
            double h, s, l;
            RgbToHsl(seed, out h, out s, out l);
            double chroma = Math.Max(0.28, Math.Min(0.76, s));
            double hSec = WrapHue(h + 0.07);
            double hTer = WrapHue(h + 0.16);

            M3Palette p = new M3Palette();
            p.SurfaceLowest = Color.FromArgb(255, 255, 255, 255);
            p.SurfaceContainer = FromHsl(h, Math.Min(0.18, chroma * 0.25), 0.96);
            p.SurfaceHigh = FromHsl(h, Math.Min(0.20, chroma * 0.28), 0.925);
            p.SurfaceHighest = FromHsl(h, Math.Min(0.20, chroma * 0.28), 0.875);

            p.Primary = FromHsl(h, Math.Max(0.58, chroma * 0.88), 0.42);
            p.OnPrimary = Color.FromArgb(255, 255, 255, 255);
            p.PrimaryContainer = FromHsl(h, Math.Max(0.55, chroma * 0.82), 0.86);
            p.OnPrimaryContainer = FromHsl(h, Math.Max(0.52, chroma * 0.78), 0.18);

            p.SecondaryContainer = FromHsl(hSec, Math.Min(0.32, chroma * 0.46), 0.88);
            p.OnSecondaryContainer = FromHsl(hSec, Math.Min(0.42, chroma * 0.56), 0.18);

            p.Tertiary = FromHsl(hTer, Math.Max(0.50, chroma * 0.80), 0.42);
            p.OnTertiary = Color.FromArgb(255, 255, 255, 255);

            p.OnSurface = FromHsl(h, 0.14, 0.13);
            p.OnSurfaceVariant = FromHsl(h, 0.12, 0.36);
            p.OutlineVariant = FromHsl(h, 0.14, 0.78);
            return p;
        }

        public static M3Palette FromSeed(Color seed)
        {
            double h, s, l;
            RgbToHsl(seed, out h, out s, out l);
            double chroma = Math.Max(0.28, Math.Min(0.82, s));
            double hSec = WrapHue(h + 0.07);
            double hTer = WrapHue(h + 0.16);

            M3Palette p = new M3Palette();
            p.SurfaceLowest = FromHsl(h, Math.Min(0.16, chroma * 0.24), 0.078);
            p.SurfaceContainer = FromHsl(h, Math.Min(0.18, chroma * 0.28), 0.122);
            p.SurfaceHigh = FromHsl(h, Math.Min(0.20, chroma * 0.30), 0.168);
            p.SurfaceHighest = FromHsl(h, Math.Min(0.18, chroma * 0.28), 0.228);

            p.Primary = FromHsl(h, Math.Max(0.62, chroma), 0.78);
            p.OnPrimary = FromHsl(h, Math.Max(0.42, chroma * 0.65), 0.16);
            p.PrimaryContainer = FromHsl(h, Math.Max(0.38, chroma * 0.56), 0.29);
            p.OnPrimaryContainer = FromHsl(h, Math.Max(0.68, chroma * 0.85), 0.90);

            p.SecondaryContainer = FromHsl(hSec, Math.Min(0.26, chroma * 0.38), 0.24);
            p.OnSecondaryContainer = FromHsl(hSec, Math.Min(0.36, chroma * 0.48), 0.89);

            p.Tertiary = FromHsl(hTer, Math.Max(0.55, chroma * 0.85), 0.77);
            p.OnTertiary = FromHsl(hTer, Math.Max(0.40, chroma * 0.62), 0.16);

            p.OnSurface = FromHsl(h, 0.10, 0.92);
            p.OnSurfaceVariant = FromHsl(h, 0.12, 0.74);
            p.OutlineVariant = FromHsl(h, 0.18, 0.34);
            return p;
        }

        public static M3Palette Lerp(M3Palette a, M3Palette b, double t)
        {
            double k = Anim.Clamp01(t);
            M3Palette r = new M3Palette();
            r.SurfaceLowest = LerpColor(a.SurfaceLowest, b.SurfaceLowest, k);
            r.SurfaceContainer = LerpColor(a.SurfaceContainer, b.SurfaceContainer, k);
            r.SurfaceHigh = LerpColor(a.SurfaceHigh, b.SurfaceHigh, k);
            r.SurfaceHighest = LerpColor(a.SurfaceHighest, b.SurfaceHighest, k);
            r.Primary = LerpColor(a.Primary, b.Primary, k);
            r.OnPrimary = LerpColor(a.OnPrimary, b.OnPrimary, k);
            r.PrimaryContainer = LerpColor(a.PrimaryContainer, b.PrimaryContainer, k);
            r.OnPrimaryContainer = LerpColor(a.OnPrimaryContainer, b.OnPrimaryContainer, k);
            r.SecondaryContainer = LerpColor(a.SecondaryContainer, b.SecondaryContainer, k);
            r.OnSecondaryContainer = LerpColor(a.OnSecondaryContainer, b.OnSecondaryContainer, k);
            r.Tertiary = LerpColor(a.Tertiary, b.Tertiary, k);
            r.OnTertiary = LerpColor(a.OnTertiary, b.OnTertiary, k);
            r.OnSurface = LerpColor(a.OnSurface, b.OnSurface, k);
            r.OnSurfaceVariant = LerpColor(a.OnSurfaceVariant, b.OnSurfaceVariant, k);
            r.OutlineVariant = LerpColor(a.OutlineVariant, b.OutlineVariant, k);
            return r;
        }

        public static Color LerpColor(Color a, Color b, double t)
        {
            return Color.FromArgb(
                ClampByte(a.A + (b.A - a.A) * t),
                ClampByte(a.R + (b.R - a.R) * t),
                ClampByte(a.G + (b.G - a.G) * t),
                ClampByte(a.B + (b.B - a.B) * t));
        }

        public static Color WithAlpha(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }

        public static bool Close(Color a, Color b)
        {
            return Math.Abs(a.R - b.R) <= 1 && Math.Abs(a.G - b.G) <= 1 && Math.Abs(a.B - b.B) <= 1;
        }

        private static double WrapHue(double h)
        {
            h = h % 1.0;
            return h < 0 ? h + 1.0 : h;
        }

        private static int ClampByte(double v)
        {
            int iv = (int)Math.Round(v);
            return iv < 0 ? 0 : (iv > 255 ? 255 : iv);
        }

        public static void RgbToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2.0;
            double d = max - min;
            if (d < 0.0001) { h = 0; s = 0; return; }
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6.0 : 0.0);
            else if (max == g) h = (b - r) / d + 2.0;
            else h = (r - g) / d + 4.0;
            h /= 6.0;
        }

        public static Color FromHsl(double h, double sat, double light)
        {
            double r, g, b;
            if (sat <= 0.0001) { r = g = b = light; }
            else
            {
                double q = light < 0.5 ? light * (1 + sat) : light + sat - light * sat;
                double p = 2 * light - q;
                r = HueToRgb(p, q, h + 1.0 / 3.0);
                g = HueToRgb(p, q, h);
                b = HueToRgb(p, q, h - 1.0 / 3.0);
            }
            return Color.FromArgb(255, ClampByte(r * 255.0), ClampByte(g * 255.0), ClampByte(b * 255.0));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 1.0 / 2.0) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }
    }

    internal enum IslandTab
    {
        Home = 0,
        Monitor = 1,
        Tools = 2,
        Shelf = 3,
        Notes = 4
    }

    // ================================================================== island
    internal sealed class Island : IDisposable
    {
        // ---- geometry in design pixels (96 dpi) ----
        public const int CanvasW = 540, CanvasH = 384;
        public const int TopMarginPx = 7;
        private const int IdleH = 38;                 // default collapsed pill height
        private const int OpenH = 278;                // default expanded panel height
        internal const int PanelMaxW = 560;
        private const int HudW = 286;
        private const int GapW = 8;
        private const int MediaW = 310;
        private const int MicIslandW = 32;
        private const int RunningW = 64;
        private const int FinishedW = 264;
        private const int CardBigH = 116;
        private const int NotifyW = 264;
        private const int CardSmallH = 100;
        private const int DownloadW = 244;
        private const int AppLaunchW = 120;
        private const int CardAppH = 120;
        private const int ChargePillW = 98;
        private const int ChargeBadgeW = 32;
        private const int FlatH = 15;
        private const int BandH = 4;

        // ---- fullscreen band colours (Material You tonal accents) ----
        private static readonly Color BandCharge = M3Theme.ChargePrimary;
        private static readonly Color BandMic = M3Theme.MicPrimary;
        private static readonly Color BandLanguage = Color.FromArgb(255, 240, 238, 246);
        private static readonly Color BandRadio = M3Theme.AlarmPrimary;
        private static readonly Color BandDownload = M3Theme.DownloadPrimary;
        private static readonly Color BandEvent = Color.FromArgb(255, 214, 184, 255);

        private const double HudDuration = 0.45;

        // ---- Material You dynamic palette & settings ----
        private Settings cfg = new Settings();
        private Color systemSeed = M3Theme.DefaultSeed;
        private Color? artworkSeed;
        private M3Palette pal;
        private M3Palette targetPal;
        private DateTime lastAccentPoll = DateTime.MinValue;

        // ---- multi-tab expanded hub + new feature services ----
        private IslandTab activeTab = IslandTab.Home;
        private bool pinnedExpanded;
        private SystemMonitorService sysMonitor;
        private WeatherService weather;
        private ShelfManager shelf;
        private PomodoroController pomodoro;
        private NotesManager notes;
        private KeepAwakeService keepAwake;
        private DateTime copiedFlashUntil = DateTime.MinValue;
        private string statusToast = "";
        private DateTime statusToastUntil = DateTime.MinValue;

        // ---- hover / close delay timers & audio-reactive peak ----
        private bool pointerOver;
        private DateTime pointerEnteredAt = DateTime.MinValue;
        private DateTime pointerLeftAt = DateTime.MinValue;
        private bool micMuted;
        private float audioPeak;
        private DateTime lastPeakPoll = DateTime.MinValue;

        private sealed class HitAction
        {
            public RectangleF Rect;
            public string Id;
            public int Index;
            public HitAction(RectangleF r, string id, int index) { Rect = r; Id = id; Index = index; }
        }
        private readonly List<HitAction> hitZones = new List<HitAction>();

        // ---- animated state ----
        private double animW = 62, velW;
        private double animH = IdleH, velH;
        private double open = 0, velOpen;
        private bool expanded;
        private bool hudMode;
        private double hud = 0, velHud;
        private DateTime hudShownAt = DateTime.MinValue;

        // ---- cached system state ----
        private float volume = -1f;
        private bool muted;
        private int brightness = -1;
        private int battery = -1;
        private bool acPower;
        private bool charging;
        private string chargeText = "";
        private double chgX, chgW;
        private string dateText = "";
        private DateTime lastSlowPoll = DateTime.MinValue;
        private DateTime lastVolumePush = DateTime.MinValue;
        private DateTime lastPrivacyPoll = DateTime.MinValue;
        private volatile bool privacyPolling;
        private readonly object privacyLock = new object();
        private PrivacyState privacyPending;
        private bool privacyDirty;
        private volatile bool mediaPolling;
        private readonly object mediaLock = new object();
        private MediaState mediaPending;
        private bool mediaDirty;
        private volatile bool brightnessPolling;
        private readonly object brightnessLock = new object();
        private int brightnessPending = -1;
        private bool brightnessDirty;
        private DateTime lastMediaPoll = DateTime.MinValue;
        private double pulseT;
        private int idleW = 62;
        private int openW = 440;
        private int offsetX;
        public double ViewW = CanvasW;
        private double dotX, dotW;
        private bool dotShown;
        private long seekPreviewMs = -1;
        private DateTime lastSeekPush = DateTime.MinValue;
        private int drag;

        // ---- live activities ----
        private ActivityManager activities;
        private Activity shown;
        private double digitsT;
        private bool locked;
        private DateTime lastLockPoll = DateTime.MinValue;
        private bool fullscreen;
        private DateTime lastFullscreenPoll = DateTime.MinValue;

        // ---- privacy + media ----
        private PrivacyState privacy = new PrivacyState();
        private MediaState media = new MediaState();
        private MediaMonitor monitor;
        private Bitmap artwork;
        private string artworkKey = "";
        private long lastPrivacyStart;
        private DateTime privacySeenAt = DateTime.MinValue;
        private int pulse;

        // ---- interaction ----
        private readonly IslandWindow host;
        private readonly Stopwatch since = Stopwatch.StartNew();
        private IntPtr curArrow;

        public Island(IslandWindow window)
        {
            host = window;
            try { curArrow = Native.LoadCursor(IntPtr.Zero, Native.IDC_ARROW); }
            catch { }
            systemSeed = M3Theme.ReadSystemAccent();
            pal = targetPal = M3Theme.FromSettings(cfg, systemSeed, artworkSeed);
            dateText = DateTime.Now.ToString("ddd, d MMM");
            if (window != null)
            {
                PollSlow();
                PollVolume(true);
            }
        }

        public bool Expanded { get { return expanded; } }
        public bool Dragging { get { return drag != 0; } }
        public double Width { get { return animW; } }
        public double Height { get { return animH; } }
        public IslandTab ActiveTab { get { return activeTab; } set { activeTab = value; } }
        public M3Palette Palette { get { return pal; } }
        public bool IsDndActive { get { return cfg != null && cfg.IsDndActiveNow(DateTime.Now); } }
        public bool IsKeepAwakeActive { get { return (keepAwake != null && keepAwake.Active) || (cfg != null && cfg.KeepAwakeEnabled); } }

        private int IdleHNow { get { return cfg != null ? cfg.IdleHeight : IdleH; } }
        private int OpenHNow
        {
            get
            {
                int h = cfg != null ? cfg.OpenHeight : OpenH;
                if (cfg != null && !cfg.ShowQuickDock) h = Math.Max(228, h - 36);
                return h;
            }
        }
        private double MarginYNow { get { return cfg != null ? cfg.MarginY : TopMarginPx; } }
        private double FontMul { get { return cfg != null ? (cfg.FontScale / 100.0) : 1.0; } }

        private double EffectiveIdleWidth()
        {
            if (cfg == null) return idleW;
            if (cfg.IdleStyle == IdlePillStyle.Clock) return Math.Max(idleW, 88);
            if (cfg.IdleStyle == IdlePillStyle.ClockWeather) return Math.Max(idleW, 148);
            if (cfg.IdleStyle == IdlePillStyle.CpuRam) return Math.Max(idleW, 166);
            return idleW;
        }

        public void AttachFeatures(SystemMonitorService sm, WeatherService wx, ShelfManager sh, PomodoroController pomo,
            NotesManager nm, KeepAwakeService ka)
        {
            sysMonitor = sm;
            weather = wx;
            shelf = sh;
            pomodoro = pomo;
            notes = nm;
            keepAwake = ka;
        }

        public void SetPinnedExpanded(bool openNow, IslandTab? tab)
        {
            if (tab.HasValue) activeTab = tab.Value;
            else if (openNow && cfg != null && cfg.DefaultTab >= 0 && cfg.DefaultTab <= 4)
                activeTab = (IslandTab)cfg.DefaultTab;
            pinnedExpanded = openNow;
            expanded = openNow;
            if (openNow) hudMode = false;
            if (host != null) host.NeedFrame();
        }

        public void ShowToast(string msg, double seconds)
        {
            statusToast = msg ?? "";
            statusToastUntil = DateTime.Now.AddSeconds(seconds);
            if (host != null) host.NeedFrame();
        }

        public bool NeedsContinuousRepaint
        {
            get
            {
                if (hud > 0.01 && hud < 0.99) return true;
                if (open > 0.01 && open < 0.99) return true;
                if (!M3Theme.Close(pal.Primary, targetPal.Primary)) return true;
                if (media.HasTrack && !fullscreen) return true;
                if (dotShown && !fullscreen) return true;
                if (pomodoro != null && pomodoro.Running && expanded) return true;
                if (cfg != null && cfg.Border == RimStyle.Glow && !fullscreen) return true;
                if (shown != null && !fullscreen)
                {
                    if (shown.Finished) return true;
                    if (shown.Kind == ActivityKind.Download && shown.Progress01 < 0) return true;
                    if (shown.Running && (shown.Kind == ActivityKind.Stopwatch || shown.Kind == ActivityKind.Timer)) return true;
                }
                return false;
            }
        }

        public void Dispose()
        {
            AttachArtwork(null);
        }

        private void RefreshTargetPalette(bool immediate)
        {
            targetPal = M3Theme.FromSettings(cfg, systemSeed, artworkSeed);
            if (immediate) pal = targetPal;
        }

        public void Pose(bool open2, bool hud2, double seconds)
        {
            expanded = open2;
            hudMode = hud2;
            if (hud2) hudShownAt = DateTime.Now.AddSeconds(-(seconds > 0 ? seconds : 1));
            if (open2 && !hud2) { animW = openW; animH = OpenHNow; }
            else if (hud2) { animW = HudW; animH = IdleHNow; }
            else if (fullscreen) { animW = idleW; animH = FlatH; }
            else { animW = EffectiveIdleWidth(); animH = IdleHeightFor(animW); }
            velW = velH = velOpen = velHud = 0;
            open = (open2 && !hud2) ? 1 : 0;
            hud = hud2 ? 1 : 0;
            if (seconds > 0) since.Restart();
        }

        public void SetSystemState(float vol, bool isMuted, int bright, int battPct, bool isCharging)
        {
            volume = vol; muted = isMuted; brightness = bright;
            battery = battPct; acPower = isCharging; charging = isCharging;
            dateText = DateTime.Now.ToString("ddd, d MMM");
        }

        /// <summary>Snapshot helper: stage a camera/microphone notification.</summary>
        public void PosePrivacy(bool camera, bool mic, string app)
        {
            privacy = new PrivacyState();
            if (camera)
            {
                CaptureUser u = new CaptureUser();
                u.Name = app; u.Kind = CaptureKind.Camera; u.StartedAt = DateTime.Now.Ticks;
                privacy.Camera.Add(u);
            }
            if (mic)
            {
                CaptureUser u = new CaptureUser();
                u.Name = app; u.Kind = CaptureKind.Microphone; u.StartedAt = DateTime.Now.Ticks;
                privacy.Mic.Add(u);
            }
            pulse = 205;
            dotShown = privacy.Any;
        }

        /// <summary>Snapshot helper: stage a now-playing track, optionally with artwork.</summary>
        public void PoseMedia(string title, string artist)
        {
            PoseMedia(title, artist, null);
        }

        public void PoseMedia(string title, string artist, string artworkPath)
        {
            media = new MediaState();
            media.Available = true;
            media.Playing = true;
            media.Title = title;
            media.Artist = artist;
            media.App = "Spotify";
            media.Source = "smtc";
            media.DurationMs = 243000;
            media.PositionMs = 102000;
            media.ArtworkKey = title + "\u0001" + artist;
            if (artworkPath != null)
            {
                try
                {
                    byte[] bytes = System.IO.File.ReadAllBytes(artworkPath);
                    using (System.IO.MemoryStream ms = new System.IO.MemoryStream(bytes))
                    using (Bitmap decoded = new Bitmap(ms))
                        AttachArtwork(new Bitmap(decoded));
                    RefreshTargetPalette(true);
                }
                catch { }
            }
        }

        /// <summary>Snapshot helper: forces which activity the island renders.</summary>
        public void PoseActivityOnly(Activity a)
        {
            shown = a;
            animW = TargetWidth(a);
            animH = TargetHeight(a);
            velW = velH = 0;
            expanded = false; open = 0; hud = 0; hudMode = false;
        }

        /// <summary>Snapshot helper: pretend an application is fullscreen.</summary>
        public void PoseFullscreen(bool on) { fullscreen = on; }

        /// <summary>Snapshot helper: pretend the battery is charging.</summary>
        public void PoseChargeOnly(bool on, string text)
        {
            charging = on;
            acPower = on;
            chargeText = text;
            if (on && shown == null && !media.HasTrack && !expanded && !fullscreen)
            {
                animW = Math.Max(idleW, ChargePillW);
                animH = IdleH;
            }
        }

        /// <summary>Snapshot helper: pretend the workstation is locked.</summary>
        public void PoseLocked(bool value) { locked = value; }

        /// <summary>Snapshot helper: force the flat fullscreen capsule regardless of content.</summary>
        public void PoseFlat()
        {
            fullscreen = true;
            animW = idleW;
            animH = FlatH;
            velW = velH = 0;
            expanded = false; open = 0; hud = 0; hudMode = false;
        }

        public void PoseGeometry(double width, double height)
        {
            animW = width;
            if (privacy.Any && !media.HasTrack) animH = IdleH;
            else animH = width < IdleH ? Math.Max(10.0, width) : height;
            velW = velH = 0;
            expanded = false; open = 0; hud = 0; hudMode = false;
        }

        // ------------------------------------------------------------- polling
        public void PollVolume(bool force)
        {
            float v = Audio.GetVolume();
            if (v < 0) return;
            bool m = Audio.GetMute();
            if (force) { volume = v; muted = m; return; }
            if (drag == 0 && (Math.Abs(v - volume) > 0.005f || m != muted))
            {
                volume = v;
                muted = m;
                if (host != null) host.NeedFrame();
            }
        }

        public void PollSlow()
        {
            try
            {
                Native.SYSTEM_POWER_STATUS ps;
                if (Native.GetSystemPowerStatus(out ps))
                {
                    battery = (ps.BatteryLifePercent >= 0 && ps.BatteryLifePercent <= 100) ? ps.BatteryLifePercent : -1;
                    acPower = ps.ACLineStatus == 1;
                }
            }
            catch { }
            dateText = DateTime.Now.ToString("ddd, d MMM");

            // DDC/CI monitor brightness queries can block for 50-300ms; poll on a worker thread
            if (!brightnessPolling)
            {
                brightnessPolling = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        int b = Brightness.Available ? Brightness.Get() : -1;
                        lock (brightnessLock) { brightnessPending = b; brightnessDirty = true; }
                    }
                    catch { }
                    finally { brightnessPolling = false; }
                });
            }

            // Periodically pick up Windows accent colour changes for Material You theming
            if ((DateTime.Now - lastAccentPoll).TotalSeconds > 15)
            {
                lastAccentPoll = DateTime.Now;
                Color sys = M3Theme.ReadSystemAccent();
                if (!M3Theme.Close(sys, systemSeed))
                {
                    systemSeed = sys;
                    RefreshTargetPalette(false);
                }
            }
        }

        private void ApplyPrivacy(PrivacyState next)
        {
            try
            {
                if (next == null) return;
                if (next.Any)
                {
                    CaptureUser p = next.Primary;
                    if (p != null && p.StartedAt > lastPrivacyStart) lastPrivacyStart = p.StartedAt;
                    privacySeenAt = DateTime.Now;
                    privacy = next;
                }
                else if (privacy.Any)
                {
                    if (privacySeenAt != DateTime.MinValue &&
                        (DateTime.Now - privacySeenAt).TotalSeconds > 6)
                        privacy = next;
                }
                else privacy = next;
            }
            catch { }
        }

        /// <summary>Starts a non-blocking SMTC poll on a worker thread.</summary>
        public void PollMediaAsync()
        {
            if (monitor == null || mediaPolling) return;
            mediaPolling = true;
            MediaMonitor m = monitor;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    m.Poll();
                    MediaState next = m.State;
                    lock (mediaLock) { mediaPending = next; mediaDirty = true; }
                }
                catch { }
                finally { mediaPolling = false; }
            });
        }

        /// <summary>Applies polled MediaState on the UI thread with strict single-owner Bitmap decoding.</summary>
        private void ApplyMedia(MediaState next)
        {
            if (next == null) return;
            media = next;

            if (!media.HasTrack)
            {
                if (artwork != null || artworkKey.Length > 0)
                {
                    artworkKey = "";
                    AttachArtwork(null);
                    RefreshTargetPalette(false);
                }
                return;
            }

            string key = media.ArtworkKey ?? "";
            if (key != artworkKey)
            {
                artworkKey = key;
                Bitmap decoded = null;
                if (media.ArtworkBytes != null && media.ArtworkBytes.Length > 0)
                {
                    try
                    {
                        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(media.ArtworkBytes))
                        using (Bitmap tmp = new Bitmap(ms))
                            decoded = new Bitmap(tmp);
                    }
                    catch { decoded = null; }
                }
                else if (media.Artwork != null)
                {
                    try { decoded = new Bitmap(media.Artwork); } catch { decoded = null; }
                }
                AttachArtwork(decoded);
                RefreshTargetPalette(false);
            }
        }

        public void AttachMedia(MediaMonitor m) { monitor = m; }

        public void ApplySettings(Settings s)
        {
            if (s == null) s = new Settings();
            cfg = s.Clone();
            idleW = Settings.Clamp(cfg.IdleWidth);
            openW = ClampOpen(cfg.OpenWidth);
            offsetX = ClampOffset(cfg.OffsetX);
            if (pomodoro != null) pomodoro.Configure(cfg.PomodoroWorkMin, cfg.PomodoroBreakMin);
            if (weather != null) weather.Configure(cfg.WeatherCity, cfg.EnableWeather);
            if (sysMonitor != null) sysMonitor.Enabled = cfg.EnableSystemMonitor;
            RefreshTargetPalette(host == null);
        }

        private void SpringParams(out double freq, out double damp)
        {
            switch (cfg != null ? cfg.Spring : SpringPreset.Standard)
            {
                case SpringPreset.Smooth: freq = 3.5; damp = 0.84; break;
                case SpringPreset.Snappy: freq = 6.2; damp = 0.72; break;
                default: freq = 4.5; damp = 0.74; break;
            }
        }

        private int ClampOpen(int w)
        {
            int max = (int)ViewW;
            int min = Math.Min(Settings.MinOpenWidth, max);
            if (w < min) w = min;
            if (w > max) w = max;
            return w;
        }

        private int ClampOffset(int w)
        {
            int max = (int)(ViewW / 2.0);
            if (w < -max) w = -max;
            if (w > max) w = max;
            return w;
        }

        public int IdleWidth { get { return idleW; } }
        public int OpenWidth { get { return openW; } }
        public int OffsetX { get { return offsetX; } }

        public void AttachActivities(ActivityManager m) { activities = m; }

        private double IdleHeightFor(double width)
        {
            int ih = IdleHNow;
            return width < ih ? Math.Max(10.0, width) : ih;
        }

        public void AttachArtwork(Bitmap b)
        {
            if (artwork != null && !ReferenceEquals(artwork, b))
            {
                try { artwork.Dispose(); } catch { }
            }
            artwork = b;
            artworkSeed = b != null ? (Color?)M3Theme.ExtractSeed(b) : null;
        }

        private void PushVolume()
        {
            if ((DateTime.Now - lastVolumePush).TotalMilliseconds < 45) return;
            lastVolumePush = DateTime.Now;
            Audio.SetVolume(volume);
        }

        private void PushBrightness()
        {
            if ((DateTime.Now - lastVolumePush).TotalMilliseconds < 45) return;
            lastVolumePush = DateTime.Now;
            Brightness.SetAsync(brightness);
        }

        private static bool IsWorkstationLocked()
        {
            IntPtr h = Native.OpenInputDesktop(0, false, Native.DESKTOP_SWITCHDESKTOP);
            if (h == IntPtr.Zero) return true;
            bool ok = Native.SwitchDesktop(h);
            Native.CloseDesktop(h);
            return !ok;
        }

        /// <summary>
        /// True when the foreground window fills the work area of the island's target monitor.
        /// </summary>
        private bool IsFullscreenApp()
        {
            if (cfg != null && cfg.FullscreenMode == FullscreenBehavior.Keep) return false;
            try
            {
                IntPtr h = Native.GetAncestor(Native.GetForegroundWindow(), 2 /* GA_ROOT */);
                if (h == IntPtr.Zero) return false;
                if (h == Native.GetShellWindow() || h == Native.GetDesktopWindow()) return false;
                if (Native.GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return false;

                Native.RECT r;
                if (!Native.GetWindowRect(h, out r)) return false;

                IntPtr mon = Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST);
                if (mon == IntPtr.Zero) return false;
                Native.MONITORINFO mi = new Native.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                if (!Native.GetMonitorInfo(mon, ref mi)) return false;

                if (host != null)
                {
                    Rectangle mb = host.TargetScreenBounds;
                    if (Math.Abs(mi.rcMonitor.Left - mb.Left) > 8 || Math.Abs(mi.rcMonitor.Top - mb.Top) > 8)
                        return false;
                }
                else if ((mi.dwFlags & Native.MONITORINFOF_PRIMARY) == 0)
                {
                    return false;
                }

                int tol = 2;
                return r.Left <= mi.rcWork.Left + tol
                    && r.Top <= mi.rcWork.Top + tol
                    && r.Right >= mi.rcWork.Right - tol
                    && r.Bottom >= mi.rcWork.Bottom - tol;
            }
            catch { return false; }
        }

        public static string DescribeFullscreen()
        {
            try
            {
                IntPtr h = Native.GetForegroundWindow();
                if (h == IntPtr.Zero) return "no foreground window";
                Native.RECT r;
                if (!Native.GetWindowRect(h, out r)) return "GetWindowRect failed";
                IntPtr mon = Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST);
                Native.MONITORINFO mi = new Native.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                if (!Native.GetMonitorInfo(mon, ref mi)) return "GetMonitorInfo failed";

                StringBuilder title = new StringBuilder(300);
                Native.GetWindowTextW(h, title, title.Capacity);

                bool owner = Native.GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero;
                bool isPrimary = (mi.dwFlags & Native.MONITORINFOF_PRIMARY) != 0;
                bool spills = r.Left < mi.rcMonitor.Left - 1 || r.Top < mi.rcMonitor.Top - 1
                           || r.Right > mi.rcMonitor.Right + 1 || r.Bottom > mi.rcMonitor.Bottom + 1;

                Island tmp = new Island(null);
                return "window   : " + title + "\r\n"
                     + "rect     : L" + r.Left + " T" + r.Top + " R" + r.Right + " B" + r.Bottom + "\r\n"
                     + "monitor  : L" + mi.rcMonitor.Left + " T" + mi.rcMonitor.Top
                     + " R" + mi.rcMonitor.Right + " B" + mi.rcMonitor.Bottom + (isPrimary ? " (primary)" : " (secondary)") + "\r\n"
                     + "work area: L" + mi.rcWork.Left + " T" + mi.rcWork.Top
                     + " R" + mi.rcWork.Right + " B" + mi.rcWork.Bottom + "\r\n"
                     + "has owner: " + owner + "\r\n"
                     + "spills past the screen edges (means maximised): " + spills + "\r\n"
                     + "=> island goes flat: " + tmp.IsFullscreenApp();
            }
            catch (Exception ex) { return "error: " + ex.Message; }
        }

        /// <summary>Material You corner radius based on settings CornerStyle.</summary>
        private double CardRadius(double ph, double scale)
        {
            double capsule = ph / 2.0;
            double cardDp = 28.0;
            if (cfg != null)
            {
                if (cfg.Corners == CornerStyle.Rounded) cardDp = 20.0;
                else if (cfg.Corners == CornerStyle.Compact) cardDp = 14.0;
            }
            double card = cardDp * scale;
            if (capsule <= card) return capsule;
            double grow = Anim.Clamp01((ph - IdleH * scale) / (36 * scale));
            return capsule + (card - capsule) * grow;
        }

        private double TargetHeight(Activity a)
        {
            if (fullscreen) return FlatH;
            if (a == null) return IdleH;
            switch (a.Kind)
            {
                case ActivityKind.Language:
                case ActivityKind.Radio:
                    return IdleH;
                case ActivityKind.Device:
                case ActivityKind.Notification:
                    return CardSmallH;
                case ActivityKind.Download:
                    return a.Finished ? CardBigH : IdleH;
                case ActivityKind.AppLaunch:
                    return CardAppH;
                default:
                    return a.Finished ? CardBigH : IdleH;
            }
        }

        private double TargetWidth(Activity a)
        {
            if (fullscreen) return idleW;
            if (a == null) return idleW;
            switch (a.Kind)
            {
                case ActivityKind.Device:
                case ActivityKind.Notification:
                    return NotifyW;
                case ActivityKind.Language:
                    return 76;
                case ActivityKind.Radio:
                    return a.Label != null && a.Label.Length > 5 ? 124 : 102;
                case ActivityKind.Download:
                    return a.Finished ? FinishedW : DownloadW;
                case ActivityKind.AppLaunch:
                    return AppLaunchW;
                default:
                    return a.Finished ? FinishedW : RunningW;
            }
        }

        // --------------------------------------------- canonical pill geometry
        private void ResolveDisplayModes(double op, double hp, out bool hudVisual,
            out bool activityMode, out bool mediaMode, out bool chargePill,
            out bool micPill, out bool micBadge, out bool chargeBadge)
        {
            hudVisual = !fullscreen && hp > 0.02 && op < 0.5 && (hudMode || hp > 0.25);
            activityMode = !fullscreen && !hudVisual && shown != null && op < 0.5;
            mediaMode = !fullscreen && !hudVisual && !activityMode && media.HasTrack && op < 0.5;
            chargePill = !fullscreen && !hudVisual && charging && !activityMode && !mediaMode && op < 0.5;
            micPill = !fullscreen && !hudVisual && !charging && !activityMode && !mediaMode && dotShown && op < 0.5;

            // Detached tonal chips sit beside the pill; never duplicate mic or draw in fullscreen
            micBadge = !fullscreen && dotShown && !micPill && animW > MicIslandW + 8;
            chargeBadge = !fullscreen && charging && !chargePill && (activityMode || mediaMode || op >= 0.5 || hudVisual);
        }

        /// <summary>
        /// Single source of truth for the pill's rectangle in canvas coordinates.
        /// Used identically by Draw(), HitTest(), ComputePanelBoxes(), and mini-player/card hit tests.
        /// </summary>
        private RectangleF ComputePillRect(double canvasPxW, double s, out bool micBadge, out bool chargeBadge)
        {
            double op = Anim.Smooth(open);
            double hp = Anim.Smooth(hud);
            bool hudVisual, actMode, medMode, chgPill, mPill;
            ResolveDisplayModes(op, hp, out hudVisual, out actMode, out medMode,
                out chgPill, out mPill, out micBadge, out chargeBadge);

            double pw = animW * s;
            double ph = animH * s;
            double margin = (fullscreen ? 0 : MarginYNow) * s;
            double top = (cfg != null && cfg.Edge == ScreenEdge.Bottom)
                ? Math.Max(2 * s, CanvasH * s - margin - ph)
                : margin;

            double leftPad = micBadge ? (GapW + MicIslandW) * s : 0;
            double rightPad = chargeBadge ? (GapW + ChargeBadgeW) * s : 0;
            double totalW = leftPad + pw + rightPad;
            double px = (canvasPxW - totalW) / 2.0 + leftPad + offsetX * s;

            if (px < 0) px = 0;
            if (px + pw > canvasPxW) px = Math.Max(0, canvasPxW - pw);

            return new RectangleF((float)px, (float)top, (float)pw, (float)ph);
        }

        public RectangleF PillScreenRect(Rectangle hostBounds, double s)
        {
            bool mb, cb;
            RectangleF local = ComputePillRect(hostBounds.Width, s, out mb, out cb);
            return new RectangleF(hostBounds.Left + local.X, hostBounds.Top + local.Y, local.Width, local.Height);
        }

        // ---- canonical expanded panel layout constants ----
        private const double TabBarY = 10;
        private const double TabBarH = 26;
        private const double HomeHeaderY = 44;
        private const double HomeHeroY = 80;
        private const double HomeHeroH = 66;
        private const double HomeRow1Y = 154;
        private const double HomeRow2Y = 188;
        private const double HomeRowH = 28;
        private const double DockH = 30;

        private double DockTopInPill(RectangleF pill, double s)
        {
            return pill.Bottom - (DockH + 12) * s;
        }

        public void ComputePanelBoxes(Rectangle hostBounds, double s,
            out Rectangle volBox, out Rectangle brightBox, out Rectangle glyphBox, out Rectangle toggleBox,
            out Rectangle prevBox, out Rectangle playBox, out Rectangle nextBox)
        {
            volBox = brightBox = glyphBox = toggleBox = Rectangle.Empty;
            prevBox = playBox = nextBox = Rectangle.Empty;
            hitZones.Clear();
            if (!expanded || (hudMode && drag == 0) || animH < 150) return;

            RectangleF pill = PillScreenRect(hostBounds, s);
            RectangleF c = ContentRect(pill, s);
            double pad = 14 * s;
            double innerW = c.Width - pad * 2;
            if (innerW < 40) return;

            // ---- 5 Segmented Tabs ----
            double tabGap = 4 * s;
            double tabW = (innerW - tabGap * 4) / 5.0;
            for (int i = 0; i < 5; i++)
            {
                RectangleF tr = new RectangleF((float)(c.X + pad + i * (tabW + tabGap)),
                    (float)(pill.Y + TabBarY * s), (float)tabW, (float)(TabBarH * s));
                hitZones.Add(new HitAction(tr, "tab", i));
            }

            // ---- Bottom Quick Actions Dock (6 pills, optional) ----
            if (cfg == null || cfg.ShowQuickDock)
            {
                double dockGap = 5 * s;
                double dockW = (innerW - dockGap * 5) / 6.0;
                double dockY = DockTopInPill(pill, s);
                string[] dockIds = { "dock_dnd", "dock_awake", "dock_shot", "dock_mic", "dock_lock", "dock_studio" };
                for (int i = 0; i < 6; i++)
                {
                    RectangleF dr = new RectangleF((float)(c.X + pad + i * (dockW + dockGap)),
                        (float)dockY, (float)dockW, (float)(DockH * s));
                    hitZones.Add(new HitAction(dr, dockIds[i], i));
                }
            }

            double bodyBottom = (cfg == null || cfg.ShowQuickDock) ? (DockTopInPill(pill, s) - 8 * s) : (pill.Bottom - 12 * s);
            double bodyH = Math.Max(140 * s, bodyBottom - (pill.Y + 46 * s));

            // ---- Tab-specific hit zones ----
            if (activeTab == IslandTab.Home)
            {
                toggleBox = new Rectangle((int)(c.X + pad), (int)(pill.Y + HomeHeaderY * s),
                    (int)(innerW * 0.55), (int)(32 * s));

                if (media.HasTrack && (cfg == null || cfg.EnableMedia))
                {
                    RectangleF hero = new RectangleF((float)(c.X + pad), (float)(pill.Y + HomeHeroY * s),
                        (float)innerW, (float)(HomeHeroH * s));
                    RectangleF rp, rpp, rn;
                    HeroMediaButtonRects(hero, s, out rp, out rpp, out rn);
                    prevBox = Rectangle.Round(rp);
                    playBox = Rectangle.Round(rpp);
                    nextBox = Rectangle.Round(rn);
                }

                double row1Y = pill.Y + HomeRow1Y * s;
                double row2Y = pill.Y + HomeRow2Y * s;
                double rowH = HomeRowH * s;
                double trackX = c.X + pad + 34 * s;
                double trackW = innerW - 34 * s - 46 * s;
                if (trackW > 20)
                {
                    volBox = new Rectangle((int)trackX, (int)row1Y, (int)trackW, (int)rowH);
                    brightBox = new Rectangle((int)trackX, (int)row2Y, (int)trackW, (int)rowH);
                }
                glyphBox = new Rectangle((int)(c.X + pad), (int)row1Y, (int)(30 * s), (int)rowH);
            }
            else if (activeTab == IslandTab.Tools)
            {
                double gap = 8 * s;
                double leftW = (innerW - gap) * 0.52;
                RectangleF leftCard = new RectangleF((float)(c.X + pad), (float)(pill.Y + 46 * s),
                    (float)leftW, (float)bodyH);

                double btnY = leftCard.Y + 104 * s;
                double btnD = 26 * s;
                double btnGap = 8 * s;
                double bx0 = leftCard.X + (leftCard.Width - (btnD * 3 + btnGap * 2)) / 2.0;
                hitZones.Add(new HitAction(new RectangleF((float)bx0, (float)btnY, (float)btnD, (float)btnD), "pomo_toggle", 0));
                hitZones.Add(new HitAction(new RectangleF((float)(bx0 + btnD + btnGap), (float)btnY, (float)btnD, (float)btnD), "pomo_reset", 0));
                hitZones.Add(new HitAction(new RectangleF((float)(bx0 + (btnD + btnGap) * 2), (float)btnY, (float)btnD, (float)btnD), "pomo_skip", 0));

                double qY = leftCard.Bottom - 29 * s;
                double qH = 22 * s;
                double qPad = 8 * s;
                double qGap = 5 * s;
                double qW = (leftCard.Width - qPad * 2 - qGap * 2) / 3.0;
                hitZones.Add(new HitAction(new RectangleF((float)(leftCard.X + qPad), (float)qY, (float)qW, (float)qH), "quick_5m", 0));
                hitZones.Add(new HitAction(new RectangleF((float)(leftCard.X + qPad + qW + qGap), (float)qY, (float)qW, (float)qH), "quick_15m", 0));
                hitZones.Add(new HitAction(new RectangleF((float)(leftCard.X + qPad + (qW + qGap) * 2), (float)qY, (float)qW, (float)qH), "quick_sw", 0));
            }
            else if (activeTab == IslandTab.Shelf)
            {
                double halfH = (bodyH - 6 * s) / 2.0;
                RectangleF fileCard = new RectangleF((float)(c.X + pad), (float)(pill.Y + 46 * s), (float)innerW, (float)halfH);
                RectangleF clipCard = new RectangleF((float)(c.X + pad), (float)(fileCard.Bottom + 6 * s), (float)innerW, (float)halfH);

                hitZones.Add(new HitAction(new RectangleF((float)(fileCard.Right - 46 * s), (float)(fileCard.Y + 5 * s),
                    (float)(40 * s), (float)(18 * s)), "shelf_clear", 0));
                hitZones.Add(new HitAction(new RectangleF((float)(clipCard.Right - 46 * s), (float)(clipCard.Y + 5 * s),
                    (float)(40 * s), (float)(18 * s)), "clip_clear", 0));

                if (shelf != null)
                {
                    ShelfItem[] fitems = shelf.GetFiles();
                    int fshow = Math.Min(2, fitems.Length);
                    double rowH = 24 * s;
                    for (int i = 0; i < fshow; i++)
                    {
                        float ry = (float)(fileCard.Y + 26 * s + i * (rowH + 4 * s));
                        float delW = (float)(20 * s);
                        RectangleF openR = new RectangleF((float)(fileCard.X + 8 * s), ry,
                            (float)(fileCard.Width - 16 * s - delW - 4 * s), (float)rowH);
                        RectangleF delR = new RectangleF(openR.Right + (float)(4 * s), ry, delW, (float)rowH);
                        hitZones.Add(new HitAction(openR, "shelf_open", i));
                        hitZones.Add(new HitAction(delR, "shelf_remove", i));
                    }

                    ClipItem[] citems = shelf.GetClips();
                    int cshow = Math.Min(2, citems.Length);
                    for (int i = 0; i < cshow; i++)
                    {
                        float ry = (float)(clipCard.Y + 26 * s + i * (rowH + 4 * s));
                        RectangleF cr = new RectangleF((float)(clipCard.X + 8 * s), ry,
                            (float)(clipCard.Width - 16 * s), (float)rowH);
                        hitZones.Add(new HitAction(cr, "clip_copy", i));
                    }
                }
            }
            else if (activeTab == IslandTab.Notes)
            {
                double gap = 8 * s;
                double leftW = (innerW - gap) * 0.56;
                RectangleF todoCard = new RectangleF((float)(c.X + pad), (float)(pill.Y + 46 * s), (float)leftW, (float)bodyH);
                hitZones.Add(new HitAction(new RectangleF((float)(todoCard.Right - 52 * s), (float)(todoCard.Y + 5 * s),
                    (float)(46 * s), (float)(18 * s)), "note_clear", 0));

                if (notes != null)
                {
                    NoteTodo[] list = notes.GetTodos();
                    int show = Math.Min(4, list.Length);
                    double rowH = 28 * s;
                    for (int i = 0; i < show; i++)
                    {
                        float ry = (float)(todoCard.Y + 30 * s + i * (rowH + 4 * s));
                        if (ry + rowH > todoCard.Bottom - 6 * s) break;
                        hitZones.Add(new HitAction(new RectangleF((float)(todoCard.X + 8 * s), ry,
                            (float)(todoCard.Width - 16 * s), (float)rowH), "note_toggle", i));
                    }
                }
            }
        }

        private static void HeroMediaButtonRects(RectangleF hero, double s,
            out RectangleF prev, out RectangleF play, out RectangleF next)
        {
            double pad = 10 * s;
            double cy = hero.Y + hero.Height / 2.0;
            double smallD = 28 * s;
            double playD = 34 * s;
            double gap = 6 * s;

            next = new RectangleF((float)(hero.Right - pad - smallD), (float)(cy - smallD / 2.0), (float)smallD, (float)smallD);
            play = new RectangleF((float)(next.X - gap - playD), (float)(cy - playD / 2.0), (float)playD, (float)playD);
            prev = new RectangleF((float)(play.X - gap - smallD), (float)(cy - smallD / 2.0), (float)smallD, (float)smallD);
        }

        private static bool IsCardActivity(Activity a)
        {
            if (a == null) return false;
            return a.Kind == ActivityKind.Device || a.Kind == ActivityKind.Notification || a.Finished;
        }

        private static void CardButtonRects(RectangleF pill, double s, Activity a,
            out RectangleF left, out RectangleF right)
        {
            left = RectangleF.Empty;
            right = RectangleF.Empty;
            if (a == null || !IsCardActivity(a)) return;

            double pad = 12 * s;
            double d = 26 * s;
            double y = pill.Bottom - pad - d;
            right = new RectangleF((float)(pill.Right - pad - d), (float)y, (float)d, (float)d);
            if (a.Kind == ActivityKind.Alarm || (a.Kind == ActivityKind.Timer && a.Finished))
                left = new RectangleF((float)(pill.X + pad), (float)y, (float)d, (float)d);
        }

        private bool ActivityButtonRects(out Rectangle left, out Rectangle right)
        {
            left = Rectangle.Empty; right = Rectangle.Empty;
            if (host == null || shown == null || fullscreen) return false;
            RectangleF pill = PillScreenRect(host.Bounds, host.ScaleForIsland);
            if (IsCardActivity(shown))
            {
                RectangleF lf, rf;
                CardButtonRects(pill, host.ScaleForIsland, shown, out lf, out rf);
                left = lf.IsEmpty ? Rectangle.Empty : Rectangle.Round(lf);
                right = rf.IsEmpty ? Rectangle.Empty : Rectangle.Round(rf);
                return !left.IsEmpty || !right.IsEmpty;
            }
            if (shown.Kind == ActivityKind.Stopwatch || shown.Kind == ActivityKind.Timer)
            {
                left = Rectangle.Round(pill);
                return true;
            }
            return false;
        }

        public Rectangle SeekBarScreenRect()
        {
            if (host == null || !media.HasTrack || media.DurationMs <= 1000 || expanded || fullscreen)
                return Rectangle.Empty;
            double s = host.ScaleForIsland;
            RectangleF pill = PillScreenRect(host.Bounds, s);
            double pad = 14 * s;
            float barH = (float)(3.2 * s);
            float barY = pill.Bottom - (float)(5.5 * s);
            return new Rectangle((int)(pill.X + pad), (int)(barY - 6 * s),
                (int)Math.Max(0, pill.Width - pad * 2), (int)(barH + 12 * s));
        }

        public Rectangle NextZoneScreenRect()
        {
            if (host == null || !media.HasTrack || expanded || fullscreen) return Rectangle.Empty;
            double s = host.ScaleForIsland;
            RectangleF pill = PillScreenRect(host.Bounds, s);
            return new Rectangle((int)(pill.X + pill.Width * 0.65), (int)pill.Y,
                (int)(pill.Width * 0.35), (int)(pill.Height - 10 * s));
        }

        // --------------------------------------------------------------- input
        public void OnMouseMove(Point screen)
        {
            if (drag == 3 && monitor != null)
            {
                Rectangle bar = SeekBarScreenRect();
                if (bar.Width > 4 && media.DurationMs > 1000)
                {
                    double f = Anim.Clamp01((screen.X - bar.Left) / (double)bar.Width);
                    seekPreviewMs = (long)(f * media.DurationMs);
                    if ((DateTime.Now - lastSeekPush).TotalMilliseconds > 180)
                    {
                        lastSeekPush = DateTime.Now;
                        monitor.Seek(seekPreviewMs);
                    }
                    host.NeedFrame();
                }
                return;
            }
            if (drag != 0)
            {
                Rectangle box = drag == 1 ? host.BoxVolume() : host.BoxBrightness();
                if (box.Width > 4)
                {
                    double f = Anim.Clamp01((screen.X - box.Left) / (double)box.Width);
                    if (drag == 1) { volume = (float)f; muted = false; PushVolume(); }
                    else
                    {
                        int span = Math.Max(1, Brightness.Max - Brightness.Min);
                        brightness = Brightness.Min + (int)Math.Round(f * span);
                        PushBrightness();
                    }
                    host.NeedFrame();
                }
                return;
            }

            bool over = host.HitTest(screen) && !fullscreen;
            if (over)
            {
                if (!pointerOver)
                {
                    pointerOver = true;
                    pointerEnteredAt = DateTime.Now;
                    pointerLeftAt = DateTime.MinValue;
                }
                if (cfg == null || cfg.OpenTrigger == OpenTriggerMode.Hover)
                {
                    int hDelay = cfg != null ? cfg.HoverDelayMs : 0;
                    if (hDelay <= 0 || (DateTime.Now - pointerEnteredAt).TotalMilliseconds >= hDelay)
                        OpenPanelNow();
                }
                host.ApplyCursor(curArrow);
            }
            else
            {
                if (pointerOver)
                {
                    pointerOver = false;
                    pointerLeftAt = DateTime.Now;
                }
                if (!pinnedExpanded && (cfg == null || cfg.OpenTrigger == OpenTriggerMode.Hover))
                {
                    int cDelay = cfg != null ? cfg.CloseDelayMs : 0;
                    if (cDelay <= 0) expanded = false;
                }
            }
        }

        private void OpenPanelNow()
        {
            if (!expanded)
            {
                if (cfg != null && cfg.DefaultTab >= 0 && cfg.DefaultTab <= 4)
                    activeTab = (IslandTab)cfg.DefaultTab;
                expanded = true;
                if (volume < 0) PollVolume(true);
            }
        }

        public void OnMouseLeave()
        {
            if (pointerOver)
            {
                pointerOver = false;
                pointerLeftAt = DateTime.Now;
            }
            if (drag == 0 && !pinnedExpanded && (cfg == null || cfg.CloseDelayMs <= 0) &&
                (cfg == null || cfg.OpenTrigger == OpenTriggerMode.Hover))
                expanded = false;
        }

        public void OnMouseDown(Point screen)
        {
            if (!host.HitTest(screen))
            {
                if (pinnedExpanded || (cfg != null && cfg.OpenTrigger == OpenTriggerMode.Click && expanded))
                {
                    pinnedExpanded = false;
                    expanded = false;
                    host.NeedFrame();
                }
                return;
            }

            bool panelOpen = expanded && !(hudMode && drag == 0) && animH >= 150;

            if (panelOpen)
            {
                for (int i = 0; i < hitZones.Count; i++)
                {
                    HitAction ha = hitZones[i];
                    if (ha.Rect.Contains(screen.X, screen.Y))
                    {
                        HandleExpandedAction(ha);
                        host.NeedFrame();
                        return;
                    }
                }

                if (activeTab == IslandTab.Home)
                {
                    if (media.HasTrack && monitor != null && (cfg == null || cfg.EnableMedia))
                    {
                        if (host.BoxPrev().Contains(screen)) { monitor.SkipPrevious(); host.NeedFrame(); return; }
                        if (host.BoxPlayPause().Contains(screen)) { monitor.TogglePlayPause(); host.NeedFrame(); return; }
                        if (host.BoxNext().Contains(screen)) { monitor.SkipNext(); host.NeedFrame(); return; }
                    }

                    Rectangle vb = host.BoxVolume(), bb = host.BoxBrightness();
                    if (vb.Width > 4 && vb.Contains(screen))
                    {
                        drag = 1;
                        double f = Anim.Clamp01((screen.X - vb.Left) / (double)vb.Width);
                        volume = (float)f; muted = false; PushVolume();
                        host.NeedFrame();
                        return;
                    }
                    if (bb.Width > 4 && bb.Contains(screen) && brightness >= 0)
                    {
                        drag = 2;
                        double f = Anim.Clamp01((screen.X - bb.Left) / (double)bb.Width);
                        int span = Math.Max(1, Brightness.Max - Brightness.Min);
                        brightness = Brightness.Min + (int)Math.Round(f * span);
                        PushBrightness();
                        host.NeedFrame();
                        return;
                    }
                }
                return;
            }

            // ---- collapsed live activity controls ----
            if (shown != null && activities != null)
            {
                Rectangle left, right;
                if (ActivityButtonRects(out left, out right))
                {
                    bool onLeft = left.Width > 4 && left.Contains(screen);
                    bool onRight = right.Width > 4 && right.Contains(screen);
                    if (onLeft || onRight)
                    {
                        HandleActivityButton(shown, onLeft);
                        host.NeedFrame();
                        return;
                    }
                }
            }

            // ---- collapsed mini-player controls ----
            if (media.HasTrack && shown == null && (cfg == null || cfg.EnableMedia))
            {
                Rectangle bar = SeekBarScreenRect();
                if (bar.Width > 4 && bar.Contains(screen))
                {
                    drag = 3;
                    double f = Anim.Clamp01((screen.X - bar.Left) / (double)bar.Width);
                    seekPreviewMs = (long)(f * media.DurationMs);
                    host.NeedFrame();
                    return;
                }
                Rectangle nextZone = NextZoneScreenRect();
                if (nextZone.Width > 4 && nextZone.Contains(screen))
                {
                    if (monitor != null) monitor.SkipNext();
                    host.NeedFrame();
                    return;
                }
            }

            // ---- Click-to-open mode ----
            if (!fullscreen && cfg != null && cfg.OpenTrigger == OpenTriggerMode.Click)
            {
                OpenPanelNow();
                pinnedExpanded = true;
                SoundEffects.Play(SoundKind.Toggle, cfg.SoundsEnabled, IsDndActive);
                host.NeedFrame();
            }
        }

        private void HandleExpandedAction(HitAction ha)
        {
            if (ha == null) return;
            bool sounds = cfg == null || cfg.SoundsEnabled;
            bool dnd = IsDndActive;

            if (ha.Id == "tab")
            {
                activeTab = (IslandTab)ha.Index;
                SoundEffects.Play(SoundKind.Toggle, sounds, dnd);
                return;
            }
            if (ha.Id == "dock_dnd") { if (host != null) host.ToggleDnd(); return; }
            if (ha.Id == "dock_awake") { if (host != null) host.ToggleKeepAwake(); return; }
            if (ha.Id == "dock_shot") { if (host != null) host.TakeScreenshotAction(); return; }
            if (ha.Id == "dock_mic")
            {
                if (host != null) host.ToggleMicMute();
                else { micMuted = !micMuted; Audio.SetMicMute(micMuted); }
                return;
            }
            if (ha.Id == "dock_lock")
            {
                pinnedExpanded = false;
                expanded = false;
                QuickActions.LockScreen();
                return;
            }
            if (ha.Id == "dock_studio")
            {
                pinnedExpanded = false;
                expanded = false;
                if (host != null) host.OpenStudio();
                return;
            }
            if (ha.Id == "pomo_toggle" && pomodoro != null) { pomodoro.StartOrToggle(); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
            if (ha.Id == "pomo_reset" && pomodoro != null) { pomodoro.Reset(); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
            if (ha.Id == "pomo_skip" && pomodoro != null) { pomodoro.SkipPhase(); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
            if (ha.Id == "quick_5m" && activities != null) { activities.StartTimer(TimeSpan.FromMinutes(5), "5m Focus"); SoundEffects.Play(SoundKind.Notify, sounds, dnd); ShowToast("Timer 5m started", 2.0); return; }
            if (ha.Id == "quick_15m" && activities != null) { activities.StartTimer(TimeSpan.FromMinutes(15), "15m Focus"); SoundEffects.Play(SoundKind.Notify, sounds, dnd); ShowToast("Timer 15m started", 2.0); return; }
            if (ha.Id == "quick_sw" && activities != null)
            {
                Activity cur = activities.Current();
                if (cur != null && cur.Kind == ActivityKind.Stopwatch) activities.ToggleStopwatch();
                else activities.StartStopwatch();
                SoundEffects.Play(SoundKind.Toggle, sounds, dnd);
                ShowToast("Stopwatch toggled", 1.8);
                return;
            }
            if (ha.Id == "shelf_open" && shelf != null) { shelf.OpenFileAt(ha.Index); return; }
            if (ha.Id == "shelf_remove" && shelf != null) { shelf.RemoveFileAt(ha.Index); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
            if (ha.Id == "shelf_clear" && shelf != null) { shelf.ClearFiles(); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
            if (ha.Id == "clip_copy" && shelf != null)
            {
                if (shelf.CopyClipAt(ha.Index)) { copiedFlashUntil = DateTime.Now.AddSeconds(1.8); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); }
                return;
            }
            if (ha.Id == "clip_clear" && shelf != null) { shelf.ClearClips(); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
            if (ha.Id == "note_toggle" && notes != null) { notes.ToggleTodo(ha.Index); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
            if (ha.Id == "note_clear" && notes != null) { notes.ClearDone(); SoundEffects.Play(SoundKind.Toggle, sounds, dnd); return; }
        }

        private void HandleActivityButton(Activity a, bool isLeft)
        {
            if (a == null || activities == null) return;
            switch (a.Kind)
            {
                case ActivityKind.Stopwatch: if (isLeft) activities.ToggleStopwatch(); else activities.ResetStopwatch(); break;
                case ActivityKind.Timer:
                    if (a.Finished) { if (isLeft) activities.ResetTimer(); else activities.DismissTimer(); }
                    else { if (isLeft) activities.ToggleTimer(); else activities.ResetTimer(); }
                    break;
                case ActivityKind.Alarm: if (isLeft) activities.SnoozeAlarm(TimeSpan.FromMinutes(10)); else activities.DismissAlarm(); break;
                case ActivityKind.Device: activities.Dismiss(ActivityKind.Device); break;
                case ActivityKind.Download: activities.Dismiss(ActivityKind.Download); break;
                case ActivityKind.Language: activities.Dismiss(ActivityKind.Language); break;
                case ActivityKind.Radio: activities.Dismiss(ActivityKind.Radio); break;
                case ActivityKind.AppLaunch: activities.Dismiss(ActivityKind.AppLaunch); break;
                default: activities.Dismiss(ActivityKind.Notification); break;
            }
        }

        public void OnMouseUp(Point screen)
        {
            if (drag == 3)
            {
                if (monitor != null && seekPreviewMs >= 0) monitor.Seek(seekPreviewMs);
                seekPreviewMs = -1;
                drag = 0;
                host.NeedFrame();
                return;
            }
            if (drag == 1) Audio.SetVolume(volume);
            else if (drag == 2) Brightness.SetAsync(brightness);
            else if (host.HitTest(screen) && expanded && activeTab == IslandTab.Home)
            {
                if (host.BoxGlyph().Contains(screen))
                {
                    muted = !muted;
                    Audio.SetMute(muted);
                    hudShownAt = DateTime.Now;
                    hudMode = true;
                }
                else if (host.BoxToggle().Contains(screen))
                {
                    hudMode = !hudMode;
                    if (hudMode) hudShownAt = DateTime.Now;
                }
            }
            drag = 0;
            host.NeedFrame();
        }

        public void OnWheel(bool up)
        {
            if (volume < 0) PollVolume(true);
            if (volume < 0) return;
            volume = (float)Anim.Clamp01(volume + (up ? 0.04 : -0.04));
            muted = false;
            Audio.SetVolume(volume);
            hudShownAt = DateTime.Now;
            hudMode = true;
            if (host != null) host.NeedFrame();
        }

        private bool IsActivityAllowedByDnd(Activity a)
        {
            if (a == null) return false;
            if (!IsDndActive) return true;
            if (cfg != null && cfg.DndAllowAlarms && (a.Kind == ActivityKind.Alarm || a.Kind == ActivityKind.Timer))
                return true;
            return false;
        }

        // ---------------------------------------------------------------- tick
        public void Tick(double dt)
        {
            if (hudMode && drag == 0 && (DateTime.Now - hudShownAt).TotalSeconds > 2.4) hudMode = false;
            if (pomodoro != null) pomodoro.Tick();

            // Hover-delay open & grace-delay close
            if (!fullscreen && drag == 0 && (cfg == null || cfg.OpenTrigger == OpenTriggerMode.Hover))
            {
                if (pointerOver && !expanded)
                {
                    int hDelay = cfg != null ? cfg.HoverDelayMs : 0;
                    if ((DateTime.Now - pointerEnteredAt).TotalMilliseconds >= hDelay)
                        OpenPanelNow();
                }
                else if (!pointerOver && expanded && !pinnedExpanded && pointerLeftAt != DateTime.MinValue)
                {
                    int cDelay = cfg != null ? cfg.CloseDelayMs : 0;
                    if ((DateTime.Now - pointerLeftAt).TotalMilliseconds >= cDelay)
                        expanded = false;
                }
            }

            // Audio-reactive peak level polling (throttled ~30Hz when expanded)
            if (host != null && expanded && (cfg == null || cfg.EnableAudioReactive) &&
                (DateTime.Now - lastPeakPoll).TotalMilliseconds > 35)
            {
                lastPeakPoll = DateTime.Now;
                float pk = Audio.GetPeakLevel();
                if (pk >= 0f) audioPeak = audioPeak * 0.45f + pk * 0.55f;
                else audioPeak *= 0.85f;
            }

            // Smooth Material You dynamic colour transition
            if (!M3Theme.Close(pal.Primary, targetPal.Primary) || !M3Theme.Close(pal.SurfaceContainer, targetPal.SurfaceContainer))
            {
                double blend = 1.0 - Math.Exp(-dt * 6.0);
                pal = M3Theme.Lerp(pal, targetPal, blend);
            }
            else
            {
                pal = targetPal;
            }

            digitsT += dt;
            if (activities != null)
            {
                activities.Update(dt);
                Activity cand = activities.Current();
                shown = IsActivityAllowedByDnd(cand) ? cand : null;
            }
            else shown = null;

            bool micEnabled = cfg == null || cfg.EnableMic;
            if (!micEnabled)
            {
                privacy = new PrivacyState();
            }
            else if ((DateTime.Now - lastPrivacyPoll).TotalMilliseconds > 600 && !privacyPolling)
            {
                lastPrivacyPoll = DateTime.Now;
                privacyPolling = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        PrivacyState next = PrivacyMonitor.Read();
                        lock (privacyLock) { privacyPending = next; privacyDirty = true; }
                    }
                    catch { }
                    finally { privacyPolling = false; }
                });
            }
            lock (privacyLock)
            {
                if (privacyDirty) { privacyDirty = false; if (micEnabled) ApplyPrivacy(privacyPending); }
            }

            lock (brightnessLock)
            {
                if (brightnessDirty)
                {
                    brightnessDirty = false;
                    if (drag != 2) brightness = brightnessPending;
                }
            }

            bool mediaEnabled = cfg == null || cfg.EnableMedia;
            if (!mediaEnabled)
            {
                if (media.HasTrack) { media.Clear(); AttachArtwork(null); RefreshTargetPalette(false); }
            }
            else
            {
                double mediaInterval = media.Playing ? 1100 : 2800;
                if ((DateTime.Now - lastMediaPoll).TotalMilliseconds > mediaInterval)
                {
                    lastMediaPoll = DateTime.Now;
                    PollMediaAsync();
                }
                lock (mediaLock)
                {
                    if (mediaDirty) { mediaDirty = false; ApplyMedia(mediaPending); }
                }
            }

            if (host != null && (DateTime.Now - lastFullscreenPoll).TotalMilliseconds > 400)
            {
                lastFullscreenPoll = DateTime.Now;
                bool wasFull = fullscreen;
                try { fullscreen = IsFullscreenApp(); } catch { }
                if (fullscreen != wasFull)
                {
                    if (fullscreen) { expanded = false; pinnedExpanded = false; hudMode = false; }
                    host.NeedFrame();
                }
            }

            if (host != null && (DateTime.Now - lastLockPoll).TotalMilliseconds > 900)
            {
                lastLockPoll = DateTime.Now;
                bool was = locked;
                try { locked = IsWorkstationLocked(); } catch { }
                if (locked != was) host.NeedFrame();
            }

            charging = false;
            chargeText = "";
            if (cfg == null || cfg.EnableCharge)
            {
                Activity ch = activities == null ? null : activities.Charging;
                if (ch != null)
                {
                    charging = true;
                    chargeText = ch.GotBytes < 0 ? "" : ch.GotBytes + "%";
                }
            }

            pulseT += dt;
            pulse = (int)Math.Round((Math.Sin(pulseT * 2.6) * 0.5 + 0.5) * 255);

            bool hudActive = hudMode && drag == 0 && !fullscreen;
            bool activityMode = !expanded && !hudActive && shown != null;
            bool mediaMode = !expanded && !hudActive && !activityMode && media.HasTrack && mediaEnabled;
            bool chargeOnly = !expanded && !hudActive && !activityMode && !mediaMode && charging;
            bool micOnly = !expanded && !hudActive && !activityMode && !mediaMode && !charging && privacy.Any;
            dotShown = privacy.Any && micEnabled;

            double spFreq, spDamp;
            SpringParams(out spFreq, out spDamp);
            double effIdleW = EffectiveIdleWidth();
            int ih = IdleHNow;
            int oh = OpenHNow;

            if (fullscreen)
            {
                Anim.Spring(ref animW, ref velW, idleW, dt, spFreq, spDamp);
                Anim.Spring(ref animH, ref velH, FlatH, dt, spFreq, spDamp);
            }
            else if (hudActive)
            {
                Anim.Spring(ref animW, ref velW, HudW, dt, spFreq * 1.15, spDamp);
                Anim.Spring(ref animH, ref velH, ih, dt, spFreq * 1.15, spDamp);
            }
            else if (expanded)
            {
                Anim.Spring(ref animW, ref velW, openW, dt, spFreq, spDamp);
                Anim.Spring(ref animH, ref velH, oh, dt, spFreq, spDamp);
            }
            else if (activityMode)
            {
                Anim.Spring(ref animW, ref velW, TargetWidth(shown), dt, spFreq * 1.05, spDamp);
                Anim.Spring(ref animH, ref velH, TargetHeight(shown), dt, spFreq * 1.05, spDamp);
            }
            else if (mediaMode)
            {
                Anim.Spring(ref animW, ref velW, MediaW, dt, spFreq, spDamp);
                Anim.Spring(ref animH, ref velH, ih, dt, spFreq, spDamp);
            }
            else if (chargeOnly)
            {
                Anim.Spring(ref animW, ref velW, Math.Max(idleW, ChargePillW), dt, spFreq, spDamp);
                Anim.Spring(ref animH, ref velH, ih, dt, spFreq, spDamp);
            }
            else if (micOnly)
            {
                Anim.Spring(ref animW, ref velW, idleW, dt, spFreq, spDamp);
                Anim.Spring(ref animH, ref velH, ih, dt, spFreq, spDamp);
            }
            else
            {
                Anim.Spring(ref animW, ref velW, effIdleW, dt, spFreq, spDamp);
                Anim.Spring(ref animH, ref velH, IdleHeightFor(effIdleW), dt, spFreq, spDamp);
            }

            double openTarget = (expanded && !hudActive && !fullscreen) ? 1.0 : 0.0;
            double hudTarget = hudActive ? 1.0 : 0.0;
            Anim.Spring(ref open, ref velOpen, openTarget, dt, spFreq * 1.15);
            Anim.Spring(ref hud, ref velHud, hudTarget, dt, spFreq * 1.25);

            if ((DateTime.Now - lastSlowPoll).TotalSeconds > 4)
            {
                lastSlowPoll = DateTime.Now;
                PollSlow();
                if (host != null) micMuted = Audio.GetMicMute();
            }
            PollVolume(false);
        }

        // -------------------------------------------------------------- drawing
        public void Draw(Graphics g, double scale)
        {
            int cw = (int)Math.Round(ViewW * scale);
            g.Clear(Color.Transparent);

            if (fullscreen && cfg != null && cfg.FullscreenMode == FullscreenBehavior.Hide)
                return;

            double op = Anim.Smooth(open);
            double hp = Anim.Smooth(hud);
            bool hudVisual, activityMode, mediaMode, chargePill, micPill, micBadge, chargeBadge;
            ResolveDisplayModes(op, hp, out hudVisual, out activityMode, out mediaMode,
                out chargePill, out micPill, out micBadge, out chargeBadge);

            bool mb2, cb2;
            RectangleF pill = ComputePillRect(cw, scale, out mb2, out cb2);
            double rad = CardRadius(pill.Height, scale);
            double alphaMul = cfg != null ? Anim.Clamp01(cfg.Opacity / 100.0) : 0.97;
            double shadowMul = cfg != null ? Anim.Clamp01(cfg.ShadowStrength / 100.0) : 0.70;
            RimStyle rimStyle = cfg != null ? cfg.Border : RimStyle.Tonal;

            // ---- M3 Elevation Shadow & Optional Luminous Glow Aura ----
            if (shadowMul > 0.02)
            {
                Guard("Shadow", delegate
                {
                    int shAlpha = Math.Max(1, (int)Math.Round(10 * shadowMul * alphaMul));
                    for (int i = 4; i >= 1; i--)
                    {
                        double grow = i * 1.8 * scale;
                        double yOff = (cfg != null && cfg.Edge == ScreenEdge.Bottom ? -1.0 : 1.0) * i * 1.1 * scale;
                        RectangleF sr = new RectangleF((float)(pill.X - grow * 0.8), (float)(pill.Y + yOff),
                            (float)(pill.Width + grow * 1.6), (float)(pill.Height + grow * 1.05));
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(shAlpha, 0, 0, 0)))
                            FillRound(g, b, sr, (float)(rad + grow * 0.6));
                    }
                });
            }

            if (rimStyle == RimStyle.Glow && !fullscreen)
            {
                Guard("GlowAura", delegate
                {
                    double breathe = 0.78 + 0.22 * Math.Sin(pulseT * 2.2);
                    for (int i = 3; i >= 1; i--)
                    {
                        double grow = i * 2.2 * scale;
                        RectangleF gr = new RectangleF((float)(pill.X - grow), (float)(pill.Y - grow),
                            (float)(pill.Width + grow * 2), (float)(pill.Height + grow * 2));
                        int ga = (int)Math.Round((26 - i * 6) * breathe * alphaMul);
                        Color gc = i == 1 ? pal.Primary : M3Theme.LerpColor(pal.Primary, pal.Tertiary, 0.5);
                        using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(gc, ga)))
                            FillRound(g, b, gr, (float)(rad + grow * 0.8));
                    }
                });
            }

            // ---- Material You Tonal Surface Shell ----
            Guard("Pill", delegate
            {
                Color topCol = pal.SurfaceContainer;
                Color botCol = pal.SurfaceLowest;
                Color rimCol = M3Theme.WithAlpha(pal.OutlineVariant, 155);

                if (micPill)
                {
                    topCol = M3Theme.LerpColor(pal.SurfaceContainer, M3Theme.MicContainer, 0.55);
                    botCol = M3Theme.LerpColor(pal.SurfaceLowest, M3Theme.MicContainer, 0.35);
                    rimCol = M3Theme.MicRim;
                }
                else if (chargePill)
                {
                    topCol = M3Theme.LerpColor(pal.SurfaceContainer, M3Theme.ChargeContainer, 0.55);
                    botCol = M3Theme.LerpColor(pal.SurfaceLowest, M3Theme.ChargeContainer, 0.35);
                    rimCol = M3Theme.ChargeRim;
                }
                else if (activityMode && shown != null && shown.Finished && shown.Kind != ActivityKind.Radio)
                {
                    Color sem = shown.Kind == ActivityKind.Download ? M3Theme.ChargeContainer
                              : shown.Kind == ActivityKind.Timer ? M3Theme.TimerContainer
                              : M3Theme.AlarmContainer;
                    topCol = M3Theme.LerpColor(pal.SurfaceContainer, sem, 0.40);
                    botCol = M3Theme.LerpColor(pal.SurfaceLowest, sem, 0.22);
                }
                else if (rimStyle == RimStyle.Neon || rimStyle == RimStyle.Glow)
                {
                    rimCol = M3Theme.WithAlpha(pal.Primary, rimStyle == RimStyle.Neon ? 235 : 210);
                }

                topCol = M3Theme.WithAlpha(topCol, (int)Math.Round(topCol.A * alphaMul));
                botCol = M3Theme.WithAlpha(botCol, (int)Math.Round(botCol.A * alphaMul));
                rimCol = M3Theme.WithAlpha(rimCol, (int)Math.Round(rimCol.A * alphaMul));

                using (GraphicsPath path = Round(pill, (float)rad))
                {
                    using (LinearGradientBrush lg = new LinearGradientBrush(
                        new RectangleF(pill.X, pill.Y, pill.Width, Math.Max(2f, pill.Height)),
                        topCol, botCol, 90f))
                        g.FillPath(lg, path);

                    if (rimStyle != RimStyle.None)
                    {
                        RectangleF inner = new RectangleF(pill.X + 0.8f, pill.Y + 0.8f,
                            Math.Max(1f, pill.Width - 1.6f), Math.Max(1f, pill.Height - 1.6f));
                        using (GraphicsPath innerPath = Round(inner, (float)Math.Max(1, rad - 0.8)))
                        using (Pen hi = new Pen(M3Theme.WithAlpha(pal.Primary, (int)(((micPill || chargePill) ? 28 : 34) * alphaMul)), (float)(1.0 * scale)))
                            g.DrawPath(hi, innerPath);

                        float bw = (float)((micPill || chargePill || rimStyle == RimStyle.Neon ? 1.6 : 1.1) * scale);
                        using (Pen pen = new Pen(rimCol, bw))
                            g.DrawPath(pen, path);
                    }
                }
            });

            // ---- Detached M3 Tonal Chips (outside pill clip) ----
            if (micBadge) Guard("MicIslandLeft", delegate
            {
                dotW = MicIslandW * scale;
                dotX = pill.X - (GapW * scale) - dotW;
                double mcy = pill.Y + Math.Min(pill.Height, IdleHNow * scale) / 2.0;
                RectangleF dr = new RectangleF((float)dotX, (float)(mcy - dotW / 2), (float)dotW, (float)dotW);
                DrawMicIslandShape(g, dr, scale);
            });
            else { dotX = 0; dotW = 0; }

            if (chargeBadge) Guard("ChargeIslandRight", delegate
            {
                chgW = ChargeBadgeW * scale;
                chgX = pill.Right + (GapW * scale);
                double ccy = pill.Y + Math.Min(pill.Height, IdleHNow * scale) / 2.0;
                RectangleF cr = new RectangleF((float)chgX, (float)(ccy - chgW / 2), (float)chgW, (float)chgW);
                DrawChargeIslandShape(g, cr, scale);
            });
            else { chgX = 0; chgW = 0; }

            // ---- Clipped Pill Interior ----
            GraphicsState state = g.Save();
            using (GraphicsPath clip = Round(pill, (float)rad)) g.SetClip(clip);

            if (fullscreen)
            {
                // Fullscreen flat capsule shows tonal status bands only
            }
            else if (hudVisual)
            {
                Guard("Hud", delegate { DrawHud(g, pill, scale, Anim.Clamp01(hp)); });
            }
            else if (activityMode)
            {
                Guard("Activity", delegate { DrawActivity(g, pill, scale, shown); });
            }
            else if (mediaMode)
            {
                Guard("Media", delegate { DrawMiniPlayer(g, pill, scale); });
            }
            else if (chargePill)
            {
                Guard("ChargePill", delegate { DrawChargePill(g, pill, scale); });
            }
            else if (micPill)
            {
                Guard("MicIsland", delegate { DrawMicIsland(g, pill, scale); });
            }
            else if (op < 0.05 && pill.Width >= 34 * scale)
            {
                Guard("IdlePill", delegate { DrawIdlePillContent(g, pill, scale); });
            }

            if (!fullscreen && op > 0.02 && !hudVisual)
                Guard("Panel", delegate { DrawPanel(g, pill, scale, Anim.Clamp01(op)); });

            g.Restore(state);

            if (fullscreen) Guard("Bands", delegate { DrawBands(g, pill, scale, BandColors()); });

            if (locked && !expanded && !fullscreen)
                Guard("Lock", delegate { DrawLockGlyph(g, pill, scale, chargeBadge); });
        }

        private void DrawIdlePillContent(Graphics g, RectangleF pill, double s)
        {
            IdlePillStyle style = cfg != null ? cfg.IdleStyle : IdlePillStyle.AccentDot;
            if (style == IdlePillStyle.PureBlank) return;

            bool showSec = cfg != null && cfg.ShowSeconds;
            bool use12 = cfg != null && cfg.Use12HourClock;
            string tFmt = use12 ? (showSec ? "h:mm:ss" : "h:mm") : (showSec ? "HH:mm:ss" : "HH:mm");
            string timeStr = DateTime.Now.ToString(tFmt);

            if (style == IdlePillStyle.Clock)
            {
                Font f = Fonts.Get("Segoe UI Variable Text", (float)(11.0 * s * FontMul), FontStyle.Bold);
                using (SolidBrush ink = new SolidBrush(pal.OnSurface))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(timeStr, f, ink, pill, sf);
                }
                return;
            }

            if (style == IdlePillStyle.ClockWeather)
            {
                Font f = Fonts.Get("Segoe UI Variable Text", (float)(10.6 * s * FontMul), FontStyle.Bold);
                using (SolidBrush ink = new SolidBrush(pal.OnSurface))
                using (SolidBrush pri = new SolidBrush(pal.Primary))
                using (StringFormat sfL = new StringFormat())
                using (StringFormat sfR = new StringFormat())
                {
                    sfL.Alignment = StringAlignment.Near; sfL.LineAlignment = StringAlignment.Center;
                    sfR.Alignment = StringAlignment.Far; sfR.LineAlignment = StringAlignment.Center;
                    g.DrawString(timeStr, f, ink, new RectangleF(pill.X + (float)(13 * s), pill.Y, (float)(64 * s), pill.Height), sfL);

                    if (weather != null)
                    {
                        WeatherInfo wi = weather.GetInfo();
                        if (wi.Valid)
                        {
                            double id = 14 * s;
                            RectangleF ico = new RectangleF((float)(pill.X + pill.Width * 0.49), (float)(pill.Y + (pill.Height - id) / 2.0), (float)id, (float)id);
                            DrawWeatherGlyph(g, ico, s, wi.Kind, wi.IsDay, 255);
                            g.DrawString(wi.FormatTemp(cfg != null && cfg.WeatherFahrenheit), f, pri,
                                new RectangleF(ico.Right + (float)(2 * s), pill.Y, Math.Max(10f, pill.Right - ico.Right - (float)(12 * s)), pill.Height), sfR);
                        }
                    }
                }
                return;
            }

            if (style == IdlePillStyle.CpuRam)
            {
                SystemSnapshot snap = sysMonitor != null ? sysMonitor.GetSnapshot() : new SystemSnapshot();
                string cpu = snap.Valid ? ("CPU " + Math.Round(snap.CpuPercent) + "%") : "CPU --";
                string ram = snap.Valid ? ("RAM " + Math.Round(snap.RamPercent) + "%") : "RAM --";
                Font f = Fonts.Get("Segoe UI Variable Text", (float)(9.6 * s * FontMul), FontStyle.Bold);
                using (SolidBrush bCpu = new SolidBrush(pal.Primary))
                using (SolidBrush bRam = new SolidBrush(pal.Tertiary))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(cpu, f, bCpu, new RectangleF(pill.X + (float)(8 * s), pill.Y, pill.Width / 2f - (float)(8 * s), pill.Height), sf);
                    g.DrawString(ram, f, bRam, new RectangleF(pill.X + pill.Width / 2f, pill.Y, pill.Width / 2f - (float)(8 * s), pill.Height), sf);
                }
                return;
            }

            // Default AccentDot: shows DND moon, Caffeine cup, Pomodoro ring, or subtle accent dot
            if (IsDndActive)
            {
                double md = 12 * s;
                RectangleF mr = new RectangleF(pill.Right - (float)(20 * s), pill.Y + (float)((pill.Height - md) / 2.0), (float)md, (float)md);
                DrawMoonGlyph(g, mr, s, M3Theme.WithAlpha(pal.Tertiary, 225));
            }
            else if (IsKeepAwakeActive)
            {
                double cd = 13 * s;
                RectangleF cr = new RectangleF(pill.Right - (float)(21 * s), pill.Y + (float)((pill.Height - cd) / 2.0), (float)cd, (float)cd);
                DrawCoffeeGlyph(g, cr, s, M3Theme.TimerPrimary);
            }
            else if (pomodoro != null && pomodoro.Running)
            {
                double rd = 13 * s;
                RectangleF rr = new RectangleF(pill.Right - (float)(20 * s), pill.Y + (float)((pill.Height - rd) / 2.0), (float)rd, (float)rd);
                DrawRing(g, rr, pomodoro.Progress, s, pomodoro.Phase == PomodoroPhase.Break ? M3Theme.ChargePrimary : pal.Primary);
            }
            else
            {
                float dotD = (float)(5.5 * s);
                using (SolidBrush br = new SolidBrush(M3Theme.WithAlpha(pal.Primary, 175)))
                    g.FillEllipse(br, pill.Right - (float)(14 * s) - dotD / 2f,
                        pill.Y + (pill.Height - dotD) / 2f, dotD, dotD);
            }
        }

        private void DrawLockGlyph(Graphics g, RectangleF pill, double s, bool afterChargeBadge)
        {
            double d = 22 * s;
            double leftX = afterChargeBadge ? (chgX + chgW + GapW * s) : (pill.Right + GapW * s);
            double cy = pill.Y + Math.Min(pill.Height, IdleH * s) / 2.0;
            RectangleF box = new RectangleF((float)leftX, (float)(cy - d / 2.0), (float)d, (float)d);

            using (SolidBrush bg = new SolidBrush(pal.SecondaryContainer))
                g.FillEllipse(bg, box);
            using (Pen rim = new Pen(M3Theme.WithAlpha(pal.OutlineVariant, 180), (float)(1.1 * s)))
                g.DrawEllipse(rim, box);

            float cx = box.X + box.Width / 2f, mcy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            Color c = pal.OnSecondaryContainer;
            using (Pen p = new Pen(c, Math.Max(1.1f, (float)(1.5 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, cx - 2.6f * u, mcy - 5.2f * u, 5.2f * u, 5.2f * u, 180, 180);
            }
            using (SolidBrush br = new SolidBrush(c))
                FillRound(g, br, new RectangleF(cx - 3.6f * u, mcy - 0.3f * u, 7.2f * u, 5.5f * u), 1.2f * u);
            using (SolidBrush dark = new SolidBrush(pal.SecondaryContainer))
                g.FillEllipse(dark, cx - 0.9f * u, mcy + 1.5f * u, 1.8f * u, 1.8f * u);
        }

        // --------------------------------------------- mic & charging M3 chips
        private void DrawMicIsland(Graphics g, RectangleF pill, double s)
        {
            double pad = 10 * s;
            double side = Math.Min(pill.Height * 0.56, pill.Width - pad * 2);
            if (side < 6 * s) return;
            RectangleF icon = new RectangleF((float)(pill.X + pad), (float)(pill.Y + (pill.Height - side) / 2),
                (float)side, (float)side);
            DrawMicGlyph(g, icon, s, M3Theme.MicPrimary, 255);

            // Soft breathing dot on the right when wide enough
            if (pill.Width >= 54 * s)
            {
                float d = (float)(6.5 * s);
                int a = 110 + (int)(pulse * 0.55);
                using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(M3Theme.MicPrimary, a)))
                    g.FillEllipse(b, pill.Right - (float)(14 * s) - d / 2f,
                        pill.Y + (pill.Height - d) / 2f, d, d);
            }
        }

        private void DrawMicIslandShape(Graphics g, RectangleF box, double s)
        {
            float rad = box.Height / 2f;
            using (GraphicsPath path = Round(box, rad))
            {
                using (SolidBrush fill = new SolidBrush(M3Theme.MicContainer))
                    g.FillPath(fill, path);
                int rimAlpha = 140 + (int)(pulse * 0.40);
                using (Pen pen = new Pen(M3Theme.WithAlpha(M3Theme.MicPrimary, rimAlpha), (float)(1.4 * s)))
                    g.DrawPath(pen, path);
            }

            double side = Math.Min(box.Width, box.Height) * 0.58;
            RectangleF icon = new RectangleF(box.X + (float)((box.Width - side) / 2),
                box.Y + (float)((box.Height - side) / 2), (float)side, (float)side);
            DrawMicGlyph(g, icon, s, M3Theme.MicOnContainer, 255);
        }

        private void DrawMicGlyph(Graphics g, RectangleF box, double s, Color ink, int alpha)
        {
            float cx = box.X + box.Width / 2f;
            float top = box.Y;
            float h = box.Height;
            float headW = h * 0.36f;
            float headH = h * 0.58f;
            Color c = Color.FromArgb(alpha, ink);

            using (SolidBrush br = new SolidBrush(c))
                FillRound(g, br, new RectangleF(cx - headW / 2, top, headW, headH), headW / 2);

            using (Pen p = new Pen(c, Math.Max(1.2f, (float)(h * 0.10))))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                float cw = h * 0.72f;
                g.DrawArc(p, cx - cw / 2, top + h * 0.24f, cw, h * 0.52f, 0, 180);
                g.DrawLine(p, cx, top + h * 0.76f, cx, top + h * 0.94f);
                g.DrawLine(p, cx - h * 0.24f, top + h * 0.94f, cx + h * 0.24f, top + h * 0.94f);
            }
        }

        private void DrawChargePill(Graphics g, RectangleF pill, double s)
        {
            string pct = chargeText;
            Font f = Fonts.Get("Segoe UI Variable Text", 13.0f * (float)s, FontStyle.Bold);
            SizeF ts = SizeF.Empty;
            if (pct.Length > 0)
            {
                try { ts = g.MeasureString(pct, f); } catch { }
            }

            double bolt = 16 * s;
            double gap = 4 * s;
            double totalW = bolt + (pct.Length > 0 ? gap + ts.Width : 0);
            double cx = pill.X + (pill.Width - totalW) / 2.0;
            double cy = pill.Y + pill.Height / 2.0;

            RectangleF box = new RectangleF((float)cx, (float)(cy - bolt / 2), (float)bolt, (float)bolt);
            DrawBolt(g, box, s, M3Theme.ChargePrimary);
            if (pct.Length > 0)
            {
                using (SolidBrush ink = new SolidBrush(M3Theme.ChargeOnContainer))
                using (StringFormat sf = new StringFormat())
                {
                    sf.LineAlignment = StringAlignment.Center;
                    sf.Alignment = StringAlignment.Near;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(pct, f, ink,
                        new RectangleF((float)(cx + bolt + gap), pill.Y, (float)(ts.Width + 6), pill.Height), sf);
                }
            }
        }

        private void DrawChargeIslandShape(Graphics g, RectangleF box, double s)
        {
            using (GraphicsPath path = Round(box, box.Height / 2f))
            {
                using (SolidBrush body = new SolidBrush(M3Theme.ChargeContainer))
                    g.FillPath(body, path);
                using (Pen rim = new Pen(M3Theme.ChargeRim, Math.Max(1f, (float)(1.4 * s))))
                    g.DrawPath(rim, path);
            }
            DrawBolt(g, new RectangleF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.20f,
                box.Width * 0.52f, box.Height * 0.60f), s, M3Theme.ChargeOnContainer);
        }

        private void DrawBolt(Graphics g, RectangleF box, double s, Color color)
        {
            float x = box.X, y = box.Y, w = box.Width, h = box.Height;
            PointF[] pts = new PointF[]
            {
                new PointF(x + w * 0.58f, y + h * 0.00f),
                new PointF(x + w * 0.20f, y + h * 0.55f),
                new PointF(x + w * 0.47f, y + h * 0.55f),
                new PointF(x + w * 0.38f, y + h * 1.00f),
                new PointF(x + w * 0.80f, y + h * 0.43f),
                new PointF(x + w * 0.52f, y + h * 0.43f)
            };
            using (SolidBrush fill = new SolidBrush(color))
                g.FillPolygon(fill, pts);
        }

        // ----------------------------------------------------- live activities
        private void DrawActivity(Graphics g, RectangleF pill, double s, Activity a)
        {
            if (a == null) return;

            if (a.Kind == ActivityKind.Language || a.Kind == ActivityKind.Radio)
            {
                DrawSimpleWord(g, pill, s, a);
                return;
            }
            if (a.Kind == ActivityKind.AppLaunch)
            {
                DrawAppLaunch(g, pill, s, a);
                return;
            }
            if (a.Kind == ActivityKind.Download && !a.Finished)
            {
                DrawDownloadBar(g, pill, s, a);
                return;
            }

            if (!IsCardActivity(a))
            {
                DrawCompactGlyph(g, pill, s, a);
                return;
            }

            // ---- Material You Activity Card ----
            double pad = 12 * s;
            double w = pill.Width, h = pill.Height;
            Color accent = ActivityAccent(a);
            Color container = ActivityContainer(a);

            // Top tonal squircle icon badge
            double badgeD = Math.Min(w * 0.16, h * 0.34);
            RectangleF iconBg = new RectangleF(pill.X + (float)((w - badgeD) / 2), pill.Y + (float)(11 * s),
                (float)badgeD, (float)badgeD);

            bool blink = a.Finished && (a.Kind == ActivityKind.Alarm || a.Kind == ActivityKind.Timer);
            int alpha = blink ? (150 + (int)(Math.Abs(Math.Sin(digitsT * 3.4)) * 105)) : 255;

            if (a.Kind == ActivityKind.Download)
            {
                DrawGreenTick(g, iconBg, s);
            }
            else
            {
                using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(container, alpha)))
                    FillRound(g, bg, iconBg, (float)(badgeD * 0.36));

                double inset = badgeD * 0.22;
                RectangleF icon = new RectangleF((float)(iconBg.X + inset), (float)(iconBg.Y + inset),
                    (float)(badgeD - inset * 2), (float)(badgeD - inset * 2));
                switch (a.Kind)
                {
                    case ActivityKind.Device: DrawDeviceIcon(g, icon, s, accent, a.Label); break;
                    case ActivityKind.Alarm: DrawBellGlyph(g, icon, s, M3Theme.WithAlpha(accent, alpha)); break;
                    case ActivityKind.Timer: DrawRing(g, icon, 1.0, s, M3Theme.WithAlpha(accent, alpha)); break;
                    default: DrawInfoGlyph(g, icon, s, accent); break;
                }
            }

            // Headline & subtitle
            string head = a.Kind == ActivityKind.Timer && a.Finished ? "Time is up"
                        : a.Kind == ActivityKind.Alarm ? "Alarm"
                        : a.Kind == ActivityKind.Download ? "Downloaded"
                        : a.Label;
            string sub = a.Detail;
            if (a.Kind == ActivityKind.Timer && a.Finished)
                sub = a.Label + " · " + Clock.Format(a.Duration);
            else if (a.Kind == ActivityKind.Download && a.Finished)
                sub = a.Label;
            else if (a.Kind == ActivityKind.Alarm && a.Finished)
                sub = !string.IsNullOrEmpty(a.Detail)
                    ? a.Detail
                    : string.Format("{0:00}:{1:00}", (int)a.Duration.TotalHours % 24, a.Duration.Minutes);

            Font fHead = Fonts.Get("Segoe UI Variable Display", 15.0f * (float)s, FontStyle.Bold);
            Font fSub = Fonts.Get("Segoe UI Variable Text", 10.2f * (float)s, FontStyle.Regular);
            Color headCol = blink ? M3Theme.WithAlpha(accent, alpha) : pal.OnSurface;

            using (SolidBrush ink = new SolidBrush(headCol))
            using (SolidBrush dim = new SolidBrush(pal.OnSurfaceVariant))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                float headY = iconBg.Bottom + (float)(4 * s);
                g.DrawString(head, fHead, ink,
                    new RectangleF(pill.X + (float)(pad * 2.2), headY, (float)(w - pad * 4.4), (float)(22 * s)), sf);
                if (!string.IsNullOrEmpty(sub))
                    g.DrawString(sub, fSub, dim,
                        new RectangleF(pill.X + (float)(pad * 2.8), headY + (float)(20 * s), (float)(w - pad * 5.6), (float)(16 * s)), sf);
            }

            // Bottom-left device transport chip + battery
            if (a.Kind == ActivityKind.Device)
            {
                double chipH = 22 * s;
                double chipY = pill.Bottom - pad - chipH;
                RectangleF badge = new RectangleF((float)(pill.X + pad), (float)chipY, (float)chipH, (float)chipH);
                DrawTransportBadge(g, badge, s, CardTransport(a));
                if (a.Duration.TotalSeconds >= 0 && a.Duration.TotalSeconds <= 100)
                {
                    Font fB = Fonts.Get("Segoe UI Variable Text", 10.0f * (float)s, FontStyle.Bold);
                    using (SolidBrush b = new SolidBrush(M3Theme.ChargePrimary))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.LineAlignment = StringAlignment.Center;
                        sf.Alignment = StringAlignment.Near;
                        g.DrawString((int)a.Duration.TotalSeconds + "%" + (a.Running ? " ⚡" : ""), fB, b,
                            new RectangleF(badge.Right + (float)(6 * s), (float)chipY, (float)(w * 0.45), (float)chipH), sf);
                    }
                }
            }

            // Bottom M3 filled tonal circular action buttons
            DrawCardButtons(g, pill, s, a, accent);
        }

        private void DrawCardButtons(Graphics g, RectangleF pill, double s, Activity a, Color accent)
        {
            RectangleF left, right;
            CardButtonRects(pill, s, a, out left, out right);

            if (!right.IsEmpty)
            {
                Color bgCol = (a.Kind == ActivityKind.Alarm || (a.Kind == ActivityKind.Timer && a.Finished))
                    ? M3Theme.AlarmContainer : pal.SecondaryContainer;
                Color fgCol = (a.Kind == ActivityKind.Alarm || (a.Kind == ActivityKind.Timer && a.Finished))
                    ? M3Theme.AlarmOnContainer : pal.OnSecondaryContainer;
                using (SolidBrush bg = new SolidBrush(bgCol)) g.FillEllipse(bg, right);
                DrawCross(g, right, s, fgCol);
            }

            if (!left.IsEmpty)
            {
                using (SolidBrush bg = new SolidBrush(pal.PrimaryContainer)) g.FillEllipse(bg, left);
                if (a.Kind == ActivityKind.Alarm)
                    DrawGlyphPlus(g, left, s, pal.OnPrimaryContainer);
                else
                    DrawGlyphReset(g, left, s, pal.OnPrimaryContainer);
            }
        }

        private void DrawSimpleWord(Graphics g, RectangleF pill, double s, Activity a)
        {
            bool radio = a.Kind == ActivityKind.Radio;
            string word = a.Label ?? "";

            if (!radio)
            {
                // Language layout pill: uppercase M3 tonal label
                Font f = Fonts.Get("Segoe UI Variable Text", 13.0f * (float)s, FontStyle.Bold);
                using (SolidBrush ink = new SolidBrush(pal.OnPrimaryContainer))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(word.ToUpperInvariant(), f, ink, pill, sf);
                }
                return;
            }

            // Radio toggle: tonal icon circle on left + label
            Color chipBg = a.Running ? M3Theme.RadioContainer : pal.SurfaceHighest;
            Color accent = a.Running ? M3Theme.RadioPrimary : pal.OnSurfaceVariant;

            double d = Math.Min(pill.Height * 0.68, 24 * s);
            RectangleF chip = new RectangleF((float)(pill.X + 7 * s),
                (float)(pill.Y + (pill.Height - d) / 2), (float)d, (float)d);
            using (SolidBrush bg = new SolidBrush(chipBg)) g.FillEllipse(bg, chip);

            double inset = d * 0.22;
            RectangleF ico = new RectangleF((float)(chip.X + inset), (float)(chip.Y + inset),
                (float)(d - inset * 2), (float)(d - inset * 2));
            DrawRadioGlyph(g, ico, s, accent, word);
            if (!a.Running) DrawStrike(g, ico, s, M3Theme.AlarmPrimary);

            Font fr = Fonts.Get("Segoe UI Variable Text", 11.5f * (float)s, FontStyle.Bold);
            using (SolidBrush ink = new SolidBrush(a.Running ? pal.OnSurface : pal.OnSurfaceVariant))
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Near;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                double tx = chip.Right + 7 * s;
                g.DrawString(word, fr, ink,
                    new RectangleF((float)tx, pill.Y, (float)Math.Max(0, pill.Right - tx - 8 * s), pill.Height), sf);
            }
        }

        private void DrawAppLaunch(Graphics g, RectangleF pill, double s, Activity a)
        {
            double d = Math.Min(pill.Width * 0.56, pill.Height * 0.62);
            RectangleF box = new RectangleF(pill.X + (float)((pill.Width - d) / 2),
                pill.Y + (float)((pill.Height - d) / 2), (float)d, (float)d);

            if (a.Icon != null)
            {
                try
                {
                    GraphicsState st = g.Save();
                    using (GraphicsPath clip = Round(box, (float)(d * 0.24))) g.SetClip(clip);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(a.Icon, box);
                    g.Restore(st);
                    return;
                }
                catch { }
            }

            // M3 tonal squircle monogram
            int hash = 0;
            string key = a.Label ?? "";
            for (int i = 0; i < key.Length; i++) hash = (hash * 31 + key[i]) & 0x7fffffff;
            M3Palette appPal = M3Theme.FromSeed(ColorFromHash(hash));
            using (GraphicsPath p = Round(box, (float)(d * 0.28)))
            {
                using (SolidBrush br = new SolidBrush(appPal.PrimaryContainer))
                    g.FillPath(br, p);
                using (Pen pen = new Pen(M3Theme.WithAlpha(appPal.Primary, 120), (float)(1.2 * s)))
                    g.DrawPath(pen, p);
            }
            string letter = key.Length > 0 ? key.Substring(0, 1).ToUpperInvariant() : "?";
            Font f = Fonts.Get("Segoe UI Variable Display", (float)(d * 0.50), FontStyle.Bold);
            using (SolidBrush ink = new SolidBrush(appPal.OnPrimaryContainer))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(letter, f, ink, box, sf);
            }
        }

        private void DrawDownloadBar(Graphics g, RectangleF pill, double s, Activity a)
        {
            double pad = 13 * s;
            double cy = pill.Y + pill.Height / 2.0;
            bool known = a.Progress01 >= 0;

            Font f = Fonts.Get("Segoe UI Variable Text", 10.5f * (float)s, FontStyle.Bold);
            using (SolidBrush ink = new SolidBrush(pal.OnSurface))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                double right = pill.Right - pad - (known ? 40 * s : 0);
                g.DrawString(a.Label, f, ink,
                    new RectangleF((float)(pill.X + pad), (float)(pill.Y - 5 * s),
                        (float)Math.Max(0, right - pill.X - pad), pill.Height), sf);
            }

            if (known)
            {
                Font fp = Fonts.Get("Segoe UI Variable Text", 10.2f * (float)s, FontStyle.Bold);
                using (SolidBrush ink = new SolidBrush(M3Theme.DownloadPrimary))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Far;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(Math.Round(a.Progress01 * 100) + "%", fp, ink,
                        new RectangleF((float)(pill.Right - pad - 40 * s), (float)(pill.Y - 5 * s),
                            (float)(40 * s), pill.Height), sf);
                }
            }

            // M3 rounded linear progress indicator
            float h = (float)(4.5 * s);
            RectangleF track = new RectangleF((float)(pill.X + pad), (float)(cy + 6.5 * s),
                (float)(pill.Width - pad * 2), h);
            using (SolidBrush b = new SolidBrush(pal.SurfaceHighest))
                FillRound(g, b, track, h / 2);

            if (known)
            {
                using (SolidBrush b = new SolidBrush(M3Theme.DownloadPrimary))
                    FillRound(g, b, new RectangleF(track.X, track.Y,
                        (float)Math.Max(h, track.Width * Anim.Clamp01(a.Progress01)), h), h / 2);
            }
            else
            {
                double t = since.Elapsed.TotalSeconds;
                double seg = track.Width * 0.30;
                double pos = (t * 0.55 % 1.0) * (track.Width + seg) - seg;
                float x0 = (float)Math.Max(track.X, track.X + pos);
                float x1 = (float)Math.Min(track.Right, track.X + pos + seg);
                if (x1 > x0)
                {
                    using (SolidBrush b = new SolidBrush(M3Theme.DownloadPrimary))
                        FillRound(g, b, new RectangleF(x0, track.Y, x1 - x0, h), h / 2);
                }
            }
        }

        private void DrawGreenTick(Graphics g, RectangleF box, double s)
        {
            using (SolidBrush b = new SolidBrush(M3Theme.ChargeContainer))
                FillRound(g, b, box, box.Width * 0.36f);
            using (Pen rim = new Pen(M3Theme.ChargeRim, Math.Max(1.1f, (float)(1.3 * s))))
            using (GraphicsPath p = Round(box, box.Width * 0.36f))
                g.DrawPath(rim, p);

            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            using (Pen p = new Pen(M3Theme.ChargePrimary, Math.Max(1.7f, (float)(2.4 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[]
                {
                    new PointF(cx - box.Width * 0.22f, cy + box.Height * 0.02f),
                    new PointF(cx - box.Width * 0.05f, cy + box.Height * 0.18f),
                    new PointF(cx + box.Width * 0.24f, cy - box.Height * 0.17f)
                });
            }
        }

        private void DrawRadioGlyph(Graphics g, RectangleF box, double s, Color c, string what)
        {
            bool wifi = what != null && what.IndexOf("wi", StringComparison.OrdinalIgnoreCase) >= 0;
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.15f, (float)(1.5 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                if (wifi)
                {
                    g.DrawArc(p, cx - 7 * u, cy - 2 * u, 14 * u, 14 * u, 200, 140);
                    g.DrawArc(p, cx - 4.6f * u, cy + 0.6f * u, 9.2f * u, 9.2f * u, 200, 140);
                    using (SolidBrush b = new SolidBrush(c))
                        g.FillEllipse(b, cx - 1.2f * u, cy + 5 * u, 2.4f * u, 2.4f * u);
                }
                else
                {
                    g.DrawLine(p, cx, cy - 6 * u, cx, cy + 6 * u);
                    g.DrawLine(p, cx, cy - 6 * u, cx + 3.8f * u, cy - 2.6f * u);
                    g.DrawLine(p, cx + 3.8f * u, cy - 2.6f * u, cx - 3.4f * u, cy + 2.6f * u);
                    g.DrawLine(p, cx, cy + 6 * u, cx + 3.8f * u, cy + 2.6f * u);
                    g.DrawLine(p, cx + 3.8f * u, cy + 2.6f * u, cx - 3.4f * u, cy - 2.6f * u);
                }
            }
        }

        private void DrawStrike(Graphics g, RectangleF box, double s, Color c)
        {
            using (Pen p = new Pen(c, Math.Max(1.4f, (float)(1.9 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawLine(p, box.Left, box.Bottom, box.Right, box.Top);
            }
        }

        /// <summary>Which transport carried the device: inspects explicit SubKind first, then Label.</summary>
        private static string CardTransport(Activity a)
        {
            string k = ((a.SubKind ?? "") + " " + (a.Label ?? "")).ToLowerInvariant();
            if (k.IndexOf("bluetooth") >= 0 || k.IndexOf("bt ") >= 0 || k.IndexOf("bth") >= 0) return "bluetooth";
            if (k.IndexOf("usb") >= 0 || k.IndexOf("drive") >= 0 || k.IndexOf("phone") >= 0
                || k.IndexOf("camera") >= 0 || k.IndexOf("input") >= 0) return "usb";
            if (k.IndexOf("network") >= 0) return "other";
            return "usb";
        }

        private List<Color> BandColors()
        {
            List<Color> list = new List<Color>();
            if (charging) list.Add(BandCharge);
            if (dotShown) list.Add(BandMic);
            if (media.HasTrack && media.Playing) list.Add(pal.Primary);

            Activity a = shown;
            if (a != null)
            {
                switch (a.Kind)
                {
                    case ActivityKind.Language: list.Add(BandLanguage); break;
                    case ActivityKind.Radio: list.Add(BandRadio); break;
                    case ActivityKind.Download: list.Add(BandDownload); break;
                    case ActivityKind.Device:
                    case ActivityKind.Notification:
                    case ActivityKind.AppLaunch:
                    case ActivityKind.Timer:
                    case ActivityKind.Stopwatch:
                    case ActivityKind.Alarm:
                        list.Add(BandEvent); break;
                }
            }
            return list;
        }

        private void DrawBands(Graphics g, RectangleF pill, double s, List<Color> colors)
        {
            if (colors == null || colors.Count == 0) return;

            float h = (float)Math.Max(1.5 * s, Math.Min(BandH * s * 0.55, pill.Height * 0.24));
            float falloff = h * 0.9f;
            float bandW = pill.Width / colors.Count;

            GraphicsState st = g.Save();
            using (GraphicsPath clip = Round(pill, (float)Math.Min(pill.Height / 2.0, 28 * s)))
                g.SetClip(clip);

            for (int i = 0; i < colors.Count; i++)
            {
                RectangleF r = new RectangleF((float)(pill.X + bandW * i), pill.Y, bandW + 1f, h);
                using (LinearGradientBrush br = new LinearGradientBrush(
                    new RectangleF(r.X, pill.Y, r.Width, h + falloff),
                    Color.FromArgb(255, colors[i]), Color.FromArgb(0, colors[i]),
                    LinearGradientMode.Vertical))
                {
                    g.FillRectangle(br, r);
                }
            }
            g.Restore(st);
        }

        private void DrawCompactGlyph(Graphics g, RectangleF pill, double s, Activity a)
        {
            double pad = 10 * s;
            double d = Math.Min(pill.Height * 0.58, pill.Width - pad * 2);
            if (d < 6 * s) return;
            RectangleF icon = new RectangleF((float)(pill.X + (pill.Width - d) / 2),
                (float)(pill.Y + (pill.Height - d) / 2), (float)d, (float)d);

            Color accent = ActivityAccent(a);
            if (a.Kind == ActivityKind.Timer) DrawRing(g, icon, a.Progress, s, accent);
            else DrawStopwatchGlyph(g, icon, s, accent);
        }

        private void DrawStopwatchGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.2f, (float)(1.8 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawEllipse(p, cx - 5.4f * u, cy - 4.4f * u, 10.8f * u, 10.8f * u);
                g.DrawLine(p, cx, cy - 4.4f * u, cx, cy - 7.6f * u);
                g.DrawLine(p, cx - 2.2f * u, cy - 7.6f * u, cx + 2.2f * u, cy - 7.6f * u);
                g.DrawLine(p, cx, cy + 1.0f * u, cx, cy - 2.6f * u);
                g.DrawLine(p, cx, cy + 1.0f * u, cx + 2.6f * u, cy + 2.4f * u);
            }
        }

        private void DrawTransportBadge(Graphics g, RectangleF box, double s, string transport)
        {
            Color bgCol = transport == "bluetooth" ? M3Theme.RadioContainer : pal.SecondaryContainer;
            Color c = transport == "bluetooth" ? M3Theme.RadioPrimary : pal.OnSecondaryContainer;
            using (SolidBrush bg = new SolidBrush(bgCol))
                FillRound(g, bg, box, (float)(box.Height * 0.36));

            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.05f, (float)(1.35 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                if (transport == "bluetooth")
                {
                    g.DrawLine(p, cx, cy - 5.2f * u, cx, cy + 5.2f * u);
                    g.DrawLine(p, cx, cy - 5.2f * u, cx + 3.4f * u, cy - 2.2f * u);
                    g.DrawLine(p, cx + 3.4f * u, cy - 2.2f * u, cx - 3.0f * u, cy + 2.2f * u);
                    g.DrawLine(p, cx, cy + 5.2f * u, cx + 3.4f * u, cy + 2.2f * u);
                    g.DrawLine(p, cx + 3.4f * u, cy + 2.2f * u, cx - 3.0f * u, cy - 2.2f * u);
                }
                else
                {
                    g.DrawLine(p, cx, cy + 5.2f * u, cx, cy - 4.8f * u);
                    using (SolidBrush br = new SolidBrush(c))
                    {
                        g.FillEllipse(br, cx - 1.6f * u, cy + 4.0f * u, 3.2f * u, 3.2f * u);
                        using (GraphicsPath a = new GraphicsPath())
                        {
                            a.AddPolygon(new PointF[]
                            {
                                new PointF(cx, cy - 6.4f * u),
                                new PointF(cx - 2.1f * u, cy - 3.4f * u),
                                new PointF(cx + 2.1f * u, cy - 3.4f * u)
                            });
                            g.FillPath(br, a);
                        }
                    }
                    g.DrawLine(p, cx, cy - 0.8f * u, cx - 3.4f * u, cy - 3.0f * u);
                    g.DrawLine(p, cx, cy + 1.0f * u, cx + 3.4f * u, cy - 1.0f * u);
                }
            }
        }

        private void DrawInfoGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.3f, (float)(1.9 * s))))
                g.DrawEllipse(p, cx - 6.4f * u, cy - 6.4f * u, 12.8f * u, 12.8f * u);
            using (SolidBrush br = new SolidBrush(c))
            {
                g.FillEllipse(br, cx - 1.2f * u, cy - 4.4f * u, 2.4f * u, 2.4f * u);
                FillRound(g, br, new RectangleF(cx - 1.2f * u, cy - 0.9f * u, 2.4f * u, 5.4f * u), 1.1f * u);
            }
        }

        private void DrawDeviceIcon(Graphics g, RectangleF box, double s, Color accent, string label)
        {
            string k = label == null ? "" : label.ToLowerInvariant();
            if (k.IndexOf("head") >= 0 || k.IndexOf("audio") >= 0 || k.IndexOf("buds") >= 0
                || k.IndexOf("speaker") >= 0 || k.IndexOf("sound") >= 0 || k.IndexOf("jabra") >= 0 || k.IndexOf("wh-") >= 0)
                DrawHeadphoneGlyph(g, box, s, accent);
            else if (k.IndexOf("gamepad") >= 0 || k.IndexOf("controller") >= 0 || k.IndexOf("xbox") >= 0
                || k.IndexOf("joy") >= 0 || k.IndexOf("dualsense") >= 0 || k.IndexOf("dualshock") >= 0)
                DrawGamepadGlyph(g, box, s, accent);
            else if (k.IndexOf("phone") >= 0 || k.IndexOf("android") >= 0 || k.IndexOf("iphone") >= 0)
                DrawPhoneGlyph(g, box, s, accent);
            else
                DrawUsbStickGlyph(g, box, s, accent);
        }

        private void DrawUsbStickGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (SolidBrush br = new SolidBrush(c))
            {
                FillRound(g, br, new RectangleF(cx - 5.2f * u, cy - 2.6f * u, 8.6f * u, 6.6f * u), 1.5f * u);
                FillRound(g, br, new RectangleF(cx + 3.0f * u, cy - 1.1f * u, 4.2f * u, 3.6f * u), 0.7f * u);
                g.FillRectangle(br, cx + 6.6f * u, cy - 0.4f * u, 1.4f * u, 2.2f * u);
            }
            using (SolidBrush dark = new SolidBrush(pal.SurfaceContainer))
                g.FillRectangle(dark, cx - 3.6f * u, cy - 1.2f * u, 5.0f * u, 3.8f * u);
        }

        private void DrawHeadphoneGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.5f, (float)(2.1 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, cx - 6.4f * u, cy - 6.4f * u, 12.8f * u, 12.8f * u, 180, 180);
            }
            using (SolidBrush br = new SolidBrush(c))
            {
                FillRound(g, br, new RectangleF(cx - 7.6f * u, cy - 0.6f * u, 3.6f * u, 6.4f * u), 1.6f * u);
                FillRound(g, br, new RectangleF(cx + 4.0f * u, cy - 0.6f * u, 3.6f * u, 6.4f * u), 1.6f * u);
            }
        }

        private void DrawGamepadGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (SolidBrush br = new SolidBrush(c))
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(cx - 7.2f * u, cy - 1.0f * u, cx - 6.4f * u, cy - 5.4f * u,
                            cx - 2.0f * u, cy - 4.4f * u, cx, cy - 4.4f * u);
                p.AddBezier(cx, cy - 4.4f * u, cx + 2.0f * u, cy - 4.4f * u,
                            cx + 6.4f * u, cy - 5.4f * u, cx + 7.2f * u, cy - 1.0f * u);
                p.AddBezier(cx + 7.2f * u, cy - 1.0f * u, cx + 7.8f * u, cy + 5.6f * u,
                            cx + 4.0f * u, cy + 5.6f * u, cx + 2.6f * u, cy + 3.0f * u);
                p.AddLine(cx + 2.6f * u, cy + 3.0f * u, cx - 2.6f * u, cy + 3.0f * u);
                p.AddBezier(cx - 2.6f * u, cy + 3.0f * u, cx - 4.0f * u, cy + 5.6f * u,
                            cx - 7.8f * u, cy + 5.6f * u, cx - 7.2f * u, cy - 1.0f * u);
                p.CloseFigure();
                g.FillPath(br, p);
            }
            using (SolidBrush dark = new SolidBrush(pal.SurfaceContainer))
            {
                g.FillRectangle(dark, cx - 5.4f * u, cy - 1.2f * u, 3.6f * u, 1.5f * u);
                g.FillRectangle(dark, cx - 4.3f * u, cy - 2.3f * u, 1.5f * u, 3.7f * u);
                g.FillEllipse(dark, cx + 2.6f * u, cy - 1.8f * u, 2.2f * u, 2.2f * u);
                g.FillEllipse(dark, cx + 4.6f * u, cy + 0.2f * u, 2.2f * u, 2.2f * u);
            }
        }

        private void DrawPhoneGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (SolidBrush br = new SolidBrush(c))
                FillRound(g, br, new RectangleF(cx - 3.6f * u, cy - 7.0f * u, 7.2f * u, 14.0f * u), 1.4f * u);
            using (SolidBrush dark = new SolidBrush(pal.SurfaceContainer))
                g.FillRectangle(dark, cx - 2.6f * u, cy - 5.4f * u, 5.2f * u, 9.6f * u);
            using (Pen p = new Pen(pal.SurfaceContainer, Math.Max(1f, (float)(1.1 * s))))
                g.DrawEllipse(p, cx - 0.8f * u, cy + 4.9f * u, 1.6f * u, 1.6f * u);
        }

        private Color ActivityAccent(Activity a)
        {
            switch (a.Kind)
            {
                case ActivityKind.Stopwatch: return pal.Primary;
                case ActivityKind.Timer: return M3Theme.TimerPrimary;
                case ActivityKind.Alarm: return M3Theme.AlarmPrimary;
                case ActivityKind.Device: return M3Theme.ChargePrimary;
                case ActivityKind.Download: return M3Theme.DownloadPrimary;
                default: return pal.OnPrimaryContainer;
            }
        }

        private Color ActivityContainer(Activity a)
        {
            switch (a.Kind)
            {
                case ActivityKind.Stopwatch: return pal.PrimaryContainer;
                case ActivityKind.Timer: return M3Theme.TimerContainer;
                case ActivityKind.Alarm: return M3Theme.AlarmContainer;
                case ActivityKind.Device: return M3Theme.ChargeContainer;
                case ActivityKind.Download: return M3Theme.DownloadContainer;
                default: return pal.PrimaryContainer;
            }
        }

        // ---- control glyphs ----
        private void DrawGlyphPause(Graphics g, RectangleF b, double s, Color c)
        {
            float w = b.Width * 0.14f, h = b.Height * 0.42f;
            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
            using (SolidBrush br = new SolidBrush(c))
            {
                FillRound(g, br, new RectangleF(cx - w * 1.45f, cy - h / 2, w, h), w * 0.45f);
                FillRound(g, br, new RectangleF(cx + w * 0.45f, cy - h / 2, w, h), w * 0.45f);
            }
        }

        private void DrawGlyphPlay(Graphics g, RectangleF b, double s, Color c)
        {
            float h = b.Height * 0.44f;
            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
            using (SolidBrush br = new SolidBrush(c))
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(new PointF[]
                {
                    new PointF(cx - h * 0.32f, cy - h / 2),
                    new PointF(cx - h * 0.32f, cy + h / 2),
                    new PointF(cx + h * 0.50f, cy)
                });
                g.FillPath(br, p);
            }
        }

        private void DrawGlyphSkip(Graphics g, RectangleF b, double s, Color c, bool next)
        {
            float h = b.Height * 0.38f;
            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
            float barW = Math.Max(1.6f, b.Width * 0.08f);
            using (SolidBrush br = new SolidBrush(c))
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    if (next)
                    {
                        p.AddPolygon(new PointF[]
                        {
                            new PointF(cx - h * 0.46f, cy - h / 2),
                            new PointF(cx - h * 0.46f, cy + h / 2),
                            new PointF(cx + h * 0.24f, cy)
                        });
                        g.FillPath(br, p);
                        FillRound(g, br, new RectangleF(cx + h * 0.28f, cy - h / 2, barW, h), barW / 2);
                    }
                    else
                    {
                        p.AddPolygon(new PointF[]
                        {
                            new PointF(cx + h * 0.46f, cy - h / 2),
                            new PointF(cx + h * 0.46f, cy + h / 2),
                            new PointF(cx - h * 0.24f, cy)
                        });
                        g.FillPath(br, p);
                        FillRound(g, br, new RectangleF(cx - h * 0.28f - barW, cy - h / 2, barW, h), barW / 2);
                    }
                }
            }
        }

        private void DrawGlyphReset(Graphics g, RectangleF b, double s, Color c)
        {
            float r = b.Width * 0.22f;
            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
            using (Pen p = new Pen(c, Math.Max(1.3f, (float)(1.7 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, cx - r, cy - r, r * 2, r * 2, -60, 290);
            }
            using (SolidBrush br = new SolidBrush(c))
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddPolygon(new PointF[]
                {
                    new PointF(cx + r * 0.05f, cy - r * 1.42f),
                    new PointF(cx + r * 0.92f, cy - r * 0.72f),
                    new PointF(cx - r * 0.28f, cy - r * 0.44f)
                });
                g.FillPath(br, path);
            }
        }

        private void DrawGlyphPlus(Graphics g, RectangleF b, double s, Color c)
        {
            float arm = (float)(b.Width * 0.18);
            float cx = b.X + b.Width / 2f, cy = (float)(b.Y + b.Height / 2f - 3.0 * s);
            using (Pen p = new Pen(c, Math.Max(1.3f, (float)(1.7 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - arm, cy, cx + arm, cy);
                g.DrawLine(p, cx, cy - arm, cx, cy + arm);
            }
            Font f = Fonts.Get("Segoe UI Variable Text", 7.0f * (float)s, FontStyle.Bold);
            using (SolidBrush br = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString("10", f, br, new RectangleF(b.X, cy + arm * 0.8f, b.Width, b.Height * 0.36f), sf);
            }
        }

        private void DrawCross(Graphics g, RectangleF b, double s, Color c)
        {
            float arm = b.Width * 0.18f;
            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
            using (Pen p = new Pen(c, Math.Max(1.3f, (float)(1.8 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - arm, cy - arm, cx + arm, cy + arm);
                g.DrawLine(p, cx + arm, cy - arm, cx - arm, cy + arm);
            }
        }

        private void DrawRing(Graphics g, RectangleF box, double frac, double s, Color accent)
        {
            float w = Math.Max(1.8f, (float)(2.8 * s));
            using (Pen track = new Pen(M3Theme.WithAlpha(accent, 65), w))
                g.DrawEllipse(track, box);
            float sweep = (float)(Anim.Clamp01(frac) * 360.0);
            if (sweep < 1) return;
            using (Pen arc = new Pen(accent, w))
            {
                arc.StartCap = LineCap.Round; arc.EndCap = LineCap.Round;
                g.DrawArc(arc, box, -90, sweep);
            }
        }

        private void DrawBellGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (SolidBrush br = new SolidBrush(c))
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(cx - 5.5f * u, cy + 3.4f * u, cx - 5.5f * u, cy - 6.6f * u,
                            cx + 5.5f * u, cy - 6.6f * u, cx + 5.5f * u, cy + 3.4f * u);
                p.AddLine(cx + 5.5f * u, cy + 3.4f * u, cx + 7.0f * u, cy + 5.0f * u);
                p.AddLine(cx + 7.0f * u, cy + 5.0f * u, cx - 7.0f * u, cy + 5.0f * u);
                p.CloseFigure();
                g.FillPath(br, p);
                g.FillEllipse(br, cx - 1.4f * u, cy - 8.0f * u, 2.8f * u, 2.8f * u);
                g.FillEllipse(br, cx - 1.8f * u, cy + 5.6f * u, 3.6f * u, 3.0f * u);
            }
        }

        // ----------------------------------------------------- mini-player (M3)
        private void DrawMiniPlayer(Graphics g, RectangleF pill, double s)
        {
            double pad = 9 * s;
            double cy = pill.Y + (pill.Height - 3 * s) / 2.0;
            double tile = pill.Height - pad * 1.45;
            RectangleF art = new RectangleF((float)(pill.X + pad), (float)(cy - tile / 2),
                (float)tile, (float)tile);

            DrawArtworkTile(g, art, s, (float)(tile * 0.34));

            // Animated 3-bar M3 equalizer on the right
            double eqW = 18 * s;
            RectangleF eqBox = new RectangleF((float)(pill.Right - pad - eqW), (float)(cy - 7 * s),
                (float)eqW, (float)(14 * s));
            DrawMiniEq(g, eqBox, s, pal.Primary);

            // Track title + optional artist preview
            double tx = art.Right + 9 * s;
            double textW = eqBox.Left - 8 * s - tx;
            string title = media.Title.Length > 0 ? media.Title : "Playing";
            Font fTitle = Fonts.Get("Segoe UI Variable Text", 11.2f * (float)s, FontStyle.Bold);
            using (SolidBrush ink = new SolidBrush(pal.OnSurface))
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Near;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                if (textW > 24 * s)
                    g.DrawString(title, fTitle, ink,
                        new RectangleF((float)tx, (float)(pill.Y - 2.0 * s), (float)textW, pill.Height), sf);
            }

            // M3 Primary progress bar along bottom edge (draggable to seek)
            long dur = media.DurationMs;
            if (dur > 1000)
            {
                long pos = seekPreviewMs >= 0 ? seekPreviewMs : media.PositionMs;
                double frac = Anim.Clamp01(pos / (double)dur);
                float barH = (float)(3.0 * s);
                float barY = pill.Bottom - (float)(5.5 * s);
                double barPad = 14 * s;
                RectangleF track = new RectangleF((float)(pill.X + barPad), barY, (float)(pill.Width - barPad * 2), barH);
                using (SolidBrush b = new SolidBrush(pal.SurfaceHighest))
                    FillRound(g, b, track, barH / 2);
                using (SolidBrush b = new SolidBrush(pal.Primary))
                    FillRound(g, b, new RectangleF(track.X, track.Y,
                        (float)Math.Max(barH, track.Width * frac), barH), barH / 2);
            }
        }

        private void DrawArtworkTile(Graphics g, RectangleF art, double s, float radius)
        {
            using (GraphicsPath p = Round(art, radius))
            {
                if (artwork != null)
                {
                    GraphicsState st = g.Save();
                    g.SetClip(p);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(artwork, art);
                    g.Restore(st);
                    using (Pen pen = new Pen(M3Theme.WithAlpha(pal.Primary, 110), (float)(1.0 * s)))
                        g.DrawPath(pen, p);
                }
                else
                {
                    using (SolidBrush bg = new SolidBrush(pal.PrimaryContainer))
                        g.FillPath(bg, p);
                    DrawNote(g, art, s, pal.OnPrimaryContainer);
                }
            }
        }

        private void DrawMiniEq(Graphics g, RectangleF box, double s, Color color)
        {
            int bars = 3;
            float gap = (float)(2.4 * s);
            float bw = Math.Max(2f, (box.Width - gap * (bars - 1)) / bars);
            double t = since.Elapsed.TotalSeconds;
            for (int i = 0; i < bars; i++)
            {
                double wave = 0.35 + 0.65 * Math.Abs(Math.Sin(t * (3.2 + i * 1.1) + i * 1.4));
                float bh = (float)Math.Max(bw, box.Height * wave);
                float x = box.X + i * (bw + gap);
                float y = box.Y + (box.Height - bh) / 2f;
                Color c = i == 1 ? pal.Tertiary : color;
                using (SolidBrush br = new SolidBrush(c))
                    FillRound(g, br, new RectangleF(x, y, bw, bh), bw / 2f);
            }
        }

        private static Color ColorFromHash(int hash)
        {
            double h = (hash % 360) / 360.0;
            return M3Theme.FromHsl(h, 0.62, 0.56);
        }

        public static bool Trace = false;
        private static void Guard(string what, Action body)
        {
            if (!Trace) { body(); return; }
            try { body(); }
            catch (Exception ex)
            {
                Console.WriteLine("    [" + what + "] " + ex.GetType().Name + ": " + ex.Message);
                Console.WriteLine("    " + ex.StackTrace.Replace("\n", "\n    "));
                throw;
            }
        }

        private static RectangleF ContentRect(RectangleF pill, double s)
        {
            double cw = Math.Min(pill.Width, PanelMaxW * s);
            return new RectangleF((float)(pill.X + (pill.Width - cw) / 2.0), pill.Y, (float)cw, pill.Height);
        }

        // ----------------------------------------------- expanded panel (M3 multi-tab)
        private void DrawPanel(Graphics g, RectangleF pill, double s, double opacity)
        {
            int a = (int)(255 * opacity);
            if (a <= 2) return;
            RectangleF c = ContentRect(pill, s);
            double pad = 14 * s;
            double innerW = c.Width - pad * 2;
            if (innerW < 60 * s) return;

            bool showDock = cfg == null || cfg.ShowQuickDock;
            double dockY = DockTopInPill(pill, s);
            double bodyBottom = showDock ? (dockY - 8 * s) : (pill.Bottom - 12 * s);
            double bodyH = Math.Max(140 * s, bodyBottom - (pill.Y + 46 * s));

            // ---- 1. M3 Segmented Tab Bar (5 tabs) ----
            DrawTabBar(g, c, pill.Y, pad, innerW, s, a);

            // ---- 2. Active Tab Body ----
            switch (activeTab)
            {
                case IslandTab.Monitor:
                    DrawMonitorTab(g, c, pill.Y, pad, innerW, bodyH, s, a);
                    break;
                case IslandTab.Tools:
                    DrawToolsTab(g, c, pill.Y, pad, innerW, bodyH, s, a);
                    break;
                case IslandTab.Shelf:
                    DrawShelfTab(g, c, pill.Y, pad, innerW, bodyH, s, a);
                    break;
                case IslandTab.Notes:
                    DrawNotesTab(g, c, pill.Y, pad, innerW, bodyH, s, a);
                    break;
                default:
                    DrawHomeTab(g, c, pill.Y, pad, innerW, s, a);
                    break;
            }

            // ---- 3. Bottom Quick Actions Dock (optional) ----
            if (showDock)
                DrawQuickDock(g, c, (float)dockY, pad, innerW, s, a);

            // ---- 4. Optional status toast ----
            if (!string.IsNullOrEmpty(statusToast) && DateTime.Now < statusToastUntil)
            {
                Font ft = Fonts.Get("Segoe UI Variable Text", (float)(9.6 * s * FontMul), FontStyle.Bold);
                SizeF sz = g.MeasureString(statusToast, ft);
                float tw = Math.Min((float)(innerW * 0.8), sz.Width + (float)(20 * s));
                float th = (float)(22 * s);
                RectangleF tr = new RectangleF((float)(c.X + (c.Width - tw) / 2.0), (float)(bodyBottom - th - 4 * s), tw, th);
                using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(pal.PrimaryContainer, a)))
                    FillRound(g, bg, tr, th / 2f);
                using (SolidBrush fg = new SolidBrush(M3Theme.WithAlpha(pal.OnPrimaryContainer, a)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(statusToast, ft, fg, tr, sf);
                }
            }
        }

        private void DrawTabBar(Graphics g, RectangleF c, float pillY, double pad, double innerW, double s, int a)
        {
            double tabGap = 4 * s;
            double tabW = (innerW - tabGap * 4) / 5.0;
            double ty = pillY + TabBarY * s;
            double th = TabBarH * s;
            int fileCount = shelf != null ? shelf.FileCount : 0;
            int todoPending = notes != null ? notes.PendingCount : 0;
            string[] labels = {
                "Home",
                "Monitor",
                "Tools",
                fileCount > 0 ? ("Shelf " + fileCount) : "Shelf",
                todoPending > 0 ? ("Notes " + todoPending) : "Notes"
            };
            Font fTab = Fonts.Get("Segoe UI Variable Text", (float)(8.9 * s * FontMul), FontStyle.Bold);

            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;

                for (int i = 0; i < 5; i++)
                {
                    bool sel = (int)activeTab == i;
                    RectangleF tr = new RectangleF((float)(c.X + pad + i * (tabW + tabGap)), (float)ty, (float)tabW, (float)th);
                    Color bgCol = sel ? pal.PrimaryContainer : pal.SurfaceHigh;
                    Color fgCol = sel ? pal.OnPrimaryContainer : pal.OnSurfaceVariant;

                    using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(bgCol, a)))
                        FillRound(g, bg, tr, (float)(th / 2.0));
                    if (sel)
                    {
                        using (Pen rim = new Pen(M3Theme.WithAlpha(pal.Primary, (int)(a * 0.45)), (float)(1.0 * s)))
                        using (GraphicsPath rp = Round(tr, (float)(th / 2.0)))
                            g.DrawPath(rim, rp);
                    }
                    using (SolidBrush fg = new SolidBrush(M3Theme.WithAlpha(fgCol, a)))
                        g.DrawString(labels[i], fTab, fg, tr, sf);

                    if (i == 2 && pomodoro != null && pomodoro.Running)
                    {
                        float dd = (float)(4.8 * s);
                        Color dc = pomodoro.Phase == PomodoroPhase.Break ? M3Theme.ChargePrimary : pal.Primary;
                        using (SolidBrush db = new SolidBrush(M3Theme.WithAlpha(dc, a)))
                            g.FillEllipse(db, tr.Right - (float)(8 * s), tr.Y + (tr.Height - dd) / 2f, dd, dd);
                    }
                }
            }
        }

        private void DrawHomeTab(Graphics g, RectangleF c, float pillY, double pad, double innerW, double s, int a)
        {
            // ---- 1. Header: Clock + Date on left; Weather chip + Battery chip on right ----
            double headTop = pillY + HomeHeaderY * s;
            bool showSec = cfg != null && cfg.ShowSeconds;
            bool use12 = cfg != null && cfg.Use12HourClock;
            string timeFmt = use12 ? (showSec ? "h:mm:ss" : "h:mm tt") : (showSec ? "HH:mm:ss" : "HH:mm");
            string timeStr = DateTime.Now.ToString(timeFmt);

            Font fTime = Fonts.Get("Segoe UI Variable Display", (showSec ? 18.0f : 20.5f) * (float)s, FontStyle.Bold);
            Font fDate = Fonts.Get("Segoe UI Variable Text", 10.0f * (float)s, FontStyle.Regular);
            Font fChip = Fonts.Get("Segoe UI Variable Text", 9.8f * (float)s, FontStyle.Bold);

            // Right chips first so we know how much space left-side text has
            bool plugged = acPower || charging;
            string battStr = battery >= 0 ? (battery + "%") : "AC";
            double chipH = 24 * s;
            double battW = (battery >= 0 ? 68 : 54) * s;
            RectangleF battChip = new RectangleF((float)(c.Right - pad - battW), (float)(headTop + 3 * s),
                (float)battW, (float)chipH);
            Color battBg = plugged ? M3Theme.ChargeContainer : pal.SecondaryContainer;
            Color battFg = plugged ? M3Theme.ChargeOnContainer : pal.OnSecondaryContainer;

            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(battBg, a)))
                FillRound(g, bg, battChip, (float)(chipH / 2.0));
            DrawBattery(g, new RectangleF((float)(battChip.X + 8 * s), (float)(battChip.Y + (chipH - 9 * s) / 2.0),
                (float)(16 * s), (float)(9 * s)), s, a, battFg, plugged);
            using (SolidBrush fg = new SolidBrush(M3Theme.WithAlpha(battFg, a)))
            using (StringFormat right = new StringFormat())
            {
                right.LineAlignment = StringAlignment.Center;
                right.Alignment = StringAlignment.Far;
                g.DrawString(battStr, fChip, fg,
                    new RectangleF((float)(battChip.X + 25 * s), battChip.Y, (float)(battW - 32 * s), (float)chipH), right);
            }

            double rightEdge = battChip.Left - 6 * s;

            // Optional Weather pill
            if ((cfg == null || cfg.EnableWeather) && weather != null)
            {
                WeatherInfo wi = weather.GetInfo();
                if (wi.Valid)
                {
                    string wt = wi.FormatTemp(cfg != null && cfg.WeatherFahrenheit);
                    SizeF wsz = g.MeasureString(wt, fChip);
                    double ww = Math.Max(58 * s, wsz.Width + 28 * s);
                    RectangleF wChip = new RectangleF((float)(rightEdge - ww), (float)(headTop + 3 * s), (float)ww, (float)chipH);
                    using (SolidBrush wbg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
                        FillRound(g, wbg, wChip, (float)(chipH / 2.0));
                    RectangleF wIco = new RectangleF((float)(wChip.X + 6 * s), (float)(wChip.Y + 4 * s),
                        (float)(16 * s), (float)(16 * s));
                    DrawWeatherGlyph(g, wIco, s, wi.Kind, wi.IsDay, a);
                    using (SolidBrush wfg = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.LineAlignment = StringAlignment.Center;
                        sf.Alignment = StringAlignment.Far;
                        g.DrawString(wt, fChip, wfg,
                            new RectangleF((float)(wIco.Right + 2 * s), wChip.Y, (float)(wChip.Right - wIco.Right - 9 * s), (float)chipH), sf);
                    }
                    rightEdge = wChip.Left - 6 * s;
                }
            }

            using (SolidBrush ink = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (SolidBrush dim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Near;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;

                SizeF timeSz = g.MeasureString(timeStr, fTime);
                float tx = (float)(c.X + pad);
                g.DrawString(timeStr, fTime, ink, new RectangleF(tx, (float)headTop, timeSz.Width + 6f, (float)(29 * s)), sf);
                float dx = tx + timeSz.Width + (float)(4 * s);
                float dw = (float)(rightEdge - dx);
                if (dw > 24 * s)
                    g.DrawString(dateText, fDate, dim, new RectangleF(dx, (float)(headTop + 5 * s), dw, (float)(20 * s)), sf);
            }

            // ---- 2. Middle M3 Hero Card (Media Card when playing, Tonal Visualizer otherwise) ----
            RectangleF hero = new RectangleF((float)(c.X + pad), (float)(pillY + HomeHeroY * s),
                (float)innerW, (float)(HomeHeroH * s));
            using (SolidBrush hbg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
                FillRound(g, hbg, hero, (float)(16 * s));
            using (Pen hrim = new Pen(M3Theme.WithAlpha(pal.OutlineVariant, (int)(a * 0.50)), (float)(1.0 * s)))
            using (GraphicsPath hp = Round(hero, (float)(16 * s)))
                g.DrawPath(hrim, hp);

            if (media.HasTrack && (cfg == null || cfg.EnableMedia))
            {
                DrawHeroMedia(g, hero, s, a);
            }
            else
            {
                double level = volume < 0 ? 0.5 : (muted ? 0.06 : 0.18 + volume * 0.82);
                RectangleF waveBox = new RectangleF((float)(hero.X + 14 * s), (float)(hero.Y + 12 * s),
                    (float)(hero.Width - 28 * s), (float)(hero.Height - 24 * s));
                DrawWave(g, waveBox, s, level, a, 38);
            }

            // ---- 3. M3 Expressive Thick Pill Sliders (Volume & Brightness) ----
            double row1Y = pillY + HomeRow1Y * s;
            double row2Y = pillY + HomeRow2Y * s;
            double rowH = HomeRowH * s;
            double pillX = c.X + pad;

            double vFrac = volume < 0 ? 0 : (muted ? 0 : volume);
            string volText = muted ? "mute" : (volume < 0 ? "--" : Math.Round(volume * 100) + "%");
            DrawM3SliderRow(g, new RectangleF((float)pillX, (float)row1Y, (float)innerW, (float)rowH),
                s, vFrac, a, pal.Primary, pal.OnPrimary, volText, true, muted);

            bool bav = brightness >= 0;
            double bFrac = bav ? Anim.Clamp01((brightness - Brightness.Min) / (double)Math.Max(1, Brightness.Max - Brightness.Min)) : 0;
            string brText = bav ? Math.Round(bFrac * 100) + "%" : "n/a";
            DrawM3SliderRow(g, new RectangleF((float)pillX, (float)row2Y, (float)innerW, (float)rowH),
                s, bFrac, a, pal.Tertiary, pal.OnTertiary, brText, false, false);
        }

        private void DrawMonitorTab(Graphics g, RectangleF c, float pillY, double pad, double innerW, double bodyH, double s, int a)
        {
            SystemSnapshot snap = sysMonitor != null ? sysMonitor.GetSnapshot() : new SystemSnapshot();
            double gap = 7 * s;
            double cardW = (innerW - gap * 2) / 3.0;
            double cardY = pillY + 46 * s;
            double barH = 34 * s;
            double cardH = Math.Max(110 * s, bodyH - barH - 8 * s);

            RectangleF rCpu = new RectangleF((float)(c.X + pad), (float)cardY, (float)cardW, (float)cardH);
            RectangleF rRam = new RectangleF((float)(rCpu.Right + gap), (float)cardY, (float)cardW, (float)cardH);
            RectangleF rNet = new RectangleF((float)(rRam.Right + gap), (float)cardY, (float)cardW, (float)cardH);

            string cpuVal = snap.Valid ? (Math.Round(snap.CpuPercent) + "%") : "--";
            string ramVal = snap.Valid ? (Math.Round(snap.RamPercent) + "%") : "--";
            string ramSub = snap.Valid ? string.Format("{0:0.0} / {1:0} GB", snap.RamUsedGb, snap.RamTotalGb) : "Memory";
            string netVal = snap.Valid ? SystemMonitorService.FormatRate(snap.NetDownKBps) : "--";
            string netSub = snap.Valid ? ("Up " + SystemMonitorService.FormatRate(snap.NetUpKBps)) : "Network";

            DrawMetricCard(g, rCpu, s, a, "CPU", cpuVal, "Processor", snap.CpuHistory, pal.Primary);
            DrawMetricCard(g, rRam, s, a, "RAM", ramVal, ramSub, snap.RamHistory, pal.Tertiary);
            DrawMetricCard(g, rNet, s, a, "NET", netVal, netSub, snap.NetHistory, M3Theme.DownloadPrimary);

            // Bottom summary bar
            RectangleF bar = new RectangleF((float)(c.X + pad), (float)(cardY + cardH + 8 * s), (float)innerW, (float)barH);
            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
                FillRound(g, bg, bar, (float)(12 * s));

            string upText = snap.Valid
                ? string.Format("Uptime {0}h {1:00}m", (int)snap.Uptime.TotalHours, snap.Uptime.Minutes)
                : "Monitoring...";
            string rightStatus = IsKeepAwakeActive ? "Keep Awake ON"
                : IsDndActive ? "DND Active"
                : (dotShown ? "Mic Active" : (battery >= 0 ? ("Battery " + battery + "%") : "Desktop AC"));

            Font fBar = Fonts.Get("Segoe UI Variable Text", (float)(9.6 * s * FontMul), FontStyle.Bold);
            using (SolidBrush fg = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (SolidBrush dim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
            using (StringFormat sfL = new StringFormat())
            using (StringFormat sfR = new StringFormat())
            {
                sfL.Alignment = StringAlignment.Near; sfL.LineAlignment = StringAlignment.Center;
                sfR.Alignment = StringAlignment.Far; sfR.LineAlignment = StringAlignment.Center;
                g.DrawString(upText, fBar, fg,
                    new RectangleF((float)(bar.X + 12 * s), bar.Y, (float)(bar.Width * 0.55), bar.Height), sfL);
                g.DrawString(rightStatus, fBar, dim,
                    new RectangleF((float)(bar.X + bar.Width * 0.45), bar.Y, (float)(bar.Width * 0.55 - 12 * s), bar.Height), sfR);
            }
        }

        private void DrawMetricCard(Graphics g, RectangleF box, double s, int a,
            string title, string value, string sub, float[] series, Color accent)
        {
            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
                FillRound(g, bg, box, (float)(16 * s));
            using (Pen rim = new Pen(M3Theme.WithAlpha(pal.OutlineVariant, (int)(a * 0.45)), (float)(1.0 * s)))
            using (GraphicsPath rp = Round(box, (float)(16 * s)))
                g.DrawPath(rim, rp);

            Font fLbl = Fonts.Get("Segoe UI Variable Text", (float)(8.8 * s * FontMul), FontStyle.Bold);
            Font fVal = Fonts.Get("Segoe UI Variable Display", (float)(14.5 * s * FontMul), FontStyle.Bold);
            Font fSub = Fonts.Get("Segoe UI Variable Text", (float)(8.4 * s * FontMul), FontStyle.Regular);

            using (SolidBrush bAcc = new SolidBrush(M3Theme.WithAlpha(accent, a)))
            using (SolidBrush bInk = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (SolidBrush bDim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;

                float px = box.X + (float)(10 * s);
                float pw = box.Width - (float)(20 * s);
                g.DrawString(title, fLbl, bAcc, new RectangleF(px, box.Y + (float)(8 * s), pw, (float)(15 * s)), sf);
                g.DrawString(value, fVal, bInk, new RectangleF(px, box.Y + (float)(24 * s), pw, (float)(24 * s)), sf);
                g.DrawString(sub, fSub, bDim, new RectangleF(px, box.Y + (float)(48 * s), pw, (float)(15 * s)), sf);
            }

            RectangleF graph = new RectangleF(box.X + (float)(8 * s), box.Y + (float)(70 * s),
                box.Width - (float)(16 * s), box.Height - (float)(80 * s));
            DrawSparkline(g, graph, s, a, series, accent);
        }

        private void DrawSparkline(Graphics g, RectangleF box, double s, int a, float[] series, Color accent)
        {
            if (series == null || series.Length < 2 || box.Width < 10 || box.Height < 10) return;

            PointF[] pts = new PointF[series.Length];
            for (int i = 0; i < series.Length; i++)
            {
                float x = box.X + (box.Width * i) / (series.Length - 1);
                float v = Math.Max(0f, Math.Min(100f, series[i])) / 100f;
                float y = box.Bottom - v * (box.Height - (float)(4 * s)) - (float)(2 * s);
                pts[i] = new PointF(x, y);
            }

            using (GraphicsPath area = new GraphicsPath())
            {
                area.AddLine(box.X, box.Bottom, pts[0].X, pts[0].Y);
                area.AddLines(pts);
                area.AddLine(pts[pts.Length - 1].X, pts[pts.Length - 1].Y, box.Right, box.Bottom);
                area.CloseFigure();
                using (LinearGradientBrush fill = new LinearGradientBrush(box,
                    M3Theme.WithAlpha(accent, (int)(a * 0.36)),
                    M3Theme.WithAlpha(accent, 0), 90f))
                    g.FillPath(fill, area);
            }
            using (Pen pen = new Pen(M3Theme.WithAlpha(accent, a), Math.Max(1.3f, (float)(1.8 * s))))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, pts);
            }
        }

        private void DrawToolsTab(Graphics g, RectangleF c, float pillY, double pad, double innerW, double bodyH, double s, int a)
        {
            double gap = 8 * s;
            double leftW = (innerW - gap) * 0.52;
            double rightW = innerW - gap - leftW;
            RectangleF leftCard = new RectangleF((float)(c.X + pad), (float)(pillY + 46 * s), (float)leftW, (float)bodyH);
            RectangleF rightCard = new RectangleF((float)(leftCard.Right + gap), (float)(pillY + 46 * s), (float)rightW, (float)bodyH);

            // ---- Left Card: Pomodoro Focus + Quick Timers ----
            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
                FillRound(g, bg, leftCard, (float)(16 * s));

            PomodoroPhase phase = pomodoro != null ? pomodoro.Phase : PomodoroPhase.Idle;
            bool running = pomodoro != null && pomodoro.Running;
            TimeSpan rem = pomodoro != null ? pomodoro.Remaining : TimeSpan.FromMinutes(25);
            float prog = pomodoro != null ? pomodoro.Progress : 0f;
            int sessions = pomodoro != null ? pomodoro.CompletedSessions : 0;

            Color ringCol = phase == PomodoroPhase.Break ? M3Theme.ChargePrimary : pal.Primary;
            double ringD = 82 * s;
            RectangleF ringR = new RectangleF(leftCard.X + (float)((leftCard.Width - ringD) / 2.0),
                leftCard.Y + (float)(12 * s), (float)ringD, (float)ringD);
            using (Pen trk = new Pen(M3Theme.WithAlpha(pal.SurfaceHighest, a), (float)(5.5 * s)))
                g.DrawEllipse(trk, ringR);
            if (prog > 0.005f || running)
            {
                using (Pen arc = new Pen(M3Theme.WithAlpha(ringCol, a), (float)(5.5 * s)))
                {
                    arc.StartCap = LineCap.Round; arc.EndCap = LineCap.Round;
                    g.DrawArc(arc, ringR, -90f, Math.Max(8f, prog * 360f));
                }
            }

            string remStr = string.Format("{0:00}:{1:00}", (int)rem.TotalMinutes, rem.Seconds);
            string phStr = phase == PomodoroPhase.Break ? "BREAK" : (running ? "FOCUS" : "POMO");
            Font fRem = Fonts.Get("Segoe UI Variable Display", 14.0f * (float)s, FontStyle.Bold);
            Font fPh = Fonts.Get("Segoe UI Variable Text", 7.8f * (float)s, FontStyle.Bold);
            using (SolidBrush ink = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (SolidBrush dim = new SolidBrush(M3Theme.WithAlpha(ringCol, a)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.DrawString(remStr, fRem, ink, new RectangleF(ringR.X, ringR.Y + (float)(18 * s), ringR.Width, (float)(26 * s)), sf);
                g.DrawString(phStr + (sessions > 0 ? (" · " + sessions) : ""), fPh, dim,
                    new RectangleF(ringR.X, ringR.Y + (float)(44 * s), ringR.Width, (float)(16 * s)), sf);
            }

            // 3 Circular controls: Start/Pause, Reset, Skip
            double btnY = leftCard.Y + 104 * s;
            double btnD = 26 * s;
            double btnGap = 8 * s;
            double bx0 = leftCard.X + (leftCard.Width - (btnD * 3 + btnGap * 2)) / 2.0;
            RectangleF bPlay = new RectangleF((float)bx0, (float)btnY, (float)btnD, (float)btnD);
            RectangleF bRst = new RectangleF((float)(bx0 + btnD + btnGap), (float)btnY, (float)btnD, (float)btnD);
            RectangleF bSkp = new RectangleF((float)(bx0 + (btnD + btnGap) * 2), (float)btnY, (float)btnD, (float)btnD);

            using (SolidBrush bP = new SolidBrush(M3Theme.WithAlpha(pal.Primary, a)))
                g.FillEllipse(bP, bPlay);
            using (SolidBrush bS = new SolidBrush(M3Theme.WithAlpha(pal.SecondaryContainer, a)))
            {
                g.FillEllipse(bS, bRst);
                g.FillEllipse(bS, bSkp);
            }
            if (running) DrawGlyphPause(g, bPlay, s, M3Theme.WithAlpha(pal.OnPrimary, a));
            else DrawGlyphPlay(g, bPlay, s, M3Theme.WithAlpha(pal.OnPrimary, a));
            DrawGlyphReset(g, bRst, s, M3Theme.WithAlpha(pal.OnSecondaryContainer, a));
            DrawGlyphSkip(g, bSkp, s, M3Theme.WithAlpha(pal.OnSecondaryContainer, a), true);

            // Quick launch chips (5m / 15m / SW)
            double qY = leftCard.Bottom - 29 * s;
            double qH = 22 * s;
            double qPad = 8 * s;
            double qGap = 5 * s;
            double qW = (leftCard.Width - qPad * 2 - qGap * 2) / 3.0;
            string[] qLbls = { "5m", "15m", "SW" };
            Font fQ = Fonts.Get("Segoe UI Variable Text", 8.8f * (float)s, FontStyle.Bold);
            using (SolidBrush qBg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHighest, a)))
            using (SolidBrush qFg = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                for (int i = 0; i < 3; i++)
                {
                    RectangleF qr = new RectangleF((float)(leftCard.X + qPad + i * (qW + qGap)), (float)qY, (float)qW, (float)qH);
                    FillRound(g, qBg, qr, (float)(qH / 2.0));
                    g.DrawString(qLbls[i], fQ, qFg, qr, sf);
                }
            }

            // ---- Right Card: Mini Calendar + Weather detail ----
            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
                FillRound(g, bg, rightCard, (float)(16 * s));

            DateTime now = DateTime.Now;
            DateTime first = new DateTime(now.Year, now.Month, 1);
            int daysInMonth = DateTime.DaysInMonth(now.Year, now.Month);
            int startCol = ((int)first.DayOfWeek + 6) % 7; // Monday = 0

            Font fMon = Fonts.Get("Segoe UI Variable Text", 9.6f * (float)s, FontStyle.Bold);
            Font fDay = Fonts.Get("Segoe UI Variable Text", 7.8f * (float)s, FontStyle.Regular);
            Font fDayB = Fonts.Get("Segoe UI Variable Text", 7.8f * (float)s, FontStyle.Bold);

            using (SolidBrush ink = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (SolidBrush dim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
            using (SolidBrush priBg = new SolidBrush(M3Theme.WithAlpha(pal.Primary, a)))
            using (SolidBrush priFg = new SolidBrush(M3Theme.WithAlpha(pal.OnPrimary, a)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.DrawString(now.ToString("MMMM yyyy"), fMon, ink,
                    new RectangleF(rightCard.X + (float)(6 * s), rightCard.Y + (float)(7 * s),
                        rightCard.Width - (float)(12 * s), (float)(18 * s)), sf);

                string[] dows = { "M", "T", "W", "T", "F", "S", "S" };
                float gx = rightCard.X + (float)(8 * s);
                float cw = (rightCard.Width - (float)(16 * s)) / 7f;
                float gy = rightCard.Y + (float)(27 * s);
                float rh = (float)(18.5 * s);
                for (int col = 0; col < 7; col++)
                    g.DrawString(dows[col], fDayB, dim, new RectangleF(gx + col * cw, gy, cw, rh), sf);

                for (int day = 1; day <= daysInMonth; day++)
                {
                    int cell = startCol + day - 1;
                    int row = cell / 7;
                    int col = cell % 7;
                    if (row >= 6) break;
                    RectangleF cr = new RectangleF(gx + col * cw, gy + (row + 1) * rh, cw, rh);
                    if (day == now.Day)
                    {
                        float d = Math.Min(cr.Width, cr.Height) - (float)(1.5 * s);
                        g.FillEllipse(priBg, cr.X + (cr.Width - d) / 2f, cr.Y + (cr.Height - d) / 2f, d, d);
                        g.DrawString(day.ToString(), fDayB, priFg, cr, sf);
                    }
                    else
                    {
                        g.DrawString(day.ToString(), fDay, ink, cr, sf);
                    }
                }
            }

            // Bottom subtle weather note inside calendar card
            if (weather != null)
            {
                WeatherInfo wi = weather.GetInfo();
                if (wi.Valid)
                {
                    Font fW = Fonts.Get("Segoe UI Variable Text", 8.2f * (float)s, FontStyle.Regular);
                    string line = wi.City + " · " + wi.Condition + " · " + wi.FormatTemp(cfg != null && cfg.WeatherFahrenheit);
                    using (SolidBrush dim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                        sf.FormatFlags = StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
                        g.DrawString(line, fW, dim, new RectangleF(rightCard.X + (float)(6 * s), rightCard.Bottom - (float)(19 * s),
                            rightCard.Width - (float)(12 * s), (float)(15 * s)), sf);
                    }
                }
            }
        }

        private void DrawShelfTab(Graphics g, RectangleF c, float pillY, double pad, double innerW, double bodyH, double s, int a)
        {
            double halfH = (bodyH - 6 * s) / 2.0;
            RectangleF fileCard = new RectangleF((float)(c.X + pad), (float)(pillY + 46 * s), (float)innerW, (float)halfH);
            RectangleF clipCard = new RectangleF((float)(c.X + pad), (float)(fileCard.Bottom + 6 * s), (float)innerW, (float)halfH);

            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
            {
                FillRound(g, bg, fileCard, (float)(15 * s));
                FillRound(g, bg, clipCard, (float)(15 * s));
            }

            Font fHdr = Fonts.Get("Segoe UI Variable Text", (float)(9.2 * s * FontMul), FontStyle.Bold);
            Font fRow = Fonts.Get("Segoe UI Variable Text", (float)(9.4 * s * FontMul), FontStyle.Regular);
            Font fBadge = Fonts.Get("Segoe UI Variable Text", (float)(7.6 * s * FontMul), FontStyle.Bold);
            Font fSmall = Fonts.Get("Segoe UI Variable Text", (float)(8.4 * s * FontMul), FontStyle.Regular);

            ShelfItem[] files = shelf != null ? shelf.GetFiles() : new ShelfItem[0];
            ClipItem[] clips = shelf != null ? shelf.GetClips() : new ClipItem[0];

            using (SolidBrush bInk = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (SolidBrush bDim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
            using (SolidBrush bPri = new SolidBrush(M3Theme.WithAlpha(pal.Primary, a)))
            using (StringFormat sfL = new StringFormat())
            using (StringFormat sfC = new StringFormat())
            using (StringFormat sfR = new StringFormat())
            {
                sfL.Alignment = StringAlignment.Near; sfL.LineAlignment = StringAlignment.Center;
                sfL.FormatFlags = StringFormatFlags.NoWrap; sfL.Trimming = StringTrimming.EllipsisCharacter;
                sfC.Alignment = StringAlignment.Center; sfC.LineAlignment = StringAlignment.Center;
                sfR.Alignment = StringAlignment.Far; sfR.LineAlignment = StringAlignment.Center;

                g.DrawString("File Drop Shelf (" + files.Length + ")", fHdr, bPri,
                    new RectangleF((float)(fileCard.X + 10 * s), (float)(fileCard.Y + 5 * s), (float)(fileCard.Width - 64 * s), (float)(18 * s)), sfL);
                if (files.Length > 0)
                    g.DrawString("Clear", fSmall, bDim,
                        new RectangleF((float)(fileCard.Right - 46 * s), (float)(fileCard.Y + 5 * s), (float)(40 * s), (float)(18 * s)), sfC);

                if (files.Length == 0)
                {
                    RectangleF dz = new RectangleF((float)(fileCard.X + 10 * s), (float)(fileCard.Y + 26 * s),
                        (float)(fileCard.Width - 20 * s), Math.Max(22f, (float)(fileCard.Height - 34 * s)));
                    using (Pen dash = new Pen(M3Theme.WithAlpha(pal.OutlineVariant, a), (float)(1.1 * s)))
                    {
                        dash.DashStyle = DashStyle.Dash;
                        using (GraphicsPath dp = Round(dz, (float)(10 * s))) g.DrawPath(dash, dp);
                    }
                    g.DrawString("Drag & drop files onto the island", fRow, bDim, dz, sfC);
                }
                else
                {
                    int show = Math.Min(2, files.Length);
                    double rowH = 24 * s;
                    for (int i = 0; i < show; i++)
                    {
                        ShelfItem fi = files[i];
                        float ry = (float)(fileCard.Y + 26 * s + i * (rowH + 4 * s));
                        float delW = (float)(20 * s);
                        RectangleF rowR = new RectangleF((float)(fileCard.X + 8 * s), ry,
                            (float)(fileCard.Width - 16 * s - delW - 4 * s), (float)rowH);
                        RectangleF delR = new RectangleF(rowR.Right + (float)(4 * s), ry, delW, (float)rowH);

                        using (SolidBrush rb = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHighest, a)))
                            FillRound(g, rb, rowR, (float)(8 * s));
                        RectangleF extR = new RectangleF(rowR.X + (float)(4 * s), rowR.Y + (float)(3 * s),
                            (float)(34 * s), rowR.Height - (float)(6 * s));
                        using (SolidBrush eb = new SolidBrush(M3Theme.WithAlpha(pal.PrimaryContainer, a)))
                            FillRound(g, eb, extR, (float)(5 * s));
                        using (SolidBrush ef = new SolidBrush(M3Theme.WithAlpha(pal.OnPrimaryContainer, a)))
                            g.DrawString(fi.Ext, fBadge, ef, extR, sfC);

                        float sizeW = (float)(46 * s);
                        g.DrawString(fi.Name, fRow, bInk,
                            new RectangleF(extR.Right + (float)(6 * s), rowR.Y, Math.Max(10f, rowR.Width - extR.Width - sizeW - (float)(16 * s)), rowR.Height), sfL);
                        g.DrawString(fi.FormatSize(), fSmall, bDim,
                            new RectangleF(rowR.Right - sizeW - (float)(6 * s), rowR.Y, sizeW, rowR.Height), sfR);

                        using (SolidBrush db = new SolidBrush(M3Theme.WithAlpha(pal.SecondaryContainer, a)))
                            FillRound(g, db, delR, (float)(8 * s));
                        DrawCross(g, delR, s * 0.8, M3Theme.WithAlpha(pal.OnSecondaryContainer, a));
                    }
                }

                bool copiedNow = DateTime.Now < copiedFlashUntil;
                g.DrawString("Clipboard History", fHdr, bPri,
                    new RectangleF((float)(clipCard.X + 10 * s), (float)(clipCard.Y + 5 * s), (float)(clipCard.Width - 76 * s), (float)(18 * s)), sfL);
                if (copiedNow)
                {
                    using (SolidBrush ok = new SolidBrush(M3Theme.WithAlpha(M3Theme.ChargePrimary, a)))
                        g.DrawString("Copied!", fSmall, ok,
                            new RectangleF((float)(clipCard.Right - 64 * s), (float)(clipCard.Y + 5 * s), (float)(56 * s), (float)(18 * s)), sfR);
                }
                else if (clips.Length > 0)
                {
                    g.DrawString("Clear", fSmall, bDim,
                        new RectangleF((float)(clipCard.Right - 46 * s), (float)(clipCard.Y + 5 * s), (float)(40 * s), (float)(18 * s)), sfC);
                }

                if (clips.Length == 0)
                {
                    g.DrawString("Copied text appears here — click to re-copy", fRow, bDim,
                        new RectangleF((float)(clipCard.X + 10 * s), (float)(clipCard.Y + 28 * s),
                            (float)(clipCard.Width - 20 * s), Math.Max(20f, (float)(clipCard.Height - 36 * s))), sfC);
                }
                else
                {
                    int show = Math.Min(2, clips.Length);
                    double rowH = 24 * s;
                    for (int i = 0; i < show; i++)
                    {
                        ClipItem ci = clips[i];
                        float ry = (float)(clipCard.Y + 26 * s + i * (rowH + 4 * s));
                        RectangleF cr = new RectangleF((float)(clipCard.X + 8 * s), ry,
                            (float)(clipCard.Width - 16 * s), (float)rowH);
                        using (SolidBrush rb = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHighest, a)))
                            FillRound(g, rb, cr, (float)(8 * s));
                        g.DrawString(ci.Preview, fRow, bInk,
                            new RectangleF(cr.X + (float)(8 * s), cr.Y, cr.Width - (float)(48 * s), cr.Height), sfL);
                        g.DrawString(ci.CopiedAt.ToString("HH:mm"), fSmall, bDim,
                            new RectangleF(cr.Right - (float)(40 * s), cr.Y, (float)(34 * s), cr.Height), sfR);
                    }
                }
            }
        }

        private void DrawNotesTab(Graphics g, RectangleF c, float pillY, double pad, double innerW, double bodyH, double s, int a)
        {
            double gap = 8 * s;
            double leftW = (innerW - gap) * 0.56;
            double rightW = innerW - gap - leftW;
            RectangleF todoCard = new RectangleF((float)(c.X + pad), (float)(pillY + 46 * s), (float)leftW, (float)bodyH);
            RectangleF stickyCard = new RectangleF((float)(todoCard.Right + gap), (float)(pillY + 46 * s), (float)rightW, (float)bodyH);

            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHigh, a)))
            {
                FillRound(g, bg, todoCard, (float)(16 * s));
                FillRound(g, bg, stickyCard, (float)(16 * s));
            }

            Font fHdr = Fonts.Get("Segoe UI Variable Text", (float)(9.2 * s * FontMul), FontStyle.Bold);
            Font fRow = Fonts.Get("Segoe UI Variable Text", (float)(9.0 * s * FontMul), FontStyle.Regular);
            Font fStrike = Fonts.Get("Segoe UI Variable Text", (float)(9.0 * s * FontMul), FontStyle.Strikeout);
            Font fSmall = Fonts.Get("Segoe UI Variable Text", (float)(8.2 * s * FontMul), FontStyle.Regular);

            NoteTodo[] list = notes != null ? notes.GetTodos() : new NoteTodo[0];
            string sticky = notes != null ? notes.StickyNote : "";

            using (SolidBrush bInk = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (SolidBrush bDim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
            using (SolidBrush bPri = new SolidBrush(M3Theme.WithAlpha(pal.Primary, a)))
            using (SolidBrush bTer = new SolidBrush(M3Theme.WithAlpha(pal.Tertiary, a)))
            using (StringFormat sfL = new StringFormat())
            using (StringFormat sfC = new StringFormat())
            {
                sfL.Alignment = StringAlignment.Near; sfL.LineAlignment = StringAlignment.Center;
                sfL.FormatFlags = StringFormatFlags.NoWrap; sfL.Trimming = StringTrimming.EllipsisCharacter;
                sfC.Alignment = StringAlignment.Center; sfC.LineAlignment = StringAlignment.Center;

                // Checklist card
                g.DrawString("Checklist", fHdr, bPri,
                    new RectangleF((float)(todoCard.X + 10 * s), (float)(todoCard.Y + 6 * s), (float)(todoCard.Width - 64 * s), (float)(18 * s)), sfL);
                g.DrawString("Clean", fSmall, bDim,
                    new RectangleF((float)(todoCard.Right - 52 * s), (float)(todoCard.Y + 6 * s), (float)(46 * s), (float)(18 * s)), sfC);

                if (list.Length == 0)
                {
                    g.DrawString("Add tasks in Studio", fRow, bDim, todoCard, sfC);
                }
                else
                {
                    int show = Math.Min(4, list.Length);
                    double rowH = 28 * s;
                    for (int i = 0; i < show; i++)
                    {
                        float ry = (float)(todoCard.Y + 30 * s + i * (rowH + 4 * s));
                        if (ry + rowH > todoCard.Bottom - 6 * s) break;
                        RectangleF rr = new RectangleF((float)(todoCard.X + 8 * s), ry, (float)(todoCard.Width - 16 * s), (float)rowH);
                        using (SolidBrush rb = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHighest, a)))
                            FillRound(g, rb, rr, (float)(9 * s));

                        double cbD = 14 * s;
                        RectangleF cb = new RectangleF((float)(rr.X + 7 * s), (float)(rr.Y + (rowH - cbD) / 2.0), (float)cbD, (float)cbD);
                        if (list[i].Done)
                        {
                            using (SolidBrush fill = new SolidBrush(M3Theme.WithAlpha(pal.Primary, a)))
                                FillRound(g, fill, cb, (float)(4 * s));
                            using (Pen ck = new Pen(M3Theme.WithAlpha(pal.OnPrimary, a), (float)(1.6 * s)))
                            {
                                ck.StartCap = LineCap.Round; ck.EndCap = LineCap.Round; ck.LineJoin = LineJoin.Round;
                                g.DrawLines(ck, new PointF[]
                                {
                                    new PointF(cb.X + cb.Width * 0.24f, cb.Y + cb.Height * 0.52f),
                                    new PointF(cb.X + cb.Width * 0.44f, cb.Y + cb.Height * 0.72f),
                                    new PointF(cb.X + cb.Width * 0.78f, cb.Y + cb.Height * 0.30f)
                                });
                            }
                        }
                        else
                        {
                            using (Pen rim = new Pen(M3Theme.WithAlpha(pal.OutlineVariant, a), (float)(1.3 * s)))
                            using (GraphicsPath rp = Round(cb, (float)(4 * s)))
                                g.DrawPath(rim, rp);
                        }

                        g.DrawString(list[i].Text, list[i].Done ? fStrike : fRow, list[i].Done ? bDim : bInk,
                            new RectangleF(cb.Right + (float)(7 * s), rr.Y, Math.Max(10f, rr.Right - cb.Right - (float)(12 * s)), rr.Height), sfL);
                    }
                }

                // Sticky Note card
                g.DrawString("Quick Note", fHdr, bTer,
                    new RectangleF((float)(stickyCard.X + 10 * s), (float)(stickyCard.Y + 6 * s), (float)(stickyCard.Width - 20 * s), (float)(18 * s)), sfL);
                using (StringFormat wrap = new StringFormat())
                {
                    wrap.Alignment = StringAlignment.Near;
                    wrap.LineAlignment = StringAlignment.Near;
                    wrap.Trimming = StringTrimming.EllipsisCharacter;
                    g.DrawString(string.IsNullOrEmpty(sticky) ? "Pin a quick note in Studio..." : sticky,
                        fRow, bInk, new RectangleF((float)(stickyCard.X + 10 * s), (float)(stickyCard.Y + 28 * s),
                            (float)(stickyCard.Width - 20 * s), Math.Max(20f, (float)(stickyCard.Height - 48 * s))), wrap);
                }
                g.DrawString("Edit in Studio", fSmall, bDim,
                    new RectangleF((float)(stickyCard.X + 10 * s), (float)(stickyCard.Bottom - 20 * s),
                        (float)(stickyCard.Width - 20 * s), (float)(15 * s)), sfL);
            }
        }

        private void DrawQuickDock(Graphics g, RectangleF c, float dy, double pad, double innerW, double s, int a)
        {
            double dockGap = 5 * s;
            double dockW = (innerW - dockGap * 5) / 6.0;
            double dh = DockH * s;
            bool dnd = IsDndActive;
            bool awake = IsKeepAwakeActive;

            string[] names = { "DND", "Awake", "Shot", "Mic", "Lock", "Studio" };
            Font fDock = Fonts.Get("Segoe UI Variable Text", (float)(8.2 * s * FontMul), FontStyle.Bold);

            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;

                for (int i = 0; i < 6; i++)
                {
                    RectangleF dr = new RectangleF((float)(c.X + pad + i * (dockW + dockGap)), dy, (float)dockW, (float)dh);
                    Color bgCol = pal.SurfaceHigh;
                    Color fgCol = pal.OnSurface;
                    if (i == 0 && dnd) { bgCol = pal.PrimaryContainer; fgCol = pal.OnPrimaryContainer; }
                    else if (i == 1 && awake) { bgCol = M3Theme.TimerContainer; fgCol = M3Theme.TimerOnContainer; }
                    else if (i == 3 && micMuted) { bgCol = M3Theme.AlarmContainer; fgCol = M3Theme.AlarmOnContainer; }
                    else if (i == 5) { bgCol = pal.SecondaryContainer; fgCol = pal.OnSecondaryContainer; }

                    using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(bgCol, a)))
                        FillRound(g, bg, dr, (float)(dh / 2.0));

                    double icoD = 12 * s;
                    RectangleF ico = new RectangleF((float)(dr.X + 6 * s), (float)(dr.Y + (dh - icoD) / 2.0), (float)icoD, (float)icoD);
                    Color icCol = M3Theme.WithAlpha(fgCol, a);
                    if (i == 0) DrawMoonGlyph(g, ico, s, icCol);
                    else if (i == 1) DrawCoffeeGlyph(g, ico, s, icCol);
                    else if (i == 2) DrawCameraGlyph(g, ico, s, icCol);
                    else if (i == 3) DrawMicMiniGlyph(g, ico, s, icCol, micMuted);
                    else if (i == 4) DrawPadlockMini(g, ico, s, icCol);
                    else DrawTuneGlyph(g, ico, s, icCol);

                    using (SolidBrush fg = new SolidBrush(icCol))
                        g.DrawString(names[i], fDock, fg,
                            new RectangleF(ico.Right + (float)(3 * s), dr.Y, Math.Max(6f, dr.Right - ico.Right - (float)(4 * s)), dr.Height), sf);
                }
            }
        }

        private void DrawCoffeeGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.1f, (float)(1.4 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                using (GraphicsPath cup = Round(new RectangleF(cx - 5.5f * u, cy - 2.0f * u, 8.6f * u, 7.6f * u), 2.2f * u))
                    g.DrawPath(p, cup);
                g.DrawArc(p, cx + 2.2f * u, cy - 0.6f * u, 4.2f * u, 4.6f * u, -90, 180);
                g.DrawLine(p, cx - 2.8f * u, cy - 6.2f * u, cx - 2.2f * u, cy - 3.8f * u);
                g.DrawLine(p, cx + 0.6f * u, cy - 6.6f * u, cx + 1.2f * u, cy - 3.8f * u);
            }
        }

        private void DrawMicMiniGlyph(Graphics g, RectangleF box, double s, Color c, bool isMuted)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.1f, (float)(1.4 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                using (GraphicsPath cap = Round(new RectangleF(cx - 2.4f * u, cy - 6.2f * u, 4.8f * u, 7.4f * u), 2.4f * u))
                    g.DrawPath(p, cap);
                g.DrawArc(p, cx - 4.8f * u, cy - 3.2f * u, 9.6f * u, 7.6f * u, 10, 160);
                g.DrawLine(p, cx, cy + 4.4f * u, cx, cy + 6.8f * u);
                if (isMuted) g.DrawLine(p, cx - 5.5f * u, cy + 5.5f * u, cx + 5.5f * u, cy - 5.5f * u);
            }
        }

        private void DrawWeatherGlyph(Graphics g, RectangleF box, double s, WeatherKind kind, bool isDay, int alpha)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            Color sunCol = M3Theme.WithAlpha(Color.FromArgb(255, 255, 206, 92), alpha);
            Color cloudCol = M3Theme.WithAlpha(Color.FromArgb(255, 214, 224, 240), alpha);
            Color rainCol = M3Theme.WithAlpha(M3Theme.DownloadPrimary, alpha);

            if (kind == WeatherKind.Clear)
            {
                if (isDay) DrawSun(g, box, s, alpha, 100, Color.FromArgb(255, 255, 206, 92));
                else DrawMoonGlyph(g, box, s, M3Theme.WithAlpha(pal.Primary, alpha));
                return;
            }
            if (kind == WeatherKind.PartlyCloudy)
            {
                using (SolidBrush sb = new SolidBrush(sunCol))
                    g.FillEllipse(sb, cx - 1 * u, cy - 6.5f * u, 6.5f * u, 6.5f * u);
            }
            // Cloud body
            using (SolidBrush cb = new SolidBrush(cloudCol))
            {
                g.FillEllipse(cb, cx - 6.2f * u, cy - 2.4f * u, 6.4f * u, 5.4f * u);
                g.FillEllipse(cb, cx - 2.6f * u, cy - 5.0f * u, 7.2f * u, 7.2f * u);
                g.FillEllipse(cb, cx + 1.0f * u, cy - 1.8f * u, 5.4f * u, 4.8f * u);
                g.FillRectangle(cb, cx - 3.6f * u, cy - 0.5f * u, 7.6f * u, 3.6f * u);
            }
            if (kind == WeatherKind.Rain || kind == WeatherKind.Storm)
            {
                using (Pen rp = new Pen(kind == WeatherKind.Storm ? sunCol : rainCol, Math.Max(1.1f, (float)(1.4 * s))))
                {
                    rp.StartCap = LineCap.Round; rp.EndCap = LineCap.Round;
                    g.DrawLine(rp, cx - 2.8f * u, cy + 4.2f * u, cx - 3.8f * u, cy + 6.8f * u);
                    g.DrawLine(rp, cx + 0.5f * u, cy + 4.2f * u, cx - 0.5f * u, cy + 6.8f * u);
                    g.DrawLine(rp, cx + 3.6f * u, cy + 4.2f * u, cx + 2.6f * u, cy + 6.8f * u);
                }
            }
            else if (kind == WeatherKind.Snow)
            {
                using (SolidBrush sb = new SolidBrush(rainCol))
                {
                    g.FillEllipse(sb, cx - 3.8f * u, cy + 4.4f * u, 2.2f * u, 2.2f * u);
                    g.FillEllipse(sb, cx - 0.5f * u, cy + 4.8f * u, 2.2f * u, 2.2f * u);
                    g.FillEllipse(sb, cx + 2.8f * u, cy + 4.4f * u, 2.2f * u, 2.2f * u);
                }
            }
        }

        private void DrawMoonGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float r = box.Width * 0.42f;
            using (Pen p = new Pen(c, Math.Max(1.3f, (float)(1.8 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, cx - r, cy - r, r * 2f, r * 2f, 35, 255);
                g.DrawArc(p, cx - r * 0.35f, cy - r * 0.95f, r * 1.55f, r * 1.55f, 115, 130);
            }
        }

        private void DrawCameraGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.1f, (float)(1.4 * s))))
            {
                using (GraphicsPath rp = Round(new RectangleF(cx - 6.2f * u, cy - 3.4f * u, 12.4f * u, 8.6f * u), 2.2f * u))
                    g.DrawPath(p, rp);
                g.DrawEllipse(p, cx - 2.6f * u, cy - 1.6f * u, 5.2f * u, 5.2f * u);
                g.DrawLine(p, cx - 2.6f * u, cy - 3.4f * u, cx - 1.6f * u, cy - 5.4f * u);
                g.DrawLine(p, cx - 1.6f * u, cy - 5.4f * u, cx + 1.6f * u, cy - 5.4f * u);
                g.DrawLine(p, cx + 1.6f * u, cy - 5.4f * u, cx + 2.6f * u, cy - 3.4f * u);
            }
        }

        private void DrawPadlockMini(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.1f, (float)(1.45 * s))))
            {
                g.DrawArc(p, cx - 3.2f * u, cy - 6.4f * u, 6.4f * u, 6.4f * u, 180, 180);
                using (GraphicsPath rp = Round(new RectangleF(cx - 4.8f * u, cy - 1.4f * u, 9.6f * u, 7.2f * u), 1.8f * u))
                    g.DrawPath(p, rp);
            }
        }

        private void DrawTuneGlyph(Graphics g, RectangleF box, double s, Color c)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (Pen p = new Pen(c, Math.Max(1.1f, (float)(1.45 * s))))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - 6 * u, cy - 3.5f * u, cx + 6 * u, cy - 3.5f * u);
                g.DrawLine(p, cx - 6 * u, cy + 3.5f * u, cx + 6 * u, cy + 3.5f * u);
            }
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillEllipse(b, cx + 0.5f * u, cy - 5.6f * u, 4.2f * u, 4.2f * u);
                g.FillEllipse(b, cx - 4.7f * u, cy + 1.4f * u, 4.2f * u, 4.2f * u);
            }
        }

        private void DrawHeroMedia(Graphics g, RectangleF hero, double s, int a)
        {
            double pad = 11 * s;
            double artD = hero.Height - pad * 2;
            RectangleF artRect = new RectangleF((float)(hero.X + pad), (float)(hero.Y + pad), (float)artD, (float)artD);
            DrawArtworkTile(g, artRect, s, (float)(12 * s));

            RectangleF rPrev, rPlay, rNext;
            HeroMediaButtonRects(hero, s, out rPrev, out rPlay, out rNext);

            // Tonal Prev & Next circular buttons, Filled Primary Play/Pause squircle button
            using (SolidBrush sb = new SolidBrush(M3Theme.WithAlpha(pal.SecondaryContainer, a)))
            {
                g.FillEllipse(sb, rPrev);
                g.FillEllipse(sb, rNext);
            }
            using (SolidBrush pb = new SolidBrush(M3Theme.WithAlpha(pal.Primary, a)))
                FillRound(g, pb, rPlay, (float)(11 * s));

            Color secFg = M3Theme.WithAlpha(pal.OnSecondaryContainer, a);
            Color priFg = M3Theme.WithAlpha(pal.OnPrimary, a);
            DrawGlyphSkip(g, rPrev, s, secFg, false);
            if (media.Playing) DrawGlyphPause(g, rPlay, s, priFg);
            else DrawGlyphPlay(g, rPlay, s, priFg);
            DrawGlyphSkip(g, rNext, s, secFg, true);

            // Title & artist text
            double tx = artRect.Right + 10 * s;
            double tw = rPrev.Left - 8 * s - tx;
            if (tw > 16 * s)
            {
                Font fTitle = Fonts.Get("Segoe UI Variable Text", 12.2f * (float)s, FontStyle.Bold);
                Font fArtist = Fonts.Get("Segoe UI Variable Text", 10.2f * (float)s, FontStyle.Regular);
                using (SolidBrush ink = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
                using (SolidBrush dim = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Near;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    sf.Trimming = StringTrimming.EllipsisCharacter;

                    string title = media.Title.Length > 0 ? media.Title : "Playing";
                    g.DrawString(title, fTitle, ink,
                        new RectangleF((float)tx, (float)(hero.Y + 14 * s), (float)tw, (float)(22 * s)), sf);
                    if (!string.IsNullOrEmpty(media.Artist))
                        g.DrawString(media.Artist, fArtist, dim,
                            new RectangleF((float)tx, (float)(hero.Y + 36 * s), (float)tw, (float)(20 * s)), sf);
                }
            }
        }

        /// <summary>Material You expressive pill slider row: icon chip + thick filled track + value.</summary>
        private void DrawM3SliderRow(Graphics g, RectangleF row, double s, double frac, int a,
            Color activeFill, Color onActive, string label, bool isVolume, bool isMuted)
        {
            double iconW = 28 * s;
            RectangleF iconChip = new RectangleF(row.X, row.Y, (float)iconW, row.Height);
            Color chipBg = (isVolume && isMuted) ? M3Theme.AlarmContainer : pal.SurfaceHighest;
            Color chipFg = (isVolume && isMuted) ? M3Theme.AlarmOnContainer : pal.OnSurface;
            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(chipBg, a)))
                g.FillEllipse(bg, iconChip);

            RectangleF glyph = new RectangleF((float)(iconChip.X + 5.5 * s), (float)(iconChip.Y + 5.5 * s),
                (float)(iconChip.Width - 11 * s), (float)(iconChip.Height - 11 * s));
            if (isVolume) DrawSpeaker(g, glyph, s, a, isMuted, chipFg);
            else DrawSun(g, glyph, s, a, brightness, chipFg);

            double trackX = row.X + 34 * s;
            double labelW = 42 * s;
            double trackW = row.Width - 34 * s - labelW - 4 * s;
            if (trackW > 12 * s)
            {
                float trackH = (float)(14 * s);
                float trackY = row.Y + (row.Height - trackH) / 2f;
                RectangleF track = new RectangleF((float)trackX, trackY, (float)trackW, trackH);

                // Inactive M3 track
                using (SolidBrush tb = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHighest, a)))
                    FillRound(g, tb, track, trackH / 2f);

                // Active M3 filled bar + crisp vertical pill handle
                double clamped = Anim.Clamp01(frac);
                float fw = (float)(track.Width * clamped);
                if (fw > 1f)
                {
                    using (SolidBrush fb = new SolidBrush(M3Theme.WithAlpha(activeFill, a)))
                        FillRound(g, fb, new RectangleF(track.X, track.Y, Math.Max(trackH, fw), trackH), trackH / 2f);
                }

                // Expressive M3 thumb pill
                float handleW = (float)(4.0 * s);
                float handleH = (float)(20.0 * s);
                float hx = track.X + Math.Max(handleW / 2f, Math.Min(track.Width - handleW / 2f, fw)) - handleW / 2f;
                float hy = row.Y + (row.Height - handleH) / 2f;
                using (SolidBrush halo = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceContainer, a)))
                    FillRound(g, halo, new RectangleF(hx - (float)(2 * s), hy - (float)(1 * s),
                        handleW + (float)(4 * s), handleH + (float)(2 * s)), (handleW + (float)(4 * s)) / 2f);
                using (SolidBrush hb = new SolidBrush(M3Theme.WithAlpha(activeFill, a)))
                    FillRound(g, hb, new RectangleF(hx, hy, handleW, handleH), handleW / 2f);
            }

            Font fVal = Fonts.Get("Segoe UI Variable Text", 10.6f * (float)s, FontStyle.Bold);
            using (SolidBrush fg = new SolidBrush(M3Theme.WithAlpha(pal.OnSurfaceVariant, a)))
            using (StringFormat right = new StringFormat())
            {
                right.LineAlignment = StringAlignment.Center;
                right.Alignment = StringAlignment.Far;
                g.DrawString(label, fVal, fg,
                    new RectangleF((float)(row.Right - labelW), row.Y, (float)labelW, row.Height), right);
            }
        }

        // ----------------------------------------------------- volume HUD (M3)
        private void DrawHud(Graphics g, RectangleF pill, double s, double opacity)
        {
            int a = (int)(255 * Anim.Clamp01(opacity));
            if (a <= 2) return;

            double pad = 8 * s;
            double cy = pill.Y + pill.Height / 2.0;
            double frac = volume < 0 ? 0 : (muted ? 0 : volume);

            // Tonal speaker badge on left
            double chipD = pill.Height - 10 * s;
            RectangleF chip = new RectangleF((float)(pill.X + pad), (float)(cy - chipD / 2.0), (float)chipD, (float)chipD);
            Color chipBg = muted ? M3Theme.AlarmContainer : pal.PrimaryContainer;
            Color chipFg = muted ? M3Theme.AlarmOnContainer : pal.OnPrimaryContainer;
            using (SolidBrush bg = new SolidBrush(M3Theme.WithAlpha(chipBg, a)))
                g.FillEllipse(bg, chip);
            DrawSpeaker(g, new RectangleF((float)(chip.X + 5 * s), (float)(chip.Y + 5 * s),
                (float)(chipD - 10 * s), (float)(chipD - 10 * s)), s, a, muted, chipFg);

            // Percentage on the right
            string txt = muted ? "mute" : (volume < 0 ? "--" : Math.Round(volume * 100) + "%");
            double textW = 38 * s;
            Font f = Fonts.Get("Segoe UI Variable Text", 10.8f * (float)s, FontStyle.Bold);
            using (SolidBrush ink = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, a)))
            using (StringFormat right = new StringFormat())
            {
                right.LineAlignment = StringAlignment.Center;
                right.Alignment = StringAlignment.Far;
                g.DrawString(txt, f, ink,
                    new RectangleF((float)(pill.Right - pad - textW - 2 * s), pill.Y, (float)textW, pill.Height), right);
            }

            // Thick M3 progress bar in middle
            double bx = chip.Right + 10 * s;
            double bw = pill.Right - pad - textW - 10 * s - bx;
            if (bw < 14 * s) return;

            float barH = (float)(10 * s);
            RectangleF track = new RectangleF((float)bx, (float)(cy - barH / 2.0), (float)bw, barH);
            using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(pal.SurfaceHighest, a)))
                FillRound(g, b, track, barH / 2f);
            if (frac > 0.005)
                using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(pal.Primary, a)))
                    FillRound(g, b, new RectangleF(track.X, track.Y,
                        (float)Math.Max(barH, track.Width * frac), barH), barH / 2f);
        }

        // ------------------------------------------------------------ primitives
        private void DrawWave(Graphics g, RectangleF box, double s, double level, int alpha, int bars)
        {
            VisualizerStyle style = cfg != null ? cfg.Visualizer : VisualizerStyle.Bars;
            double reactive = level;
            if (cfg != null && cfg.EnableAudioReactive && audioPeak > 0.005f)
            {
                double peakBoost = Math.Min(1.0, audioPeak * 1.55);
                reactive = Math.Max(level * 0.45, Math.Min(1.0, peakBoost * 0.78 + level * 0.35));
            }

            double mid = box.Y + box.Height / 2.0;
            double t = since.Elapsed.TotalSeconds;

            if (style == VisualizerStyle.Wave)
            {
                int pts = Math.Max(14, Math.Min(32, bars));
                PointF[] topPts = new PointF[pts];
                PointF[] botPts = new PointF[pts];
                for (int i = 0; i < pts; i++)
                {
                    double p = i / (double)(pts - 1);
                    double env = Math.Sin(Math.PI * p);
                    double w1 = Math.Sin(t * 2.8 + p * Math.PI * 3.4);
                    double w2 = Math.Sin(t * 1.4 - p * Math.PI * 5.2) * 0.45;
                    double amp = box.Height * 0.44 * env * (0.28 + reactive * 0.85) * (0.55 + 0.45 * (w1 + w2));
                    float x = (float)(box.X + p * box.Width);
                    topPts[i] = new PointF(x, (float)(mid - Math.Abs(amp) - 1.5 * s));
                    botPts[i] = new PointF(x, (float)(mid + Math.Abs(amp) + 1.5 * s));
                }
                using (GraphicsPath area = new GraphicsPath())
                {
                    area.AddCurve(topPts, 0.45f);
                    PointF[] botRev = new PointF[pts];
                    for (int i = 0; i < pts; i++) botRev[i] = botPts[pts - 1 - i];
                    area.AddCurve(botRev, 0.45f);
                    area.CloseFigure();
                    using (LinearGradientBrush fill = new LinearGradientBrush(box,
                        M3Theme.WithAlpha(pal.Primary, (int)(alpha * 0.32)),
                        M3Theme.WithAlpha(pal.Tertiary, (int)(alpha * 0.32)),
                        LinearGradientMode.Horizontal))
                        g.FillPath(fill, area);
                }
                using (LinearGradientBrush strokeBr = new LinearGradientBrush(box,
                    M3Theme.WithAlpha(pal.Primary, alpha),
                    M3Theme.WithAlpha(pal.Tertiary, alpha),
                    LinearGradientMode.Horizontal))
                using (Pen pen = new Pen(strokeBr, (float)(1.8 * s)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawCurve(pen, topPts, 0.45f);
                    g.DrawCurve(pen, botPts, 0.45f);
                }
                using (Pen centerPen = new Pen(M3Theme.WithAlpha(pal.OnSurface, (int)(alpha * 0.22)), (float)(1.0 * s)))
                    g.DrawLine(centerPen, box.X, (float)mid, box.Right, (float)mid);
                return;
            }

            if (style == VisualizerStyle.Dots)
            {
                int cols = Math.Max(12, Math.Min(26, bars - 8));
                double step = box.Width / cols;
                float rMax = (float)Math.Max(1.6 * s, Math.Min(3.4 * s, step * 0.34));
                for (int i = 0; i < cols; i++)
                {
                    double p = cols > 1 ? i / (double)(cols - 1) : 0;
                    double env = Math.Sin(Math.PI * p);
                    double wob = 0.5 + 0.5 * Math.Sin(t * 2.4 + i * 0.62) * Math.Cos(t * 1.1 + i * 0.28);
                    double amp = box.Height * 0.44 * env * (0.22 + wob * 0.78) * (0.20 + reactive * 0.92);
                    float cx = (float)(box.X + (i + 0.5) * step);
                    Color col = M3Theme.LerpColor(pal.Primary, pal.Tertiary, p);
                    int al = (int)(alpha * (0.45 + 0.55 * env));
                    // Center anchor dot
                    using (SolidBrush bc = new SolidBrush(M3Theme.WithAlpha(col, (int)(al * 0.38))))
                        g.FillEllipse(bc, cx - rMax * 0.55f, (float)mid - rMax * 0.55f, rMax * 1.1f, rMax * 1.1f);
                    // Upper & lower crest dots
                    using (SolidBrush bp = new SolidBrush(M3Theme.WithAlpha(col, al)))
                    {
                        g.FillEllipse(bp, cx - rMax, (float)(mid - amp) - rMax, rMax * 2f, rMax * 2f);
                        g.FillEllipse(bp, cx - rMax, (float)(mid + amp) - rMax, rMax * 2f, rMax * 2f);
                    }
                }
                return;
            }

            if (style == VisualizerStyle.Spectrum)
            {
                int cols = Math.Max(16, Math.Min(34, bars));
                double gapX = 2.4 * s;
                double bw = Math.Max(2.0, (box.Width - gapX * (cols - 1)) / cols);
                for (int i = 0; i < cols; i++)
                {
                    double p = cols > 1 ? i / (double)(cols - 1) : 0;
                    double freqShape = 0.45 + 0.55 * Math.Sin(Math.PI * (0.12 + p * 0.82));
                    double wob = 0.5 + 0.5 * Math.Sin(t * 3.1 + i * 0.75) * Math.Sin(t * 1.35 + i * 0.31);
                    double hgt = Math.Max(2.8 * s, box.Height * 0.84 * freqShape * (0.18 + wob * 0.82) * (0.22 + reactive * 0.95));
                    double x = box.X + i * (bw + gapX);
                    double y = box.Bottom - hgt;
                    Color col = M3Theme.LerpColor(pal.Primary, pal.Tertiary, p);
                    int al = (int)(alpha * (0.55 + 0.45 * freqShape));
                    using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(col, al)))
                        FillRound(g, b, new RectangleF((float)x, (float)y, (float)bw, (float)hgt), (float)(bw * 0.45));
                    // Floating peak cap
                    double capY = Math.Max(box.Y + 1.0 * s, y - 3.2 * s);
                    using (SolidBrush cap = new SolidBrush(M3Theme.WithAlpha(pal.OnSurface, (int)(alpha * 0.65))))
                        FillRound(g, cap, new RectangleF((float)x, (float)capY, (float)bw, (float)(1.8 * s)), (float)(0.9 * s));
                }
                return;
            }

            // Default: VisualizerStyle.Bars (symmetric rounded bars)
            {
                double gapX = 2.6 * s;
                double bw = Math.Max(1.8, (box.Width - gapX * (bars - 1)) / bars);
                for (int i = 0; i < bars; i++)
                {
                    double p = bars > 1 ? i / (double)(bars - 1) : 0;
                    double env = Math.Sin(Math.PI * p);
                    double wob = 0.5 + 0.5 * Math.Sin(t * 1.9 + i * 0.52) * Math.Sin(t * 0.92 + i * 0.24);
                    double amp = box.Height * 0.48 * env * (0.25 + wob * 0.75) * (0.16 + reactive * 0.96);
                    double hgt = Math.Max(1.6 * s, Math.Abs(amp));
                    double x = box.X + i * (bw + gapX);
                    Color barCol = M3Theme.LerpColor(pal.Primary, pal.Tertiary, p);
                    int al = (int)(alpha * (0.45 + 0.55 * env));
                    using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(barCol, al)))
                        FillRound(g, b, new RectangleF((float)x, (float)(mid - hgt), (float)bw, (float)(hgt * 2)), (float)(bw / 2));
                }
            }
        }

        private void DrawNote(Graphics g, RectangleF tile, double s, Color color)
        {
            float cx = tile.X + tile.Width / 2f, cy = tile.Y + tile.Height / 2f;
            float u = tile.Width / 16f;
            using (SolidBrush b = new SolidBrush(color))
            {
                g.FillEllipse(b, cx - 5.4f * u, cy + 2.2f * u, 4.4f * u, 3.4f * u);
                g.FillEllipse(b, cx + 1.6f * u, cy + 1.0f * u, 4.4f * u, 3.4f * u);
                using (Pen pen = new Pen(color, 1.7f * (float)s))
                {
                    g.DrawLine(pen, cx - 1.2f * u, cy + 3.6f * u, cx - 1.2f * u, cy - 5.4f * u);
                    g.DrawLine(pen, cx + 5.8f * u, cy + 2.4f * u, cx + 5.8f * u, cy - 6.2f * u);
                    g.DrawLine(pen, cx - 1.2f * u, cy - 5.4f * u, cx + 5.8f * u, cy - 6.2f * u);
                }
            }
        }

        private void DrawBattery(Graphics g, RectangleF box, double s, int alpha, Color color, bool plugged)
        {
            float rad = (float)(box.Height * 0.32);
            using (Pen pen = new Pen(M3Theme.WithAlpha(color, (int)(alpha * 0.85)), (float)(1.2 * s)))
            using (GraphicsPath p = Round(new RectangleF(box.X, box.Y, box.Width, box.Height), rad))
                g.DrawPath(pen, p);
            using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(color, (int)(alpha * 0.75))))
                g.FillRectangle(b, box.Right + (float)(1.0 * s), box.Y + box.Height * 0.32f, (float)(1.7 * s), box.Height * 0.36f);

            if (battery >= 0)
            {
                float f = battery / 100f;
                float iw = (float)Math.Max(1.0, (box.Width - box.Height * 0.5f) * f);
                RectangleF inner = new RectangleF(box.X + box.Height * 0.25f, box.Y + box.Height * 0.25f, iw, box.Height * 0.5f);
                Color fillCol = battery <= 20 && !plugged ? M3Theme.AlarmPrimary : color;
                using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(fillCol, alpha)))
                    FillRound(g, b, inner, (float)(box.Height * 0.2));
            }
        }

        private void DrawSpeaker(Graphics g, RectangleF box, double s, int alpha, bool mute, Color color)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(color, alpha)))
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(new PointF[]
                {
                    new PointF(cx - 6.2f*u, cy - 2.2f*u), new PointF(cx - 3.4f*u, cy - 2.2f*u),
                    new PointF(cx - 0.7f*u, cy - 5.0f*u), new PointF(cx - 0.7f*u, cy + 5.0f*u),
                    new PointF(cx - 3.4f*u, cy + 2.2f*u), new PointF(cx - 6.2f*u, cy + 2.2f*u)
                });
                g.FillPath(b, p);
            }
            using (Pen pen = new Pen(M3Theme.WithAlpha(color, alpha), 1.45f * (float)s))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                if (mute)
                {
                    g.DrawLine(pen, cx + 1.6f*u, cy - 3.0f*u, cx + 6.0f*u, cy + 3.0f*u);
                    g.DrawLine(pen, cx + 6.0f*u, cy - 3.0f*u, cx + 1.6f*u, cy + 3.0f*u);
                }
                else
                {
                    g.DrawArc(pen, cx - 0.3f*u, cy - 3.4f*u, 5.0f*u, 6.8f*u, -58, 116);
                    g.DrawArc(pen, cx - 0.3f*u, cy - 6.2f*u, 9.0f*u, 12.4f*u, -54, 108);
                }
            }
        }

        private void DrawSun(Graphics g, RectangleF box, double s, int alpha, int value, Color color)
        {
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
            float u = box.Width / 16f;
            int dim = (value >= 0 && value < 40) ? (int)(alpha * 0.65) : alpha;
            using (SolidBrush b = new SolidBrush(M3Theme.WithAlpha(color, dim)))
                g.FillEllipse(b, cx - 3.0f*u, cy - 3.0f*u, 6.0f*u, 6.0f*u);
            using (Pen pen = new Pen(M3Theme.WithAlpha(color, dim), 1.35f * (float)s))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4;
                    g.DrawLine(pen,
                        cx + (float)(Math.Cos(ang) * 4.6 * u), cy + (float)(Math.Sin(ang) * 4.6 * u),
                        cx + (float)(Math.Cos(ang) * 6.5 * u), cy + (float)(Math.Sin(ang) * 6.5 * u));
                }
            }
        }

        // ------------------------------------------------------------ path utils
        internal static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            rad = Math.Max(0, Math.Min(rad, Math.Min(r.Width, r.Height) / 2f));
            if (rad < 0.5f) { p.AddRectangle(r); return p; }
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static void FillRound(Graphics g, Brush b, RectangleF r, float rad)
        {
            using (GraphicsPath p = Round(r, rad)) g.FillPath(b, p);
        }
    }

    // ================================================================== window
    internal sealed class IslandWindow : Form
    {
        private const int IdExit = 1, IdCenter = 2, IdReset = 3, IdAutoStart = 4, IdAbout = 5;
        private const int IdWidthBase = 100, IdEditSettings = 6, IdOpenStudio = 7, IdToggleDnd = 8;
        private const int IdOpenBase = 500, IdOffsetBase = 600;
        private const int IdOffsetCustom = 700, IdOpenCustom = 701, IdWidthCustom = 702;

        private const int HotkeyIdToggle = 9001;
        private const int HotkeyIdDnd = 9002;
        private const int HotkeyIdPomodoro = 9003;
        private const int HotkeyIdStudio = 9004;

        /// <summary>Resting-width presets offered in the tray menu: {width, label}.</summary>
        private static readonly int[][] WidthPresets = new int[][]
        {
            new int[] { 16, 0 },     // dot
            new int[] { 40, 1 },
            new int[] { 62, 2 },     // default
            new int[] { 90, 3 },
            new int[] { 127, 4 },    // original
            new int[] { 170, 5 }
        };

        private static string WidthPresetLabel(int w, int kind)
        {
            switch (kind)
            {
                case 0: return "Dot (" + w + " px)";
                case 1: return "Tiny (" + w + " px)";
                case 2: return "Small (" + w + " px)";
                case 3: return "Medium (" + w + " px)";
                case 4: return "Wide (" + w + " px)";
                default: return "Extra wide (" + w + " px)";
            }
        }

        private Settings settings = new Settings();
        private StudioForm studioForm;

        internal Settings CurrentSettings { get { return settings; } }
        internal Island IslandRef { get { return island; } }
        internal ActivityManager Activities { get { return activities; } }
        internal SystemMonitorService SysMonitor { get { return sysMonitor; } }
        internal WeatherService Weather { get { return weatherService; } }
        internal ShelfManager Shelf { get { return shelfManager; } }
        internal PomodoroController Pomodoro { get { return pomodoro; } }
        internal NotesManager Notes { get { return notesManager; } }
        internal KeepAwakeService KeepAwake { get { return keepAwake; } }

        internal Rectangle TargetScreenBounds
        {
            get
            {
                try
                {
                    Screen[] all = Screen.AllScreens;
                    if (settings != null && settings.MonitorIndex >= 0 && settings.MonitorIndex < all.Length)
                        return all[settings.MonitorIndex].Bounds;
                    return Screen.PrimaryScreen.Bounds;
                }
                catch { return new Rectangle(0, 0, 1920, 1080); }
            }
        }

        internal Rectangle TargetScreenWorkingArea
        {
            get
            {
                try
                {
                    Screen[] all = Screen.AllScreens;
                    if (settings != null && settings.MonitorIndex >= 0 && settings.MonitorIndex < all.Length)
                        return all[settings.MonitorIndex].WorkingArea;
                    return Screen.PrimaryScreen.WorkingArea;
                }
                catch { return new Rectangle(0, 0, 1920, 1040); }
            }
        }

        internal void OpenStudio()
        {
            try
            {
                if (studioForm == null || studioForm.IsDisposed)
                {
                    studioForm = new StudioForm(this);
                }
                if (!studioForm.Visible) studioForm.Show();
                if (studioForm.WindowState == FormWindowState.Minimized)
                    studioForm.WindowState = FormWindowState.Normal;
                studioForm.Activate();
                studioForm.BringToFront();
            }
            catch (Exception ex)
            {
                Native.MessageBox(hwnd, "Could not open Dynamic Island Studio:\n\n" + ex.Message,
                    "Dynamic Island Studio", Native.MB_ICONINFORMATION);
            }
        }

        internal void ApplySettingsLive(Settings updated)
        {
            if (updated == null) return;
            settings.CopyFrom(updated);
            settings.Save();
            if (keepAwake != null) keepAwake.SetEnabled(settings.KeepAwakeEnabled);
            island.ApplySettings(settings);
            ResolveGeometry(true);
            Place();
            RegisterAllHotkeys();
            dirty = true;
        }

        internal void ToggleDnd()
        {
            settings.DndEnabled = !settings.DndEnabled;
            settings.Save();
            island.ApplySettings(settings);
            SoundEffects.Play(SoundKind.Toggle, settings.SoundsEnabled, false);
            island.ShowToast(settings.DndEnabled ? "Do Not Disturb: ON" : "Do Not Disturb: OFF", 2.0);
            if (studioForm != null && !studioForm.IsDisposed) studioForm.SyncFromLive();
            dirty = true;
        }

        internal void ToggleKeepAwake()
        {
            settings.KeepAwakeEnabled = !settings.KeepAwakeEnabled;
            settings.Save();
            if (keepAwake != null) keepAwake.SetEnabled(settings.KeepAwakeEnabled);
            island.ApplySettings(settings);
            SoundEffects.Play(SoundKind.Toggle, settings.SoundsEnabled, island.IsDndActive);
            island.ShowToast(settings.KeepAwakeEnabled ? "Keep Awake (Caffeine): ON" : "Keep Awake: OFF", 2.2);
            if (studioForm != null && !studioForm.IsDisposed) studioForm.SyncFromLive();
            dirty = true;
        }

        internal void ToggleMicMute()
        {
            bool cur = Audio.GetMicMute();
            bool next = !cur;
            if (Audio.SetMicMute(next))
            {
                SoundEffects.Play(SoundKind.Toggle, settings.SoundsEnabled, island.IsDndActive);
                island.ShowToast(next ? "Microphone Muted" : "Microphone Unmuted", 2.0);
            }
            else
            {
                island.ShowToast("No default microphone found", 2.0);
            }
            dirty = true;
        }

        internal void TakeScreenshotAction()
        {
            island.SetPinnedExpanded(false, null);
            Render();
            Rectangle bounds = TargetScreenBounds;
            string saved = QuickActions.CaptureScreen(bounds);
            if (!string.IsNullOrEmpty(saved))
            {
                if (shelfManager != null && settings.EnableShelf) shelfManager.AddFile(saved);
                if (activities != null)
                    activities.Notify("Screenshot saved", System.IO.Path.GetFileName(saved), 5);
                SoundEffects.Play(SoundKind.Notify, settings.SoundsEnabled, island.IsDndActive);
            }
            dirty = true;
        }

        internal void CenterIsland()
        {
            settings.OffsetX = 0;
            settings.Save();
            island.ApplySettings(settings);
            Place();
            dirty = true;
        }

        internal void OpenSettingsFile()
        {
            try
            {
                settings.Save();
                Process.Start(new ProcessStartInfo(Settings.FilePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Native.MessageBox(hwnd, "Could not open " + Settings.FilePath + "\n\n" + ex.Message,
                    "Settings", Native.MB_ICONINFORMATION);
            }
        }

        internal string BuildDiagnosticsText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Dynamic Island Studio — Live Diagnostics");
            sb.AppendLine("----------------------------------------");
            sb.AppendLine("Settings file : " + Settings.FilePath);
            sb.AppendLine("Theme / Rim   : " + settings.Theme + " (" + settings.CustomAccentHex + ") | Rim=" + settings.Border + " | Viz=" + settings.Visualizer);
            sb.AppendLine("Placement     : Edge=" + settings.Edge + " | Trigger=" + settings.OpenTrigger + " | IdleStyle=" + settings.IdleStyle);
            sb.AppendLine("Monitor       : " + (settings.MonitorIndex < 0 ? "Primary" : ("#" + (settings.MonitorIndex + 1))) + "  " + TargetScreenBounds);
            sb.AppendLine("DPI / Font    : " + scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "x | FontScale=" + settings.FontScale + "%");
            float v = Audio.GetVolume();
            sb.AppendLine("Audio / Mic   : " + (v < 0 ? "unavailable" : (Math.Round(v * 100) + "% (mute=" + Audio.GetMute() + ")")) + " | MicMuted=" + Audio.GetMicMute());
            sb.AppendLine("Brightness    : " + (Brightness.Available ? (Brightness.Get() + " (" + Brightness.Min + "-" + Brightness.Max + ")") : "unavailable (no DDC/CI)"));
            sb.AppendLine("DND / Awake   : DND=" + island.IsDndActive + " | KeepAwake=" + (keepAwake != null && keepAwake.Active));
            if (sysMonitor != null)
            {
                SystemSnapshot ss = sysMonitor.GetSnapshot();
                if (ss.Valid)
                    sb.AppendLine(string.Format("System        : CPU {0:0}% | RAM {1:0.0}/{2:0} GB ({3:0}%) | Net Dn {4}",
                        ss.CpuPercent, ss.RamUsedGb, ss.RamTotalGb, ss.RamPercent, SystemMonitorService.FormatRate(ss.NetDownKBps)));
            }
            if (weatherService != null)
            {
                WeatherInfo wi = weatherService.GetInfo();
                sb.AppendLine("Weather       : " + (wi.Valid ? (wi.City + " " + wi.FormatTemp(settings.WeatherFahrenheit) + " (" + wi.Condition + ")") : (wi.Error ?? "pending")));
            }
            if (shelfManager != null)
                sb.AppendLine("Shelf / Clips : " + shelfManager.FileCount + " file(s), " + shelfManager.ClipCount + " clip(s)");
            if (notesManager != null)
                sb.AppendLine("Notes / Todos : " + notesManager.PendingCount + " pending / " + notesManager.Count + " total");
            return sb.ToString();
        }

        private bool PromptNumber(string title, string prompt, int current, out int value)
        {
            value = 0;
            try
            {
                using (Form f = new Form())
                {
                    f.Text = title;
                    f.FormBorderStyle = FormBorderStyle.FixedDialog;
                    f.MaximizeBox = false;
                    f.MinimizeBox = false;
                    f.ShowInTaskbar = false;
                    f.StartPosition = FormStartPosition.CenterScreen;
                    f.ClientSize = new Size(312, 128);

                    Label lbl = new Label();
                    lbl.Text = prompt;
                    lbl.Location = new Point(12, 10);
                    lbl.AutoSize = true;

                    TextBox tb = new TextBox();
                    tb.Text = current.ToString();
                    tb.Location = new Point(12, 38);
                    tb.Width = 288;

                    Button ok = new Button();
                    ok.Text = "OK";
                    ok.DialogResult = DialogResult.OK;
                    ok.Location = new Point(130, 80);
                    ok.Width = 80;

                    Button cancel = new Button();
                    cancel.Text = "Cancel";
                    cancel.DialogResult = DialogResult.Cancel;
                    cancel.Location = new Point(218, 80);
                    cancel.Width = 82;

                    f.Controls.Add(lbl);
                    f.Controls.Add(tb);
                    f.Controls.Add(ok);
                    f.Controls.Add(cancel);
                    f.AcceptButton = ok;
                    f.CancelButton = cancel;

                    if (f.ShowDialog() != DialogResult.OK) return false;
                    if (!int.TryParse(tb.Text.Trim(),
                        System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out value)) return false;
                    return true;
                }
            }
            catch { return false; }
        }

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "DynamicIsland";

        private readonly Island island;
        private readonly System.Windows.Forms.Timer timer;
        private IntPtr hwnd;
        private double scale = 1.0;
        private int canvasW = Island.CanvasW, canvasH = Island.CanvasH;
        private Point lastCursor = new Point(int.MinValue, int.MinValue);
        private bool lastInside, lastDown;
        private int trayAdded;
        private IntPtr trayIcon;
        private volatile bool dirty = true;
        private DateTime lastFrame = DateTime.Now;
        private DateTime lastIdlePaint = DateTime.MinValue;
        private Rectangle boxVolume, boxBrightness, boxGlyph, boxToggle;
        private Rectangle boxPrev, boxPlayPause, boxNext;
        private IntPtr curArrow;
        private MediaMonitor mediaMonitor;
        private ActivityManager activities;
        private ActivityPipe pipe;
        private DeviceWatcher devices;
        private LanguageWatcher languages;
        private AppLaunchWatcher appLaunches;
        private RadioWatcher radios;
        private DownloadWatcher downloads;
        private ChargeWatcher charges;
        private SystemMonitorService sysMonitor;
        private WeatherService weatherService;
        private ShelfManager shelfManager;
        private PomodoroController pomodoro;
        private NotesManager notesManager;
        private KeepAwakeService keepAwake;
        private bool clipboardHooked;
        private string lastLanguage = "";

        // ------------------------------------------------------- activity intake

        private void OnPipeCommand(string raw)
        {
            try
            {
                if (!IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { RunActivityCommand(raw); });
            }
            catch { }
        }

        internal void RunActivityCommand(string raw)
        {
            if (activities == null || string.IsNullOrEmpty(raw)) return;
            string line = raw.Trim();
            if (line.Length == 0) return;

            string[] parts = SplitArgs(line);
            if (parts.Length == 0) return;
            string verb = parts[0].ToLowerInvariant();

            switch (verb)
            {
                case "settings":
                case "--settings":
                case "studio":
                    OpenStudio();
                    break;

                case "dnd":
                    {
                        string w = parts.Length > 1 ? parts[1].ToLowerInvariant() : "toggle";
                        if (w == "on") settings.DndEnabled = true;
                        else if (w == "off") settings.DndEnabled = false;
                        else settings.DndEnabled = !settings.DndEnabled;
                        settings.Save();
                        island.ApplySettings(settings);
                        island.ShowToast(settings.DndEnabled ? "Do Not Disturb: ON" : "Do Not Disturb: OFF", 2.0);
                        break;
                    }

                case "awake":
                case "caffeine":
                    {
                        string w = parts.Length > 1 ? parts[1].ToLowerInvariant() : "toggle";
                        if (w == "on") settings.KeepAwakeEnabled = true;
                        else if (w == "off") settings.KeepAwakeEnabled = false;
                        else settings.KeepAwakeEnabled = !settings.KeepAwakeEnabled;
                        settings.Save();
                        if (keepAwake != null) keepAwake.SetEnabled(settings.KeepAwakeEnabled);
                        island.ApplySettings(settings);
                        island.ShowToast(settings.KeepAwakeEnabled ? "Keep Awake: ON" : "Keep Awake: OFF", 2.0);
                        if (studioForm != null && !studioForm.IsDisposed) studioForm.SyncFromLive();
                        break;
                    }

                case "micmute":
                case "mic":
                    {
                        string w = parts.Length > 1 ? parts[1].ToLowerInvariant() : "toggle";
                        if (w == "on" || w == "mute") Audio.SetMicMute(true);
                        else if (w == "off" || w == "unmute") Audio.SetMicMute(false);
                        else Audio.SetMicMute(!Audio.GetMicMute());
                        island.ShowToast(Audio.GetMicMute() ? "Microphone Muted" : "Microphone Unmuted", 2.0);
                        break;
                    }

                case "profile":
                    if (parts.Length > 1)
                    {
                        settings.ApplyProfile(parts[1].ToLowerInvariant());
                        ApplySettingsLive(settings);
                        island.ShowToast("Profile: " + parts[1], 2.2);
                        if (studioForm != null && !studioForm.IsDisposed) studioForm.SyncFromLive();
                    }
                    break;

                case "note":
                case "todo":
                    if (notesManager != null && parts.Length > 1)
                    {
                        string w = parts[1].ToLowerInvariant();
                        if (w == "add" && parts.Length > 2)
                        {
                            string text = line.Substring(line.IndexOf(parts[1], StringComparison.OrdinalIgnoreCase) + parts[1].Length).Trim();
                            if (text.StartsWith("\"") && text.EndsWith("\"") && text.Length >= 2)
                                text = text.Substring(1, text.Length - 2);
                            notesManager.AddTodo(text);
                            island.SetPinnedExpanded(true, IslandTab.Notes);
                        }
                        else if (w == "toggle" && parts.Length > 2)
                        {
                            int idx;
                            if (int.TryParse(parts[2], out idx)) notesManager.ToggleTodo(idx);
                            island.SetPinnedExpanded(true, IslandTab.Notes);
                        }
                        else if (w == "clear")
                        {
                            notesManager.ClearDone();
                            island.SetPinnedExpanded(true, IslandTab.Notes);
                        }
                        else if (w == "sticky" && parts.Length > 2)
                        {
                            string body = line.Substring(line.IndexOf(parts[1], StringComparison.OrdinalIgnoreCase) + parts[1].Length).Trim();
                            if (body.StartsWith("\"") && body.EndsWith("\"") && body.Length >= 2)
                                body = body.Substring(1, body.Length - 2);
                            notesManager.StickyNote = body;
                            island.SetPinnedExpanded(true, IslandTab.Notes);
                        }
                        if (studioForm != null && !studioForm.IsDisposed) studioForm.SyncFromLive();
                    }
                    break;

                case "pomodoro":
                case "pomo":
                    if (pomodoro != null)
                    {
                        string w = parts.Length > 1 ? parts[1].ToLowerInvariant() : "start";
                        if (w == "reset") pomodoro.Reset();
                        else if (w == "skip") pomodoro.SkipPhase();
                        else pomodoro.StartOrToggle();
                        island.SetPinnedExpanded(true, IslandTab.Tools);
                    }
                    break;

                case "tab":
                    if (parts.Length > 1)
                    {
                        string t = parts[1].ToLowerInvariant();
                        IslandTab target = IslandTab.Home;
                        if (t == "monitor" || t == "sys") target = IslandTab.Monitor;
                        else if (t == "tools" || t == "pomo") target = IslandTab.Tools;
                        else if (t == "shelf" || t == "files") target = IslandTab.Shelf;
                        else if (t == "notes" || t == "todo") target = IslandTab.Notes;
                        island.SetPinnedExpanded(true, target);
                    }
                    break;

                case "screenshot":
                case "shot":
                    TakeScreenshotAction();
                    break;

                case "stopwatch":
                case "sw":
                    {
                        string what = parts.Length > 1 ? parts[1].ToLowerInvariant() : "start";
                        if (what == "stop") activities.StopStopwatch();
                        else if (what == "reset") activities.ResetStopwatch();
                        else if (what == "pause" || what == "resume" || what == "toggle") activities.ToggleStopwatch();
                        else activities.StartStopwatch();
                        break;
                    }

                case "timer":
                    {
                        if (parts.Length < 2) { activities.StartTimer(TimeSpan.FromMinutes(5), "Timer"); break; }
                        string what = parts[1].ToLowerInvariant();
                        if (what == "pause" || what == "resume" || what == "toggle") activities.ToggleTimer();
                        else if (what == "reset") activities.ResetTimer();
                        else if (what == "dismiss") activities.DismissTimer();
                        else if (what.StartsWith("+"))
                        {
                            TimeSpan extra;
                            if (ActivityGrammar.TryDuration(what.Substring(1), out extra)) activities.ExtendTimer(extra);
                        }
                        else
                        {
                            TimeSpan d;
                            if (ActivityGrammar.TryDuration(what, out d))
                                activities.StartTimer(d, parts.Length > 2 ? parts[2] : "Timer");
                        }
                        break;
                    }

                case "alarm":
                    {
                        if (parts.Length < 2) break;
                        string what = parts[1].ToLowerInvariant();
                        if (what == "snooze") activities.SnoozeAlarm(TimeSpan.FromMinutes(10));
                        else if (what == "dismiss") activities.DismissAlarm();
                        else if (what == "now")
                        {
                            TimeSpan nowTod = DateTime.Now.TimeOfDay;
                            activities.RingAlarm(nowTod, parts.Length > 2 ? parts[2] : "Alarm");
                        }
                        else
                        {
                            TimeSpan at;
                            if (ActivityGrammar.TryTimeOfDay(what, out at))
                                activities.ScheduleAlarm(at, parts.Length > 2 ? parts[2] : ("Alarm " + what));
                        }
                        break;
                    }

                case "notify":
                case "notification":
                    {
                        string title = parts.Length > 1 ? parts[1] : "Notification";
                        string body = parts.Length > 2 ? parts[2] : "";
                        activities.Notify(title, body, 9);
                        SoundEffects.Play(SoundKind.Notify, settings.SoundsEnabled, island.IsDndActive);
                        break;
                    }

                case "lang":
                    if (parts.Length > 1) activities.ShowLanguage(parts[1].ToLowerInvariant(), 3);
                    break;

                case "radio":
                    if (parts.Length > 1)
                        activities.ShowRadio(parts[1].ToLowerInvariant(),
                            parts.Length > 2 ? parts[2].ToLowerInvariant() != "off" : true, 3);
                    break;

                case "download":
                    if (parts.Length > 1)
                    {
                        double frac = -1;
                        if (parts.Length > 2)
                        {
                            double parsed;
                            if (double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out parsed)
                                && !double.IsNaN(parsed) && !double.IsInfinity(parsed))
                                frac = parsed;
                        }
                        activities.DownloadProgress(parts[1], frac, 0, -1);
                    }
                    break;

                case "downloaded":
                    if (parts.Length > 1) activities.DownloadDone(parts[1], 6);
                    break;

                case "charging":
                    if (parts.Length > 1)
                    {
                        int pc;
                        bool ok = int.TryParse(parts[1].TrimEnd('%'),
                            System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out pc);
                        if (!ok || pc < 0) activities.ClearCharging(); else activities.ShowCharging(Math.Min(100, pc));
                    }
                    break;

                case "app":
                    if (parts.Length > 1) activities.ShowAppLaunch(parts[1], null, 3);
                    break;

                case "clear":
                    activities.DismissAll();
                    break;
            }

            dirty = true;
        }

        internal static string[] SplitArgs(string line)
        {
            List<string> outp = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') { inQuotes = !inQuotes; continue; }
                if (c == ' ' && !inQuotes)
                {
                    if (cur.Length > 0) { outp.Add(cur.ToString()); cur.Length = 0; }
                    continue;
                }
                cur.Append(c);
            }
            if (cur.Length > 0) outp.Add(cur.ToString());
            return outp.ToArray();
        }

        private void OnLanguageChanged(string label)
        {
            try
            {
                if (!settings.EnableLanguage || label == lastLanguage) return;
                lastLanguage = label;
                activities.ShowLanguage(label, 2);
                dirty = true;
            }
            catch { }
        }

        private void OnAppLaunched(string name, System.Drawing.Bitmap icon)
        {
            try
            {
                if (!settings.EnableAppLaunch)
                {
                    if (icon != null) { try { icon.Dispose(); } catch { } }
                    return;
                }
                if (!IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    activities.ShowAppLaunch(name, icon, 3);
                    dirty = true;
                });
            }
            catch { }
        }

        private void OnRadioChanged(string what, bool on)
        {
            try
            {
                if (!settings.EnableRadio || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    activities.ShowRadio(what, on, 3);
                    dirty = true;
                });
            }
            catch { }
        }

        private void OnCharging(int percent)
        {
            try
            {
                if (!IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!settings.EnableCharge || percent < 0)
                        activities.ClearCharging();
                    else
                        activities.ShowCharging(percent);
                    dirty = true;
                });
            }
            catch { }
        }

        private void OnDownloadProgress(string name, double fraction, bool done, long got, long total)
        {
            try
            {
                if (!settings.EnableDownloads || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (done)
                    {
                        activities.DownloadDone(name, 6);
                        SoundEffects.Play(SoundKind.Notify, settings.SoundsEnabled, island.IsDndActive);
                    }
                    else activities.DownloadProgress(name, fraction, got, total);
                    dirty = true;
                });
            }
            catch { }
        }

        private void OnDownloadCancelled(string name)
        {
            try
            {
                if (!IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    activities.Dismiss(ActivityKind.Download);
                    dirty = true;
                });
            }
            catch { }
        }

        private void OnDeviceEvent(DeviceEvent e)
        {
            try
            {
                if (!settings.EnableDevices || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    string detail = e.Detail;
                    if (e.Battery >= 0)
                        detail = (detail.Length > 0 ? detail + "  " : "") + e.Battery + "%" + (e.Charging ? " charging" : "");
                    activities.NotifyDevice(e.Name, e.Kind, detail, e.Battery, e.Charging, 9);
                    SoundEffects.Play(SoundKind.Notify, settings.SoundsEnabled, island.IsDndActive);
                    dirty = true;
                });
            }
            catch { }
        }

        private void OnPomodoroPhaseCompleted(PomodoroPhase finished)
        {
            try
            {
                if (!IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    string title = finished == PomodoroPhase.Work ? "Focus session done!" : "Break finished!";
                    string body = finished == PomodoroPhase.Work ? "Time for a short break" : "Ready for next focus block";
                    if (activities != null) activities.Notify(title, body, 10);
                    SoundEffects.Play(SoundKind.TimerDone, settings.SoundsEnabled, false);
                    dirty = true;
                });
            }
            catch { }
        }

        private static bool ProbeMediaSupport()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Arguments = "--probe-media";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string line = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(4000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    return line != null && line.IndexOf("smtc=ok", StringComparison.Ordinal) >= 0;
                }
            }
            catch { return false; }
        }

        // persistent 32bpp DIB back buffer
        private IntPtr dib, dibOld, dibDc;
        private Graphics dibG;

        public IslandWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "D|Island";
            island = new Island(this);
            timer = new System.Windows.Forms.Timer();
            timer.Interval = 8;                 // ~120 fps target for smooth morphs
            timer.Tick += OnTick;
        }

        public string PendingCommand;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style = Native.WS_POPUP;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW
                            | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE | Native.WS_EX_ACCEPTFILES;
                return cp;
            }
        }

        private void RegisterAllHotkeys()
        {
            if (hwnd == IntPtr.Zero) return;
            UnregisterAllHotkeys();
            if (!settings.HotkeysEnabled) return;
            TryRegisterOneHotkey(HotkeyIdToggle, settings.HotkeyToggleIsland);
            TryRegisterOneHotkey(HotkeyIdDnd, settings.HotkeyToggleDnd);
            TryRegisterOneHotkey(HotkeyIdPomodoro, settings.HotkeyPomodoro);
            TryRegisterOneHotkey(HotkeyIdStudio, settings.HotkeyOpenStudio);
        }

        private void TryRegisterOneHotkey(int id, string spec)
        {
            try
            {
                uint mod, vk;
                if (QuickActions.ParseHotkey(spec, out mod, out vk))
                    Native.RegisterHotKey(hwnd, id, mod, vk);
            }
            catch { }
        }

        private void UnregisterAllHotkeys()
        {
            if (hwnd == IntPtr.Zero) return;
            try { Native.UnregisterHotKey(hwnd, HotkeyIdToggle); } catch { }
            try { Native.UnregisterHotKey(hwnd, HotkeyIdDnd); } catch { }
            try { Native.UnregisterHotKey(hwnd, HotkeyIdPomodoro); } catch { }
            try { Native.UnregisterHotKey(hwnd, HotkeyIdStudio); } catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            hwnd = Handle;
            curArrow = Native.LoadCursor(IntPtr.Zero, Native.IDC_ARROW);

            settings = Settings.Load();

            // New feature services
            sysMonitor = new SystemMonitorService();
            sysMonitor.Enabled = settings.EnableSystemMonitor;
            weatherService = new WeatherService(settings.WeatherCity, settings.EnableWeather);
            weatherService.Updated += delegate { dirty = true; };
            shelfManager = new ShelfManager();
            shelfManager.Changed += delegate { dirty = true; };
            pomodoro = new PomodoroController();
            pomodoro.Configure(settings.PomodoroWorkMin, settings.PomodoroBreakMin);
            pomodoro.PhaseCompleted += OnPomodoroPhaseCompleted;
            notesManager = new NotesManager();
            notesManager.Changed += delegate { dirty = true; };
            keepAwake = new KeepAwakeService();
            keepAwake.SetEnabled(settings.KeepAwakeEnabled);
            island.AttachFeatures(sysMonitor, weatherService, shelfManager, pomodoro, notesManager, keepAwake);

            ResolveGeometry(true);
            BuildTrayIcon();
            island.ApplySettings(settings);

            // Drag & drop + clipboard + global hotkeys
            try { Native.DragAcceptFiles(hwnd, true); } catch { }
            try { clipboardHooked = Native.AddClipboardFormatListener(hwnd); } catch { }
            RegisterAllHotkeys();

            // media detection sources
            bool smtc = ProbeMediaSupport();
            mediaMonitor = new MediaMonitor(smtc, false);
            island.AttachMedia(mediaMonitor);

            // live activities
            activities = new ActivityManager();
            try
            {
                ActivityManager.StatusPath = System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(Application.ExecutablePath), "island-status.txt");
            }
            catch { }
            activities.Changed += delegate { dirty = true; };
            island.AttachActivities(activities);

            pipe = new ActivityPipe(activities, OnPipeCommand);
            pipe.Start();

            devices = new DeviceWatcher();
            devices.Arrived += OnDeviceEvent;
            devices.Start();

            languages = new LanguageWatcher();
            lastLanguage = LanguageWatcher.CurrentLabel();
            languages.Changed += OnLanguageChanged;
            languages.Start();

            appLaunches = new AppLaunchWatcher();
            appLaunches.Launched += OnAppLaunched;
            appLaunches.Start();

            radios = new RadioWatcher();
            radios.Changed += OnRadioChanged;
            radios.Start();

            downloads = new DownloadWatcher();
            downloads.Progress += OnDownloadProgress;
            downloads.Cancelled += OnDownloadCancelled;
            downloads.Start();

            charges = new ChargeWatcher();
            charges.Charging += OnCharging;
            charges.Start();
        }

        // ----------------------------------------------------------- geometry
        private void ResolveGeometry(bool force)
        {
            uint dx = 96, dy = 96;
            try
            {
                IntPtr mon = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
                if (mon != IntPtr.Zero) Native.GetDpiForMonitor(mon, Native.MDT_EFFECTIVE_DPI, out dx, out dy);
            }
            catch { }
            double ns = Math.Max(1.0, dx / 96.0);
            int screenW;
            try { screenW = TargetScreenBounds.Width; }
            catch { screenW = (int)Math.Round(Island.CanvasW * ns); }
            if (!force && Math.Abs(ns - scale) < 0.01 && screenW == canvasW) return;
            scale = ns;

            canvasW = screenW;
            canvasH = (int)Math.Round(Island.CanvasH * scale);
            island.ViewW = canvasW / scale;

            ClientSize = new Size(canvasW, canvasH);
            RebuildBackBuffer();

            if (settings != null) island.ApplySettings(settings);
            dirty = true;
        }

        private void RebuildBackBuffer()
        {
            ReleaseBackBuffer();
            Native.BITMAPINFO bmi = new Native.BITMAPINFO();
            bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = canvasW;
            bmi.bmiHeader.biHeight = -canvasH;
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = Native.BI_RGB;
            IntPtr bits;
            dib = Native.CreateDIBSection(IntPtr.Zero, ref bmi, Native.DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) return;
            dibDc = Native.CreateCompatibleDC(IntPtr.Zero);
            dibOld = Native.SelectObject(dibDc, dib);
            dibG = Graphics.FromHdc(dibDc);
            dibG.SmoothingMode = SmoothingMode.AntiAlias;
            dibG.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            dibG.InterpolationMode = InterpolationMode.HighQualityBicubic;
            dibG.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        private void ReleaseBackBuffer()
        {
            if (dibG != null) { dibG.Dispose(); dibG = null; }
            if (dibDc != IntPtr.Zero)
            {
                if (dibOld != IntPtr.Zero) Native.SelectObject(dibDc, dibOld);
                Native.DeleteDC(dibDc);
                dibDc = IntPtr.Zero; dibOld = IntPtr.Zero;
            }
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
        }

        private int AnchorTop(Rectangle screenBounds)
        {
            try
            {
                if (screenBounds.Top == 0 && screenBounds.Left == 0)
                {
                    IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
                    if (tb != IntPtr.Zero)
                    {
                        Native.RECT r;
                        if (Native.GetWindowRect(tb, out r) && r.Top <= 2)
                        {
                            int gap = r.Bottom;
                            if (gap >= 0 && gap < 400) return gap;
                        }
                    }
                }
            }
            catch { }
            return screenBounds.Top;
        }

        private bool FullScreenAppActive()
        {
            if (settings != null && settings.FullscreenMode == FullscreenBehavior.Keep) return false;
            int qs;
            if (Native.SHQueryUserNotificationState(out qs) != 0) return false;
            if (qs != Native.QUNS_RUNNING_D3D_FULL_SCREEN) return false;

            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                Native.RECT r;
                if (!Native.GetWindowRect(fg, out r)) return false;
                IntPtr mon = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
                if (mon == IntPtr.Zero) return false;
                Native.MONITORINFO mi = new Native.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                if (!Native.GetMonitorInfo(mon, ref mi)) return false;
                Rectangle tb = TargetScreenBounds;
                if (Math.Abs(mi.rcMonitor.Left - tb.Left) > 8 || Math.Abs(mi.rcMonitor.Top - tb.Top) > 8)
                    return false;
                return r.Left <= mi.rcMonitor.Left + 2 && r.Top <= mi.rcMonitor.Top + 2
                    && r.Right >= mi.rcMonitor.Right - 2 && r.Bottom >= mi.rcMonitor.Bottom - 2;
            }
            catch { return false; }
        }

        private void Place()
        {
            try
            {
                Rectangle b = TargetScreenBounds;
                if (settings != null && settings.Edge == ScreenEdge.Bottom)
                {
                    Rectangle wa = TargetScreenWorkingArea;
                    int y = Math.Max(b.Top, wa.Bottom - canvasH);
                    Location = new Point(b.Left, y);
                }
                else
                {
                    Location = new Point(b.Left, AnchorTop(b));
                }
            }
            catch { }
        }

        // --------------------------------------------------------------- tray
        private void BuildTrayIcon()
        {
            try
            {
                M3Palette pal = M3Theme.FromSettings(settings, M3Theme.ReadSystemAccent(), null);
                using (Bitmap bmp = new Bitmap(32, 32))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);
                        using (SolidBrush b = new SolidBrush(pal.SurfaceContainer))
                        using (GraphicsPath p = Island.Round(new RectangleF(1, 8, 30, 16), 8))
                            g.FillPath(b, p);
                        using (Pen rim = new Pen(pal.OutlineVariant, 1.2f))
                        using (GraphicsPath p = Island.Round(new RectangleF(1.5f, 8.5f, 29, 15), 7.5f))
                            g.DrawPath(rim, p);
                        using (SolidBrush b = new SolidBrush(pal.OnSurface))
                        using (GraphicsPath p = Island.Round(new RectangleF(6, 13.5f, 10, 5), 2.5f))
                            g.FillPath(b, p);
                        using (SolidBrush b = new SolidBrush(pal.Primary))
                            g.FillEllipse(b, 19.5f, 12.5f, 7f, 7f);
                    }
                    trayIcon = bmp.GetHicon();
                }
                Native.NOTIFYICONDATA nid = new Native.NOTIFYICONDATA();
                nid.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATA));
                nid.hWnd = hwnd;
                nid.uID = 1;
                nid.uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP;
                nid.uCallbackMessage = Native.WM_TRAYICON;
                nid.hIcon = trayIcon;
                nid.szTip = "D|Island";
                if (Native.Shell_NotifyIcon(Native.NIM_ADD, ref nid)) trayAdded = 1;
            }
            catch { }
        }

        private void RemoveTrayIcon()
        {
            if (trayAdded != 0)
            {
                try
                {
                    Native.NOTIFYICONDATA nid = new Native.NOTIFYICONDATA();
                    nid.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATA));
                    nid.hWnd = hwnd; nid.uID = 1;
                    Native.Shell_NotifyIcon(Native.NIM_DELETE, ref nid);
                }
                catch { }
                trayAdded = 0;
            }
            if (trayIcon != IntPtr.Zero)
            {
                try { Native.DestroyIcon(trayIcon); } catch { }
                trayIcon = IntPtr.Zero;
            }
        }

        internal bool IsAutoStartEnabled
        {
            get { return AutoStartEnabled(); }
        }

        internal void SetAutoStart(bool enable)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (!enable) k.DeleteValue(AppName, false);
                    else k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch { }
        }

        private bool AutoStartEnabled()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return k != null && k.GetValue(AppName) != null;
            }
            catch { return false; }
        }

        private void ToggleAutoStart()
        {
            SetAutoStart(!AutoStartEnabled());
        }

        private void HandleDropFiles(IntPtr hDrop)
        {
            if (hDrop == IntPtr.Zero) return;
            try
            {
                if (!settings.EnableShelf || shelfManager == null) return;
                uint count = Native.DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0);
                int added = 0;
                for (uint i = 0; i < count; i++)
                {
                    uint len = Native.DragQueryFileW(hDrop, i, null, 0);
                    if (len == 0) continue;
                    StringBuilder sb = new StringBuilder((int)len + 2);
                    Native.DragQueryFileW(hDrop, i, sb, (uint)sb.Capacity);
                    if (shelfManager.AddFile(sb.ToString())) added++;
                }
                if (added > 0)
                {
                    SoundEffects.Play(SoundKind.Drop, settings.SoundsEnabled, island.IsDndActive);
                    island.SetPinnedExpanded(true, IslandTab.Shelf);
                    island.ShowToast("Pinned " + added + (added == 1 ? " item" : " items") + " to Shelf", 2.2);
                    if (studioForm != null && !studioForm.IsDisposed) studioForm.SyncFromLive();
                }
            }
            catch { }
            finally { try { Native.DragFinish(hDrop); } catch { } }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_TRAYICON)
            {
                int evt = (int)(m.LParam.ToInt64() & 0xFFFFL);
                if (evt == Native.WM_RBUTTONUP) { ShowTrayMenu(); return; }
                if (evt == Native.WM_LBUTTONUP) { OpenStudio(); return; }
            }
            if (m.Msg == Native.WM_DROPFILES)
            {
                HandleDropFiles(m.WParam);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == Native.WM_CLIPBOARDUPDATE)
            {
                try
                {
                    if (settings.EnableClipboard && shelfManager != null && Clipboard.ContainsText())
                        shelfManager.RecordClipboardText(Clipboard.GetText());
                }
                catch { }
                return;
            }
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HotkeyIdToggle)
                    island.SetPinnedExpanded(!island.Expanded, null);
                else if (id == HotkeyIdDnd)
                    ToggleDnd();
                else if (id == HotkeyIdPomodoro && pomodoro != null)
                {
                    pomodoro.StartOrToggle();
                    island.SetPinnedExpanded(true, IslandTab.Tools);
                }
                else if (id == HotkeyIdStudio)
                    OpenStudio();
                dirty = true;
                return;
            }
            if (m.Msg == Native.WM_MOUSEWHEEL)
            {
                short delta = unchecked((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
                if (delta != 0)
                {
                    island.OnWheel(delta > 0);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            if (m.Msg == Native.WM_NCHITTEST)
            {
                long lp = m.LParam.ToInt64();
                int x = unchecked((short)(lp & 0xFFFF));
                int y = unchecked((short)((lp >> 16) & 0xFFFF));
                m.Result = HitTest(new Point(x, y)) ? new IntPtr(Native.HTCLIENT) : new IntPtr(Native.HTTRANSPARENT);
                return;
            }
            base.WndProc(ref m);
        }

        private void ShowTrayMenu()
        {
            IntPtr menu = Native.CreatePopupMenu();
            if (menu == IntPtr.Zero) return;
            try
            {
                int vw = (int)Math.Round(island.ViewW);

                Native.AppendMenu(menu, Native.MF_STRING, IdOpenStudio, "Open Dynamic Island Studio...");
                Native.AppendMenu(menu, Native.MF_STRING | (settings.DndEnabled ? Native.MF_CHECKED : 0),
                    IdToggleDnd, "Do Not Disturb");
                Native.AppendMenu(menu, Native.MF_SEPARATOR, 0, null);

                int[] offsetValues = new int[] { 0,
                    -(int)(vw * 0.12), -(int)(vw * 0.25), -(int)(vw * 0.40),
                    (int)(vw * 0.12), (int)(vw * 0.25), (int)(vw * 0.40) };
                string[] offsetLabels = new string[] { "Center",
                    "Slightly left", "Left", "Far left",
                    "Slightly right", "Right", "Far right" };
                Native.AppendMenu(menu, Native.MF_STRING, IdCenter, "Center island");
                IntPtr posMenu = Native.CreatePopupMenu();
                for (int i = 0; i < offsetValues.Length; i++)
                {
                    int flags = Native.MF_STRING | (island.OffsetX == offsetValues[i] ? Native.MF_CHECKED : 0);
                    Native.AppendMenu(posMenu, flags, IdOffsetBase + i, offsetLabels[i]);
                }
                Native.AppendMenu(posMenu, Native.MF_SEPARATOR, 0, null);
                Native.AppendMenu(posMenu, Native.MF_STRING, IdOffsetCustom, "Custom value...");
                Native.AppendSubMenu(menu, posMenu, "Position");

                int[] openValues = new int[] { 420, vw / 2, vw * 2 / 3, vw };
                string[] openLabels = new string[]
                {
                    "Default (420 px)",
                    "Half screen (" + (vw / 2) + " px)",
                    "Two thirds (" + (vw * 2 / 3) + " px)",
                    "Full screen (" + vw + " px)"
                };
                IntPtr openMenu = Native.CreatePopupMenu();
                for (int i = 0; i < openValues.Length; i++)
                {
                    int flags = Native.MF_STRING | (island.OpenWidth == openValues[i] ? Native.MF_CHECKED : 0);
                    Native.AppendMenu(openMenu, flags, IdOpenBase + i, openLabels[i]);
                }
                Native.AppendMenu(openMenu, Native.MF_SEPARATOR, 0, null);
                Native.AppendMenu(openMenu, Native.MF_STRING, IdOpenCustom, "Custom value...");
                Native.AppendSubMenu(menu, openMenu, "Expanded width");

                IntPtr sizeMenu = Native.CreatePopupMenu();
                foreach (int[] preset in WidthPresets)
                {
                    int w = preset[0];
                    string label = WidthPresetLabel(preset[0], preset[1]);
                    int flags = Native.MF_STRING | (island.IdleWidth == w ? Native.MF_CHECKED : 0);
                    Native.AppendMenu(sizeMenu, flags, IdWidthBase + w, label);
                }
                Native.AppendMenu(sizeMenu, Native.MF_SEPARATOR, 0, null);
                Native.AppendMenu(sizeMenu, Native.MF_STRING, IdWidthCustom, "Custom value...");
                Native.AppendSubMenu(menu, sizeMenu, "Resting width");
                Native.AppendMenu(menu, Native.MF_SEPARATOR, 0, null);

                Native.AppendMenu(menu, Native.MF_STRING | (AutoStartEnabled() ? Native.MF_CHECKED : 0),
                    IdAutoStart, "Start with Windows");
                Native.AppendMenu(menu, Native.MF_SEPARATOR, 0, null);
                Native.AppendMenu(menu, Native.MF_STRING, IdAbout, "About");
                Native.AppendMenu(menu, Native.MF_STRING, IdEditSettings, "Edit settings.ini...");
                Native.AppendMenu(menu, Native.MF_STRING, IdExit, "Quit");

                Native.POINT p;
                Native.GetCursorPos(out p);
                Native.SetForegroundWindow(hwnd);
                int cmd = Native.TrackPopupMenu(menu,
                    Native.TPM_RIGHTBUTTON | Native.TPM_RETURNCMD | Native.TPM_NONOTIFY, p.X, p.Y, 0, hwnd, IntPtr.Zero);
                switch (cmd)
                {
                    case IdOpenStudio:
                        OpenStudio(); break;
                    case IdToggleDnd:
                        ToggleDnd(); break;
                    case IdExit:
                        timer.Stop();
                        if (studioForm != null && !studioForm.IsDisposed) studioForm.Close();
                        Close();
                        Application.Exit();
                        break;
                    case IdCenter:
                    case IdReset:
                        CenterIsland(); break;
                    case IdAutoStart:
                        ToggleAutoStart(); break;
                    case IdEditSettings:
                        OpenSettingsFile(); break;
                    default:
                        if (cmd == IdOffsetCustom)
                        {
                            int v;
                            if (PromptNumber("Position", "Horizontal offset along the top edge.\nNegative = left, positive = right.", settings.OffsetX, out v))
                            {
                                settings.OffsetX = Settings.ClampOffset(v);
                                ApplySettingsLive(settings);
                            }
                        }
                        else if (cmd == IdOpenCustom)
                        {
                            int v;
                            if (PromptNumber("Expanded width", "Width of the island when hovered, in pixels.\nUp to the full screen width (" + (int)Math.Round(island.ViewW) + ").", settings.OpenWidth, out v))
                            {
                                settings.OpenWidth = Settings.ClampOpen(v);
                                ApplySettingsLive(settings);
                            }
                        }
                        else if (cmd == IdWidthCustom)
                        {
                            int v;
                            if (PromptNumber("Resting width", "Width of the island at rest, in pixels (16-220).", settings.IdleWidth, out v))
                            {
                                settings.IdleWidth = Settings.Clamp(v);
                                ApplySettingsLive(settings);
                            }
                        }
                        else if (cmd >= IdOffsetBase && cmd < IdOffsetBase + offsetValues.Length)
                        {
                            settings.OffsetX = offsetValues[cmd - IdOffsetBase];
                            ApplySettingsLive(settings);
                        }
                        else if (cmd >= IdOpenBase && cmd < IdOpenBase + openValues.Length)
                        {
                            settings.OpenWidth = openValues[cmd - IdOpenBase];
                            ApplySettingsLive(settings);
                        }
                        else if (cmd >= IdWidthBase && cmd <= IdWidthBase + Settings.MaxIdleWidth)
                        {
                            settings.IdleWidth = cmd - IdWidthBase;
                            ApplySettingsLive(settings);
                        }
                        break;
                    case IdAbout:
                        Native.MessageBox(hwnd,
                            "Dynamic Island & Studio for Windows 11 (Material You)\n\n" +
                            "HOVER the pill to open the 4-tab hub: Home (clock, weather, media,\n" +
                            "volume & brightness), Monitor (CPU/RAM/Net sparklines), Tools\n" +
                            "(Pomodoro, quick timers & calendar), and Shelf (file drag & drop +\n" +
                            "clipboard history).\n\n" +
                            "Click 'Studio' on the island or left-click the tray icon to open\n" +
                            "Dynamic Island Studio for full theming, modules, DND & hotkeys.",
                            "About Dynamic Island", Native.MB_ICONINFORMATION);
                        break;
                }
            }
            finally { Native.DestroyMenu(menu); }
        }

        // --------------------------------------------------------- hit testing
        public bool HitTest(Point screen)
        {
            if (!Visible && !IsHandleCreated) return false;
            Rectangle b = Bounds;
            if (b.Width <= 0) return false;
            int pad = (int)Math.Round(4 * scale);
            RectangleF pill = island.PillScreenRect(b, scale);
            Rectangle hit = new Rectangle((int)Math.Floor(pill.X) - pad, (int)Math.Floor(pill.Y) - pad,
                (int)Math.Ceiling(pill.Width) + pad * 2, (int)Math.Ceiling(pill.Height) + pad * 2);
            return hit.Contains(screen);
        }

        public Rectangle BoxVolume() { return boxVolume; }
        public Rectangle BoxBrightness() { return boxBrightness; }
        public Rectangle BoxGlyph() { return boxGlyph; }
        public Rectangle BoxToggle() { return boxToggle; }
        public Rectangle BoxPrev() { return boxPrev; }
        public Rectangle BoxPlayPause() { return boxPlayPause; }
        public Rectangle BoxNext() { return boxNext; }

        private void ComputeBoxes()
        {
            island.ComputePanelBoxes(Bounds, scale,
                out boxVolume, out boxBrightness, out boxGlyph, out boxToggle,
                out boxPrev, out boxPlayPause, out boxNext);
        }

        public void ApplyCursor(IntPtr cursor)
        {
            try { if (cursor != IntPtr.Zero && Native.GetCursor() != cursor) Native.SetCursor(cursor); }
            catch { }
        }

        public void NeedFrame() { dirty = true; }
        public double ScaleForIsland { get { return scale; } }

        // ------------------------------------------------------------- the loop
        private void OnTick(object sender, EventArgs e)
        {
            try
            {
                double dt = (DateTime.Now - lastFrame).TotalSeconds;
                lastFrame = DateTime.Now;
                if (dt <= 0) dt = 0.016;
                if (dt > 0.25) dt = 0.25;

                ResolveGeometry(false);

                int qs;
                bool suppress = false;
                if (Native.SHQueryUserNotificationState(out qs) == 0)
                    suppress = qs == Native.QUNS_PRESENTATION_MODE || FullScreenAppActive();

                Native.POINT cp;
                Native.GetCursorPos(out cp);
                Point cur = new Point(cp.X, cp.Y);

                if (suppress)
                {
                    island.OnMouseLeave();
                }
                else
                {
                    if (cur != lastCursor) { lastCursor = cur; island.OnMouseMove(cur); }
                    bool down = (Control.MouseButtons & MouseButtons.Left) == MouseButtons.Left;
                    if (down && !lastDown) island.OnMouseDown(cur);
                    if (!down && lastDown) island.OnMouseUp(cur);
                    lastDown = down;
                }

                bool inside = !suppress && HitTest(cur);
                if (inside != lastInside)
                {
                    lastInside = inside;
                    if (!inside) island.OnMouseLeave();
                    dirty = true;
                }
                if (inside && !island.Dragging) ApplyCursor(curArrow);

                double measure = island.Width + island.Height * 1000.0;
                island.Tick(dt);
                if (Math.Abs(island.Width + island.Height * 1000.0 - measure) > 0.01) dirty = true;

                ComputeBoxes();

                if (suppress)
                {
                    if (Visible) Visible = false;
                    return;
                }
                if (!Visible) { Visible = true; Place(); dirty = true; }

                bool repaint = dirty || island.Expanded || island.Dragging || island.NeedsContinuousRepaint
                    || (DateTime.Now - lastIdlePaint).TotalMilliseconds > 900;
                if (repaint)
                {
                    Render();
                    dirty = false;
                    lastIdlePaint = DateTime.Now;
                }
            }
            catch { }
        }

        private void Render()
        {
            if (dibG == null || canvasW <= 0) return;
            island.Draw(dibG, scale);

            Native.POINT dst = new Native.POINT { X = Left, Y = Top };
            Native.POINT src = new Native.POINT { X = 0, Y = 0 };
            Native.SIZE size = new Native.SIZE { CX = canvasW, CY = canvasH };
            Native.BLENDFUNCTION bf = new Native.BLENDFUNCTION();
            bf.BlendOp = Native.AC_SRC_OVER;
            bf.BlendFlags = 0;
            bf.SourceConstantAlpha = 255;
            bf.AlphaFormat = Native.AC_SRC_ALPHA;

            Native.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref dst, ref size, dibDc, ref src, 0, ref bf, Native.ULW_ALPHA);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ResolveGeometry(true);
            Place();
            dirty = true;
            Render();
            timer.Start();

            if (!string.IsNullOrEmpty(PendingCommand))
            {
                RunActivityCommand(PendingCommand);
                PendingCommand = null;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try { timer.Stop(); } catch { }
            UnregisterAllHotkeys();
            if (clipboardHooked && hwnd != IntPtr.Zero)
            {
                try { Native.RemoveClipboardFormatListener(hwnd); } catch { }
                clipboardHooked = false;
            }
            RemoveTrayIcon();
            Brightness.Release();
            ReleaseBackBuffer();
            try { if (studioForm != null && !studioForm.IsDisposed) studioForm.Dispose(); } catch { }
            try { if (keepAwake != null) keepAwake.Dispose(); } catch { }
            try { if (sysMonitor != null) sysMonitor.Dispose(); } catch { }
            try { if (weatherService != null) weatherService.Dispose(); } catch { }
            try { if (island != null) island.Dispose(); } catch { }
            try { if (pipe != null) pipe.Dispose(); } catch { }
            try { if (devices != null) devices.Dispose(); } catch { }
            try { if (languages != null) languages.Dispose(); } catch { }
            try { if (appLaunches != null) appLaunches.Dispose(); } catch { }
            try { if (radios != null) radios.Dispose(); } catch { }
            try { if (downloads != null) downloads.Dispose(); } catch { }
            try { if (charges != null) charges.Dispose(); } catch { }
            base.OnFormClosing(e);
        }
    }

    // ================================================================= program
    internal static class Program
    {
        [STAThread]
        /// <summary>
        /// Last-resort error reporting. Without this, ANY exception during startup kills
        /// the process silently: no window, no console (this is a GUI subsystem build),
        /// no clue at all. That is the worst failure mode on an unfamiliar machine, so the
        /// error is reported twice - a message box that cannot be missed and a log file
        /// next to the exe.
        /// </summary>
        internal static void ReportFatal(Exception ex)
        {
            string text = ex.GetType().Name + ": " + ex.Message;
            string where = " startup";
            try
            {
                if (ex.StackTrace != null)
                {
                    string[] lines = ex.StackTrace.Split('\n');
                    if (lines.Length > 0) where = lines[0].Trim();
                }
            }
            catch { }

            string log = "";
            try
            {
                log = System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(Application.ExecutablePath), "island-error.log");
                System.IO.File.AppendAllText(log,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + "\r\n" + where + "\r\n\r\n");
            }
            catch { }

            try
            {
                Native.MessageBox(IntPtr.Zero,
                    "Dynamic Island could not start.\r\n\r\n" + text + "\r\n\r\n" + where
                    + (log.Length > 0 ? "\r\n\r\nFull details: " + log : ""),
                    "Dynamic Island - error", 0x10 /* MB_ICONERROR */);
            }
            catch { }
        }

        private static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception ex) { ReportFatal(ex); return 70; }
        }

        private static int Run(string[] args)
        {
            // DPI awareness must be set before any GDI+ surface is created
            Native.EnablePerMonitorDpi();
            if (args.Length > 0 && args[0] == "--selftest") return SelfTest();
            if (args.Length > 0 && args[0] == "--privacy") return PrivacyTest();
            if (args.Length > 0 && args[0] == "--watch") return WatchTest();
            if (args.Length > 0 && args[0] == "--apps")
            {
                Console.WriteLine("== visible application windows ==");
                AppLaunchWatcher.DescribeAll();
                Console.WriteLine("APPS DONE");
                return 0;
            }
            if (args.Length > 0 && args[0] == "--probe-media") return MediaProbe.Run();
            if (args.Length > 0 && args[0] == "--fullscreen")
            {
                Console.WriteLine("== fullscreen test ==");
                Console.WriteLine(Island.DescribeFullscreen());
                Console.WriteLine("FULLSCREEN DONE");
                return 0;
            }
            if (args.Length > 0 && args[0] == "--charge")
            {
                Console.WriteLine("power: " + ChargeWatcher.Describe());
                Console.WriteLine("CHARGE DONE");
                return 0;
            }
            if (args.Length > 1 && args[0] == "--snapshot") return Snapshot(args[1]);
            if (args.Length > 1 && args[0] == "--snapshot-studio") return StudioForm.RenderSnapshots(args[1]);

            // Any other argument is an activity command. If an island is already
            // running, forward the line over the named pipe and exit; otherwise start
            // the island and apply the command once it is up.
            string command = args.Length > 0 ? JoinCommandArgs(args) : null;
            if (!string.IsNullOrEmpty(command))
            {
                if (ActivityPipe.TrySend(command, 700))
                {
                    Console.WriteLine("sent: " + command);
                    return 0;
                }
            }

            bool created;
            using (Mutex mutex = new Mutex(true, "DynamicIsland_SingleInstance_Mutex", out created))
            {
                if (!created)
                {
                    // If already running and launched with no arguments (e.g. Desktop icon), open Studio
                    string fwd = !string.IsNullOrEmpty(command) ? command : "studio";
                    ActivityPipe.TrySend(fwd, 1500);
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                IslandWindow window = new IslandWindow();
                if (!string.IsNullOrEmpty(command)) window.PendingCommand = command;
                Application.Run(window);
            }
            return 0;
        }

        private static string JoinCommandArgs(string[] args)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                string a = args[i] ?? "";
                if (a.Length == 0 || a.IndexOf(' ') >= 0 || a.IndexOf('\t') >= 0 || a.IndexOf('"') >= 0)
                    sb.Append('"').Append(a.Replace("\"", "")).Append('"');
                else
                    sb.Append(a);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Diagnostic: runs the language / radio / window watchers and prints what they
        /// see every few seconds. Used to tell "the watcher never fired" apart from
        /// "the island did not draw it".
        /// </summary>
        private static int WatchTest()
        {
            Console.WriteLine("== watchers ==");

            Console.WriteLine("layout now: " + LanguageWatcher.CurrentLabel()
                + "   (switch with Alt+Shift or Win+Space and watch this line)");

            LanguageWatcher lang = new LanguageWatcher();
            lang.Changed += delegate(string s) { Console.WriteLine("  [LANG] -> " + s); };

            RadioWatcher radio = new RadioWatcher();
            radio.Changed += delegate(string what, bool on)
            { Console.WriteLine("  [RADIO] " + what + " -> " + (on ? "ON" : "OFF")); };

            AppLaunchWatcher apps = new AppLaunchWatcher();
            apps.Launched += delegate(string n, Bitmap b)
            {
                Console.WriteLine("  [APP] " + n + "  icon=" + (b != null));
                if (b != null) { try { b.Dispose(); } catch { } }
            };

            DownloadWatcher dl = new DownloadWatcher();
            dl.Progress += delegate(string n, double fr, bool done, long got, long total)
            { Console.WriteLine("  [DL] " + n + " frac=" + fr + " done=" + done); };
            dl.Cancelled += delegate(string n)
            { Console.WriteLine("  [DL] cancelled: " + n); };

            lang.Start();
            radio.Start();
            apps.Start();
            dl.Start();

            Console.WriteLine("  bluetooth state: " + (RadioWatcher.BluetoothOn() ? "ON" : "OFF"));
            Console.WriteLine("  wi-fi state    : " + (RadioWatcher.WifiOn() ? "ON" : "OFF"));

            // Pump WinForms messages so the watchers' Timers actually fire during --watch
            DateTime end = DateTime.Now.AddSeconds(40);
            DateTime nextPrint = DateTime.Now.AddSeconds(3);
            while (DateTime.Now < end)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(25);
                if (DateTime.Now >= nextPrint)
                {
                    nextPrint = DateTime.Now.AddSeconds(3);
                    Console.WriteLine("  ... layout=" + LanguageWatcher.CurrentLabel()
                        + " bt=" + (RadioWatcher.BluetoothOn() ? "ON" : "OFF")
                        + " wifi=" + (RadioWatcher.WifiOn() ? "ON" : "OFF"));
                }
            }
            lang.Dispose(); radio.Dispose(); apps.Dispose(); dl.Dispose();
            Console.WriteLine("WATCH DONE");
            return 0;
        }

        /// <summary>Reports camera/microphone capture state, and optionally watches it.</summary>
        private static int PrivacyTest()
        {
            Console.WriteLine("== camera / microphone capture state ==");
            int ticks = 0;
            while (true)
            {
                PrivacyState p = PrivacyMonitor.Read();
                string cam = p.CameraActive ? Describe(p.Camera) : "-";
                string mic = p.MicActive ? Describe(p.Mic) : "-";
                Console.WriteLine(string.Format("[{0:HH:mm:ss}] camera: {1,-28} mic: {2}", DateTime.Now, cam, mic));
                foreach (CaptureUser u in p.Camera) Console.WriteLine("      cam user: " + u.Name + "  " + u.Detail);
                foreach (CaptureUser u in p.Mic) Console.WriteLine("      mic user: " + u.Name + "  " + u.Detail);
                ticks++;
                if (ticks >= 40) break;                 // ~20 seconds when watching
                System.Threading.Thread.Sleep(500);
            }
            Console.WriteLine("PRIVACY TEST DONE");
            return 0;
        }

        private static string Describe(System.Collections.Generic.List<CaptureUser> list)
        {
            string s = "";
            foreach (CaptureUser u in list) { if (s.Length > 0) s += ", "; s += u.Name; }
            return s;
        }

        /// <summary>Exercises the fragile COM/P-Invoke paths and reports, then exits.</summary>
        private static int SelfTest()
        {
            Console.WriteLine("== Dynamic Island self-test ==");
            // Only things that are genuinely broken count as failures. A missing audio
            // endpoint, no battery or no DDC/CI brightness is a normal configuration
            // (servers, VMs, some desktops) - those are reported as notes, not errors,
            // otherwise the test fails on machines where the app works fine.
            int failures = 0;
            int notes = 0;

            float v = Audio.GetVolume();
            Console.WriteLine("volume        : " + (v < 0 ? "UNAVAILABLE (no audio endpoint - volume HUD will be idle)" : Math.Round(v * 100) + "%"));
            if (v < 0) notes++;

            bool m = Audio.GetMute();
            Console.WriteLine("mute state    : " + m);

            Brightness.Probe();
            Console.WriteLine("brightness    : " + (Brightness.Available
                ? Brightness.Get() + " (range " + Brightness.Min + "-" + Brightness.Max + ")"
                : "UNAVAILABLE (no DDC/CI - shows n/a)"));

            Native.SYSTEM_POWER_STATUS ps;
            if (Native.GetSystemPowerStatus(out ps))
            {
                // 255 is the "unknown / no battery" sentinel on a desktop
                Console.WriteLine("battery       : " + (ps.BatteryLifePercent > 100
                    ? "none present (desktop)"
                    : ps.BatteryLifePercent + "%  ac=" + ps.ACLineStatus));
            }
            else { Console.WriteLine("battery       : UNAVAILABLE"); notes++; }

            int qs;
            Console.WriteLine("notif state   : " + (Native.SHQueryUserNotificationState(out qs) == 0 ? qs.ToString() : "n/a"));

            int dpiX, dpiY;
            // a real display surface is mandatory: without it nothing can be drawn
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                { dpiX = (int)g.DpiX; dpiY = (int)g.DpiY; }
                Console.WriteLine("screen dpi    : " + dpiX + "x" + dpiY);
                Console.WriteLine("primary screen: " + Screen.PrimaryScreen.Bounds);
                Console.WriteLine("work area     : " + Screen.PrimaryScreen.WorkingArea);
                if (Screen.PrimaryScreen.Bounds.Width <= 0) { Console.WriteLine("ERROR: no usable display"); failures++; }
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: no usable display - " + ex.Message);
                failures++;
            }

            IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
            Native.RECT r;
            if (tb != IntPtr.Zero && Native.GetWindowRect(tb, out r))
                Console.WriteLine("taskbar rect  : L" + r.Left + " T" + r.Top + " R" + r.Right + " B" + r.Bottom);
            else Console.WriteLine("taskbar rect  : not found (explorer not running?)");

            // one round of layout math, to be sure the geometry does not collapse
            Island probe = new Island(null);
            for (int i = 0; i < 240; i++) probe.Tick(1.0 / 60.0);
            Console.WriteLine("collapsed size: " + Math.Round(probe.Width) + " x " + Math.Round(probe.Height) + " dp");
            if (probe.Width <= 0 || probe.Height <= 0)
            {
                Console.WriteLine("ERROR: layout collapsed to zero");
                failures++;
            }

            if (notes > 0)
                Console.WriteLine("notes         : " + notes + " optional feature(s) unavailable on this machine");

            Console.WriteLine(failures == 0 ? "SELFTEST PASS" : "SELFTEST FAIL (" + failures + ")");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>
        /// Renders the three island states to PNGs on a checkerboard so the visual design
        /// can be inspected without a human watching the screen.
        /// </summary>
        /// <summary>Snapshot helper: shows the given activity, with the clock advanced.</summary>
        private static void PoseActivity(Island island, ActivityManager mgr, TimeSpan advance)
        {
            Activity a = mgr.Current();
            if (a == null) return;
            if (advance > TimeSpan.Zero)
            {
                a.Elapsed = advance;
                if (a.Kind == ActivityKind.Stopwatch) a.Running = true;
            }
            island.PoseActivityOnly(a);
        }

        private static int Snapshot(string folder)
        {
            try
            {
                if (!System.IO.Directory.Exists(folder)) System.IO.Directory.CreateDirectory(folder);
                double scale = 2.0;
                string[] names = { "idle-black", "idle-dot", "expanded", "volume-hud",
                                   "mic-dot", "mini-player", "mini-player-art", "mini-plus-mic",
                                   "act-stopwatch", "act-timer", "act-alarm", "act-notify", "act-device",
                                   "act-timer-running", "act-timer-done", "act-alarm-ring", "act-locked",
                                   "act-device-bt", "act-device-gamepad", "act-alarm-mic",
                                   "act-lang-rus", "act-lang-eng", "act-radio-bt-on", "act-radio-wifi-off",
                                   "act-download", "act-download-unknown", "act-download-done", "act-app-open",
                                   "act-charge", "act-charge-badge", "act-charge-mic", "act-charge-device-mic",
                                   "band-charge", "band-mic", "band-charge-lang", "band-wifi",
                                   "band-download", "band-three", "flat-charge-mic", "flat-lang",
                                   "flat-idle", "expanded-wide", "expanded-media",
                                   "expanded-monitor", "expanded-tools", "expanded-shelf", "idle-dnd",
                                   "expanded-notes", "idle-clock-weather", "idle-cpu-ram",
                                   "theme-cyber-wave", "theme-bottom-dock" };

                for (int mode = 0; mode < names.Length; mode++)
                {
                    using (Island island = new Island(null))
                    using (SystemMonitorService sm = new SystemMonitorService(false))
                    using (WeatherService wx = new WeatherService("Kyiv", false, false))
                    using (KeepAwakeService ka = new KeepAwakeService())
                    {
                    sm.Enabled = false;
                    ShelfManager sh = new ShelfManager();
                    PomodoroController pomo = new PomodoroController();
                    NotesManager nm = new NotesManager();
                    sm.SetPreview(28f, 62f, 9.9f, 16f, 2450f, 380f, new TimeSpan(5, 24, 0),
                        new float[] { 18, 22, 19, 25, 31, 28, 35, 42, 36, 30, 27, 33, 39, 34, 29, 25, 22, 26, 31, 28, 24, 29, 34, 32, 27, 25, 26, 28 },
                        new float[] { 56, 57, 57, 58, 59, 60, 60, 61, 61, 60, 61, 62, 62, 61, 61, 62, 63, 62, 62, 61, 62, 62, 63, 62, 62, 62, 62, 62 },
                        new float[] { 12, 18, 26, 42, 58, 74, 66, 52, 40, 35, 48, 62, 78, 70, 56, 44, 38, 49, 64, 72, 68, 55, 48, 54, 66, 60, 58, 62 });
                    wx.SetPreview("Kyiv", 18f, 17f, 11f, 2, true);
                    pomo.SetPreview(PomodoroPhase.Work, true, TimeSpan.FromMinutes(17).Add(TimeSpan.FromSeconds(42)), TimeSpan.FromMinutes(25), 2);
                    sh.SetPreviewData(
                        new ShelfItem[] {
                            new ShelfItem { Name = "Presentation_Q4.pdf", Ext = "PDF", SizeBytes = 2480000, FullPath = "C:\\Presentation_Q4.pdf" },
                            new ShelfItem { Name = "Island_Mockup.png", Ext = "PNG", SizeBytes = 842000, FullPath = "C:\\Island_Mockup.png" }
                        },
                        new ClipItem[] {
                            new ClipItem { Text = "https://github.com/Maksik4038/dynamic-island-windows", Preview = "https://github.com/Maksik4038/dynamic-island-windows", CopiedAt = DateTime.Now.AddMinutes(-2) },
                            new ClipItem { Text = "powershell -ExecutionPolicy Bypass -File Build.ps1", Preview = "powershell -ExecutionPolicy Bypass -File Build.ps1", CopiedAt = DateTime.Now.AddMinutes(-9) }
                        });
                    nm.SetPreviewData(
                        new NoteTodo[] {
                            new NoteTodo { Text = "Finish Dynamic Island v2.1 UI", Done = true },
                            new NoteTodo { Text = "Test Bottom Dock & Neon Glow", Done = false },
                            new NoteTodo { Text = "Record demo clip for README", Done = false }
                        },
                        "Release checklist:\n- Check 12 themes\n- Verify Caffeine & Mic Mute");
                    island.AttachFeatures(sm, wx, sh, pomo, nm, ka);
                    island.ApplySettings(new Settings());
                    island.SetSystemState(0.62f, false, 78, 84, false);
                    if (mode == 0) island.PoseGeometry(62, 38);
                    if (mode == 1) island.PoseGeometry(16, 38);
                    if (mode == 2) island.Pose(true, false, 1.7);
                    if (mode == 3) island.Pose(false, true, 1.7);
                    if (mode == 4) { island.PosePrivacy(false, true, "Discord"); island.PoseGeometry(127, 38); }
                    if (mode == 5) { island.PoseMedia("Midnight City", "M83"); island.PoseGeometry(310, 38); }
                    if (mode == 7)
                    {
                        island.PoseMedia("Midnight City", "M83");
                        island.PosePrivacy(false, true, "Discord");
                        island.PoseGeometry(310, 38);
                    }
                    if (mode >= 8 && mode < 42)
                    {
                        ActivityManager mgr = new ActivityManager();
                        island.AttachActivities(mgr);
                        if (mode == 8) { mgr.StartStopwatch(); mgr.Update(0); PoseActivity(island, mgr, new TimeSpan(0, 4, 12)); }
                        if (mode == 9) { mgr.StartTimer(TimeSpan.FromMinutes(25), "Focus"); PoseActivity(island, mgr, new TimeSpan(0, 6, 30)); }
                        if (mode == 10) { mgr.RingAlarm(new TimeSpan(7, 30, 0), "Alarm 07:30"); mgr.Update(0); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 11) { mgr.Notify("Build finished", "3 tests failed", 9); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 12) { mgr.NotifyDevice("WH-1000XM4", "Bluetooth", "Sony  82%", 82, false, 9); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 13) { mgr.StartTimer(TimeSpan.FromMinutes(25), "Focus"); PoseActivity(island, mgr, new TimeSpan(0, 6, 30)); }
                        if (mode == 14)
                        {
                            mgr.StartTimer(TimeSpan.FromMinutes(1), "Focus");
                            PoseActivity(island, mgr, TimeSpan.FromMinutes(1));
                            Activity t = mgr.Current(); if (t != null) { t.Finished = true; t.Running = false; }
                            PoseActivity(island, mgr, TimeSpan.FromMinutes(1));
                        }
                        if (mode == 15) { mgr.RingAlarm(new TimeSpan(7, 30, 0), "Alarm 07:30"); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 16) { island.PoseLocked(true); island.PoseGeometry(127, 38); }
                        if (mode == 17)
                        {
                            mgr.NotifyDevice("Jabra Elite 85h", "Bluetooth", "Jabra  64%", 64, false, 9);
                            PoseActivity(island, mgr, TimeSpan.Zero);
                        }
                        if (mode == 20) { mgr.ShowLanguage("rus", 30); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 21) { mgr.ShowLanguage("eng", 30); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 22) { mgr.ShowRadio("bluetooth", true, 30); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 23) { mgr.ShowRadio("wi-fi", false, 30); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 24) { mgr.DownloadProgress("setup_installer_x64.exe", 0.42, 4200000, 10000000); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 25) { mgr.DownloadProgress("ubuntu-24.04.iso", -1, 900000, -1); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 26) { mgr.DownloadDone("setup_installer_x64.exe", 30); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 27) { mgr.ShowAppLaunch("Photoshop", null, 30); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 28) { mgr.ShowCharging(85); PoseActivity(island, mgr, TimeSpan.Zero); island.PoseChargeOnly(true, "85%"); }
                        if (mode == 29)
                        {
                            mgr.ShowCharging(64);
                            mgr.NotifyDevice("Jabra Elite 85h", "Bluetooth", "Jabra", 64, false, 30);
                            PoseActivity(island, mgr, TimeSpan.Zero);
                            island.PoseChargeOnly(true, "64%");
                        }
                        if (mode == 30)
                        {
                            mgr.ShowCharging(41);
                            island.PosePrivacy(false, true, "Discord");
                            PoseActivity(island, mgr, TimeSpan.Zero);
                            island.PoseChargeOnly(true, "41%");
                        }
                        if (mode == 31)
                        {
                            mgr.ShowCharging(72);
                            island.PosePrivacy(false, true, "Discord");
                            island.PoseChargeOnly(true, "72%");
                            mgr.NotifyDevice("Jabra Elite 85h", "Bluetooth", "Jabra", 72, false, 30);
                            PoseActivity(island, mgr, TimeSpan.Zero);
                        }
                        if (mode == 32) { island.PoseChargeOnly(true, ""); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 33) { island.PosePrivacy(false, true, "Discord"); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 34) { mgr.ShowLanguage("rus", 30); island.PoseChargeOnly(true, ""); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 35) { mgr.ShowRadio("wi-fi", false, 30); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 36) { mgr.DownloadProgress("ubuntu-24.04.iso", -1, 900000, -1); PoseActivity(island, mgr, TimeSpan.Zero); }
                        if (mode == 37)
                        {
                            mgr.ShowCharging(70);
                            island.PoseChargeOnly(true, "");
                            island.PosePrivacy(false, true, "Discord");
                            mgr.NotifyDevice("Jabra Elite 85h", "Bluetooth", "Jabra", 70, false, 30);
                            PoseActivity(island, mgr, TimeSpan.Zero);
                        }
                        if (mode == 38)
                        {
                            island.PoseFullscreen(true);
                            island.PoseChargeOnly(true, "");
                            island.PosePrivacy(false, true, "Discord");
                            mgr.NotifyDevice("Jabra Elite 85h", "Bluetooth", "Jabra", 70, false, 30);
                            PoseActivity(island, mgr, TimeSpan.Zero);
                            island.PoseFlat();
                        }
                        if (mode == 39)
                        {
                            island.PoseFullscreen(true);
                            mgr.ShowLanguage("eng", 30);
                            PoseActivity(island, mgr, TimeSpan.Zero);
                            island.PoseFlat();
                        }
                        if (mode == 40)
                        {
                            island.PoseFullscreen(true);
                            island.PosePrivacy(false, true, "Discord");
                            PoseActivity(island, mgr, TimeSpan.Zero);
                            island.PoseFlat();
                        }
                        if (mode == 41)
                        {
                            island.ViewW = 1400;
                            Settings wide = new Settings();
                            wide.OpenWidth = 1400;
                            island.ApplySettings(wide);
                            island.Pose(true, false, 1.7);
                        }
                        if (mode == 19)
                        {
                            mgr.RingAlarm(new TimeSpan(7, 30, 0), "Alarm 07:30");
                            island.PosePrivacy(false, true, "Discord");
                            PoseActivity(island, mgr, TimeSpan.Zero);
                        }
                        if (mode == 18)
                        {
                            mgr.NotifyDevice("Xbox Wireless Controller", "Bluetooth", "Microsoft", -1, false, 9);
                            PoseActivity(island, mgr, TimeSpan.Zero);
                        }
                    }
                    if (mode == 6 || mode == 42)
                    {
                        string art = System.IO.Path.Combine(folder, "_art_source.png");
                        using (Bitmap probe = new Bitmap(256, 256))
                        {
                            using (Graphics pg = Graphics.FromImage(probe))
                            {
                                pg.SmoothingMode = SmoothingMode.AntiAlias;
                                using (LinearGradientBrush bg = new LinearGradientBrush(
                                    new Rectangle(0, 0, 256, 256),
                                    Color.FromArgb(255, 24, 152, 118),
                                    Color.FromArgb(255, 16, 78, 128), 45f))
                                    pg.FillRectangle(bg, 0, 0, 256, 256);
                                using (SolidBrush br = new SolidBrush(Color.FromArgb(230, 252, 212, 72)))
                                    pg.FillEllipse(br, 44, 44, 168, 168);
                                using (SolidBrush br = new SolidBrush(Color.FromArgb(230, 224, 52, 92)))
                                    pg.FillEllipse(br, 96, 96, 64, 64);
                            }
                            probe.Save(art, ImageFormat.Png);
                        }
                        island.PoseMedia("Midnight City", "M83", art);
                        if (mode == 6) island.PoseGeometry(310, 38);
                        else island.Pose(true, false, 1.7);
                        try { System.IO.File.Delete(art); } catch { }
                    }
                    if (mode == 43) { island.ActiveTab = IslandTab.Monitor; island.Pose(true, false, 1.7); }
                    if (mode == 44) { island.ActiveTab = IslandTab.Tools; island.Pose(true, false, 1.7); }
                    if (mode == 45) { island.ActiveTab = IslandTab.Shelf; island.Pose(true, false, 1.7); }
                    if (mode == 46)
                    {
                        Settings dndS = new Settings();
                        dndS.DndEnabled = true;
                        island.ApplySettings(dndS);
                        island.PoseGeometry(62, 38);
                    }
                    if (mode == 47)
                    {
                        island.ActiveTab = IslandTab.Notes;
                        island.Pose(true, false, 1.7);
                    }
                    if (mode == 48)
                    {
                        Settings cw = new Settings();
                        cw.IdleStyle = IdlePillStyle.ClockWeather;
                        cw.Theme = ThemePreset.Ocean;
                        cw.Border = RimStyle.Glow;
                        island.ApplySettings(cw);
                        island.PoseGeometry(138, 36);
                    }
                    if (mode == 49)
                    {
                        Settings cr = new Settings();
                        cr.IdleStyle = IdlePillStyle.CpuRam;
                        cr.Theme = ThemePreset.Emerald;
                        cr.Border = RimStyle.Neon;
                        island.ApplySettings(cr);
                        island.PoseGeometry(148, 36);
                    }
                    if (mode == 50)
                    {
                        Settings cy = new Settings();
                        cy.ApplyProfile("cyber");
                        island.ApplySettings(cy);
                        island.Pose(true, false, 1.7);
                    }
                    if (mode == 51)
                    {
                        Settings bt = new Settings();
                        bt.ApplyProfile("bottom");
                        island.ApplySettings(bt);
                        island.Pose(true, false, 1.7);
                    }

                    int w = (int)Math.Round(island.ViewW * scale);
                    int h = (int)Math.Round(Island.CanvasH * scale);
                    using (Bitmap canvas = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(canvas))
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                            int cell = 16;
                            for (int y = 0; y < h; y += cell)
                                for (int x = 0; x < w; x += cell)
                                {
                                    bool alt = ((x / cell) + (y / cell)) % 2 == 0;
                                    using (SolidBrush b = new SolidBrush(alt
                                        ? Color.FromArgb(255, 44, 46, 54) : Color.FromArgb(255, 34, 36, 43)))
                                        g.FillRectangle(b, x, y, cell, cell);
                                }

                            using (Bitmap layer = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                            {
                                using (Graphics lg = Graphics.FromImage(layer))
                                {
                                    lg.SmoothingMode = SmoothingMode.AntiAlias;
                                    lg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                                    try { island.Draw(lg, scale); }
                                    catch (Exception dex)
                                    {
                                        Console.WriteLine("  draw error in " + names[mode] + ": "
                                            + dex.GetType().Name + ": " + dex.Message);
                                        Console.WriteLine("  state: w=" + island.Width + " h=" + island.Height);
                                        throw;
                                    }
                                }
                                g.DrawImageUnscaled(layer, 0, 0);
                            }
                        }
                        string path = System.IO.Path.Combine(folder, names[mode] + ".png");
                        canvas.Save(path, ImageFormat.Png);
                        Console.WriteLine("wrote " + path + "  (" + island.Width + " x " + island.Height + " dp)");
                    }
                    }
                }
                Console.WriteLine("SNAPSHOT OK");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("SNAPSHOT FAIL: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }
    }
}
