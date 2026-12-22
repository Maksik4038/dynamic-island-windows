// ============================================================================
//  SystemFeatures - real Windows backend services for the Dynamic Island:
//    * SystemMonitorService : CPU, RAM, Network Rx/Tx, Uptime + sparklines
//    * WeatherService       : Open-Meteo live weather (no API key required)
//    * ShelfManager         : File Drop Shelf + Clipboard History
//    * PomodoroController   : Focus/Break Pomodoro engine
//    * SoundEffects         : Pure in-memory synthesized Material chimes
//    * QuickActions         : Screenshot, Lock Screen, Hotkey parser
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Media;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DynamicIsland
{
    // =========================================================================
    //  1. SYSTEM MONITOR (CPU / RAM / NETWORK / UPTIME)
    // =========================================================================
    internal sealed class SystemSnapshot
    {
        public float CpuPercent;
        public float RamPercent;
        public float RamUsedGb;
        public float RamTotalGb;
        public float NetDownKBps;
        public float NetUpKBps;
        public TimeSpan Uptime;
        public float[] CpuHistory = new float[28];
        public float[] RamHistory = new float[28];
        public float[] NetHistory = new float[28];
        public bool Valid;
    }

    internal sealed class SystemMonitorService : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint Low;
            public uint High;
            public ulong ToUInt64() { return ((ulong)High << 32) | Low; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buf);

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        private readonly object gate = new object();
        private readonly System.Threading.Timer timer;
        private int polling;
        private bool disposed;
        private bool enabled = true;

        private ulong prevIdle, prevKernel, prevUser;
        private bool hasPrevCpu;
        private long prevRx, prevTx;
        private DateTime prevNetAt;
        private bool hasPrevNet;

        private readonly float[] cpuHist = new float[28];
        private readonly float[] ramHist = new float[28];
        private readonly float[] netHist = new float[28];
        private int histCount;

        private SystemSnapshot current = new SystemSnapshot();

        public SystemMonitorService() : this(true) { }

        public SystemMonitorService(bool startTimer)
        {
            enabled = startTimer;
            if (startTimer) timer = new System.Threading.Timer(OnTick, null, 400, 1100);
        }

        public bool Enabled
        {
            get { return enabled; }
            set { enabled = value; }
        }

        public SystemSnapshot GetSnapshot()
        {
            lock (gate)
            {
                SystemSnapshot copy = new SystemSnapshot();
                copy.CpuPercent = current.CpuPercent;
                copy.RamPercent = current.RamPercent;
                copy.RamUsedGb = current.RamUsedGb;
                copy.RamTotalGb = current.RamTotalGb;
                copy.NetDownKBps = current.NetDownKBps;
                copy.NetUpKBps = current.NetUpKBps;
                copy.Uptime = current.Uptime;
                copy.Valid = current.Valid;
                Array.Copy(current.CpuHistory, copy.CpuHistory, copy.CpuHistory.Length);
                Array.Copy(current.RamHistory, copy.RamHistory, copy.RamHistory.Length);
                Array.Copy(current.NetHistory, copy.NetHistory, copy.NetHistory.Length);
                return copy;
            }
        }

        public void SetPreview(float cpu, float ramPct, float ramUsed, float ramTotal,
                               float downKBps, float upKBps, TimeSpan uptime,
                               float[] cpuSeries, float[] ramSeries, float[] netSeries)
        {
            lock (gate)
            {
                current.CpuPercent = cpu;
                current.RamPercent = ramPct;
                current.RamUsedGb = ramUsed;
                current.RamTotalGb = ramTotal;
                current.NetDownKBps = downKBps;
                current.NetUpKBps = upKBps;
                current.Uptime = uptime;
                current.Valid = true;
                if (cpuSeries != null) Array.Copy(cpuSeries, current.CpuHistory, Math.Min(cpuSeries.Length, current.CpuHistory.Length));
                if (ramSeries != null) Array.Copy(ramSeries, current.RamHistory, Math.Min(ramSeries.Length, current.RamHistory.Length));
                if (netSeries != null) Array.Copy(netSeries, current.NetHistory, Math.Min(netSeries.Length, current.NetHistory.Length));
            }
        }

        private void OnTick(object state)
        {
            if (disposed || !enabled) return;
            if (Interlocked.Exchange(ref polling, 1) != 0) return;
            try
            {
                float cpu = ReadCpu();
                float ramPct, ramUsed, ramTotal;
                ReadMemory(out ramPct, out ramUsed, out ramTotal);
                float downKb, upKb;
                ReadNetwork(out downKb, out upKb);
                TimeSpan up = ReadUptime();

                lock (gate)
                {
                    Push(cpuHist, cpu);
                    Push(ramHist, ramPct);
                    // normalize network throughput on log scale for sparkline (0..100)
                    float totalKb = downKb + upKb;
                    float netNorm = totalKb <= 0.5f ? 0f : (float)(Math.Log10(1.0 + totalKb) / 4.2 * 100.0);
                    if (netNorm > 100f) netNorm = 100f;
                    Push(netHist, netNorm);
                    if (histCount < cpuHist.Length) histCount++;

                    current.CpuPercent = cpu;
                    current.RamPercent = ramPct;
                    current.RamUsedGb = ramUsed;
                    current.RamTotalGb = ramTotal;
                    current.NetDownKBps = downKb;
                    current.NetUpKBps = upKb;
                    current.Uptime = up;
                    current.Valid = true;
                    Array.Copy(cpuHist, current.CpuHistory, cpuHist.Length);
                    Array.Copy(ramHist, current.RamHistory, ramHist.Length);
                    Array.Copy(netHist, current.NetHistory, netHist.Length);
                }
            }
            catch { }
            finally { Interlocked.Exchange(ref polling, 0); }
        }

        private static void Push(float[] arr, float val)
        {
            for (int i = 0; i < arr.Length - 1; i++) arr[i] = arr[i + 1];
            arr[arr.Length - 1] = val;
        }

        private float ReadCpu()
        {
            try
            {
                FILETIME fi, fk, fu;
                if (!GetSystemTimes(out fi, out fk, out fu)) return current.CpuPercent;
                ulong idle = fi.ToUInt64();
                ulong kernel = fk.ToUInt64();
                ulong user = fu.ToUInt64();
                if (!hasPrevCpu)
                {
                    prevIdle = idle; prevKernel = kernel; prevUser = user;
                    hasPrevCpu = true;
                    return 0f;
                }
                ulong dIdle = idle - prevIdle;
                ulong dKernel = kernel - prevKernel;
                ulong dUser = user - prevUser;
                prevIdle = idle; prevKernel = kernel; prevUser = user;
                ulong total = dKernel + dUser;
                if (total == 0) return 0f;
                double busy = total > dIdle ? (double)(total - dIdle) / (double)total : 0.0;
                float pct = (float)(busy * 100.0);
                if (pct < 0f) pct = 0f;
                if (pct > 100f) pct = 100f;
                return pct;
            }
            catch { return 0f; }
        }

        private static void ReadMemory(out float pct, out float usedGb, out float totalGb)
        {
            pct = 0f; usedGb = 0f; totalGb = 0f;
            try
            {
                MEMORYSTATUSEX m = new MEMORYSTATUSEX();
                m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref m) && m.ullTotalPhys > 0)
                {
                    const double GB = 1024.0 * 1024.0 * 1024.0;
                    totalGb = (float)(m.ullTotalPhys / GB);
                    usedGb = (float)((m.ullTotalPhys - m.ullAvailPhys) / GB);
                    pct = (float)((m.ullTotalPhys - m.ullAvailPhys) * 100.0 / m.ullTotalPhys);
                }
            }
            catch { }
        }

        private void ReadNetwork(out float downKBps, out float upKBps)
        {
            downKBps = 0f; upKBps = 0f;
            try
            {
                long rx = 0, tx = 0;
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    try
                    {
                        IPv4InterfaceStatistics st = nic.GetIPv4Statistics();
                        rx += st.BytesReceived;
                        tx += st.BytesSent;
                    }
                    catch { }
                }
                DateTime now = DateTime.UtcNow;
                if (hasPrevNet)
                {
                    double dt = (now - prevNetAt).TotalSeconds;
                    if (dt > 0.15)
                    {
                        long dRx = rx - prevRx;
                        long dTx = tx - prevTx;
                        if (dRx < 0) dRx = 0;
                        if (dTx < 0) dTx = 0;
                        downKBps = (float)(dRx / 1024.0 / dt);
                        upKBps = (float)(dTx / 1024.0 / dt);
                    }
                }
                prevRx = rx; prevTx = tx; prevNetAt = now; hasPrevNet = true;
            }
            catch { }
        }

        private static TimeSpan ReadUptime()
        {
            try
            {
                return TimeSpan.FromMilliseconds(GetTickCount64());
            }
            catch
            {
                return TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue);
            }
        }

        public static string FormatRate(float kbps)
        {
            if (kbps >= 1024f) return (kbps / 1024f).ToString("0.0", CultureInfo.InvariantCulture) + " MB/s";
            if (kbps >= 10f) return ((int)Math.Round(kbps)).ToString(CultureInfo.InvariantCulture) + " KB/s";
            return kbps.ToString("0.0", CultureInfo.InvariantCulture) + " KB/s";
        }

        public void Dispose()
        {
            disposed = true;
            try { timer.Dispose(); } catch { }
        }
    }

    // =========================================================================
    //  2. WEATHER SERVICE (Open-Meteo, no API key required)
    // =========================================================================
    internal enum WeatherKind { Clear = 0, PartlyCloudy = 1, Cloudy = 2, Fog = 3, Rain = 4, Snow = 5, Storm = 6 }

    internal sealed class WeatherInfo
    {
        public bool Valid;
        public string City = "Kyiv";
        public float TempC;
        public float FeelsLikeC;
        public float WindKmh;
        public int WmoCode;
        public bool IsDay = true;
        public WeatherKind Kind = WeatherKind.Clear;
        public string Condition = "Clear";
        public DateTime UpdatedAt;
        public string Error;

        public string FormatTemp(bool fahrenheit)
        {
            if (!Valid) return "--°";
            float t = fahrenheit ? (TempC * 9f / 5f + 32f) : TempC;
            return ((int)Math.Round(t)).ToString(CultureInfo.InvariantCulture) + (fahrenheit ? "°F" : "°C");
        }

        public string FormatFeels(bool fahrenheit)
        {
            if (!Valid) return "--";
            float t = fahrenheit ? (FeelsLikeC * 9f / 5f + 32f) : FeelsLikeC;
            return ((int)Math.Round(t)).ToString(CultureInfo.InvariantCulture) + "°";
        }
    }

    internal sealed class WeatherService : IDisposable
    {
        private readonly object gate = new object();
        private readonly System.Threading.Timer timer;
        private bool disposed;
        private int fetching;
        private bool enabled = true;
        private string targetCity = "Kyiv";
        private string cachedGeoCity = "";
        private double cachedLat, cachedLon;
        private string cachedResolvedName = "";
        private WeatherInfo current = new WeatherInfo();

        public event Action Updated;

        public WeatherService(string city, bool isEnabled) : this(city, isEnabled, true) { }

        public WeatherService(string city, bool isEnabled, bool startTimer)
        {
            targetCity = string.IsNullOrEmpty(city) ? "Kyiv" : city.Trim();
            enabled = isEnabled;
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            if (startTimer) timer = new System.Threading.Timer(OnTimer, null, 2500, 20 * 60 * 1000);
        }

        public void Configure(string city, bool isEnabled)
        {
            string norm = string.IsNullOrEmpty(city) ? "Kyiv" : city.Trim();
            bool changed = !string.Equals(norm, targetCity, StringComparison.OrdinalIgnoreCase) || (enabled != isEnabled);
            targetCity = norm;
            enabled = isEnabled;
            if (changed && enabled) RefreshNow();
        }

        public void RefreshNow()
        {
            if (disposed || !enabled) return;
            ThreadPool.QueueUserWorkItem(delegate { Fetch(); });
        }

        public WeatherInfo GetInfo()
        {
            lock (gate)
            {
                WeatherInfo c = new WeatherInfo();
                c.Valid = current.Valid;
                c.City = current.City;
                c.TempC = current.TempC;
                c.FeelsLikeC = current.FeelsLikeC;
                c.WindKmh = current.WindKmh;
                c.WmoCode = current.WmoCode;
                c.IsDay = current.IsDay;
                c.Kind = current.Kind;
                c.Condition = current.Condition;
                c.UpdatedAt = current.UpdatedAt;
                c.Error = current.Error;
                return c;
            }
        }

        public void SetPreview(string city, float tempC, float feelsC, float windKmh, int wmo, bool isDay)
        {
            lock (gate)
            {
                current.Valid = true;
                current.City = city;
                current.TempC = tempC;
                current.FeelsLikeC = feelsC;
                current.WindKmh = windKmh;
                current.WmoCode = wmo;
                current.IsDay = isDay;
                current.Kind = ClassifyWmo(wmo);
                current.Condition = DescribeWmo(wmo);
                current.UpdatedAt = DateTime.Now;
                current.Error = null;
            }
        }

        private void OnTimer(object state)
        {
            if (!disposed && enabled) Fetch();
        }

        private void Fetch()
        {
            if (disposed || !enabled) return;
            if (Interlocked.Exchange(ref fetching, 1) != 0) return;
            try
            {
                string city = targetCity;
                double lat = cachedLat, lon = cachedLon;
                string resolved = cachedResolvedName;

                if (!string.Equals(city, cachedGeoCity, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(resolved))
                {
                    string geoUrl = "https://geocoding-api.open-meteo.com/v1/search?name=" +
                                    Uri.EscapeDataString(city) + "&count=1&language=en&format=json";
                    string geoJson = HttpGet(geoUrl, 6000);
                    double gLat, gLon;
                    if (!TryJsonDouble(geoJson, "latitude", out gLat) || !TryJsonDouble(geoJson, "longitude", out gLon))
                    {
                        SetError("City not found");
                        return;
                    }
                    string gName = TryJsonString(geoJson, "name");
                    lat = gLat; lon = gLon;
                    resolved = string.IsNullOrEmpty(gName) ? city : gName;
                    cachedGeoCity = city;
                    cachedLat = lat;
                    cachedLon = lon;
                    cachedResolvedName = resolved;
                }

                string wxUrl = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:0.####}&longitude={1:0.####}&current=temperature_2m,apparent_temperature,is_day,weather_code,wind_speed_10m",
                    lat, lon);
                string wxJson = HttpGet(wxUrl, 6000);
                int curIdx = wxJson.IndexOf("\"current\"", StringComparison.Ordinal);
                string curBlock = curIdx >= 0 ? wxJson.Substring(curIdx) : wxJson;

                double temp, feels, wind, wmo, isDay;
                if (!TryJsonDouble(curBlock, "temperature_2m", out temp))
                {
                    SetError("Unavailable");
                    return;
                }
                if (!TryJsonDouble(curBlock, "apparent_temperature", out feels)) feels = temp;
                if (!TryJsonDouble(curBlock, "wind_speed_10m", out wind)) wind = 0;
                if (!TryJsonDouble(curBlock, "weather_code", out wmo)) wmo = 0;
                if (!TryJsonDouble(curBlock, "is_day", out isDay)) isDay = 1;

                int code = (int)Math.Round(wmo);
                lock (gate)
                {
                    current.Valid = true;
                    current.City = resolved;
                    current.TempC = (float)temp;
                    current.FeelsLikeC = (float)feels;
                    current.WindKmh = (float)wind;
                    current.WmoCode = code;
                    current.IsDay = isDay >= 0.5;
                    current.Kind = ClassifyWmo(code);
                    current.Condition = DescribeWmo(code);
                    current.UpdatedAt = DateTime.Now;
                    current.Error = null;
                }
                Action cb = Updated;
                if (cb != null) cb();
            }
            catch
            {
                SetError("Offline");
            }
            finally { Interlocked.Exchange(ref fetching, 0); }
        }

        private void SetError(string msg)
        {
            lock (gate) { current.Error = msg; }
        }

        private static string HttpGet(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "DynamicIslandWindows/2.0";
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream st = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static bool TryJsonDouble(string json, string key, out double val)
        {
            val = 0;
            if (string.IsNullOrEmpty(json)) return false;
            string pat = "\"" + key + "\"";
            int idx = json.IndexOf(pat, StringComparison.Ordinal);
            if (idx < 0) return false;
            int col = json.IndexOf(':', idx + pat.Length);
            if (col < 0) return false;
            int p = col + 1;
            while (p < json.Length && (json[p] == ' ' || json[p] == '\t')) p++;
            int start = p;
            while (p < json.Length && (char.IsDigit(json[p]) || json[p] == '-' || json[p] == '+' || json[p] == '.' || json[p] == 'e' || json[p] == 'E'))
                p++;
            if (p <= start) return false;
            return double.TryParse(json.Substring(start, p - start), NumberStyles.Float, CultureInfo.InvariantCulture, out val);
        }

        private static string TryJsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return null;
            string pat = "\"" + key + "\"";
            int idx = json.IndexOf(pat, StringComparison.Ordinal);
            if (idx < 0) return null;
            int col = json.IndexOf(':', idx + pat.Length);
            if (col < 0) return null;
            int q1 = json.IndexOf('"', col + 1);
            if (q1 < 0) return null;
            StringBuilder sb = new StringBuilder();
            for (int i = q1 + 1; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '\\' && i + 1 < json.Length)
                {
                    char nx = json[++i];
                    if (nx == 'n') sb.Append(' ');
                    else if (nx == 'u' && i + 4 < json.Length)
                    {
                        int code;
                        if (int.TryParse(json.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            sb.Append((char)code);
                            i += 4;
                        }
                    }
                    else sb.Append(nx);
                }
                else if (ch == '"') break;
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        public static WeatherKind ClassifyWmo(int code)
        {
            if (code == 0 || code == 1) return WeatherKind.Clear;
            if (code == 2) return WeatherKind.PartlyCloudy;
            if (code == 3) return WeatherKind.Cloudy;
            if (code == 45 || code == 48) return WeatherKind.Fog;
            if ((code >= 71 && code <= 77) || code == 85 || code == 86) return WeatherKind.Snow;
            if (code >= 95) return WeatherKind.Storm;
            return WeatherKind.Rain;
        }

        public static string DescribeWmo(int code)
        {
            switch (ClassifyWmo(code))
            {
                case WeatherKind.Clear: return "Clear";
                case WeatherKind.PartlyCloudy: return "Partly cloudy";
                case WeatherKind.Cloudy: return "Cloudy";
                case WeatherKind.Fog: return "Foggy";
                case WeatherKind.Rain: return "Rain";
                case WeatherKind.Snow: return "Snow";
                case WeatherKind.Storm: return "Storm";
                default: return "Clear";
            }
        }

        public void Dispose()
        {
            disposed = true;
            try { timer.Dispose(); } catch { }
        }
    }

    // =========================================================================
    //  3. FILE DROP SHELF & CLIPBOARD HISTORY
    // =========================================================================
    internal sealed class ShelfItem
    {
        public string FullPath;
        public string Name;
        public string Ext;
        public long SizeBytes;
        public bool IsFolder;
        public DateTime AddedAt;

        public string FormatSize()
        {
            if (IsFolder) return "Folder";
            if (SizeBytes < 1024) return SizeBytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (SizeBytes < 1024 * 1024) return (SizeBytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (SizeBytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
    }

    internal sealed class ClipItem
    {
        public string Text;
        public string Preview;
        public DateTime CopiedAt;
    }

    internal sealed class ShelfManager
    {
        private readonly object gate = new object();
        private readonly List<ShelfItem> files = new List<ShelfItem>();
        private readonly List<ClipItem> clips = new List<ClipItem>();
        private string suppressNextClip = null;

        public const int MaxFiles = 10;
        public const int MaxClips = 12;

        public event Action Changed;

        private static string StorePath
        {
            get
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                return Path.Combine(dir, "shelf.txt");
            }
        }

        public ShelfManager()
        {
            LoadFiles();
        }

        public ShelfItem[] GetFiles()
        {
            lock (gate) { return files.ToArray(); }
        }

        public ClipItem[] GetClips()
        {
            lock (gate) { return clips.ToArray(); }
        }

        public int FileCount { get { lock (gate) { return files.Count; } } }
        public int ClipCount { get { lock (gate) { return clips.Count; } } }

        public bool AddFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            bool isDir = Directory.Exists(path);
            bool isFile = !isDir && File.Exists(path);
            if (!isDir && !isFile) return false;

            ShelfItem item = new ShelfItem();
            item.FullPath = path;
            item.IsFolder = isDir;
            item.Name = Path.GetFileName(path.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(item.Name)) item.Name = path;
            item.Ext = isDir ? "DIR" : (Path.GetExtension(path) ?? "").TrimStart('.').ToUpperInvariant();
            if (item.Ext.Length > 4) item.Ext = item.Ext.Substring(0, 4);
            if (item.Ext.Length == 0) item.Ext = "FILE";
            item.AddedAt = DateTime.Now;
            if (isFile)
            {
                try { item.SizeBytes = new FileInfo(path).Length; } catch { }
            }

            lock (gate)
            {
                for (int i = files.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(files[i].FullPath, path, StringComparison.OrdinalIgnoreCase))
                        files.RemoveAt(i);
                }
                files.Insert(0, item);
                while (files.Count > MaxFiles) files.RemoveAt(files.Count - 1);
            }
            SaveFiles();
            RaiseChanged();
            return true;
        }

        public void RemoveFileAt(int index)
        {
            bool removed = false;
            lock (gate)
            {
                if (index >= 0 && index < files.Count)
                {
                    files.RemoveAt(index);
                    removed = true;
                }
            }
            if (removed) { SaveFiles(); RaiseChanged(); }
        }

        public void ClearFiles()
        {
            lock (gate) { files.Clear(); }
            SaveFiles();
            RaiseChanged();
        }

        public void OpenFileAt(int index)
        {
            string path = null;
            lock (gate)
            {
                if (index >= 0 && index < files.Count) path = files[index].FullPath;
            }
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }

        public void CopyFilePathAt(int index)
        {
            string path = null;
            lock (gate)
            {
                if (index >= 0 && index < files.Count) path = files[index].FullPath;
            }
            if (string.IsNullOrEmpty(path)) return;
            SetClipboardTextSafe(path);
        }

        public void RecordClipboardText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) return;
            if (trimmed.Length > 4000) trimmed = trimmed.Substring(0, 4000);

            lock (gate)
            {
                if (suppressNextClip != null && string.Equals(suppressNextClip, trimmed, StringComparison.Ordinal))
                {
                    suppressNextClip = null;
                    return;
                }
                if (clips.Count > 0 && string.Equals(clips[0].Text, trimmed, StringComparison.Ordinal))
                    return;
                for (int i = clips.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(clips[i].Text, trimmed, StringComparison.Ordinal))
                        clips.RemoveAt(i);
                }
                ClipItem ci = new ClipItem();
                ci.Text = trimmed;
                ci.Preview = trimmed.Replace('\r', ' ').Replace('\n', ' ');
                while (ci.Preview.IndexOf("  ", StringComparison.Ordinal) >= 0)
                    ci.Preview = ci.Preview.Replace("  ", " ");
                if (ci.Preview.Length > 64) ci.Preview = ci.Preview.Substring(0, 61) + "...";
                ci.CopiedAt = DateTime.Now;
                clips.Insert(0, ci);
                while (clips.Count > MaxClips) clips.RemoveAt(clips.Count - 1);
            }
            RaiseChanged();
        }

        public bool CopyClipAt(int index)
        {
            string text = null;
            lock (gate)
            {
                if (index >= 0 && index < clips.Count)
                {
                    text = clips[index].Text;
                    suppressNextClip = text;
                }
            }
            if (text == null) return false;
            return SetClipboardTextSafe(text);
        }

        public void ClearClips()
        {
            lock (gate) { clips.Clear(); }
            RaiseChanged();
        }

        public void SetPreviewData(ShelfItem[] previewFiles, ClipItem[] previewClips)
        {
            lock (gate)
            {
                files.Clear();
                if (previewFiles != null) files.AddRange(previewFiles);
                clips.Clear();
                if (previewClips != null) clips.AddRange(previewClips);
            }
        }

        private static bool SetClipboardTextSafe(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch { return false; }
        }

        private void LoadFiles()
        {
            try
            {
                if (!File.Exists(StorePath)) return;
                foreach (string line in File.ReadAllLines(StorePath))
                {
                    string p = line.Trim();
                    if (p.Length > 0 && (File.Exists(p) || Directory.Exists(p)))
                        AddFileNoSave(p);
                }
            }
            catch { }
        }

        private void AddFileNoSave(string path)
        {
            bool isDir = Directory.Exists(path);
            ShelfItem item = new ShelfItem();
            item.FullPath = path;
            item.IsFolder = isDir;
            item.Name = Path.GetFileName(path.TrimEnd('\\', '/'));
            item.Ext = isDir ? "DIR" : (Path.GetExtension(path) ?? "").TrimStart('.').ToUpperInvariant();
            if (item.Ext.Length > 4) item.Ext = item.Ext.Substring(0, 4);
            if (item.Ext.Length == 0) item.Ext = "FILE";
            item.AddedAt = DateTime.Now;
            if (!isDir) { try { item.SizeBytes = new FileInfo(path).Length; } catch { } }
            lock (gate)
            {
                if (files.Count < MaxFiles) files.Add(item);
            }
        }

        private void SaveFiles()
        {
            try
            {
                ShelfItem[] snap = GetFiles();
                using (StreamWriter w = new StreamWriter(StorePath, false))
                {
                    for (int i = 0; i < snap.Length; i++) w.WriteLine(snap[i].FullPath);
                }
            }
            catch { }
        }

        private void RaiseChanged()
        {
            Action cb = Changed;
            if (cb != null) cb();
        }
    }

    // =========================================================================
    //  4. POMODORO CONTROLLER
    // =========================================================================
    internal enum PomodoroPhase { Idle = 0, Work = 1, Break = 2 }

    internal sealed class PomodoroController
    {
        public PomodoroPhase Phase = PomodoroPhase.Idle;
        public bool Running;
        public int CompletedSessions;
        public int WorkMinutes = 25;
        public int BreakMinutes = 5;

        private TimeSpan total = TimeSpan.FromMinutes(25);
        private TimeSpan baseElapsed = TimeSpan.Zero;
        private DateTime startedAt;

        public event Action<PomodoroPhase> PhaseCompleted;

        public void Configure(int workMin, int breakMin)
        {
            WorkMinutes = Settings.ClampRange(workMin, 5, 90);
            BreakMinutes = Settings.ClampRange(breakMin, 1, 30);
            if (Phase == PomodoroPhase.Idle)
            {
                total = TimeSpan.FromMinutes(WorkMinutes);
                baseElapsed = TimeSpan.Zero;
            }
        }

        public TimeSpan TotalDuration { get { return total; } }

        public TimeSpan Remaining
        {
            get
            {
                TimeSpan el = baseElapsed;
                if (Running)
                {
                    TimeSpan d = DateTime.UtcNow - startedAt;
                    if (d > TimeSpan.Zero) el += d;
                }
                TimeSpan rem = total - el;
                return rem > TimeSpan.Zero ? rem : TimeSpan.Zero;
            }
        }

        public float Progress
        {
            get
            {
                if (total.TotalSeconds <= 0.1) return 0f;
                float p = (float)(1.0 - Remaining.TotalSeconds / total.TotalSeconds);
                if (p < 0f) p = 0f;
                if (p > 1f) p = 1f;
                return p;
            }
        }

        public void StartOrToggle()
        {
            if (Phase == PomodoroPhase.Idle)
            {
                Phase = PomodoroPhase.Work;
                total = TimeSpan.FromMinutes(WorkMinutes);
                baseElapsed = TimeSpan.Zero;
                startedAt = DateTime.UtcNow;
                Running = true;
                return;
            }
            if (Running)
            {
                TimeSpan d = DateTime.UtcNow - startedAt;
                if (d > TimeSpan.Zero) baseElapsed += d;
                Running = false;
            }
            else
            {
                startedAt = DateTime.UtcNow;
                Running = true;
            }
        }

        public void Reset()
        {
            Phase = PomodoroPhase.Idle;
            Running = false;
            total = TimeSpan.FromMinutes(WorkMinutes);
            baseElapsed = TimeSpan.Zero;
        }

        public void SkipPhase()
        {
            if (Phase == PomodoroPhase.Work)
            {
                CompletedSessions++;
                Phase = PomodoroPhase.Break;
                total = TimeSpan.FromMinutes(BreakMinutes);
            }
            else
            {
                Phase = PomodoroPhase.Work;
                total = TimeSpan.FromMinutes(WorkMinutes);
            }
            baseElapsed = TimeSpan.Zero;
            startedAt = DateTime.UtcNow;
            Running = true;
        }

        public void Tick()
        {
            if (!Running || Phase == PomodoroPhase.Idle) return;
            if (Remaining <= TimeSpan.Zero)
            {
                PomodoroPhase finished = Phase;
                if (finished == PomodoroPhase.Work)
                {
                    CompletedSessions++;
                    Phase = PomodoroPhase.Break;
                    total = TimeSpan.FromMinutes(BreakMinutes);
                }
                else
                {
                    Phase = PomodoroPhase.Work;
                    total = TimeSpan.FromMinutes(WorkMinutes);
                }
                baseElapsed = TimeSpan.Zero;
                Running = false;
                Action<PomodoroPhase> cb = PhaseCompleted;
                if (cb != null) cb(finished);
            }
        }

        public void SetPreview(PomodoroPhase phase, bool running, TimeSpan rem, TimeSpan tot, int sessions)
        {
            Phase = phase;
            Running = running;
            total = tot;
            baseElapsed = tot - rem;
            if (baseElapsed < TimeSpan.Zero) baseElapsed = TimeSpan.Zero;
            startedAt = DateTime.UtcNow;
            CompletedSessions = sessions;
        }
    }

    // =========================================================================
    //  5. SOUND EFFECTS (pure in-memory synthesized PCM WAV chimes)
    // =========================================================================
    internal enum SoundKind { Toggle = 0, Notify = 1, TimerDone = 2, Drop = 3 }

    internal static class SoundEffects
    {
        private static readonly byte[] wavToggle = SynthChime(new double[] { 660.0 }, 0.055, 0.14);
        private static readonly byte[] wavNotify = SynthChime(new double[] { 587.33, 880.0 }, 0.11, 0.20);
        private static readonly byte[] wavTimer = SynthChime(new double[] { 523.25, 659.25, 783.99, 1046.5 }, 0.14, 0.24);
        private static readonly byte[] wavDrop = SynthChime(new double[] { 440.0, 659.25 }, 0.08, 0.18);

        public static void Play(SoundKind kind, bool enabled, bool dndActive)
        {
            if (!enabled) return;
            if (dndActive && kind != SoundKind.TimerDone) return;
            byte[] data;
            switch (kind)
            {
                case SoundKind.Toggle: data = wavToggle; break;
                case SoundKind.TimerDone: data = wavTimer; break;
                case SoundKind.Drop: data = wavDrop; break;
                default: data = wavNotify; break;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(data, false))
                    using (SoundPlayer sp = new SoundPlayer(ms))
                    {
                        sp.PlaySync();
                    }
                }
                catch { }
            });
        }

        private static byte[] SynthChime(double[] freqs, double noteSec, double amp)
        {
            const int sr = 22050;
            int samplesPerNote = (int)(sr * noteSec);
            int totalSamples = samplesPerNote * freqs.Length;
            int dataBytes = totalSamples * 2;
            using (MemoryStream ms = new MemoryStream(44 + dataBytes))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);   // PCM
                bw.Write((short)1);   // Mono
                bw.Write(sr);
                bw.Write(sr * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);

                for (int n = 0; n < freqs.Length; n++)
                {
                    double f = freqs[n];
                    for (int i = 0; i < samplesPerNote; i++)
                    {
                        double t = (double)i / sr;
                        double u = (double)i / samplesPerNote;
                        double attack = u < 0.08 ? (u / 0.08) : 1.0;
                        double decay = Math.Pow(1.0 - u, 1.8);
                        double env = attack * decay;
                        // soft fundamental + warm 2nd harmonic
                        double s = (Math.Sin(2.0 * Math.PI * f * t) * 0.82 +
                                    Math.Sin(4.0 * Math.PI * f * t) * 0.18) * env * amp;
                        short pcm = (short)Math.Max(-32767, Math.Min(32767, (int)(s * 32767.0)));
                        bw.Write(pcm);
                    }
                }
                return ms.ToArray();
            }
        }
    }

    // =========================================================================
    //  6. QUICK ACTIONS & HOTKEY PARSER
    // =========================================================================
    internal static class QuickActions
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool LockWorkStation();

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public static void LockScreen()
        {
            try { LockWorkStation(); } catch { }
        }

        public static string CaptureScreen(Rectangle bounds)
        {
            try
            {
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    bounds = Screen.PrimaryScreen.Bounds;

                using (Bitmap bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                    try { Clipboard.SetImage(bmp); } catch { }

                    string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                    if (string.IsNullOrEmpty(pics)) pics = Path.GetTempPath();
                    string dir = Path.Combine(pics, "Screenshots");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    string name = "Island_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".png";
                    string full = Path.Combine(dir, name);
                    bmp.Save(full, ImageFormat.Png);
                    return full;
                }
            }
            catch { return null; }
        }

        public static bool ParseHotkey(string spec, out uint modifiers, out uint vk)
        {
            modifiers = MOD_NOREPEAT;
            vk = 0;
            if (string.IsNullOrEmpty(spec)) return false;
            string[] parts = spec.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().ToUpperInvariant();
                if (p.Length == 0) continue;
                if (p == "ALT") modifiers |= MOD_ALT;
                else if (p == "CTRL" || p == "CONTROL") modifiers |= MOD_CONTROL;
                else if (p == "SHIFT") modifiers |= MOD_SHIFT;
                else if (p == "WIN" || p == "SUPER") modifiers |= MOD_WIN;
                else
                {
                    if (p.Length == 1 && ((p[0] >= 'A' && p[0] <= 'Z') || (p[0] >= '0' && p[0] <= '9')))
                    {
                        vk = (uint)p[0];
                    }
                    else if (p == "SPACE") vk = (uint)Keys.Space;
                    else if (p == "TAB") vk = (uint)Keys.Tab;
                    else if (p == "ENTER") vk = (uint)Keys.Enter;
                    else if (p.StartsWith("F") && p.Length >= 2)
                    {
                        int fn;
                        if (int.TryParse(p.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out fn) && fn >= 1 && fn <= 12)
                            vk = (uint)(Keys.F1 + fn - 1);
                    }
                }
            }
            return vk != 0 && (modifiers & (MOD_ALT | MOD_CONTROL | MOD_SHIFT | MOD_WIN)) != 0;
        }
    }

    // =========================================================================
    //  7. QUICK NOTES & CHECKLIST (persisted to notes.txt)
    // =========================================================================
    internal sealed class NoteTodo
    {
        public string Text;
        public bool Done;
    }

    internal sealed class NotesManager
    {
        private readonly object gate = new object();
        private readonly List<NoteTodo> todos = new List<NoteTodo>();
        private string stickyText = "Write quick notes in Studio or via CLI:\nDynamicIsland.exe note add \"Task\"";

        public const int MaxTodos = 12;
        public event Action Changed;

        private static string StorePath
        {
            get
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                return Path.Combine(dir, "notes.txt");
            }
        }

        public NotesManager()
        {
            Load();
        }

        public NoteTodo[] GetTodos()
        {
            lock (gate)
            {
                NoteTodo[] arr = new NoteTodo[todos.Count];
                for (int i = 0; i < todos.Count; i++)
                    arr[i] = new NoteTodo { Text = todos[i].Text, Done = todos[i].Done };
                return arr;
            }
        }

        public string StickyNote
        {
            get { lock (gate) { return stickyText; } }
            set
            {
                lock (gate) { stickyText = value ?? ""; }
                Save();
                RaiseChanged();
            }
        }

        public int Count
        {
            get { lock (gate) return todos.Count; }
        }

        public int PendingCount
        {
            get
            {
                lock (gate)
                {
                    int c = 0;
                    for (int i = 0; i < todos.Count; i++) if (!todos[i].Done) c++;
                    return c;
                }
            }
        }

        public void AddTodo(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            string t = text.Trim();
            if (t.Length == 0) return;
            lock (gate)
            {
                todos.Insert(0, new NoteTodo { Text = t, Done = false });
                while (todos.Count > MaxTodos) todos.RemoveAt(todos.Count - 1);
            }
            Save();
            RaiseChanged();
        }

        public void ToggleTodo(int index)
        {
            bool changed = false;
            lock (gate)
            {
                if (index >= 0 && index < todos.Count)
                {
                    todos[index].Done = !todos[index].Done;
                    changed = true;
                }
            }
            if (changed) { Save(); RaiseChanged(); }
        }

        public void RemoveTodo(int index)
        {
            bool changed = false;
            lock (gate)
            {
                if (index >= 0 && index < todos.Count)
                {
                    todos.RemoveAt(index);
                    changed = true;
                }
            }
            if (changed) { Save(); RaiseChanged(); }
        }

        public void ClearDone()
        {
            bool changed = false;
            lock (gate)
            {
                for (int i = todos.Count - 1; i >= 0; i--)
                {
                    if (todos[i].Done) { todos.RemoveAt(i); changed = true; }
                }
            }
            if (changed) { Save(); RaiseChanged(); }
        }

        public void SetPreviewData(NoteTodo[] items, string sticky)
        {
            lock (gate)
            {
                todos.Clear();
                if (items != null) todos.AddRange(items);
                stickyText = sticky ?? "";
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(StorePath))
                {
                    lock (gate)
                    {
                        todos.Add(new NoteTodo { Text = "Try Material You themes in Studio", Done = false });
                        todos.Add(new NoteTodo { Text = "Drag & drop files onto Shelf", Done = false });
                        todos.Add(new NoteTodo { Text = "Customize Idle pill style", Done = true });
                    }
                    return;
                }
                StringBuilder sticky = new StringBuilder();
                bool inSticky = false;
                lock (gate)
                {
                    todos.Clear();
                    foreach (string raw in File.ReadAllLines(StorePath))
                    {
                        if (raw == "---STICKY---") { inSticky = true; continue; }
                        if (inSticky)
                        {
                            if (sticky.Length > 0) sticky.Append("\n");
                            sticky.Append(raw);
                        }
                        else if (raw.StartsWith("[x] ") || raw.StartsWith("[X] "))
                        {
                            todos.Add(new NoteTodo { Done = true, Text = raw.Substring(4) });
                        }
                        else if (raw.StartsWith("[ ] "))
                        {
                            todos.Add(new NoteTodo { Done = false, Text = raw.Substring(4) });
                        }
                    }
                    stickyText = sticky.ToString();
                }
            }
            catch { }
        }

        private void Save()
        {
            try
            {
                NoteTodo[] snap = GetTodos();
                string st = StickyNote;
                using (StreamWriter w = new StreamWriter(StorePath, false))
                {
                    for (int i = 0; i < snap.Length; i++)
                        w.WriteLine((snap[i].Done ? "[x] " : "[ ] ") + snap[i].Text);
                    w.WriteLine("---STICKY---");
                    w.Write(st);
                }
            }
            catch { }
        }

        private void RaiseChanged()
        {
            Action cb = Changed;
            if (cb != null) cb();
        }
    }

    // =========================================================================
    //  8. KEEP AWAKE / CAFFEINE SERVICE (Win32 SetThreadExecutionState)
    // =========================================================================
    internal sealed class KeepAwakeService : IDisposable
    {
        private const uint ES_CONTINUOUS = 0x80000000u;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001u;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002u;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SetThreadExecutionState(uint esFlags);

        private bool active;

        public bool Active { get { return active; } }

        public void SetEnabled(bool enable)
        {
            active = enable;
            try
            {
                if (enable)
                    SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
                else
                    SetThreadExecutionState(ES_CONTINUOUS);
            }
            catch { }
        }

        public void Dispose()
        {
            if (active) SetEnabled(false);
        }
    }
}

