// ============================================================================
//  DIslandSetup - Simple Material You installer & uninstaller for D|Island.
//  Zero external dependencies, strict C# 5 (.NET Framework 4.x).
//  - Embeds compressed DynamicIsland.exe + DIsland.ico as managed resources.
//  - Installs to %LOCALAPPDATA%\DIsland (no UAC elevation required).
//  - Creates Desktop & Start Menu shortcuts with the Material You pill icon.
//  - Registers D|Island in Windows Control Panel / Apps & Features
//    (HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\DIsland).
//  - Copies itself as Uninstall.exe for clean 1-click removal from Windows.
// ============================================================================
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DIslandInstaller
{
    internal static class SetupConfig
    {
        public const string DisplayName = "D|Island";
        // Unicode U+2502 looks identical to '|' while remaining 100% legal in Windows filenames
        public const string ShortcutName = "D\u2502Island";
        public const string StudioShortcutName = "D\u2502Island Studio";
        public const string AppVersion = "2.1.0";
        public const string Publisher = "D|Island";
        public const string InstallFolderName = "DIsland";
        public const string ExeName = "DynamicIsland.exe";
        public const string IconName = "DIsland.ico";
        public const string UninstallerName = "Uninstall.exe";
        public const string RunValueName = "DynamicIsland";
        public const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DIsland";
        public const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string PayloadResource = "DIsland.Payload.gz";
        public const string IconResource = "DIsland.AppIcon.ico";

        public static string InstallDir
        {
            get
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(localApp, InstallFolderName);
            }
        }
    }

    internal static class SetupLogic
    {
        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private const int SHCNE_ASSOCCHANGED = 0x08000000;

        public static void StopRunningApp()
        {
            try
            {
                Process[] list = Process.GetProcessesByName("DynamicIsland");
                for (int i = 0; i < list.Length; i++)
                {
                    try { list[i].Kill(); list[i].WaitForExit(1500); }
                    catch { }
                    finally { list[i].Dispose(); }
                }
                if (list.Length > 0) Thread.Sleep(300);
            }
            catch { }
        }

        public static void CreateShortcut(string linkPath, string targetPath, string workingDir,
            string arguments, string description, string iconPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("WScript.Shell unavailable");
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
                Type scType = sc.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workingDir });
                if (!string.IsNullOrEmpty(arguments))
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { arguments });
                if (!string.IsNullOrEmpty(description))
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
                if (!string.IsNullOrEmpty(iconPath))
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { iconPath + ",0" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                try { Marshal.FinalReleaseComObject(sc); } catch { }
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }

        private static void ExtractResource(string resName, string destPath, bool gunzip)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream src = asm.GetManifestResourceStream(resName))
            {
                if (src == null) throw new FileNotFoundException("Embedded resource missing: " + resName);
                using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (gunzip)
                    {
                        using (GZipStream gz = new GZipStream(src, CompressionMode.Decompress))
                            gz.CopyTo(dst);
                    }
                    else
                    {
                        src.CopyTo(dst);
                    }
                }
            }
        }

        public static void Install(bool createDesktopShortcut, bool enableAutoStart, bool launchAfter)
        {
            StopRunningApp();

            string dir = SetupConfig.InstallDir;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string exePath = Path.Combine(dir, SetupConfig.ExeName);
            string icoPath = Path.Combine(dir, SetupConfig.IconName);
            string uninstPath = Path.Combine(dir, SetupConfig.UninstallerName);

            ExtractResource(SetupConfig.PayloadResource, exePath, true);
            ExtractResource(SetupConfig.IconResource, icoPath, false);

            // Copy self as Uninstall.exe so Windows Control Panel can uninstall cleanly
            string selfPath = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstPath), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(selfPath, uninstPath, true);
            }

            // Desktop shortcut (single clean Material You pill icon)
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string desktopLink = Path.Combine(desktop, SetupConfig.ShortcutName + ".lnk");
            if (createDesktopShortcut)
            {
                CreateShortcut(desktopLink, exePath, dir, "",
                    "D|Island — Material You Dynamic Island for Windows 11", icoPath);
            }

            // Start Menu shortcuts (D|Island + D|Island Studio)
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            CreateShortcut(Path.Combine(programs, SetupConfig.ShortcutName + ".lnk"), exePath, dir, "",
                "D|Island — Material You Dynamic Island for Windows 11", icoPath);
            CreateShortcut(Path.Combine(programs, SetupConfig.StudioShortcutName + ".lnk"), exePath, dir, "--settings",
                "D|Island Studio — настройки и кастомизация", icoPath);

            // Autostart (HKCU\...\Run)
            using (RegistryKey runKey = Registry.CurrentUser.CreateSubKey(SetupConfig.RunRegPath))
            {
                if (runKey != null)
                {
                    if (enableAutoStart)
                        runKey.SetValue(SetupConfig.RunValueName, "\"" + exePath + "\"");
                    else
                        runKey.DeleteValue(SetupConfig.RunValueName, false);
                }
            }

            // Control Panel / Windows 11 Apps & Features Uninstall registration
            int sizeKb = 400;
            try
            {
                long bytes = new FileInfo(exePath).Length + new FileInfo(icoPath).Length + new FileInfo(uninstPath).Length;
                sizeKb = Math.Max(100, (int)(bytes / 1024L));
            }
            catch { }

            using (RegistryKey uKey = Registry.CurrentUser.CreateSubKey(SetupConfig.UninstallRegPath))
            {
                if (uKey != null)
                {
                    uKey.SetValue("DisplayName", SetupConfig.DisplayName, RegistryValueKind.String);
                    uKey.SetValue("DisplayVersion", SetupConfig.AppVersion, RegistryValueKind.String);
                    uKey.SetValue("Publisher", SetupConfig.Publisher, RegistryValueKind.String);
                    uKey.SetValue("DisplayIcon", icoPath, RegistryValueKind.String);
                    uKey.SetValue("InstallLocation", dir, RegistryValueKind.String);
                    uKey.SetValue("UninstallString", "\"" + uninstPath + "\" --uninstall", RegistryValueKind.String);
                    uKey.SetValue("QuietUninstallString", "\"" + uninstPath + "\" --uninstall --silent", RegistryValueKind.String);
                    uKey.SetValue("URLInfoAbout", "https://github.com/Maksik4038/dynamic-island-windows", RegistryValueKind.String);
                    uKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    uKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    uKey.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
                }
            }

            try { SHChangeNotify(SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero); } catch { }

            if (launchAfter)
            {
                ProcessStartInfo psi = new ProcessStartInfo(exePath);
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
        }

        private static void SafeDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        public static void Uninstall(bool removeUserData)
        {
            StopRunningApp();

            // Remove autostart entries
            try
            {
                using (RegistryKey runKey = Registry.CurrentUser.OpenSubKey(SetupConfig.RunRegPath, true))
                {
                    if (runKey != null)
                    {
                        runKey.DeleteValue(SetupConfig.RunValueName, false);
                        runKey.DeleteValue("DIsland", false);
                    }
                }
            }
            catch { }

            // Remove Control Panel Uninstall entry
            try { Registry.CurrentUser.DeleteSubKeyTree(SetupConfig.UninstallRegPath, false); } catch { }

            // Remove Desktop & Start Menu shortcuts (new and legacy names)
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string[] links = new string[]
            {
                Path.Combine(desktop, SetupConfig.ShortcutName + ".lnk"),
                Path.Combine(desktop, SetupConfig.StudioShortcutName + ".lnk"),
                Path.Combine(desktop, "Dynamic Island.lnk"),
                Path.Combine(desktop, "Dynamic Island Studio.lnk"),
                Path.Combine(programs, SetupConfig.ShortcutName + ".lnk"),
                Path.Combine(programs, SetupConfig.StudioShortcutName + ".lnk"),
                Path.Combine(programs, "Dynamic Island.lnk"),
                Path.Combine(programs, "Dynamic Island Studio.lnk")
            };
            for (int i = 0; i < links.Length; i++) SafeDelete(links[i]);

            string dir = SetupConfig.InstallDir;
            if (Directory.Exists(dir))
            {
                SafeDelete(Path.Combine(dir, SetupConfig.ExeName));
                SafeDelete(Path.Combine(dir, SetupConfig.IconName));
                SafeDelete(Path.Combine(dir, "island-status.txt"));
                SafeDelete(Path.Combine(dir, "island-error.log"));
                if (removeUserData)
                {
                    SafeDelete(Path.Combine(dir, "settings.ini"));
                    SafeDelete(Path.Combine(dir, "notes.txt"));
                }
                string shotsDir = Path.Combine(dir, "shots");
                try { if (Directory.Exists(shotsDir)) Directory.Delete(shotsDir, true); } catch { }

                // Schedule delayed removal of Uninstall.exe & folder after process exits
                string selfPath = Path.GetFullPath(Application.ExecutablePath);
                string uninstPath = Path.GetFullPath(Path.Combine(dir, SetupConfig.UninstallerName));
                if (string.Equals(selfPath, uninstPath, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        string cmdArgs = removeUserData
                            ? "/C ping 127.0.0.1 -n 3 >NUL & del /F /Q \"" + uninstPath + "\" & rmdir /S /Q \"" + dir + "\""
                            : "/C ping 127.0.0.1 -n 3 >NUL & del /F /Q \"" + uninstPath + "\" & rmdir \"" + dir + "\"";
                        ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmdArgs);
                        psi.WindowStyle = ProcessWindowStyle.Hidden;
                        psi.CreateNoWindow = true;
                        psi.UseShellExecute = false;
                        Process.Start(psi);
                    }
                    catch { }
                }
                else
                {
                    SafeDelete(uninstPath);
                    if (removeUserData)
                    {
                        try { Directory.Delete(dir, true); } catch { }
                    }
                }
            }

            try { SHChangeNotify(SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero); } catch { }
        }
    }

    // ==================================================== Custom Material You UI
    internal static class DrawKit
    {
        public static readonly Color BgLowest = Color.FromArgb(255, 16, 19, 28);
        public static readonly Color BgCard = Color.FromArgb(255, 25, 29, 43);
        public static readonly Color BgHigh = Color.FromArgb(255, 34, 40, 58);
        public static readonly Color Outline = Color.FromArgb(255, 68, 76, 104);
        public static readonly Color Primary = Color.FromArgb(255, 168, 199, 250);
        public static readonly Color OnPrimary = Color.FromArgb(255, 14, 34, 68);
        public static readonly Color Tertiary = Color.FromArgb(255, 208, 188, 255);
        public static readonly Color Danger = Color.FromArgb(255, 242, 139, 130);
        public static readonly Color OnDanger = Color.FromArgb(255, 68, 14, 14);
        public static readonly Color Ink = Color.FromArgb(255, 232, 236, 248);
        public static readonly Color Dim = Color.FromArgb(255, 160, 168, 194);
        public static readonly Color Success = Color.FromArgb(255, 129, 212, 152);

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            rad = Math.Max(0, Math.Min(rad, Math.Min(r.Width, r.Height) / 2f));
            if (rad < 0.5f) { p.AddRectangle(r); return p; }
            float d = rad * 2f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Brush b, RectangleF r, float rad)
        {
            using (GraphicsPath p = Round(r, rad)) g.FillPath(b, p);
        }

        public static void DrawPillLogo(Graphics g, RectangleF tile)
        {
            float s = tile.Width / 64f;
            float tileRad = 16f * s;
            using (GraphicsPath tp = Round(tile, tileRad))
            {
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    tile, Color.FromArgb(255, 31, 37, 57), Color.FromArgb(255, 16, 19, 30), 135f))
                    g.FillPath(bg, tp);
                using (LinearGradientBrush rimBr = new LinearGradientBrush(
                    tile, Color.FromArgb(190, 168, 199, 250), Color.FromArgb(140, 208, 188, 255), 45f))
                using (Pen rim = new Pen(rimBr, 1.4f * s))
                    g.DrawPath(rim, tp);
            }

            RectangleF pill = new RectangleF(tile.X + 8f * s, tile.Y + 20f * s, 48f * s, 24f * s);
            using (GraphicsPath pp = Round(pill, 12f * s))
            {
                using (SolidBrush pb = new SolidBrush(Color.FromArgb(255, 11, 13, 21))) g.FillPath(pb, pp);
                using (LinearGradientBrush prb = new LinearGradientBrush(pill, Primary, Tertiary, 0f))
                using (Pen pr = new Pen(prb, 1.6f * s)) g.DrawPath(pr, pp);
            }

            using (SolidBrush b1 = new SolidBrush(Color.FromArgb(255, 232, 238, 255)))
                FillRound(g, b1, new RectangleF(pill.X + 7f * s, pill.Y + 8.5f * s, 15f * s, 7f * s), 3.5f * s);
            using (SolidBrush b2 = new SolidBrush(Tertiary))
                FillRound(g, b2, new RectangleF(pill.X + 25f * s, pill.Y + 6.5f * s, 4f * s, 11f * s), 2f * s);
            using (SolidBrush dot = new SolidBrush(Primary))
                g.FillEllipse(dot, pill.X + 33f * s, pill.Y + 7f * s, 10f * s, 10f * s);
        }
    }

    internal sealed class SetupButton : Control
    {
        public bool PrimaryStyle;
        public bool DangerStyle;
        private bool hovered;
        private bool pressed;

        public SetupButton(string text, bool primary, bool danger)
        {
            Text = text;
            PrimaryStyle = primary;
            DangerStyle = danger;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = r.Height / 2f;

            Color bg = DangerStyle ? DrawKit.Danger : (PrimaryStyle ? DrawKit.Primary : DrawKit.BgHigh);
            Color fg = DangerStyle ? DrawKit.OnDanger : (PrimaryStyle ? DrawKit.OnPrimary : DrawKit.Ink);
            if (!Enabled) bg = Color.FromArgb(120, bg.R, bg.G, bg.B);
            else if (pressed) bg = ControlPaint.Dark(bg, 0.12f);
            else if (hovered) bg = ControlPaint.Light(bg, 0.08f);

            using (SolidBrush b = new SolidBrush(bg)) DrawKit.FillRound(g, b, r, rad);
            using (Font f = new Font("Segoe UI", 10.2f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(fg))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(Text, f, tb, r, sf);
            }
        }
    }

    internal sealed class SetupCheck : Control
    {
        private bool isChecked;
        private bool hovered;

        public SetupCheck(string text, bool initial)
        {
            Text = text;
            isChecked = initial;
            Height = 32;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public bool Checked
        {
            get { return isChecked; }
            set { isChecked = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { isChecked = !isChecked; Invalidate(); base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            RectangleF box = new RectangleF(2f, (Height - 20f) / 2f, 20f, 20f);
            if (isChecked)
            {
                using (SolidBrush b = new SolidBrush(DrawKit.Primary)) DrawKit.FillRound(g, b, box, 6f);
                using (Pen p = new Pen(DrawKit.OnPrimary, 2.2f))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(box.X + 4.5f, box.Y + 10.5f),
                        new PointF(box.X + 8.5f, box.Y + 14.5f),
                        new PointF(box.X + 15.5f, box.Y + 6.0f)
                    });
                }
            }
            else
            {
                using (SolidBrush b = new SolidBrush(hovered ? DrawKit.BgHigh : DrawKit.BgCard))
                    DrawKit.FillRound(g, b, box, 6f);
                using (Pen p = new Pen(DrawKit.Outline, 1.5f))
                using (GraphicsPath gp = DrawKit.Round(box, 6f))
                    g.DrawPath(p, gp);
            }

            using (Font f = new Font("Segoe UI", 9.8f, FontStyle.Regular))
            using (SolidBrush tb = new SolidBrush(DrawKit.Ink))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(Text, f, tb, new RectangleF(32f, 0f, Width - 34f, Height), sf);
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly bool uninstallMode;
        private bool finished;
        private string statusText = "";
        private Color statusColor = DrawKit.Dim;
        private Point dragStart;
        private bool dragging;

        private SetupCheck chkDesktop;
        private SetupCheck chkAutoStart;
        private SetupCheck chkRemoveData;
        private SetupButton btnAction;
        private SetupButton btnCancel;

        public SetupForm(bool isUninstall)
        {
            uninstallMode = isUninstall;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(460, isUninstall ? 320 : 374);
            BackColor = DrawKit.BgLowest;
            Text = isUninstall ? ("Удаление " + SetupConfig.DisplayName) : ("Установка " + SetupConfig.DisplayName);
            DoubleBuffered = true;

            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(SetupConfig.IconResource))
                {
                    if (s != null) Icon = new Icon(s);
                }
            }
            catch { }

            BuildControls();
        }

        private void BuildControls()
        {
            // Close 'X' button inside top-right of hero card
            SetupButton btnX = new SetupButton("\u2715", false, false);
            btnX.SetBounds(ClientSize.Width - 58, 28, 28, 28);
            btnX.Click += delegate { Close(); };
            Controls.Add(btnX);

            if (!uninstallMode)
            {
                chkDesktop = new SetupCheck("Создать ярлык на рабочем столе (D|Island)", true);
                chkDesktop.SetBounds(30, 198, ClientSize.Width - 60, 32);
                Controls.Add(chkDesktop);

                chkAutoStart = new SetupCheck("Запускать вместе с Windows", true);
                chkAutoStart.SetBounds(30, 236, ClientSize.Width - 60, 32);
                Controls.Add(chkAutoStart);

                btnAction = new SetupButton("Установить", true, false);
                btnAction.SetBounds(30, 306, ClientSize.Width - 60, 42);
                btnAction.Click += OnInstallClick;
                Controls.Add(btnAction);
            }
            else
            {
                chkRemoveData = new SetupCheck("Удалить сохранённые настройки и заметки", true);
                chkRemoveData.SetBounds(30, 186, ClientSize.Width - 60, 32);
                Controls.Add(chkRemoveData);

                btnCancel = new SetupButton("Отмена", false, false);
                btnCancel.SetBounds(30, 250, 188, 42);
                btnCancel.Click += delegate { Close(); };
                Controls.Add(btnCancel);

                btnAction = new SetupButton("Удалить", false, true);
                btnAction.SetBounds(230, 250, 200, 42);
                btnAction.Click += OnUninstallClick;
                Controls.Add(btnAction);
            }
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            if (finished) { Close(); return; }
            btnAction.Enabled = false;
            statusText = "Устанавливаем D|Island...";
            statusColor = DrawKit.Primary;
            Invalidate();
            Application.DoEvents();

            try
            {
                SetupLogic.Install(chkDesktop.Checked, chkAutoStart.Checked, true);
                finished = true;
                chkDesktop.Visible = false;
                chkAutoStart.Visible = false;
                statusText = "Установлено! D|Island уже запущен сверху экрана.";
                statusColor = DrawKit.Success;
                btnAction.Text = "Готово";
                btnAction.Enabled = true;
                Invalidate();
            }
            catch (Exception ex)
            {
                statusText = "Ошибка: " + ex.Message;
                statusColor = DrawKit.Danger;
                btnAction.Enabled = true;
                Invalidate();
            }
        }

        private void OnUninstallClick(object sender, EventArgs e)
        {
            if (finished) { Close(); return; }
            btnAction.Enabled = false;
            if (btnCancel != null) btnCancel.Enabled = false;
            statusText = "Удаляем D|Island...";
            statusColor = DrawKit.Primary;
            Invalidate();
            Application.DoEvents();

            try
            {
                SetupLogic.Uninstall(chkRemoveData.Checked);
                finished = true;
                chkRemoveData.Visible = false;
                if (btnCancel != null) btnCancel.Visible = false;
                btnAction.SetBounds(30, 250, ClientSize.Width - 60, 42);
                btnAction.DangerStyle = false;
                btnAction.PrimaryStyle = true;
                btnAction.Text = "Закрыть";
                btnAction.Enabled = true;
                statusText = "D|Island полностью удалён с компьютера.";
                statusColor = DrawKit.Success;
                Invalidate();
            }
            catch (Exception ex)
            {
                statusText = "Ошибка: " + ex.Message;
                statusColor = DrawKit.Danger;
                btnAction.Enabled = true;
                if (btnCancel != null) btnCancel.Enabled = true;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Y < 130) { dragging = true; dragStart = e.Location; }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
                Location = new Point(Location.X + e.X - dragStart.X, Location.Y + e.Y - dragStart.Y);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            RenderChrome(e.Graphics, ClientSize.Width, ClientSize.Height, uninstallMode, finished, statusText, statusColor);
        }

        internal static void RenderChrome(Graphics g, int w, int h, bool isUninstall, bool isDone, string status, Color statusCol)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(DrawKit.BgLowest);

            RectangleF outer = new RectangleF(1f, 1f, w - 2f, h - 2f);
            using (SolidBrush bg = new SolidBrush(DrawKit.BgLowest)) DrawKit.FillRound(g, bg, outer, 20f);
            using (Pen rim = new Pen(Color.FromArgb(140, DrawKit.Outline), 1.4f))
            using (GraphicsPath gp = DrawKit.Round(outer, 20f))
                g.DrawPath(rim, gp);

            // Top hero card
            RectangleF hero = new RectangleF(18f, 18f, w - 36f, 114f);
            using (SolidBrush hb = new SolidBrush(DrawKit.BgCard)) DrawKit.FillRound(g, hb, hero, 18f);

            DrawKit.DrawPillLogo(g, new RectangleF(36f, 43f, 64f, 64f));

            using (Font fTitle = new Font("Segoe UI", 17.5f, FontStyle.Bold))
            using (Font fSub = new Font("Segoe UI", 9.0f, FontStyle.Regular))
            using (Font fHint = new Font("Segoe UI", 8.2f, FontStyle.Regular))
            using (SolidBrush ink = new SolidBrush(DrawKit.Ink))
            using (SolidBrush dim = new SolidBrush(DrawKit.Dim))
            using (StringFormat sfCenter = new StringFormat())
            {
                sfCenter.Alignment = StringAlignment.Center;
                sfCenter.LineAlignment = StringAlignment.Center;

                string title = isUninstall ? ("Удалить " + SetupConfig.DisplayName) : SetupConfig.DisplayName;
                string sub = isUninstall
                    ? "Файлы, ярлыки и автозапуск будут удалены"
                    : ("Material You Dynamic Island · v" + SetupConfig.AppVersion);
                g.DrawString(title, fTitle, ink, 116f, 44f);
                g.DrawString(sub, fSub, dim, 118f, 78f);

                if (!isUninstall)
                {
                    RectangleF pathBox = new RectangleF(30f, 146f, w - 60f, 36f);
                    using (SolidBrush pb = new SolidBrush(DrawKit.BgCard)) DrawKit.FillRound(g, pb, pathBox, 12f);
                    g.DrawString("%LOCALAPPDATA%\\DIsland  ·  Удаление в Панели управления",
                        fHint, dim, pathBox, sfCenter);
                }
                else
                {
                    RectangleF pathBox = new RectangleF(30f, 144f, w - 60f, 32f);
                    using (SolidBrush pb = new SolidBrush(DrawKit.BgCard)) DrawKit.FillRound(g, pb, pathBox, 12f);
                    g.DrawString("Папка установки: %LOCALAPPDATA%\\DIsland",
                        fHint, dim, pathBox, sfCenter);
                }
            }

            if (!string.IsNullOrEmpty(status))
            {
                using (Font fSt = new Font("Segoe UI", 9.5f, isDone ? FontStyle.Bold : FontStyle.Regular))
                using (SolidBrush sb = new SolidBrush(statusCol))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    float sy = isUninstall ? 220f : 272f;
                    g.DrawString(status, fSt, sb, new RectangleF(24f, sy, w - 48f, 26f), sf);
                }
            }
        }

        internal static int RenderSnapshots(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                RenderShot(Path.Combine(dir, "installer-install.png"), false);
                RenderShot(Path.Combine(dir, "installer-uninstall.png"), true);
                Console.WriteLine("INSTALLER SNAPSHOT OK");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("INSTALLER SNAPSHOT FAIL: " + ex.Message);
                return 1;
            }
        }

        private static void RenderShot(string path, bool isUninstall)
        {
            int w = 460, h = isUninstall ? 320 : 374;
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                RenderChrome(g, w, h, isUninstall, false, "", DrawKit.Dim);

                // Close pill inside hero card
                RectangleF xr = new RectangleF(w - 58, 28, 28, 28);
                using (SolidBrush xb = new SolidBrush(DrawKit.BgHigh))
                    DrawKit.FillRound(g, xb, xr, 14f);
                using (Font fx = new Font("Segoe UI", 9.0f, FontStyle.Bold))
                using (SolidBrush ib = new SolidBrush(DrawKit.Ink))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("X", fx, ib, xr, sf);
                }

                // Draw sample checkboxes & buttons matching the real controls
                using (Font fLbl = new Font("Segoe UI", 9.8f, FontStyle.Regular))
                using (Font fBtn = new Font("Segoe UI", 10.2f, FontStyle.Bold))
                using (SolidBrush ink = new SolidBrush(DrawKit.Ink))
                using (StringFormat sfL = new StringFormat())
                using (StringFormat sfC = new StringFormat())
                {
                    sfL.Alignment = StringAlignment.Near; sfL.LineAlignment = StringAlignment.Center;
                    sfC.Alignment = StringAlignment.Center; sfC.LineAlignment = StringAlignment.Center;

                    if (!isUninstall)
                    {
                        DrawCheckPreview(g, 30, 198, w - 60, "Создать ярлык на рабочем столе (D|Island)", fLbl, ink, sfL);
                        DrawCheckPreview(g, 30, 236, w - 60, "Запускать вместе с Windows", fLbl, ink, sfL);

                        RectangleF br = new RectangleF(30, 306, w - 60, 42);
                        using (SolidBrush b = new SolidBrush(DrawKit.Primary)) DrawKit.FillRound(g, b, br, 21f);
                        using (SolidBrush tb = new SolidBrush(DrawKit.OnPrimary)) g.DrawString("Установить", fBtn, tb, br, sfC);
                    }
                    else
                    {
                        DrawCheckPreview(g, 30, 186, w - 60, "Удалить сохранённые настройки и заметки", fLbl, ink, sfL);

                        RectangleF bc = new RectangleF(30, 250, 188, 42);
                        using (SolidBrush b = new SolidBrush(DrawKit.BgHigh)) DrawKit.FillRound(g, b, bc, 21f);
                        g.DrawString("Отмена", fBtn, ink, bc, sfC);

                        RectangleF bd = new RectangleF(230, 250, 200, 42);
                        using (SolidBrush b = new SolidBrush(DrawKit.Danger)) DrawKit.FillRound(g, b, bd, 21f);
                        using (SolidBrush tb = new SolidBrush(DrawKit.OnDanger)) g.DrawString("Удалить", fBtn, tb, bd, sfC);
                    }
                }
                bmp.Save(path, ImageFormat.Png);
                Console.WriteLine("wrote " + path);
            }
        }

        private static void DrawCheckPreview(Graphics g, float x, float y, float w, string text, Font f, Brush ink, StringFormat sf)
        {
            RectangleF box = new RectangleF(x + 2, y + 6, 20, 20);
            using (SolidBrush b = new SolidBrush(DrawKit.Primary)) DrawKit.FillRound(g, b, box, 6f);
            using (Pen p = new Pen(DrawKit.OnPrimary, 2.2f))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[]
                {
                    new PointF(box.X + 4.5f, box.Y + 10.5f),
                    new PointF(box.X + 8.5f, box.Y + 14.5f),
                    new PointF(box.X + 15.5f, box.Y + 6.0f)
                });
            }
            g.DrawString(text, f, ink, new RectangleF(x + 32, y, w - 34, 32), sf);
        }
    }

    internal static class Program
    {
        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            try { SetProcessDpiAwareness(2); }
            catch { try { SetProcessDPIAware(); } catch { } }

            if (args.Length > 1 && args[0] == "--snapshot-installer")
                return SetupForm.RenderSnapshots(args[1]);

            bool uninstall = false;
            bool silent = false;
            string exeFile = Path.GetFileName(Application.ExecutablePath);
            if (!string.IsNullOrEmpty(exeFile) &&
                exeFile.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0)
                uninstall = true;

            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? "").ToLowerInvariant();
                if (a == "--uninstall" || a == "/uninstall" || a == "-u") uninstall = true;
                if (a == "--silent" || a == "/s" || a == "/silent" || a == "-s") silent = true;
            }

            if (silent)
            {
                try
                {
                    if (uninstall) SetupLogic.Uninstall(true);
                    else SetupLogic.Install(true, true, true);
                    return 0;
                }
                catch { return 1; }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(uninstall));
            return 0;
        }
    }
}
