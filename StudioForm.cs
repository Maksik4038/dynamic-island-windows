// ============================================================================
//  StudioForm - "Dynamic Island Studio" companion desktop application.
//  Custom-drawn Material You (Material 3) WinForms UI with dark & light modes,
//  navigation rail, live embedded Island preview, full settings management,
//  activity control console, and diagnostics. Zero external dependencies.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace DynamicIsland
{
    // ==================================================== Studio Theme Context
    internal sealed class StudioTheme
    {
        public M3Palette Pal;
        public bool Dark;

        public static StudioTheme Build(Settings s)
        {
            StudioTheme t = new StudioTheme();
            t.Dark = s == null || s.StudioDark;
            Color sys = M3Theme.ReadSystemAccent();
            Color seed = M3Theme.SeedForPreset(s != null ? s.Theme : ThemePreset.Dynamic,
                sys, null, s != null ? s.GetCustomAccentColor() : M3Theme.DefaultSeed);
            t.Pal = t.Dark ? M3Theme.FromSeed(seed) : M3Theme.FromLightSeed(seed);
            return t;
        }
    }

    // ==================================================== Custom M3 Controls
    internal sealed class M3Button : Control
    {
        public StudioTheme Theme;
        public bool Filled;
        public bool Active;
        public bool Danger;
        private bool hovered;
        private bool pressed;

        public M3Button(string text, StudioTheme theme, bool filled)
        {
            Text = text;
            Theme = theme;
            Filled = filled;
            Height = 36;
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
            M3Palette p = Theme != null ? Theme.Pal : M3Theme.FromSeed(M3Theme.DefaultSeed);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Math.Min(r.Height / 2f, 18f);

            Color bg = Danger ? M3Theme.AlarmContainer
                     : (Filled || Active) ? p.Primary
                     : p.SecondaryContainer;
            Color fg = Danger ? M3Theme.AlarmOnContainer
                     : (Filled || Active) ? p.OnPrimary
                     : p.OnSecondaryContainer;

            if (pressed) bg = M3Theme.LerpColor(bg, Color.Black, 0.16);
            else if (hovered) bg = M3Theme.LerpColor(bg, Color.White, Theme != null && Theme.Dark ? 0.10 : 0.08);

            using (SolidBrush br = new SolidBrush(bg)) Island.FillRound(g, br, r, rad);
            Font f = Fonts.Get("Segoe UI Variable Text", 9.6f, FontStyle.Bold);
            using (SolidBrush fb = new SolidBrush(fg))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(Text, f, fb, r, sf);
            }
        }
    }

    internal sealed class M3Switch : Control
    {
        public StudioTheme Theme;
        private bool isOn;
        private bool hovered;
        public event Action<bool> Toggled;

        public M3Switch(StudioTheme theme, bool initial)
        {
            Theme = theme;
            isOn = initial;
            Size = new Size(50, 28);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public bool Checked
        {
            get { return isOn; }
            set { if (isOn != value) { isOn = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            isOn = !isOn;
            Invalidate();
            Action<bool> cb = Toggled;
            if (cb != null) cb(isOn);
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            M3Palette p = Theme != null ? Theme.Pal : M3Theme.FromSeed(M3Theme.DefaultSeed);

            RectangleF tr = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
            float rad = tr.Height / 2f;
            Color trackCol = isOn ? p.Primary : p.SurfaceHighest;
            if (hovered) trackCol = M3Theme.LerpColor(trackCol, Color.White, 0.08);

            using (SolidBrush tb = new SolidBrush(trackCol))
                Island.FillRound(g, tb, tr, rad);
            if (!isOn)
            {
                using (Pen rim = new Pen(p.OutlineVariant, 1.5f))
                using (GraphicsPath rp = Island.Round(tr, rad))
                    g.DrawPath(rim, rp);
            }

            float thumbD = isOn ? (Height - 8f) : (Height - 12f);
            float tx = isOn ? (Width - thumbD - 4f) : 6f;
            float ty = (Height - thumbD) / 2f;
            Color thumbCol = isOn ? p.OnPrimary : p.OnSurfaceVariant;
            using (SolidBrush hb = new SolidBrush(thumbCol))
                g.FillEllipse(hb, tx, ty, thumbD, thumbD);

            if (isOn)
            {
                float cx = tx + thumbD / 2f, cy = ty + thumbD / 2f;
                using (Pen ck = new Pen(p.Primary, 1.8f))
                {
                    ck.StartCap = LineCap.Round; ck.EndCap = LineCap.Round; ck.LineJoin = LineJoin.Round;
                    g.DrawLines(ck, new PointF[]
                    {
                        new PointF(cx - 4.2f, cy + 0.3f),
                        new PointF(cx - 1.2f, cy + 3.2f),
                        new PointF(cx + 4.4f, cy - 2.8f)
                    });
                }
            }
        }
    }

    internal sealed class M3Slider : Control
    {
        public StudioTheme Theme;
        public int Min;
        public int Max;
        public string Suffix = "";
        private int val;
        private bool dragging;
        public event Action<int> ValueChanged;

        public M3Slider(StudioTheme theme, int min, int max, int initial, string suffix)
        {
            Theme = theme;
            Min = min;
            Max = max;
            val = Math.Max(min, Math.Min(max, initial));
            Suffix = suffix ?? "";
            Height = 34;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public int Value
        {
            get { return val; }
            set
            {
                int nv = Math.Max(Min, Math.Min(Max, value));
                if (nv != val) { val = nv; Invalidate(); }
            }
        }

        private void UpdateFromX(int x)
        {
            int trackW = Math.Max(10, Width - 70);
            double f = Anim.Clamp01((x - 4.0) / trackW);
            int nv = Min + (int)Math.Round(f * (Max - Min));
            if (nv != val)
            {
                val = nv;
                Invalidate();
                Action<int> cb = ValueChanged;
                if (cb != null) cb(val);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { dragging = true; UpdateFromX(e.X); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) UpdateFromX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            M3Palette p = Theme != null ? Theme.Pal : M3Theme.FromSeed(M3Theme.DefaultSeed);

            float trackW = Math.Max(20f, Width - 70f);
            float trackH = 12f;
            float trackY = (Height - trackH) / 2f;
            RectangleF tr = new RectangleF(4f, trackY, trackW, trackH);

            using (SolidBrush tb = new SolidBrush(p.SurfaceHighest))
                Island.FillRound(g, tb, tr, trackH / 2f);

            double frac = Max > Min ? (val - Min) / (double)(Max - Min) : 0.0;
            float fw = (float)(trackW * Anim.Clamp01(frac));
            if (fw > 1f)
            {
                using (SolidBrush fb = new SolidBrush(p.Primary))
                    Island.FillRound(g, fb, new RectangleF(tr.X, tr.Y, Math.Max(trackH, fw), trackH), trackH / 2f);
            }

            float hw = 4.5f, hh = 22f;
            float hx = tr.X + Math.Max(hw / 2f, Math.Min(trackW - hw / 2f, fw)) - hw / 2f;
            float hy = (Height - hh) / 2f;
            using (SolidBrush halo = new SolidBrush(p.SurfaceContainer))
                Island.FillRound(g, halo, new RectangleF(hx - 2.5f, hy - 1f, hw + 5f, hh + 2f), 4f);
            using (SolidBrush hb = new SolidBrush(p.Primary))
                Island.FillRound(g, hb, new RectangleF(hx, hy, hw, hh), hw / 2f);

            Font f = Fonts.Get("Segoe UI Variable Text", 9.6f, FontStyle.Bold);
            using (SolidBrush ink = new SolidBrush(p.OnSurface))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Far;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(val.ToString(CultureInfo.InvariantCulture) + Suffix, f, ink,
                    new RectangleF(Width - 62f, 0f, 60f, Height), sf);
            }
        }
    }

    internal sealed class M3Segmented : Control
    {
        public StudioTheme Theme;
        private readonly string[] items;
        private int selected;
        public event Action<int> SelectedChanged;

        public M3Segmented(StudioTheme theme, string[] options, int initial)
        {
            Theme = theme;
            items = options;
            selected = initial;
            Height = 36;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public int SelectedIndex
        {
            get { return selected; }
            set { if (value >= 0 && value < items.Length && value != selected) { selected = value; Invalidate(); } }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (items.Length > 0 && Width > 0)
            {
                int idx = (int)((e.X / (double)Width) * items.Length);
                if (idx < 0) idx = 0;
                if (idx >= items.Length) idx = items.Length - 1;
                if (idx != selected)
                {
                    selected = idx;
                    Invalidate();
                    Action<int> cb = SelectedChanged;
                    if (cb != null) cb(selected);
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            M3Palette p = Theme != null ? Theme.Pal : M3Theme.FromSeed(M3Theme.DefaultSeed);

            RectangleF outer = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
            float rad = outer.Height / 2f;
            using (SolidBrush bg = new SolidBrush(p.SurfaceHigh))
                Island.FillRound(g, bg, outer, rad);
            using (Pen rim = new Pen(p.OutlineVariant, 1f))
            using (GraphicsPath rp = Island.Round(outer, rad))
                g.DrawPath(rim, rp);

            if (items.Length == 0) return;
            float segW = (Width - 6f) / items.Length;
            Font f = Fonts.Get("Segoe UI Variable Text", 9.3f, FontStyle.Bold);
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                for (int i = 0; i < items.Length; i++)
                {
                    RectangleF sr = new RectangleF(3f + i * segW, 3f, segW, Height - 6f);
                    bool sel = i == selected;
                    if (sel)
                    {
                        using (SolidBrush sb = new SolidBrush(p.PrimaryContainer))
                            Island.FillRound(g, sb, sr, sr.Height / 2f);
                    }
                    using (SolidBrush fg = new SolidBrush(sel ? p.OnPrimaryContainer : p.OnSurfaceVariant))
                        g.DrawString(items[i], f, fg, sr, sf);
                }
            }
        }
    }

    internal sealed class M3Card : Panel
    {
        public StudioTheme Theme;
        public string Title;
        public string Subtitle;

        public M3Card(StudioTheme theme, string title, string subtitle)
        {
            Theme = theme;
            Title = title;
            Subtitle = subtitle;
            Padding = new Padding(18, string.IsNullOrEmpty(title) ? 14 : (string.IsNullOrEmpty(subtitle) ? 42 : 56), 18, 16);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            M3Palette p = Theme != null ? Theme.Pal : M3Theme.FromSeed(M3Theme.DefaultSeed);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (SolidBrush bg = new SolidBrush(p.SurfaceContainer))
                Island.FillRound(g, bg, r, 20f);
            using (Pen rim = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 120), 1f))
            using (GraphicsPath rp = Island.Round(r, 20f))
                g.DrawPath(rim, rp);

            if (!string.IsNullOrEmpty(Title))
            {
                Font ft = Fonts.Get("Segoe UI Variable Display", 11.2f, FontStyle.Bold);
                using (SolidBrush ink = new SolidBrush(p.OnSurface))
                    g.DrawString(Title, ft, ink, 18f, 14f);
            }
            if (!string.IsNullOrEmpty(Subtitle))
            {
                Font fs = Fonts.Get("Segoe UI Variable Text", 8.8f, FontStyle.Regular);
                using (SolidBrush dim = new SolidBrush(p.OnSurfaceVariant))
                    g.DrawString(Subtitle, fs, dim, 18f, 35f);
            }
        }
    }

    // ==================================================== Embedded Live Preview
    internal sealed class M3PreviewPanel : Control
    {
        public StudioTheme Theme;
        private Settings previewSettings = new Settings();
        private int previewMode = 1; // 0=Idle, 1=Home, 2=Monitor, 3=Tools, 4=Shelf, 5=Notes, 6=Notify

        public M3PreviewPanel(StudioTheme theme)
        {
            Theme = theme;
            Height = 290;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public int PreviewMode
        {
            get { return previewMode; }
            set { previewMode = value; Invalidate(); }
        }

        public void SetSettings(Settings s)
        {
            previewSettings = s != null ? s.Clone() : new Settings();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            M3Palette p = Theme != null ? Theme.Pal : M3Theme.FromSeed(M3Theme.DefaultSeed);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath clip = Island.Round(r, 22f))
            {
                GraphicsState st = g.Save();
                g.SetClip(clip);

                // Expressive desktop wallpaper backdrop
                Color c1 = M3Theme.LerpColor(p.PrimaryContainer, p.SurfaceLowest, 0.45);
                Color c2 = M3Theme.LerpColor(p.SecondaryContainer, p.SurfaceLowest, 0.55);
                using (LinearGradientBrush bg = new LinearGradientBrush(r, c1, c2, 35f))
                    g.FillRectangle(bg, r);
                using (SolidBrush orb1 = new SolidBrush(M3Theme.WithAlpha(p.Primary, 48)))
                    g.FillEllipse(orb1, -40f, -30f, 240f, 240f);
                using (SolidBrush orb2 = new SolidBrush(M3Theme.WithAlpha(p.Tertiary, 42)))
                    g.FillEllipse(orb2, Width - 190f, Height - 160f, 230f, 230f);

                // Render real Island onto preview canvas
                DrawPreviewIsland(g, previewSettings, previewMode, Width, Height);

                g.Restore(st);
                using (Pen rim = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 140), 1f))
                    g.DrawPath(rim, clip);
            }
        }

        internal static void DrawPreviewIsland(Graphics g, Settings s, int mode, int width, int height)
        {
            using (Island isl = new Island(null))
                using (SystemMonitorService sm = new SystemMonitorService(false))
                using (WeatherService wx = new WeatherService(s.WeatherCity, false, false))
                using (KeepAwakeService ka = new KeepAwakeService())
            {
                sm.Enabled = false;
                sm.SetPreview(28f, 62f, 9.9f, 16f, 2450f, 380f, new TimeSpan(5, 24, 0),
                    new float[] { 18, 22, 19, 25, 31, 28, 35, 42, 36, 30, 27, 33, 39, 34, 29, 25, 22, 26, 31, 28, 24, 29, 34, 32, 27, 25, 26, 28 },
                    new float[] { 56, 57, 57, 58, 59, 60, 60, 61, 61, 60, 61, 62, 62, 61, 61, 62, 63, 62, 62, 61, 62, 62, 63, 62, 62, 62, 62, 62 },
                    new float[] { 12, 18, 26, 42, 58, 74, 66, 52, 40, 35, 48, 62, 78, 70, 56, 44, 38, 49, 64, 72, 68, 55, 48, 54, 66, 60, 58, 62 });
                wx.SetPreview(string.IsNullOrEmpty(s.WeatherCity) ? "Kyiv" : s.WeatherCity, 18f, 17f, 11f, 2, true);
                ShelfManager sh = new ShelfManager();
                sh.SetPreviewData(
                    new ShelfItem[] {
                        new ShelfItem { Name = "Presentation_Q4.pdf", Ext = "PDF", SizeBytes = 2480000, FullPath = "C:\\Presentation_Q4.pdf" },
                        new ShelfItem { Name = "Island_Mockup.png", Ext = "PNG", SizeBytes = 842000, FullPath = "C:\\Island_Mockup.png" }
                    },
                    new ClipItem[] {
                        new ClipItem { Text = "https://github.com/Maksik4038/dynamic-island-windows", Preview = "https://github.com/Maksik4038/dynamic-island-windows", CopiedAt = DateTime.Now }
                    });
                PomodoroController pomo = new PomodoroController();
                pomo.SetPreview(PomodoroPhase.Work, true, TimeSpan.FromMinutes(17).Add(TimeSpan.FromSeconds(42)), TimeSpan.FromMinutes(s.PomodoroWorkMin), 2);
                NotesManager nm = new NotesManager();
                nm.SetPreviewData(
                    new NoteTodo[] {
                        new NoteTodo { Text = "Настроить тему и визуализатор", Done = true },
                        new NoteTodo { Text = "Проверить режим Нижнего дока", Done = false },
                        new NoteTodo { Text = "Отправить отчёт команде", Done = false }
                    },
                    "Быстрая заметка:\nAlt+I — раскрыть остров\nAlt+Shift+D — DND");

                isl.AttachFeatures(sm, wx, sh, pomo, nm, ka);
                isl.ViewW = Math.Max(500, width);
                Settings clamped = s.Clone();
                clamped.OffsetX = 0;
                clamped.OpenWidth = Math.Min(clamped.OpenWidth, Math.Max(360, width - 36));
                isl.ApplySettings(clamped);
                isl.SetSystemState(0.68f, false, 78, 86, false);

                if (mode == 0)
                {
                    double idleW = clamped.IdleWidth;
                    if (clamped.IdleStyle == IdlePillStyle.Clock) idleW = Math.Max(idleW, 92);
                    else if (clamped.IdleStyle == IdlePillStyle.ClockWeather) idleW = Math.Max(idleW, 138);
                    else if (clamped.IdleStyle == IdlePillStyle.CpuRam) idleW = Math.Max(idleW, 148);
                    isl.PoseGeometry(idleW, clamped.IdleHeight);
                }
                else if (mode == 1) { isl.ActiveTab = IslandTab.Home; isl.Pose(true, false, 1.5); }
                else if (mode == 2) { isl.ActiveTab = IslandTab.Monitor; isl.Pose(true, false, 1.5); }
                else if (mode == 3) { isl.ActiveTab = IslandTab.Tools; isl.Pose(true, false, 1.5); }
                else if (mode == 4) { isl.ActiveTab = IslandTab.Shelf; isl.Pose(true, false, 1.5); }
                else if (mode == 5) { isl.ActiveTab = IslandTab.Notes; isl.Pose(true, false, 1.5); }
                else
                {
                    ActivityManager am = new ActivityManager();
                    am.Notify("Dynamic Island Studio", "Live Material You preview", 10);
                    isl.AttachActivities(am);
                    isl.PoseActivityOnly(am.Current());
                }

                double scale = Math.Min(1.0, (height - 16.0) / (double)Island.CanvasH);
                int layerW = (int)Math.Round(isl.ViewW * scale);
                int layerH = (int)Math.Round(Island.CanvasH * scale);
                using (Bitmap layer = new Bitmap(Math.Max(1, layerW), Math.Max(1, layerH), PixelFormat.Format32bppArgb))
                {
                    using (Graphics lg = Graphics.FromImage(layer))
                    {
                        lg.SmoothingMode = SmoothingMode.AntiAlias;
                        lg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                        isl.Draw(lg, scale);
                    }
                    int ox = (width - layerW) / 2;
                    int oy;
                    if (clamped.Edge == ScreenEdge.Bottom)
                        oy = Math.Max(4, height - layerH - 4);
                    else
                        oy = mode == 0 ? (height / 2 - 26) : Math.Max(4, (height - layerH) / 2 + 4);
                    g.DrawImageUnscaled(layer, ox, oy);
                }
            }
        }
    }

    // ==================================================== Main Studio Window
    internal sealed class StudioForm : Form
    {
        private readonly IslandWindow host;
        private readonly Settings draft;
        private StudioTheme theme;
        private int activePage;

        private Panel navRail;
        private Panel headerBar;
        private Panel contentHost;
        private M3PreviewPanel previewPanel;
        private TextBox diagBox;
        private M3Switch swDndQuick;
        private M3Switch swAwakeQuick;

        private static readonly string[] NavTitles = {
            "Обзор", "Внешний вид", "Экран и размер", "Модули", "Фокус и звук", "Пульт", "Система"
        };
        private static readonly string[] NavSubtitles = {
            "Живой предпросмотр, готовые стили в 1 клик и быстрый статус",
            "12 тем Material You, цвет фона, рамки, визуализаторы, тени и шрифт",
            "Верхний/нижний док, высота, триггеры, задержки и монитор",
            "Датчики, погода, заметки, аудио-реактивность, полка и буфер",
            "DND по расписанию, Caffeine (не спать), микрофон, звуки и Помодоро",
            "Таймеры, уведомления, чек-лист заметок, стикеры и полка файлов",
            "Автозапуск, экспорт настроек и живая диагностика"
        };

        public StudioForm(IslandWindow ownerHost)
        {
            host = ownerHost;
            draft = ownerHost != null ? ownerHost.CurrentSettings.Clone() : Settings.Load();
            theme = StudioTheme.Build(draft);

            Text = "D|Island Studio";
            Size = new Size(1000, 720);
            MinimumSize = new Size(880, 620);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try
            {
                Icon appIco = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIco != null) Icon = appIco;
            }
            catch { }

            BuildChrome();
            ApplyThemeToWindow();
            ShowPage(0);
        }

        public void SyncFromLive()
        {
            if (host == null) return;
            draft.CopyFrom(host.CurrentSettings);
            if (swDndQuick != null && !swDndQuick.IsDisposed) swDndQuick.Checked = draft.DndEnabled;
            if (swAwakeQuick != null && !swAwakeQuick.IsDisposed) swAwakeQuick.Checked = draft.KeepAwakeEnabled;
            if (previewPanel != null && !previewPanel.IsDisposed) previewPanel.SetSettings(draft);
        }

        private void CommitChanges()
        {
            theme = StudioTheme.Build(draft);
            if (host != null) host.ApplySettingsLive(draft);
            else draft.Save();
            ApplyThemeToWindow();
            if (previewPanel != null && !previewPanel.IsDisposed)
            {
                previewPanel.Theme = theme;
                previewPanel.SetSettings(draft);
            }
            Invalidate(true);
        }

        private void ApplyThemeToWindow()
        {
            BackColor = theme.Pal.SurfaceLowest;
            ForeColor = theme.Pal.OnSurface;
            if (navRail != null) navRail.BackColor = theme.Pal.SurfaceContainer;
            if (headerBar != null) headerBar.BackColor = theme.Pal.SurfaceLowest;
            if (contentHost != null) contentHost.BackColor = theme.Pal.SurfaceLowest;
            if (navRail != null) navRail.Invalidate();
            if (headerBar != null) headerBar.Invalidate();
        }

        private void BuildChrome()
        {
            navRail = new Panel();
            navRail.Dock = DockStyle.Left;
            navRail.Width = 216;
            navRail.Paint += PaintNavRail;
            navRail.MouseDown += OnNavMouseDown;
            navRail.Cursor = Cursors.Hand;

            Panel rightShell = new Panel();
            rightShell.Dock = DockStyle.Fill;

            headerBar = new Panel();
            headerBar.Dock = DockStyle.Top;
            headerBar.Height = 72;
            headerBar.Paint += PaintHeader;

            M3Button btnThemeMode = new M3Button(draft.StudioDark ? "Светлая" : "Тёмная", theme, false);
            btnThemeMode.Width = 96;
            btnThemeMode.Height = 32;
            btnThemeMode.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnThemeMode.Location = new Point(headerBar.Width - 116, 20);
            btnThemeMode.Click += delegate
            {
                draft.StudioDark = !draft.StudioDark;
                btnThemeMode.Text = draft.StudioDark ? "Светлая" : "Тёмная";
                CommitChanges();
                btnThemeMode.Theme = theme;
                ShowPage(activePage);
            };
            headerBar.Controls.Add(btnThemeMode);

            contentHost = new Panel();
            contentHost.Dock = DockStyle.Fill;
            contentHost.AutoScroll = true;
            contentHost.Padding = new Padding(24, 8, 24, 24);

            rightShell.Controls.Add(contentHost);
            rightShell.Controls.Add(headerBar);

            Controls.Add(rightShell);
            Controls.Add(navRail);
        }

        private void PaintNavRail(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            M3Palette p = theme.Pal;

            g.Clear(p.SurfaceContainer);
            using (Pen sep = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 95), 1f))
                g.DrawLine(sep, navRail.Width - 1, 0, navRail.Width - 1, navRail.Height);

            // Top Brand Badge
            RectangleF pillIco = new RectangleF(20, 22, 42, 20);
            using (SolidBrush b = new SolidBrush(p.PrimaryContainer)) Island.FillRound(g, b, pillIco, 10f);
            using (SolidBrush dot = new SolidBrush(p.Primary)) g.FillEllipse(dot, 45, 27, 10, 10);
            using (SolidBrush bar = new SolidBrush(p.OnPrimaryContainer)) Island.FillRound(g, bar, new RectangleF(26, 29, 13, 6), 3f);

            Font fBrand = Fonts.Get("Segoe UI Variable Display", 12.2f, FontStyle.Bold);
            Font fSub = Fonts.Get("Segoe UI Variable Text", 8.6f, FontStyle.Regular);
            using (SolidBrush ink = new SolidBrush(p.OnSurface))
            using (SolidBrush dim = new SolidBrush(p.OnSurfaceVariant))
            {
                g.DrawString("D|Island", fBrand, ink, 70, 16);
                g.DrawString("Material You Studio", fSub, dim, 70, 36);
            }

            Font fNav = Fonts.Get("Segoe UI Variable Text", 10.0f, FontStyle.Bold);
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Near;
                for (int i = 0; i < NavTitles.Length; i++)
                {
                    RectangleF itemR = new RectangleF(14, 78 + i * 48, navRail.Width - 28, 40);
                    bool sel = i == activePage;
                    if (sel)
                    {
                        using (SolidBrush sb = new SolidBrush(p.PrimaryContainer))
                            Island.FillRound(g, sb, itemR, 20f);
                    }
                    Color fg = sel ? p.OnPrimaryContainer : p.OnSurfaceVariant;
                    using (SolidBrush dot = new SolidBrush(sel ? p.Primary : M3Theme.WithAlpha(p.OnSurfaceVariant, 150)))
                        g.FillEllipse(dot, itemR.X + 14, itemR.Y + 16, 8, 8);
                    using (SolidBrush tb = new SolidBrush(fg))
                        g.DrawString(NavTitles[i], fNav, tb, new RectangleF(itemR.X + 32, itemR.Y, itemR.Width - 40, itemR.Height), sf);
                }
            }

            // Footer version label
            using (SolidBrush dim = new SolidBrush(p.OnSurfaceVariant))
                g.DrawString("v2.1 · Material 3", fSub, dim, 22, navRail.Height - 30);
        }

        private void OnNavMouseDown(object sender, MouseEventArgs e)
        {
            for (int i = 0; i < NavTitles.Length; i++)
            {
                Rectangle itemR = new Rectangle(14, 78 + i * 48, navRail.Width - 28, 40);
                if (itemR.Contains(e.Location))
                {
                    if (activePage != i) ShowPage(i);
                    return;
                }
            }
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            M3Palette p = theme.Pal;
            g.Clear(p.SurfaceLowest);

            Font ft = Fonts.Get("Segoe UI Variable Display", 17.5f, FontStyle.Bold);
            Font fs = Fonts.Get("Segoe UI Variable Text", 9.4f, FontStyle.Regular);
            using (SolidBrush ink = new SolidBrush(p.OnSurface))
            using (SolidBrush dim = new SolidBrush(p.OnSurfaceVariant))
            {
                g.DrawString(NavTitles[activePage], ft, ink, 24, 12);
                g.DrawString(NavSubtitles[activePage], fs, dim, 24, 44);
            }
        }

        private void ShowPage(int page)
        {
            activePage = page;
            navRail.Invalidate();
            headerBar.Invalidate();
            contentHost.SuspendLayout();
            contentHost.Controls.Clear();
            previewPanel = null;
            diagBox = null;
            swDndQuick = null;
            swAwakeQuick = null;

            FlowLayoutPanel stack = new FlowLayoutPanel();
            stack.FlowDirection = FlowDirection.TopDown;
            stack.WrapContents = false;
            stack.AutoSize = true;
            stack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stack.Padding = new Padding(0, 0, 0, 18);
            stack.Width = Math.Max(660, contentHost.ClientSize.Width - 54);

            switch (page)
            {
                case 0: BuildDashboardPage(stack); break;
                case 1: BuildAppearancePage(stack); break;
                case 2: BuildLayoutPage(stack); break;
                case 3: BuildModulesPage(stack); break;
                case 4: BuildFocusPage(stack); break;
                case 5: BuildActionsPage(stack); break;
                default: BuildSystemPage(stack); break;
            }

            contentHost.Controls.Add(stack);
            contentHost.ResumeLayout(true);
        }

        private M3Card MakeCard(FlowLayoutPanel stack, string title, string sub, int height)
        {
            M3Card c = new M3Card(theme, title, sub);
            c.Width = stack.Width - 6;
            c.Height = height;
            c.Margin = new Padding(0, 0, 0, 14);
            stack.Controls.Add(c);
            return c;
        }

        private Label MakeLabel(string text, int x, int y, bool bold, bool secondary)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.AutoSize = true;
            l.BackColor = Color.Transparent;
            l.ForeColor = secondary ? theme.Pal.OnSurfaceVariant : theme.Pal.OnSurface;
            l.Font = Fonts.Get("Segoe UI Variable Text", bold ? 9.8f : 9.0f, bold ? FontStyle.Bold : FontStyle.Regular);
            return l;
        }

        private TextBox MakeTextBox(string value, int x, int y, int width)
        {
            TextBox tb = new TextBox();
            tb.Text = value ?? "";
            tb.Location = new Point(x, y);
            tb.Width = width;
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.BackColor = theme.Pal.SurfaceHigh;
            tb.ForeColor = theme.Pal.OnSurface;
            tb.Font = Fonts.Get("Segoe UI Variable Text", 10.0f, FontStyle.Regular);
            return tb;
        }

        private void AddSwitchRow(Control parent, string title, string desc, bool initial, int y, Action<bool> onChange)
        {
            parent.Controls.Add(MakeLabel(title, 18, y, true, false));
            if (!string.IsNullOrEmpty(desc))
                parent.Controls.Add(MakeLabel(desc, 18, y + 19, false, true));
            M3Switch sw = new M3Switch(theme, initial);
            sw.Location = new Point(parent.Width - 70, y + 6);
            sw.Toggled += onChange;
            parent.Controls.Add(sw);
        }

        // ====================================================== PAGE 0: DASHBOARD
        private void BuildDashboardPage(FlowLayoutPanel stack)
        {
            M3Card prevCard = MakeCard(stack, "Живой предпросмотр острова", "Переключайте состояния, чтобы увидеть остров с вашими настройками", 396);

            previewPanel = new M3PreviewPanel(theme);
            previewPanel.Location = new Point(18, 58);
            previewPanel.Size = new Size(prevCard.Width - 36, 278);
            previewPanel.SetSettings(draft);
            prevCard.Controls.Add(previewPanel);

            string[] modes = { "Покой", "Главная", "Монитор", "Таймер", "Полка", "Заметки", "Карточка" };
            int bw = (prevCard.Width - 36 - (modes.Length - 1) * 5) / modes.Length;
            List<M3Button> modeBtns = new List<M3Button>();
            for (int i = 0; i < modes.Length; i++)
            {
                int idx = i;
                M3Button b = new M3Button(modes[i], theme, false);
                b.Active = idx == 1;
                b.SetBounds(18 + i * (bw + 5), 346, bw, 34);
                b.Click += delegate
                {
                    for (int k = 0; k < modeBtns.Count; k++) { modeBtns[k].Active = (k == idx); modeBtns[k].Invalidate(); }
                    previewPanel.PreviewMode = idx;
                };
                modeBtns.Add(b);
                prevCard.Controls.Add(b);
            }

            // 1-click Style Profiles
            M3Card profCard = MakeCard(stack, "Готовые стили в 1 клик", "Мгновенно применяют тему, рамку, визуализатор, вид в покое и расположение", 118);
            string[] pNames = { "Material You", "Stealth OLED", "Cyber Neon", "Pro HUD", "Нижний док" };
            string[] pKeys = { "classic", "stealth", "cyber", "pro", "bottom" };
            int pbw = (profCard.Width - 36 - (pNames.Length - 1) * 6) / pNames.Length;
            for (int i = 0; i < pNames.Length; i++)
            {
                string pKey = pKeys[i];
                M3Button bp = new M3Button(pNames[i], theme, i == 0);
                bp.SetBounds(18 + i * (pbw + 6), 62, pbw, 36);
                bp.Click += delegate
                {
                    draft.ApplyProfile(pKey);
                    CommitChanges();
                    ShowPage(activePage);
                };
                profCard.Controls.Add(bp);
            }

            M3Card quickCard = MakeCard(stack, "Быстрое управление", "Моментальные действия для активного острова", 122);
            int qy = 64;
            int qbw = (quickCard.Width - 36 - 24) / 5;

            M3Button bOpen = new M3Button("Раскрыть", theme, true);
            bOpen.SetBounds(18, qy, qbw, 38);
            bOpen.Click += delegate { if (host != null) host.IslandRef.SetPinnedExpanded(true, IslandTab.Home); };
            quickCard.Controls.Add(bOpen);

            M3Button bDnd = new M3Button(draft.DndEnabled ? "DND: Вкл" : "DND: Выкл", theme, false);
            bDnd.Active = draft.DndEnabled;
            bDnd.SetBounds(18 + (qbw + 6), qy, qbw, 38);
            bDnd.Click += delegate
            {
                draft.DndEnabled = !draft.DndEnabled;
                bDnd.Text = draft.DndEnabled ? "DND: Вкл" : "DND: Выкл";
                bDnd.Active = draft.DndEnabled;
                CommitChanges();
            };
            quickCard.Controls.Add(bDnd);

            M3Button bAwake = new M3Button(draft.KeepAwakeEnabled ? "Awake: Вкл" : "Awake: Выкл", theme, false);
            bAwake.Active = draft.KeepAwakeEnabled;
            bAwake.SetBounds(18 + (qbw + 6) * 2, qy, qbw, 38);
            bAwake.Click += delegate
            {
                draft.KeepAwakeEnabled = !draft.KeepAwakeEnabled;
                bAwake.Text = draft.KeepAwakeEnabled ? "Awake: Вкл" : "Awake: Выкл";
                bAwake.Active = draft.KeepAwakeEnabled;
                CommitChanges();
            };
            quickCard.Controls.Add(bAwake);

            M3Button bMic = new M3Button("Микрофон", theme, false);
            bMic.SetBounds(18 + (qbw + 6) * 3, qy, qbw, 38);
            bMic.Click += delegate { if (host != null) host.ToggleMicMute(); };
            quickCard.Controls.Add(bMic);

            M3Button bShot = new M3Button("Скриншот", theme, false);
            bShot.SetBounds(18 + (qbw + 6) * 4, qy, qbw, 38);
            bShot.Click += delegate { if (host != null) host.TakeScreenshotAction(); };
            quickCard.Controls.Add(bShot);
        }

        // ====================================================== PAGE 1: APPEARANCE
        private void BuildAppearancePage(FlowLayoutPanel stack)
        {
            M3Card themeCard = MakeCard(stack, "Цветовая тема Material You (12 пресетов)", "Динамический акцент Windows + обложки треков или 12 авторских палитр", 316);
            string[] tNames = {
                "Dynamic", "OLED", "Glass", "Lavender",
                "Emerald", "Sunset", "Ocean", "Custom",
                "Sakura", "Amber", "Crimson", "Cyberpunk"
            };
            int colW = (themeCard.Width - 36 - 18) / 4;
            List<M3Button> tBtns = new List<M3Button>();
            for (int i = 0; i < tNames.Length; i++)
            {
                int idx = i;
                int row = i / 4;
                int col = i % 4;
                M3Button b = new M3Button(tNames[i], theme, false);
                b.Active = (int)draft.Theme == idx;
                b.SetBounds(18 + col * (colW + 6), 60 + row * 42, colW, 34);
                b.Click += delegate
                {
                    draft.Theme = (ThemePreset)idx;
                    for (int k = 0; k < tBtns.Count; k++) { tBtns[k].Active = (k == idx); }
                    CommitChanges();
                    ShowPage(activePage);
                };
                tBtns.Add(b);
                themeCard.Controls.Add(b);
            }

            themeCard.Controls.Add(MakeLabel("Свой цвет акцента (HEX):", 18, 194, true, false));
            TextBox tbHex = MakeTextBox(draft.CustomAccentHex, 200, 190, 108);
            themeCard.Controls.Add(tbHex);
            M3Button btnPick = new M3Button("Выбрать...", theme, false);
            btnPick.SetBounds(318, 186, 108, 30);
            btnPick.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    cd.Color = draft.GetCustomAccentColor();
                    if (cd.ShowDialog() == DialogResult.OK)
                    {
                        draft.CustomAccentHex = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", cd.Color.R, cd.Color.G, cd.Color.B);
                        draft.Theme = ThemePreset.Custom;
                        tbHex.Text = draft.CustomAccentHex;
                        CommitChanges();
                        ShowPage(activePage);
                    }
                }
            };
            themeCard.Controls.Add(btnPick);

            M3Button btnApplyHex = new M3Button("Применить", theme, true);
            btnApplyHex.SetBounds(434, 186, 108, 30);
            btnApplyHex.Click += delegate
            {
                draft.CustomAccentHex = Settings.NormalizeHex(tbHex.Text);
                draft.Theme = ThemePreset.Custom;
                CommitChanges();
                ShowPage(activePage);
            };
            themeCard.Controls.Add(btnApplyHex);

            AddSwitchRow(themeCard, "Свой цвет фона оболочки острова", "Переопределяет базовый цвет корпуса острова", draft.UseCustomSurface, 228,
                delegate(bool v) { draft.UseCustomSurface = v; CommitChanges(); });

            themeCard.Controls.Add(MakeLabel("Фон оболочки (HEX):", 18, 276, true, false));
            TextBox tbSurf = MakeTextBox(draft.CustomSurfaceHex, 200, 272, 108);
            themeCard.Controls.Add(tbSurf);
            M3Button btnPickSurf = new M3Button("Палитра...", theme, false);
            btnPickSurf.SetBounds(318, 268, 108, 30);
            btnPickSurf.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    cd.Color = draft.GetCustomSurfaceColor();
                    if (cd.ShowDialog() == DialogResult.OK)
                    {
                        draft.CustomSurfaceHex = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", cd.Color.R, cd.Color.G, cd.Color.B);
                        draft.UseCustomSurface = true;
                        tbSurf.Text = draft.CustomSurfaceHex;
                        CommitChanges();
                        ShowPage(activePage);
                    }
                }
            };
            themeCard.Controls.Add(btnPickSurf);

            M3Button btnApplySurf = new M3Button("Применить", theme, false);
            btnApplySurf.SetBounds(434, 268, 108, 30);
            btnApplySurf.Click += delegate
            {
                draft.CustomSurfaceHex = Settings.NormalizeHex(tbSurf.Text);
                draft.UseCustomSurface = true;
                CommitChanges();
                ShowPage(activePage);
            };
            themeCard.Controls.Add(btnApplySurf);

            // Idle Style, Border/Rim & Visualizer Card
            M3Card decoCard = MakeCard(stack, "Вид в покое, рамка и визуализатор", "Полная кастомизация свернутой капсулы, свечения и аудио-волны", 214);
            decoCard.Controls.Add(MakeLabel("Вид в покое", 18, 66, true, false));
            M3Segmented segIdle = new M3Segmented(theme, new string[] { "Точка", "Часы", "Часы+Пог.", "CPU/RAM", "Чистый" }, (int)draft.IdleStyle);
            segIdle.SetBounds(185, 58, decoCard.Width - 203, 36);
            segIdle.SelectedChanged += delegate(int i) { draft.IdleStyle = (IdlePillStyle)i; CommitChanges(); };
            decoCard.Controls.Add(segIdle);

            decoCard.Controls.Add(MakeLabel("Рамка и аура", 18, 114, true, false));
            M3Segmented segRim = new M3Segmented(theme, new string[] { "Tonal", "Glow (Аура)", "Neon", "Нет" }, (int)draft.Border);
            segRim.SetBounds(185, 106, decoCard.Width - 203, 36);
            segRim.SelectedChanged += delegate(int i) { draft.Border = (RimStyle)i; CommitChanges(); };
            decoCard.Controls.Add(segRim);

            decoCard.Controls.Add(MakeLabel("Визуализатор", 18, 162, true, false));
            M3Segmented segViz = new M3Segmented(theme, new string[] { "Столбцы", "Волна", "Точки", "Спектр" }, (int)draft.Visualizer);
            segViz.SetBounds(185, 154, decoCard.Width - 203, 36);
            segViz.SelectedChanged += delegate(int i) { draft.Visualizer = (VisualizerStyle)i; CommitChanges(); };
            decoCard.Controls.Add(segViz);

            // Shape, Opacity, Shadow, Font & Spring Card
            M3Card styleCard = MakeCard(stack, "Форма, тени, шрифт и анимация", "Настройка прозрачности, глубины тени, размера текста и пружины", 316);
            styleCard.Controls.Add(MakeLabel("Прозрачность острова", 18, 62, true, false));
            M3Slider slOp = new M3Slider(theme, Settings.MinOpacity, Settings.MaxOpacity, draft.Opacity, "%");
            slOp.SetBounds(210, 54, styleCard.Width - 228, 34);
            slOp.ValueChanged += delegate(int v) { draft.Opacity = v; CommitChanges(); };
            styleCard.Controls.Add(slOp);

            styleCard.Controls.Add(MakeLabel("Глубина тени", 18, 106, true, false));
            M3Slider slSh = new M3Slider(theme, 0, 100, draft.ShadowStrength, "%");
            slSh.SetBounds(210, 98, styleCard.Width - 228, 34);
            slSh.ValueChanged += delegate(int v) { draft.ShadowStrength = v; CommitChanges(); };
            styleCard.Controls.Add(slSh);

            styleCard.Controls.Add(MakeLabel("Масштаб шрифта", 18, 150, true, false));
            M3Slider slFs = new M3Slider(theme, 85, 120, draft.FontScale, "%");
            slFs.SetBounds(210, 142, styleCard.Width - 228, 34);
            slFs.ValueChanged += delegate(int v) { draft.FontScale = v; CommitChanges(); };
            styleCard.Controls.Add(slFs);

            styleCard.Controls.Add(MakeLabel("Скругление углов", 18, 200, true, false));
            M3Segmented segCorner = new M3Segmented(theme, new string[] { "Pill (28dp)", "Rounded (20dp)", "Compact (14dp)" }, (int)draft.Corners);
            segCorner.SetBounds(210, 192, styleCard.Width - 228, 36);
            segCorner.SelectedChanged += delegate(int i) { draft.Corners = (CornerStyle)i; CommitChanges(); };
            styleCard.Controls.Add(segCorner);

            styleCard.Controls.Add(MakeLabel("Физика пружины", 18, 250, true, false));
            M3Segmented segSpring = new M3Segmented(theme, new string[] { "Плавная", "Стандарт", "Быстрая" }, (int)draft.Spring);
            segSpring.SetBounds(210, 242, styleCard.Width - 228, 36);
            segSpring.SelectedChanged += delegate(int i) { draft.Spring = (SpringPreset)i; CommitChanges(); };
            styleCard.Controls.Add(segSpring);

            M3Card clockCard = MakeCard(stack, "Часы и тема Студии", null, 186);
            AddSwitchRow(clockCard, "Показывать секунды", "Отображать HH:mm:ss на вкладке Главная", draft.ShowSeconds, 46,
                delegate(bool v) { draft.ShowSeconds = v; CommitChanges(); });
            AddSwitchRow(clockCard, "12-часовой формат", "Использовать AM/PM вместо 24 часов", draft.Use12HourClock, 92,
                delegate(bool v) { draft.Use12HourClock = v; CommitChanges(); });
            AddSwitchRow(clockCard, "Тёмная тема Dynamic Island Studio", "Переключение светлого/тёмного интерфейса приложения", draft.StudioDark, 138,
                delegate(bool v) { draft.StudioDark = v; CommitChanges(); ShowPage(activePage); });
        }

        // ====================================================== PAGE 2: LAYOUT
        private void BuildLayoutPage(FlowLayoutPanel stack)
        {
            M3Card sizeCard = MakeCard(stack, "Положение и размеры капсулы", "Верхний или нижний край экрана, отступ и точные габариты", 374);

            sizeCard.Controls.Add(MakeLabel("Край экрана", 18, 64, true, false));
            M3Segmented segEdge = new M3Segmented(theme, new string[] { "Сверху экрана", "Снизу (Нижний док)" }, (int)draft.Edge);
            segEdge.SetBounds(210, 56, sizeCard.Width - 228, 36);
            segEdge.SelectedChanged += delegate(int i) { draft.Edge = (ScreenEdge)i; CommitChanges(); };
            sizeCard.Controls.Add(segEdge);

            sizeCard.Controls.Add(MakeLabel("Отступ от края (Y)", 18, 110, true, false));
            M3Slider slMY = new M3Slider(theme, 0, 40, draft.MarginY, " px");
            slMY.SetBounds(210, 102, sizeCard.Width - 228, 34);
            slMY.ValueChanged += delegate(int v) { draft.MarginY = v; CommitChanges(); };
            sizeCard.Controls.Add(slMY);

            sizeCard.Controls.Add(MakeLabel("Ширина в покое", 18, 152, true, false));
            M3Slider slIdle = new M3Slider(theme, Settings.MinIdleWidth, Settings.MaxIdleWidth, draft.IdleWidth, " px");
            slIdle.SetBounds(210, 144, sizeCard.Width - 228, 34);
            slIdle.ValueChanged += delegate(int v) { draft.IdleWidth = v; CommitChanges(); };
            sizeCard.Controls.Add(slIdle);

            sizeCard.Controls.Add(MakeLabel("Высота в покое", 18, 194, true, false));
            M3Slider slIdleH = new M3Slider(theme, Settings.MinIdleHeight, Settings.MaxIdleHeight, draft.IdleHeight, " px");
            slIdleH.SetBounds(210, 186, sizeCard.Width - 228, 34);
            slIdleH.ValueChanged += delegate(int v) { draft.IdleHeight = v; CommitChanges(); };
            sizeCard.Controls.Add(slIdleH);

            sizeCard.Controls.Add(MakeLabel("Ширина при раскрытии", 18, 236, true, false));
            M3Slider slOpen = new M3Slider(theme, Settings.MinOpenWidth, 1400, Math.Min(1400, draft.OpenWidth), " px");
            slOpen.SetBounds(210, 228, sizeCard.Width - 228, 34);
            slOpen.ValueChanged += delegate(int v) { draft.OpenWidth = v; CommitChanges(); };
            sizeCard.Controls.Add(slOpen);

            sizeCard.Controls.Add(MakeLabel("Высота при раскрытии", 18, 278, true, false));
            M3Slider slOpenH = new M3Slider(theme, Settings.MinOpenHeight, Settings.MaxOpenHeight, draft.OpenHeight, " px");
            slOpenH.SetBounds(210, 270, sizeCard.Width - 228, 34);
            slOpenH.ValueChanged += delegate(int v) { draft.OpenHeight = v; CommitChanges(); };
            sizeCard.Controls.Add(slOpenH);

            sizeCard.Controls.Add(MakeLabel("Смещение по X", 18, 322, true, false));
            M3Slider slOff = new M3Slider(theme, -800, 800, Math.Max(-800, Math.Min(800, draft.OffsetX)), " px");
            slOff.SetBounds(210, 314, sizeCard.Width - 330, 34);
            slOff.ValueChanged += delegate(int v) { draft.OffsetX = v; CommitChanges(); };
            sizeCard.Controls.Add(slOff);

            M3Button btnCtr = new M3Button("Центр", theme, false);
            btnCtr.SetBounds(sizeCard.Width - 108, 314, 90, 32);
            btnCtr.Click += delegate { draft.OffsetX = 0; slOff.Value = 0; CommitChanges(); };
            sizeCard.Controls.Add(btnCtr);

            // Behavior & Triggers Card
            M3Card behCard = MakeCard(stack, "Поведение и взаимодействие", "Настройте триггер раскрытия, задержки, стартовую вкладку и Quick Dock", 296);

            behCard.Controls.Add(MakeLabel("Способ раскрытия", 18, 64, true, false));
            M3Segmented segTrig = new M3Segmented(theme, new string[] { "Наведение (Hover)", "По клику (Click)" }, (int)draft.OpenTrigger);
            segTrig.SetBounds(210, 56, behCard.Width - 228, 36);
            segTrig.SelectedChanged += delegate(int i) { draft.OpenTrigger = (OpenTriggerMode)i; CommitChanges(); };
            behCard.Controls.Add(segTrig);

            behCard.Controls.Add(MakeLabel("Задержка открытия", 18, 110, true, false));
            M3Slider slHD = new M3Slider(theme, 0, 600, draft.HoverDelayMs, " мс");
            slHD.SetBounds(210, 102, behCard.Width - 228, 34);
            slHD.ValueChanged += delegate(int v) { draft.HoverDelayMs = v; CommitChanges(); };
            behCard.Controls.Add(slHD);

            behCard.Controls.Add(MakeLabel("Задержка закрытия", 18, 152, true, false));
            M3Slider slCD = new M3Slider(theme, 0, 1500, draft.CloseDelayMs, " мс");
            slCD.SetBounds(210, 144, behCard.Width - 228, 34);
            slCD.ValueChanged += delegate(int v) { draft.CloseDelayMs = v; CommitChanges(); };
            behCard.Controls.Add(slCD);

            behCard.Controls.Add(MakeLabel("Стартовая вкладка", 18, 198, true, false));
            M3Segmented segDefTab = new M3Segmented(theme, new string[] { "Последняя", "Home", "Mon", "Tools", "Shelf", "Notes" }, draft.DefaultTab + 1);
            segDefTab.SetBounds(210, 190, behCard.Width - 228, 36);
            segDefTab.SelectedChanged += delegate(int i) { draft.DefaultTab = i - 1; CommitChanges(); };
            behCard.Controls.Add(segDefTab);

            AddSwitchRow(behCard, "Показывать нижнюю панель (Quick Dock)", "Кнопки DND, Awake, Скриншот, Микрофон, Блокировка и Студия", draft.ShowQuickDock, 240,
                delegate(bool v) { draft.ShowQuickDock = v; CommitChanges(); });

            M3Card screenCard = MakeCard(stack, "Монитор и полноэкранный режим", "Выберите дисплей для острова и реакцию на полноэкранные окна", 174);
            screenCard.Controls.Add(MakeLabel("Монитор", 18, 66, true, false));
            int screenCount = 1;
            try { screenCount = Math.Max(1, Screen.AllScreens.Length); } catch { }
            List<string> monOpts = new List<string>();
            monOpts.Add("Основной");
            for (int i = 0; i < Math.Min(3, screenCount); i++) monOpts.Add("Дисплей " + (i + 1));
            int monSel = draft.MonitorIndex < 0 ? 0 : Math.Min(monOpts.Count - 1, draft.MonitorIndex + 1);
            M3Segmented segMon = new M3Segmented(theme, monOpts.ToArray(), monSel);
            segMon.SetBounds(210, 58, screenCard.Width - 228, 36);
            segMon.SelectedChanged += delegate(int idx)
            {
                draft.MonitorIndex = idx == 0 ? -1 : (idx - 1);
                CommitChanges();
            };
            screenCard.Controls.Add(segMon);

            screenCard.Controls.Add(MakeLabel("В полноэкранном режиме", 18, 118, true, false));
            M3Segmented segFs = new M3Segmented(theme, new string[] { "Плоская полоса", "Скрывать", "Не сворачивать" }, (int)draft.FullscreenMode);
            segFs.SetBounds(210, 110, screenCard.Width - 228, 36);
            segFs.SelectedChanged += delegate(int idx) { draft.FullscreenMode = (FullscreenBehavior)idx; CommitChanges(); };
            screenCard.Controls.Add(segFs);
        }

        // ====================================================== PAGE 3: MODULES
        private void BuildModulesPage(FlowLayoutPanel stack)
        {
            M3Card wxCard = MakeCard(stack, "Виджет погоды (Open-Meteo)", "Бесплатный прогноз без API-ключа — отображается в шапке и календаре", 180);
            AddSwitchRow(wxCard, "Показывать погоду", "Автоматическое обновление каждые 20 минут", draft.EnableWeather, 58,
                delegate(bool v) { draft.EnableWeather = v; CommitChanges(); });
            wxCard.Controls.Add(MakeLabel("Город:", 18, 112, true, false));
            TextBox tbCity = MakeTextBox(draft.WeatherCity, 90, 108, 200);
            wxCard.Controls.Add(tbCity);
            M3Button btnWxSave = new M3Button("Обновить погоду", theme, true);
            btnWxSave.SetBounds(302, 104, 150, 32);
            btnWxSave.Click += delegate
            {
                draft.WeatherCity = string.IsNullOrEmpty(tbCity.Text.Trim()) ? "Kyiv" : tbCity.Text.Trim();
                CommitChanges();
                if (host != null && host.Weather != null) host.Weather.RefreshNow();
            };
            wxCard.Controls.Add(btnWxSave);

            M3Segmented segUnit = new M3Segmented(theme, new string[] { "°C", "°F" }, draft.WeatherFahrenheit ? 1 : 0);
            segUnit.SetBounds(wxCard.Width - 130, 104, 112, 32);
            segUnit.SelectedChanged += delegate(int i) { draft.WeatherFahrenheit = (i == 1); CommitChanges(); };
            wxCard.Controls.Add(segUnit);

            M3Card modCard = MakeCard(stack, "Датчики и модули острова", "Отключайте всё лишнее для максимальной минималистичности", 638);
            int y = 58;
            AddSwitchRow(modCard, "Медиа-плеер (SMTC)", "Обложки альбомов, эквалайзер и кнопки переключения", draft.EnableMedia, y, delegate(bool v) { draft.EnableMedia = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Аудио-реактивный визуализатор", "Визуализатор реагирует на живой пик звука Windows (CoreAudio)", draft.EnableAudioReactive, y, delegate(bool v) { draft.EnableAudioReactive = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Индикатор микрофона", "Оранжевый чип при активной записи голоса", draft.EnableMic, y, delegate(bool v) { draft.EnableMic = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Индикатор зарядки", "Проценты и зелёная молния при подключении питания", draft.EnableCharge, y, delegate(bool v) { draft.EnableCharge = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "USB / Bluetooth устройства", "Карточка подключённого устройства и заряд батареи", draft.EnableDevices, y, delegate(bool v) { draft.EnableDevices = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Смена раскладки клавиатуры", "Краткий код языка: RUS, ENG, UKR", draft.EnableLanguage, y, delegate(bool v) { draft.EnableLanguage = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Wi-Fi и Bluetooth радио", "Уведомление при включении/выключении модулей", draft.EnableRadio, y, delegate(bool v) { draft.EnableRadio = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Отслеживание загрузок", "Прогресс-бар и подтверждение файлов в папке Загрузки", draft.EnableDownloads, y, delegate(bool v) { draft.EnableDownloads = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Иконки открытых приложений", "Показ иконки при запуске новой программы", draft.EnableAppLaunch, y, delegate(bool v) { draft.EnableAppLaunch = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Системный монитор (CPU / RAM / Сеть)", "Графики нагрузки в реальном времени на вкладке Монитор", draft.EnableSystemMonitor, y, delegate(bool v) { draft.EnableSystemMonitor = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Полка файлов (Drag & Drop)", "Перетаскивайте файлы прямо на остров для быстрого доступа", draft.EnableShelf, y, delegate(bool v) { draft.EnableShelf = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "История буфера обмена", "Запоминает последние скопированные текстовые фрагменты", draft.EnableClipboard, y, delegate(bool v) { draft.EnableClipboard = v; CommitChanges(); }); y += 44;
            AddSwitchRow(modCard, "Заметки и чек-лист (Notes)", "5-я вкладка острова для быстрых задач и стикер-заметки", draft.EnableNotes, y, delegate(bool v) { draft.EnableNotes = v; CommitChanges(); });
        }

        // ====================================================== PAGE 4: FOCUS & AUDIO
        private void BuildFocusPage(FlowLayoutPanel stack)
        {
            M3Card dndCard = MakeCard(stack, "Режим «Не беспокоить» (DND)", "Скрывает всплывающие карточки, чтобы ничто не отвлекало", 244);
            swDndQuick = new M3Switch(theme, draft.DndEnabled);
            dndCard.Controls.Add(MakeLabel("Включить «Не беспокоить» сейчас", 18, 60, true, false));
            dndCard.Controls.Add(MakeLabel("В свернутом острове появится значок луны", 18, 79, false, true));
            swDndQuick.Location = new Point(dndCard.Width - 70, 66);
            swDndQuick.Toggled += delegate(bool v) { draft.DndEnabled = v; CommitChanges(); };
            dndCard.Controls.Add(swDndQuick);

            AddSwitchRow(dndCard, "Расписание DND", "Автоматически включать тихий режим по времени", draft.DndScheduleEnabled, 108,
                delegate(bool v) { draft.DndScheduleEnabled = v; CommitChanges(); });

            dndCard.Controls.Add(MakeLabel("С (ЧЧ:ММ):", 18, 158, true, false));
            TextBox tbStart = MakeTextBox(string.Format("{0:00}:{1:00}", draft.DndStartHour, draft.DndStartMinute), 108, 154, 72);
            dndCard.Controls.Add(tbStart);
            dndCard.Controls.Add(MakeLabel("До (ЧЧ:ММ):", 196, 158, true, false));
            TextBox tbEnd = MakeTextBox(string.Format("{0:00}:{1:00}", draft.DndEndHour, draft.DndEndMinute), 290, 154, 72);
            dndCard.Controls.Add(tbEnd);
            M3Button btnSch = new M3Button("Сохранить время", theme, false);
            btnSch.SetBounds(376, 150, 140, 30);
            btnSch.Click += delegate
            {
                string[] ps = tbStart.Text.Split(':');
                string[] pe = tbEnd.Text.Split(':');
                int h, m;
                if (ps.Length == 2 && int.TryParse(ps[0], out h) && int.TryParse(ps[1], out m)) { draft.DndStartHour = Settings.ClampHour(h); draft.DndStartMinute = Settings.ClampMinute(m); }
                if (pe.Length == 2 && int.TryParse(pe[0], out h) && int.TryParse(pe[1], out m)) { draft.DndEndHour = Settings.ClampHour(h); draft.DndEndMinute = Settings.ClampMinute(m); }
                CommitChanges();
            };
            dndCard.Controls.Add(btnSch);

            AddSwitchRow(dndCard, "Пропускать будильники и таймеры в DND", "Важные сигналы всё равно появятся", draft.DndAllowAlarms, 192,
                delegate(bool v) { draft.DndAllowAlarms = v; CommitChanges(); });

            // Caffeine / Keep Awake + Hardware Mic Mute Card
            M3Card caffCard = MakeCard(stack, "Caffeine (Не усыплять ПК) и микрофон", "Блокирует выключение экрана Windows и позволяет мгновенно заглушить микрофон", 156);
            swAwakeQuick = new M3Switch(theme, draft.KeepAwakeEnabled);
            caffCard.Controls.Add(MakeLabel("Не усыплять экран и ПК (Keep Awake)", 18, 60, true, false));
            caffCard.Controls.Add(MakeLabel("Полезно при презентациях, загрузках и рендеринге (значок кофе в острове)", 18, 79, false, true));
            swAwakeQuick.Location = new Point(caffCard.Width - 70, 66);
            swAwakeQuick.Toggled += delegate(bool v) { draft.KeepAwakeEnabled = v; CommitChanges(); };
            caffCard.Controls.Add(swAwakeQuick);

            M3Button btnMicToggle = new M3Button("Переключить Mute микрофона", theme, false);
            btnMicToggle.SetBounds(18, 110, 240, 32);
            btnMicToggle.Click += delegate { if (host != null) host.ToggleMicMute(); };
            caffCard.Controls.Add(btnMicToggle);

            M3Card audioCard = MakeCard(stack, "Звуковые эффекты и Помодоро", "Мягкие синтезированные звуки Material и длительность сессий фокуса", 214);
            AddSwitchRow(audioCard, "Звуковые эффекты острова", "Отклики на переключения, уведомления и окончание таймера", draft.SoundsEnabled, 58,
                delegate(bool v) { draft.SoundsEnabled = v; CommitChanges(); });

            M3Button bTest1 = new M3Button("Тест: Уведомление", theme, false);
            bTest1.SetBounds(18, 108, 165, 32);
            bTest1.Click += delegate { SoundEffects.Play(SoundKind.Notify, true, false); };
            audioCard.Controls.Add(bTest1);

            M3Button bTest2 = new M3Button("Тест: Таймер", theme, false);
            bTest2.SetBounds(192, 108, 145, 32);
            bTest2.Click += delegate { SoundEffects.Play(SoundKind.TimerDone, true, false); };
            audioCard.Controls.Add(bTest2);

            audioCard.Controls.Add(MakeLabel("Помодоро (работа):", 18, 152, true, false));
            M3Slider slWork = new M3Slider(theme, 5, 90, draft.PomodoroWorkMin, " м");
            slWork.SetBounds(180, 144, 180, 32);
            slWork.ValueChanged += delegate(int v) { draft.PomodoroWorkMin = v; CommitChanges(); };
            audioCard.Controls.Add(slWork);

            audioCard.Controls.Add(MakeLabel("Перерыв:", 380, 152, true, false));
            M3Slider slBreak = new M3Slider(theme, 1, 30, draft.PomodoroBreakMin, " м");
            slBreak.SetBounds(460, 144, audioCard.Width - 478, 32);
            slBreak.ValueChanged += delegate(int v) { draft.PomodoroBreakMin = v; CommitChanges(); };
            audioCard.Controls.Add(slBreak);

            M3Card hkCard = MakeCard(stack, "Глобальные горячие клавиши", "Работают из любого приложения Windows (формат: Alt+I, Alt+Shift+D)", 218);
            AddSwitchRow(hkCard, "Включить глобальные горячие клавиши", "Мгновенное управление островом с клавиатуры", draft.HotkeysEnabled, 58,
                delegate(bool v) { draft.HotkeysEnabled = v; CommitChanges(); });

            hkCard.Controls.Add(MakeLabel("Раскрыть остров:", 18, 110, false, true));
            TextBox hk1 = MakeTextBox(draft.HotkeyToggleIsland, 150, 106, 130);
            hkCard.Controls.Add(hk1);

            hkCard.Controls.Add(MakeLabel("Не беспокоить:", 310, 110, false, true));
            TextBox hk2 = MakeTextBox(draft.HotkeyToggleDnd, 430, 106, 130);
            hkCard.Controls.Add(hk2);

            hkCard.Controls.Add(MakeLabel("Помодоро:", 18, 146, false, true));
            TextBox hk3 = MakeTextBox(draft.HotkeyPomodoro, 150, 142, 130);
            hkCard.Controls.Add(hk3);

            hkCard.Controls.Add(MakeLabel("Открыть Студию:", 310, 146, false, true));
            TextBox hk4 = MakeTextBox(draft.HotkeyOpenStudio, 430, 142, 130);
            hkCard.Controls.Add(hk4);

            M3Button btnHk = new M3Button("Применить клавиши", theme, true);
            btnHk.SetBounds(18, 178, 175, 30);
            btnHk.Click += delegate
            {
                draft.HotkeyToggleIsland = hk1.Text.Trim();
                draft.HotkeyToggleDnd = hk2.Text.Trim();
                draft.HotkeyPomodoro = hk3.Text.Trim();
                draft.HotkeyOpenStudio = hk4.Text.Trim();
                CommitChanges();
            };
            hkCard.Controls.Add(btnHk);
        }

        // ====================================================== PAGE 5: ACTIONS
        private void BuildActionsPage(FlowLayoutPanel stack)
        {
            M3Card notesCard = MakeCard(stack, "Заметки и чек-лист острова (Notes)", "Добавляйте задачи и редактируйте стикер — они сразу появятся на 5-й вкладке острова", 218);
            notesCard.Controls.Add(MakeLabel("Новая задача:", 18, 66, true, false));
            TextBox tbTodo = MakeTextBox("", 125, 62, 260);
            notesCard.Controls.Add(tbTodo);

            M3Button bAddTodo = new M3Button("Добавить", theme, true);
            bAddTodo.SetBounds(395, 58, 110, 32);
            bAddTodo.Click += delegate
            {
                string txt = tbTodo.Text.Trim();
                if (txt.Length > 0 && host != null && host.Notes != null)
                {
                    host.Notes.AddTodo(txt);
                    tbTodo.Text = "";
                    host.IslandRef.SetPinnedExpanded(true, IslandTab.Notes);
                }
            };
            notesCard.Controls.Add(bAddTodo);

            M3Button bClrTodo = new M3Button("Очистить готовые", theme, false);
            bClrTodo.SetBounds(512, 58, 142, 32);
            bClrTodo.Click += delegate
            {
                if (host != null && host.Notes != null) host.Notes.ClearDone();
            };
            notesCard.Controls.Add(bClrTodo);

            notesCard.Controls.Add(MakeLabel("Быстрый стикер:", 18, 106, true, false));
            TextBox tbSticky = new TextBox();
            tbSticky.Multiline = true;
            tbSticky.ScrollBars = ScrollBars.Vertical;
            tbSticky.BorderStyle = BorderStyle.FixedSingle;
            tbSticky.BackColor = theme.Pal.SurfaceHigh;
            tbSticky.ForeColor = theme.Pal.OnSurface;
            tbSticky.Font = Fonts.Get("Segoe UI Variable Text", 9.4f, FontStyle.Regular);
            tbSticky.SetBounds(18, 128, notesCard.Width - 170, 72);
            tbSticky.Text = (host != null && host.Notes != null) ? host.Notes.StickyNote : "";
            notesCard.Controls.Add(tbSticky);

            M3Button bSaveSticky = new M3Button("Сохранить стикер", theme, true);
            bSaveSticky.SetBounds(notesCard.Width - 144, 128, 126, 34);
            bSaveSticky.Click += delegate
            {
                if (host != null && host.Notes != null)
                {
                    host.Notes.StickyNote = tbSticky.Text;
                    host.IslandRef.SetPinnedExpanded(true, IslandTab.Notes);
                }
            };
            notesCard.Controls.Add(bSaveSticky);

            M3Button bOpenNotes = new M3Button("Открыть Notes", theme, false);
            bOpenNotes.SetBounds(notesCard.Width - 144, 168, 126, 32);
            bOpenNotes.Click += delegate { if (host != null) host.IslandRef.SetPinnedExpanded(true, IslandTab.Notes); };
            notesCard.Controls.Add(bOpenNotes);

            M3Card timerCard = MakeCard(stack, "Таймер, Помодоро и Секундомер", "Запускайте активности прямо из Студии без командной строки", 168);
            timerCard.Controls.Add(MakeLabel("Длительность:", 18, 66, true, false));
            TextBox tbDur = MakeTextBox("10m", 125, 62, 85);
            timerCard.Controls.Add(tbDur);
            timerCard.Controls.Add(MakeLabel("Подпись:", 224, 66, true, false));
            TextBox tbLbl = MakeTextBox("Фокус", 296, 62, 160);
            timerCard.Controls.Add(tbLbl);

            M3Button bTStart = new M3Button("Старт таймера", theme, true);
            bTStart.SetBounds(470, 58, 130, 32);
            bTStart.Click += delegate
            {
                if (host != null) host.RunActivityCommand("timer " + tbDur.Text.Trim() + " \"" + tbLbl.Text.Trim() + "\"");
            };
            timerCard.Controls.Add(bTStart);

            int b2w = (timerCard.Width - 36 - 18) / 4;
            M3Button bPomo = new M3Button("Помодоро Старт", theme, false);
            bPomo.SetBounds(18, 112, b2w, 34);
            bPomo.Click += delegate { if (host != null) host.RunActivityCommand("pomodoro start"); };
            timerCard.Controls.Add(bPomo);

            M3Button bSw = new M3Button("Секундомер", theme, false);
            bSw.SetBounds(18 + (b2w + 6), 112, b2w, 34);
            bSw.Click += delegate { if (host != null) host.RunActivityCommand("stopwatch start"); };
            timerCard.Controls.Add(bSw);

            M3Button bAl = new M3Button("Будильник сейчас", theme, false);
            bAl.SetBounds(18 + (b2w + 6) * 2, 112, b2w, 34);
            bAl.Click += delegate { if (host != null) host.RunActivityCommand("alarm now"); };
            timerCard.Controls.Add(bAl);

            M3Button bClr = new M3Button("Очистить всё", theme, false);
            bClr.Danger = true;
            bClr.SetBounds(18 + (b2w + 6) * 3, 112, b2w, 34);
            bClr.Click += delegate { if (host != null) host.RunActivityCommand("clear"); };
            timerCard.Controls.Add(bClr);

            M3Card notifyCard = MakeCard(stack, "Отправить уведомление на остров", "Проверка внешнего вида карточек или быстрая заметка", 142);
            notifyCard.Controls.Add(MakeLabel("Заголовок:", 18, 66, true, false));
            TextBox tbNT = MakeTextBox("Сборка завершена", 104, 62, 190);
            notifyCard.Controls.Add(tbNT);
            notifyCard.Controls.Add(MakeLabel("Текст:", 308, 66, true, false));
            TextBox tbNB = MakeTextBox("Все тесты пройдены успешно", 358, 62, 200);
            notifyCard.Controls.Add(tbNB);

            M3Button bSend = new M3Button("Показать карточку", theme, true);
            bSend.SetBounds(18, 98, 175, 32);
            bSend.Click += delegate
            {
                if (host != null) host.RunActivityCommand("notify \"" + tbNT.Text.Trim() + "\" \"" + tbNB.Text.Trim() + "\"");
            };
            notifyCard.Controls.Add(bSend);

            M3Card shelfCard = MakeCard(stack, "Полка файлов и буфер обмена", "Добавляйте файлы вручную или очищайте сохранённую историю", 118);
            M3Button bAddFile = new M3Button("Добавить файл на полку...", theme, true);
            bAddFile.SetBounds(18, 64, 210, 34);
            bAddFile.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Multiselect = true;
                    if (ofd.ShowDialog() == DialogResult.OK && host != null && host.Shelf != null)
                    {
                        foreach (string f in ofd.FileNames) host.Shelf.AddFile(f);
                        host.IslandRef.SetPinnedExpanded(true, IslandTab.Shelf);
                    }
                }
            };
            shelfCard.Controls.Add(bAddFile);

            M3Button bClrFiles = new M3Button("Очистить полку", theme, false);
            bClrFiles.SetBounds(238, 64, 150, 34);
            bClrFiles.Click += delegate { if (host != null && host.Shelf != null) host.Shelf.ClearFiles(); };
            shelfCard.Controls.Add(bClrFiles);

            M3Button bClrClips = new M3Button("Очистить буфер", theme, false);
            bClrClips.SetBounds(398, 64, 150, 34);
            bClrClips.Click += delegate { if (host != null && host.Shelf != null) host.Shelf.ClearClips(); };
            shelfCard.Controls.Add(bClrClips);
        }

        // ====================================================== PAGE 6: SYSTEM
        private void BuildSystemPage(FlowLayoutPanel stack)
        {
            M3Card sysCard = MakeCard(stack, "Интеграция с Windows и настройки", "Автозапуск, резервное копирование и сброс конфигурации", 162);
            bool autoStart = host != null && host.IsAutoStartEnabled;
            AddSwitchRow(sysCard, "Запускать вместе с Windows", "Добавляет Dynamic Island в автозагрузку текущего пользователя (HKCU)", autoStart, 58,
                delegate(bool v) { if (host != null) host.SetAutoStart(v); });

            int bw = (sysCard.Width - 36 - 18) / 4;
            M3Button bIni = new M3Button("Открыть INI", theme, false);
            bIni.SetBounds(18, 112, bw, 34);
            bIni.Click += delegate { if (host != null) host.OpenSettingsFile(); };
            sysCard.Controls.Add(bIni);

            M3Button bExp = new M3Button("Экспорт...", theme, false);
            bExp.SetBounds(18 + (bw + 6), 112, bw, 34);
            bExp.Click += delegate
            {
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Filter = "INI files (*.ini)|*.ini";
                    sfd.FileName = "dynamic-island-backup.ini";
                    if (sfd.ShowDialog() == DialogResult.OK) draft.SaveTo(sfd.FileName);
                }
            };
            sysCard.Controls.Add(bExp);

            M3Button bImp = new M3Button("Импорт...", theme, false);
            bImp.SetBounds(18 + (bw + 6) * 2, 112, bw, 34);
            bImp.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Filter = "INI files (*.ini)|*.ini";
                    if (ofd.ShowDialog() == DialogResult.OK)
                    {
                        Settings loaded = Settings.LoadFrom(ofd.FileName, false);
                        draft.CopyFrom(loaded);
                        CommitChanges();
                        ShowPage(activePage);
                    }
                }
            };
            sysCard.Controls.Add(bImp);

            M3Button bRst = new M3Button("Сбросить всё", theme, false);
            bRst.Danger = true;
            bRst.SetBounds(18 + (bw + 6) * 3, 112, bw, 34);
            bRst.Click += delegate
            {
                draft.CopyFrom(new Settings());
                CommitChanges();
                ShowPage(activePage);
            };
            sysCard.Controls.Add(bRst);

            M3Card diagCard = MakeCard(stack, "Живая диагностика", "Состояние датчиков, аудио, яркости, погоды и полки", 252);
            diagBox = new TextBox();
            diagBox.Multiline = true;
            diagBox.ReadOnly = true;
            diagBox.ScrollBars = ScrollBars.Vertical;
            diagBox.BorderStyle = BorderStyle.FixedSingle;
            diagBox.BackColor = theme.Pal.SurfaceLowest;
            diagBox.ForeColor = theme.Pal.OnSurface;
            diagBox.Font = Fonts.Get("Consolas", 9.0f, FontStyle.Regular);
            diagBox.SetBounds(18, 60, diagCard.Width - 36, 134);
            diagBox.Text = host != null ? host.BuildDiagnosticsText() : "Offline preview mode";
            diagCard.Controls.Add(diagBox);

            M3Button bRef = new M3Button("Обновить диагностику", theme, true);
            bRef.SetBounds(18, 204, 185, 32);
            bRef.Click += delegate { if (host != null && diagBox != null) diagBox.Text = host.BuildDiagnosticsText(); };
            diagCard.Controls.Add(bRef);

            M3Button bCopy = new M3Button("Скопировать", theme, false);
            bCopy.SetBounds(212, 204, 130, 32);
            bCopy.Click += delegate { try { Clipboard.SetText(diagBox.Text); } catch { } };
            diagCard.Controls.Add(bCopy);
        }

        // ==================================================== Headless Snapshot Renderer
        /// <summary>
        /// Renders visual snapshots of Dynamic Island Studio (dark + light) using pure GDI+
        /// without requiring a window server, for automated visual inspection and README shots.
        /// </summary>
        internal static int RenderSnapshots(string folder)
        {
            try
            {
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                Settings sDark = new Settings();
                sDark.StudioDark = true;
                RenderStudioShot(Path.Combine(folder, "studio-dashboard.png"), sDark, 0);
                RenderStudioShot(Path.Combine(folder, "studio-appearance.png"), sDark, 1);

                Settings sLight = new Settings();
                sLight.StudioDark = false;
                sLight.Theme = ThemePreset.Emerald;
                RenderStudioShot(Path.Combine(folder, "studio-light.png"), sLight, 0);

                Console.WriteLine("STUDIO SNAPSHOT OK");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("STUDIO SNAPSHOT FAIL: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        private static void RenderStudioShot(string path, Settings s, int page)
        {
            const int W = 1000, H = 700;
            StudioTheme t = StudioTheme.Build(s);
            M3Palette p = t.Pal;

            using (Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(p.SurfaceLowest);

                // Left Nav Rail
                using (SolidBrush rb = new SolidBrush(p.SurfaceContainer))
                    g.FillRectangle(rb, 0, 0, 216, H);
                using (Pen sep = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 95), 1f))
                    g.DrawLine(sep, 215, 0, 215, H);

                RectangleF pillIco = new RectangleF(20, 22, 42, 20);
                using (SolidBrush b = new SolidBrush(p.PrimaryContainer)) Island.FillRound(g, b, pillIco, 10f);
                using (SolidBrush dot = new SolidBrush(p.Primary)) g.FillEllipse(dot, 45, 27, 10, 10);
                using (SolidBrush bar = new SolidBrush(p.OnPrimaryContainer)) Island.FillRound(g, bar, new RectangleF(26, 29, 13, 6), 3f);

                Font fBrand = Fonts.Get("Segoe UI Variable Display", 12.2f, FontStyle.Bold);
                Font fSub = Fonts.Get("Segoe UI Variable Text", 8.6f, FontStyle.Regular);
                Font fNav = Fonts.Get("Segoe UI Variable Text", 10.0f, FontStyle.Bold);
                Font fHdr = Fonts.Get("Segoe UI Variable Display", 17.5f, FontStyle.Bold);
                Font fCardT = Fonts.Get("Segoe UI Variable Display", 11.2f, FontStyle.Bold);
                Font fTxt = Fonts.Get("Segoe UI Variable Text", 9.0f, FontStyle.Bold);

                using (SolidBrush ink = new SolidBrush(p.OnSurface))
                using (SolidBrush dim = new SolidBrush(p.OnSurfaceVariant))
                using (StringFormat sfL = new StringFormat())
                using (StringFormat sfC = new StringFormat())
                {
                    sfL.LineAlignment = StringAlignment.Center; sfL.Alignment = StringAlignment.Near;
                    sfC.LineAlignment = StringAlignment.Center; sfC.Alignment = StringAlignment.Center;

                    g.DrawString("Dynamic Island", fBrand, ink, 70, 16);
                    g.DrawString("Material You Studio", fSub, dim, 70, 36);

                    for (int i = 0; i < NavTitles.Length; i++)
                    {
                        RectangleF ir = new RectangleF(14, 78 + i * 48, 188, 40);
                        bool sel = i == page;
                        if (sel) using (SolidBrush sb = new SolidBrush(p.PrimaryContainer)) Island.FillRound(g, sb, ir, 20f);
                        using (SolidBrush dt = new SolidBrush(sel ? p.Primary : M3Theme.WithAlpha(p.OnSurfaceVariant, 150)))
                            g.FillEllipse(dt, ir.X + 14, ir.Y + 16, 8, 8);
                        using (SolidBrush fg = new SolidBrush(sel ? p.OnPrimaryContainer : p.OnSurfaceVariant))
                            g.DrawString(NavTitles[i], fNav, fg, new RectangleF(ir.X + 32, ir.Y, ir.Width - 40, ir.Height), sfL);
                    }
                    g.DrawString("v2.1 · Material 3", fSub, dim, 22, H - 30);

                    // Header
                    g.DrawString(NavTitles[page], fHdr, ink, 240, 16);
                    g.DrawString(NavSubtitles[page], fSub, dim, 240, 48);

                    RectangleF themePill = new RectangleF(W - 122, 22, 96, 32);
                    using (SolidBrush sb = new SolidBrush(p.SecondaryContainer)) Island.FillRound(g, sb, themePill, 16f);
                    using (SolidBrush fg = new SolidBrush(p.OnSecondaryContainer))
                        g.DrawString(s.StudioDark ? "Светлая" : "Тёмная", fTxt, fg, themePill, sfC);

                    if (page == 0)
                    {
                        // Preview Card
                        RectangleF card1 = new RectangleF(240, 80, W - 264, 376);
                        using (SolidBrush cb = new SolidBrush(p.SurfaceContainer)) Island.FillRound(g, cb, card1, 20f);
                        using (Pen cr = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 120), 1f))
                        using (GraphicsPath cp = Island.Round(card1, 20f)) g.DrawPath(cr, cp);
                        g.DrawString("Живой предпросмотр острова", fCardT, ink, card1.X + 18, card1.Y + 12);
                        g.DrawString("Переключайте состояния, чтобы увидеть остров с вашими настройками", fSub, dim, card1.X + 18, card1.Y + 33);

                        RectangleF prevR = new RectangleF(card1.X + 18, card1.Y + 56, card1.Width - 36, 260);
                        using (GraphicsPath clip = Island.Round(prevR, 20f))
                        {
                            GraphicsState st = g.Save();
                            g.SetClip(clip);
                            Color c1 = M3Theme.LerpColor(p.PrimaryContainer, p.SurfaceLowest, 0.45);
                            Color c2 = M3Theme.LerpColor(p.SecondaryContainer, p.SurfaceLowest, 0.55);
                            using (LinearGradientBrush bg = new LinearGradientBrush(prevR, c1, c2, 35f))
                                g.FillRectangle(bg, prevR);
                            g.TranslateTransform(prevR.X, prevR.Y);
                            M3PreviewPanel.DrawPreviewIsland(g, s, 1, (int)prevR.Width, (int)prevR.Height);
                            g.Restore(st);
                        }

                        string[] modes = { "Покой", "Главная", "Монитор", "Таймер", "Полка", "Заметки", "Карточка" };
                        float bw = (card1.Width - 36 - (modes.Length - 1) * 5) / modes.Length;
                        for (int i = 0; i < modes.Length; i++)
                        {
                            RectangleF br = new RectangleF(card1.X + 18 + i * (bw + 5), card1.Y + 328, bw, 34);
                            bool act = i == 1;
                            using (SolidBrush bb = new SolidBrush(act ? p.Primary : p.SecondaryContainer)) Island.FillRound(g, bb, br, 17f);
                            using (SolidBrush bf = new SolidBrush(act ? p.OnPrimary : p.OnSecondaryContainer))
                                g.DrawString(modes[i], fTxt, bf, br, sfC);
                        }

                        // 1-Click Style Profiles Card
                        RectangleF cardProf = new RectangleF(240, 468, W - 264, 102);
                        using (SolidBrush cb = new SolidBrush(p.SurfaceContainer)) Island.FillRound(g, cb, cardProf, 20f);
                        using (Pen cr = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 120), 1f))
                        using (GraphicsPath cp = Island.Round(cardProf, 20f)) g.DrawPath(cr, cp);
                        g.DrawString("Готовые стили в 1 клик", fCardT, ink, cardProf.X + 18, cardProf.Y + 12);
                        g.DrawString("Мгновенно применяют тему, рамку, визуализатор, вид в покое и расположение", fSub, dim, cardProf.X + 18, cardProf.Y + 32);

                        string[] profs = { "Material You", "Stealth OLED", "Cyber Neon", "Pro HUD", "Нижний док" };
                        float pbw = (cardProf.Width - 36 - (profs.Length - 1) * 6) / profs.Length;
                        for (int i = 0; i < profs.Length; i++)
                        {
                            RectangleF br = new RectangleF(cardProf.X + 18 + i * (pbw + 6), cardProf.Y + 56, pbw, 34);
                            using (SolidBrush bb = new SolidBrush(i == 0 ? p.Primary : p.SecondaryContainer)) Island.FillRound(g, bb, br, 17f);
                            using (SolidBrush bf = new SolidBrush(i == 0 ? p.OnPrimary : p.OnSecondaryContainer))
                                g.DrawString(profs[i], fTxt, bf, br, sfC);
                        }

                        // Quick Controls Card
                        RectangleF card2 = new RectangleF(240, 582, W - 264, 102);
                        using (SolidBrush cb = new SolidBrush(p.SurfaceContainer)) Island.FillRound(g, cb, card2, 20f);
                        using (Pen cr = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 120), 1f))
                        using (GraphicsPath cp = Island.Round(card2, 20f)) g.DrawPath(cr, cp);
                        g.DrawString("Быстрое управление", fCardT, ink, card2.X + 18, card2.Y + 12);
                        g.DrawString("Моментальные действия для активного острова", fSub, dim, card2.X + 18, card2.Y + 32);

                        string[] acts = { "Раскрыть", "DND: Выкл", "Awake: Выкл", "Микрофон", "Скриншот" };
                        float abw = (card2.Width - 36 - (acts.Length - 1) * 6) / acts.Length;
                        for (int i = 0; i < acts.Length; i++)
                        {
                            RectangleF br = new RectangleF(card2.X + 18 + i * (abw + 6), card2.Y + 56, abw, 34);
                            using (SolidBrush bb = new SolidBrush(i == 0 ? p.Primary : p.SecondaryContainer)) Island.FillRound(g, bb, br, 17f);
                            using (SolidBrush bf = new SolidBrush(i == 0 ? p.OnPrimary : p.OnSecondaryContainer))
                                g.DrawString(acts[i], fTxt, bf, br, sfC);
                        }
                    }
                    else
                    {
                        // Appearance page preview: 12 Themes
                        RectangleF card1 = new RectangleF(240, 80, W - 264, 212);
                        using (SolidBrush cb = new SolidBrush(p.SurfaceContainer)) Island.FillRound(g, cb, card1, 20f);
                        using (Pen cr = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 120), 1f))
                        using (GraphicsPath cp = Island.Round(card1, 20f)) g.DrawPath(cr, cp);
                        g.DrawString("Цветовая тема Material You (12 пресетов)", fCardT, ink, card1.X + 18, card1.Y + 12);
                        g.DrawString("Динамический акцент Windows + обложки треков или 12 авторских палитр", fSub, dim, card1.X + 18, card1.Y + 33);

                        string[] tNames = {
                            "Dynamic", "OLED", "Glass", "Lavender",
                            "Emerald", "Sunset", "Ocean", "Custom",
                            "Sakura", "Amber", "Crimson", "Cyberpunk"
                        };
                        float cw = (card1.Width - 36 - 18) / 4f;
                        for (int i = 0; i < tNames.Length; i++)
                        {
                            int r = i / 4, c = i % 4;
                            RectangleF br = new RectangleF(card1.X + 18 + c * (cw + 6), card1.Y + 60 + r * 44, cw, 36);
                            bool act = i == (int)s.Theme;
                            using (SolidBrush bb = new SolidBrush(act ? p.Primary : p.SecondaryContainer)) Island.FillRound(g, bb, br, 18f);
                            using (SolidBrush bf = new SolidBrush(act ? p.OnPrimary : p.OnSecondaryContainer))
                                g.DrawString(tNames[i], fTxt, bf, br, sfC);
                        }

                        // Idle Style, Border/Rim & Visualizer Card
                        RectangleF cardDeco = new RectangleF(240, 306, W - 264, 198);
                        using (SolidBrush cb = new SolidBrush(p.SurfaceContainer)) Island.FillRound(g, cb, cardDeco, 20f);
                        using (Pen cr = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 120), 1f))
                        using (GraphicsPath cp = Island.Round(cardDeco, 20f)) g.DrawPath(cr, cp);
                        g.DrawString("Вид в покое, рамка и визуализатор", fCardT, ink, cardDeco.X + 18, cardDeco.Y + 12);
                        g.DrawString("Полная кастомизация свернутой капсулы, свечения и аудио-волны", fSub, dim, cardDeco.X + 18, cardDeco.Y + 33);

                        using (SolidBrush onPri = new SolidBrush(p.OnPrimaryContainer))
                        {
                            string[][] rows = new string[][] {
                                new string[] { "Точка", "Часы", "Часы+Пог.", "CPU/RAM", "Чистый" },
                                new string[] { "Tonal", "Glow (Аура)", "Neon", "Нет" },
                                new string[] { "Столбцы", "Волна", "Точки", "Спектр" }
                            };
                            string[] rLabels = { "Вид в покое", "Рамка и аура", "Визуализатор" };
                            int[] rSel = { (int)s.IdleStyle, (int)s.Border, (int)s.Visualizer };
                            for (int ri = 0; ri < 3; ri++)
                            {
                                float ry = cardDeco.Y + 60 + ri * 44;
                                g.DrawString(rLabels[ri], fTxt, ink, cardDeco.X + 18, ry + 8);
                                RectangleF seg = new RectangleF(cardDeco.X + 190, ry, cardDeco.Width - 208, 34);
                                using (SolidBrush sb = new SolidBrush(p.SurfaceHigh)) Island.FillRound(g, sb, seg, 17f);
                                string[] opts = rows[ri];
                                float sw = (seg.Width - 6f) / opts.Length;
                                for (int oi = 0; oi < opts.Length; oi++)
                                {
                                    RectangleF or = new RectangleF(seg.X + 3 + oi * sw, seg.Y + 3, sw, 28);
                                    bool sel = oi == rSel[ri];
                                    if (sel) using (SolidBrush sb2 = new SolidBrush(p.PrimaryContainer)) Island.FillRound(g, sb2, or, 14f);
                                    g.DrawString(opts[oi], fTxt, sel ? onPri : dim, or, sfC);
                                }
                            }
                        }

                        // Sliders Card
                        RectangleF card2 = new RectangleF(240, 518, W - 264, 166);
                        using (SolidBrush cb = new SolidBrush(p.SurfaceContainer)) Island.FillRound(g, cb, card2, 20f);
                        using (Pen cr = new Pen(M3Theme.WithAlpha(p.OutlineVariant, 120), 1f))
                        using (GraphicsPath cp = Island.Round(card2, 20f)) g.DrawPath(cr, cp);
                        g.DrawString("Форма, тени и масштаб текста", fCardT, ink, card2.X + 18, card2.Y + 12);

                        string[] sNames = { "Прозрачность: " + s.Opacity + "%", "Глубина тени: " + s.ShadowStrength + "%", "Масштаб шрифта: " + s.FontScale + "%" };
                        float[] sFrac = { (s.Opacity - 65f) / 35f, s.ShadowStrength / 100f, (s.FontScale - 85f) / 35f };
                        for (int si = 0; si < 3; si++)
                        {
                            float sy = card2.Y + 52 + si * 36;
                            g.DrawString(sNames[si], fTxt, ink, card2.X + 18, sy);
                            RectangleF tr = new RectangleF(card2.X + 220, sy + 3, card2.Width - 246, 12);
                            using (SolidBrush tb = new SolidBrush(p.SurfaceHighest)) Island.FillRound(g, tb, tr, 6f);
                            using (SolidBrush fb = new SolidBrush(p.Primary)) Island.FillRound(g, fb, new RectangleF(tr.X, tr.Y, Math.Max(12f, tr.Width * sFrac[si]), 12), 6f);
                        }
                    }
                }

                bmp.Save(path, ImageFormat.Png);
                Console.WriteLine("wrote " + path);
            }
        }
    }
}
