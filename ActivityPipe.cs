// ============================================================================
//  ActivityPipe - lets any process drive the island's live activities.
//
//  A named pipe ("DynamicIsland.Activity") accepts one text command per line.
//  Two ways in:
//     1. a companion app / script connects and writes a line
//     2. run the exe again with an argument, e.g.
//            DynamicIsland.exe stopwatch start
//            DynamicIsland.exe timer 10m
//            DynamicIsland.exe alarm 07:30
//            DynamicIsland.exe notify "Build done" "3 tests failed"
//        The second instance forwards the line to the running island and exits.
//
//  Grammar (case-insensitive, extra spaces ignored):
//     stopwatch start | stop | pause | toggle | reset
//     timer <duration>        e.g. 10m, 90s, 1h30m, 5
//     timer pause | resume | reset | +10m | dismiss
//     alarm <HH:mm>           e.g. 07:30
//     alarm snooze | dismiss
//     notify "<title>" ["<body>"]
//     clear
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace DynamicIsland
{
    internal static class ActivityGrammar
    {
        /// <summary>Parses "90", "90s", "10m", "1h30m", "00:90"? -> a duration.</summary>
        public static bool TryDuration(string text, out TimeSpan value)
        {
            value = TimeSpan.Zero;
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Trim().ToLowerInvariant();
            if (s.Length == 0) return false;

            // hh:mm[:ss]
            if (s.IndexOf(':') > 0)
            {
                string[] parts = s.Split(':');
                if (parts.Length < 2 || parts.Length > 3) return false;
                int h, m, sec = 0;
                if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out h)) return false;
                if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out m)) return false;
                if (parts.Length == 3 && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out sec)) return false;
                if (h < 0 || m < 0 || sec < 0 || h > 9999) return false;
                try
                {
                    value = new TimeSpan(h, m, sec);
                    return value > TimeSpan.Zero;
                }
                catch (OverflowException) { return false; }
            }

            // sequences like 1h30m or 45s or 10
            double total = 0;
            int i = 0;
            bool any = false;
            while (i < s.Length)
            {
                int start = i;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                if (i == start) return false;
                double n;
                if (!double.TryParse(s.Substring(start, i - start), NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out n)) return false;
                if (double.IsNaN(n) || double.IsInfinity(n) || n < 0) return false;
                char unit = i < s.Length ? s[i] : 's';
                if (char.IsLetter(unit)) i++;
                switch (unit)
                {
                    case 'h': total += n * 3600; break;
                    case 'm': total += n * 60; break;
                    case 's': total += n; break;
                    default: return false;
                }
                any = true;
            }
            if (!any || total <= 0 || double.IsNaN(total) || double.IsInfinity(total) || total > 86400.0 * 365.0)
                return false;
            try
            {
                value = TimeSpan.FromSeconds(total);
                return value > TimeSpan.Zero;
            }
            catch (OverflowException) { return false; }
        }

        /// <summary>Parses "7:30" or "07:30:15" into a time of day.</summary>
        public static bool TryTimeOfDay(string text, out TimeSpan value)
        {
            value = TimeSpan.Zero;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Trim().Split(':');
            if (parts.Length < 2 || parts.Length > 3) return false;
            int h, m, s = 0;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out h)) return false;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out m)) return false;
            if (parts.Length == 3 && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out s)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59 || s < 0 || s > 59) return false;
            value = new TimeSpan(h, m, s);
            return true;
        }

        /// <summary>Remaining time until the next occurrence of a time of day.</summary>
        public static TimeSpan UntilNext(TimeSpan timeOfDay)
        {
            DateTime now = DateTime.Now;
            DateTime target = now.Date.Add(timeOfDay);
            if (target <= now) target = target.AddDays(1);
            return target - now;
        }
    }

    internal sealed class ActivityPipe : IDisposable
    {
        public const string PipeName = "DynamicIsland.Activity";

        private readonly Action<string> sink;        // called with a raw line; caller marshals to UI
        private readonly ManualResetEvent stopEvent = new ManualResetEvent(false);
        private readonly object serverGate = new object();
        private NamedPipeServerStream activeServer;
        private Thread thread;
        private volatile bool running;

        public ActivityPipe(ActivityManager manager, Action<string> uiSink)
        {
            sink = uiSink;
        }

        public void Start()
        {
            running = true;
            stopEvent.Reset();
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "ActivityPipe";
            thread.Start();
        }

        private void Loop()
        {
            WaitHandle[] waits = new WaitHandle[2];
            waits[0] = stopEvent;

            while (running)
            {
                NamedPipeServerStream server = null;
                try
                {
                    server = new NamedPipeServerStream(PipeName, PipeDirection.InOut,
                        4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    lock (serverGate) activeServer = server;

                    IAsyncResult connAr = server.BeginWaitForConnection(null, null);
                    waits[1] = connAr.AsyncWaitHandle;
                    int idx = WaitHandle.WaitAny(waits);
                    if (idx == 0 || !running) break;
                    server.EndWaitForConnection(connAr);

                    string line = ReadLineWithTimeout(server, 2000);
                    if (!string.IsNullOrEmpty(line))
                    {
                        // hand off to the caller (which marshals to the UI thread); reply immediately
                        Action<string> h = sink;
                        if (h != null) { try { h(line.Trim()); } catch { } }
                        try
                        {
                            byte[] ok = Encoding.UTF8.GetBytes("ok\n");
                            server.Write(ok, 0, ok.Length);
                            server.Flush();
                        }
                        catch { }
                    }
                }
                catch
                {
                    if (!running) break;
                    stopEvent.WaitOne(200);
                }
                finally
                {
                    lock (serverGate) { if (ReferenceEquals(activeServer, server)) activeServer = null; }
                    try { if (server != null) server.Dispose(); } catch { }
                }
            }
        }

        private string ReadLineWithTimeout(NamedPipeServerStream server, int timeoutMs)
        {
            byte[] buf = new byte[1024];
            using (MemoryStream ms = new MemoryStream())
            {
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                WaitHandle[] waits = new WaitHandle[2];
                waits[0] = stopEvent;

                while (running && ms.Length < 4096)
                {
                    int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) break;

                    IAsyncResult ar = server.BeginRead(buf, 0, buf.Length, null, null);
                    waits[1] = ar.AsyncWaitHandle;
                    int idx = WaitHandle.WaitAny(waits, left);
                    if (idx != 1) break;

                    int n = server.EndRead(ar);
                    if (n <= 0) break;

                    int nl = Array.IndexOf<byte>(buf, (byte)'\n', 0, n);
                    if (nl >= 0)
                    {
                        ms.Write(buf, 0, nl);
                        break;
                    }
                    ms.Write(buf, 0, n);
                }
                if (ms.Length == 0) return null;
                return Encoding.UTF8.GetString(ms.ToArray()).TrimEnd('\r');
            }
        }

        /// <summary>
        /// Sends one command to a running island. Returns false when nothing is
        /// listening, so the caller can fall back to starting normally.
        /// </summary>
        public static bool TrySend(string command, int timeoutMs)
        {
            try
            {
                using (NamedPipeClientStream client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
                {
                    client.Connect(timeoutMs);
                    byte[] data = Encoding.UTF8.GetBytes(command + "\n");
                    client.Write(data, 0, data.Length);
                    client.Flush();
                    // read the acknowledgement so the server finishes the exchange
                    try { client.ReadTimeout = timeoutMs; } catch { }
                    byte[] buf = new byte[16];
                    try { client.Read(buf, 0, buf.Length); } catch { }
                    return true;
                }
            }
            catch { return false; }
        }

        public void Dispose()
        {
            running = false;
            try { stopEvent.Set(); } catch { }
            NamedPipeServerStream s;
            lock (serverGate) { s = activeServer; activeServer = null; }
            try { if (s != null) s.Dispose(); } catch { }
            try { if (thread != null) thread.Join(500); } catch { }
            try { stopEvent.Close(); } catch { }
        }
    }
}
