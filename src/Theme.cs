using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SunBright
{
    public static class Theme
    {
        private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static bool IsDark { get; private set; }

        public static void ApplyPreference(string pref)
        {
            if (string.Equals(pref, "dark", StringComparison.OrdinalIgnoreCase))
            {
                IsDark = true;
            }
            else if (string.Equals(pref, "light", StringComparison.OrdinalIgnoreCase))
            {
                IsDark = false;
            }
            else
            {
                IsDark = DetectSystemDark();
            }
        }

        private static bool DetectSystemDark()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, false))
                {
                    if (key != null)
                    {
                        object appLight = key.GetValue("AppsUseLightTheme");
                        if (appLight is int) return ((int)appLight) == 0;
                        object sysLight = key.GetValue("SystemUsesLightTheme");
                        if (sysLight is int) return ((int)sysLight) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public static Color FormBg { get { return IsDark ? Color.FromArgb(26, 28, 32) : Color.FromArgb(245, 247, 250); } }
        public static Color HeaderBg { get { return IsDark ? Color.FromArgb(36, 41, 50) : Color.FromArgb(32, 92, 148); } }
        public static Color CardBg { get { return IsDark ? Color.FromArgb(35, 38, 44) : Color.White; } }
        public static Color SubCardBg { get { return IsDark ? Color.FromArgb(33, 37, 45) : Color.FromArgb(234, 241, 248); } }
        public static Color TextPrimary { get { return IsDark ? Color.FromArgb(232, 236, 242) : Color.FromArgb(35, 42, 54); } }
        public static Color TextMuted { get { return IsDark ? Color.FromArgb(182, 190, 204) : Color.FromArgb(45, 55, 70); } }
        public static Color TextSched { get { return IsDark ? Color.FromArgb(196, 210, 228) : Color.FromArgb(30, 55, 85); } }
        public static Color BadgeBg { get { return IsDark ? Color.FromArgb(46, 53, 66) : Color.FromArgb(232, 240, 248); } }
        public static Color BadgeFg { get { return IsDark ? Color.FromArgb(138, 196, 255) : Color.FromArgb(20, 60, 110); } }
        public static Color ButtonBg { get { return IsDark ? Color.FromArgb(48, 52, 60) : Color.White; } }
        public static Color ButtonHoverBg { get { return IsDark ? Color.FromArgb(62, 68, 78) : Color.FromArgb(235, 240, 247); } }
        public static Color ButtonPressBg { get { return IsDark ? Color.FromArgb(40, 44, 52) : Color.FromArgb(222, 230, 242); } }
        public static Color ButtonFg { get { return IsDark ? Color.FromArgb(230, 234, 240) : Color.FromArgb(40, 44, 52); } }
        public static Color ButtonBorder { get { return IsDark ? Color.FromArgb(72, 78, 90) : Color.FromArgb(202, 208, 218); } }
        public static Color AccentBg { get { return IsDark ? Color.FromArgb(48, 116, 184) : Color.FromArgb(32, 92, 148); } }
        public static Color AccentHoverBg { get { return IsDark ? Color.FromArgb(62, 132, 202) : Color.FromArgb(44, 108, 170); } }
        public static Color AccentPressBg { get { return IsDark ? Color.FromArgb(38, 96, 156) : Color.FromArgb(25, 76, 126); } }
        public static Color SuccessBg { get { return IsDark ? Color.FromArgb(46, 130, 72) : Color.FromArgb(46, 125, 50); } }
        public static Color SuccessHoverBg { get { return IsDark ? Color.FromArgb(56, 148, 84) : Color.FromArgb(56, 142, 60); } }
        public static Color WindowBorder { get { return IsDark ? Color.FromArgb(64, 70, 82) : Color.FromArgb(186, 196, 210); } }
        public static Color StatusOk { get { return IsDark ? Color.FromArgb(104, 211, 128) : Color.FromArgb(30, 115, 45); } }
        public static Color StatusErr { get { return IsDark ? Color.FromArgb(244, 118, 118) : Color.FromArgb(180, 40, 40); } }
        public static Color StatusWarn { get { return IsDark ? Color.FromArgb(240, 178, 84) : Color.FromArgb(180, 95, 20); } }
        public static Color InputBg { get { return IsDark ? Color.FromArgb(30, 33, 38) : Color.White; } }
        public static Color InputFg { get { return IsDark ? Color.FromArgb(228, 232, 238) : Color.FromArgb(25, 28, 32); } }
        public static Color GridHeaderBg { get { return IsDark ? Color.FromArgb(44, 48, 56) : Color.FromArgb(240, 243, 247); } }
        public static Color GridLine { get { return IsDark ? Color.FromArgb(60, 66, 76) : Color.FromArgb(215, 220, 228); } }
        public static Color SliderTrack { get { return IsDark ? Color.FromArgb(62, 68, 80) : Color.FromArgb(206, 214, 226); } }
        public static Color SliderActive { get { return IsDark ? Color.FromArgb(76, 158, 238) : Color.FromArgb(0, 103, 192); } }
        public static Color SliderTick { get { return IsDark ? Color.FromArgb(72, 78, 92) : Color.FromArgb(196, 204, 216); } }
        public static Color ThumbOuter { get { return IsDark ? Color.FromArgb(52, 56, 66) : Color.White; } }
        public static Color ThumbBorder { get { return IsDark ? Color.FromArgb(88, 96, 112) : Color.FromArgb(170, 180, 196); } }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static bool ApplyNativeWindowStyle(Form form, bool setBorderColor)
        {
            if (form == null || !form.IsHandleCreated) return false;
            bool roundedOk = false;
            try
            {
                int darkVal = IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(form.Handle, 20, ref darkVal, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref darkVal, sizeof(int));

                // 33 = DWMWA_WINDOW_CORNER_PREFERENCE, 2 = DWMWCP_ROUND (Windows 11)
                int cornerPref = 2;
                roundedOk = DwmSetWindowAttribute(form.Handle, 33, ref cornerPref, sizeof(int)) == 0;

                if (setBorderColor)
                {
                    // 34 = DWMWA_BORDER_COLOR (Windows 11)
                    Color c = WindowBorder;
                    int colorRef = c.R | (c.G << 8) | (c.B << 16);
                    DwmSetWindowAttribute(form.Handle, 34, ref colorRef, sizeof(int));
                }
            }
            catch { }
            return roundedOk;
        }

        public static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2f;
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            if (d <= 0.5f)
            {
                path.AddRectangle(bounds);
                return path;
            }

            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void ApplyMenuTheme(ContextMenuStrip menu)
        {
            if (menu == null) return;
            menu.Renderer = new ModernToolStripRenderer();
            menu.BackColor = IsDark ? Color.FromArgb(36, 39, 46) : Color.FromArgb(249, 250, 252);
            menu.ForeColor = TextPrimary;

            foreach (ToolStripItem item in menu.Items)
            {
                item.ForeColor = menu.ForeColor;
            }
        }

        private sealed class ModernToolStripRenderer : ToolStripProfessionalRenderer
        {
            public ModernToolStripRenderer() : base(new ModernColorTable())
            {
                RoundedEdges = true;
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected)
                {
                    base.OnRenderMenuItemBackground(e);
                    return;
                }

                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var rect = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                Color sel = IsDark ? Color.FromArgb(56, 62, 74) : Color.FromArgb(228, 236, 246);
                using (var path = CreateRoundedRectPath(rect, 5f))
                using (var brush = new SolidBrush(sel))
                {
                    e.Graphics.FillPath(brush, path);
                }
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = TextPrimary;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = TextMuted;
                base.OnRenderArrow(e);
            }
        }

        private sealed class ModernColorTable : ProfessionalColorTable
        {
            private static Color Bg { get { return IsDark ? Color.FromArgb(36, 39, 46) : Color.FromArgb(249, 250, 252); } }
            private static Color Sel { get { return IsDark ? Color.FromArgb(56, 62, 74) : Color.FromArgb(228, 236, 246); } }
            private static Color Brd { get { return IsDark ? Color.FromArgb(64, 70, 82) : Color.FromArgb(204, 212, 224); } }

            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color MenuBorder { get { return Brd; } }
            public override Color MenuItemBorder { get { return Sel; } }
            public override Color MenuItemSelected { get { return Sel; } }
            public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
            public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
            public override Color SeparatorDark { get { return Brd; } }
            public override Color SeparatorLight { get { return Brd; } }
            public override Color CheckBackground { get { return AccentBg; } }
            public override Color CheckSelectedBackground { get { return AccentHoverBg; } }
            public override Color CheckPressedBackground { get { return AccentPressBg; } }
        }
    }

    public sealed class RoundedPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public RoundedPanel()
        {
            CornerRadius = 10;
            FillColor = Color.White;
            BorderColor = Color.Gray;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent != null ? Parent.BackColor : Theme.FormBg;
            e.Graphics.Clear(parentBg);
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.CreateRoundedRectPath(rect, CornerRadius))
            using (var brush = new SolidBrush(FillColor))
            using (var pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    public sealed class RoundedBadge : Label
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public RoundedBadge()
        {
            CornerRadius = 7;
            FillColor = Color.White;
            BorderColor = Color.Gray;
            DoubleBuffered = true;
            AutoSize = false;
            TextAlign = ContentAlignment.MiddleCenter;
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent is RoundedPanel ? ((RoundedPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : Theme.CardBg);
            e.Graphics.Clear(parentBg);
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.CreateRoundedRectPath(rect, CornerRadius))
            using (var brush = new SolidBrush(FillColor))
            using (var pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(pen, path);
            }

            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                ClientRectangle,
                ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    public enum ButtonTone
    {
        Standard,
        Accent,
        Success,
        HeaderIcon
    }

    public sealed class RoundedButton : Button
    {
        private bool _hover;
        private bool _pressed;

        public int CornerRadius { get; set; }
        public ButtonTone Tone { get; set; }
        public bool IsSelectedTab { get; set; }

        public RoundedButton()
        {
            CornerRadius = 8;
            Tone = ButtonTone.Standard;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { _pressed = false; Invalidate(); base.OnMouseUp(mevent); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent != null ? Parent.BackColor : Theme.FormBg;
            if (parentBg == Color.Transparent && Parent is RoundedPanel)
                parentBg = ((RoundedPanel)Parent).FillColor;
            e.Graphics.Clear(parentBg);

            Color fill, fg, border;
            bool drawBorder = false;

            if (Tone == ButtonTone.HeaderIcon)
            {
                if (_pressed)
                {
                    fill = Theme.AccentPressBg;
                }
                else if (_hover)
                {
                    fill = Color.FromArgb(
                        Math.Min(255, Theme.HeaderBg.R + 22),
                        Math.Min(255, Theme.HeaderBg.G + 22),
                        Math.Min(255, Theme.HeaderBg.B + 22));
                }
                else
                {
                    fill = Theme.HeaderBg;
                }
                fg = Color.White;
                border = fill;
            }
            else if (Tone == ButtonTone.Accent || IsSelectedTab)
            {
                fill = _pressed ? Theme.AccentPressBg : (_hover ? Theme.AccentHoverBg : Theme.AccentBg);
                fg = Color.White;
                border = fill;
            }
            else if (Tone == ButtonTone.Success)
            {
                fill = _hover ? Theme.SuccessHoverBg : Theme.SuccessBg;
                fg = Color.White;
                border = fill;
            }
            else
            {
                fill = _pressed ? Theme.ButtonPressBg : (_hover ? Theme.ButtonHoverBg : Theme.ButtonBg);
                fg = Enabled ? Theme.ButtonFg : Theme.TextMuted;
                border = Theme.ButtonBorder;
                drawBorder = true;
            }

            if (!Enabled && Tone != ButtonTone.Standard)
            {
                fill = Theme.ButtonBg;
                fg = Theme.TextMuted;
                border = Theme.ButtonBorder;
                drawBorder = true;
            }

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.CreateRoundedRectPath(rect, CornerRadius))
            using (var brush = new SolidBrush(fill))
            {
                e.Graphics.FillPath(brush, path);
                if (drawBorder)
                {
                    using (var pen = new Pen(border, 1f))
                        e.Graphics.DrawPath(pen, path);
                }
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            if (AutoEllipsis) flags |= TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(e.Graphics, Text, Font, Rectangle.Inflate(ClientRectangle, -4, 0), fg, flags);
        }
    }

    public sealed class ModernVerticalSlider : Control
    {
        private int _minimum = 0;
        private int _maximum = 100;
        private int _value = 50;
        private bool _hover;
        private bool _dragging;

        public event EventHandler ValueChanged;

        public bool CenterOrigin { get; set; }

        public int Minimum
        {
            get { return _minimum; }
            set { _minimum = value; if (_value < _minimum) Value = _minimum; Invalidate(); }
        }

        public int Maximum
        {
            get { return _maximum; }
            set { _maximum = value; if (_value > _maximum) Value = _maximum; Invalidate(); }
        }

        public int Value
        {
            get { return _value; }
            set
            {
                int clamped = value;
                if (clamped < _minimum) clamped = _minimum;
                if (clamped > _maximum) clamped = _maximum;
                if (_value == clamped) return;
                _value = clamped;
                Invalidate();
                var h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public ModernVerticalSlider()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                _dragging = true;
                UpdateValueFromY(e.Y);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                UpdateValueFromY(e.Y);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.PageUp || keyData == Keys.PageDown)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up) { Value += 2; e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { Value -= 2; e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { Value += 10; e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { Value -= 10; e.Handled = true; }
            base.OnKeyDown(e);
        }

        private void UpdateValueFromY(int y)
        {
            const float padY = 12f;
            float trackH = Height - padY * 2f;
            if (trackH <= 1f) return;

            float ratio = 1f - ((y - padY) / trackH);
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;

            int newVal = _minimum + (int)Math.Round(ratio * (_maximum - _minimum));
            Value = newVal;
        }

        private float ValueToY(int val)
        {
            const float padY = 12f;
            float trackH = Height - padY * 2f;
            if (_maximum <= _minimum) return Height / 2f;
            float ratio = (float)(val - _minimum) / (_maximum - _minimum);
            return padY + (1f - ratio) * trackH;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = Parent is RoundedPanel ? ((RoundedPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : Theme.CardBg);
            e.Graphics.Clear(bg);

            float cx = Width / 2f;
            const float padY = 12f;
            float trackTop = padY;
            float trackBottom = Height - padY;
            float trackH = trackBottom - trackTop;
            const float trackW = 6f;

            // Боковые риски (аккуратные тонкие деления)
            using (var tickPen = new Pen(Theme.SliderTick, 1f))
            {
                for (int i = 0; i <= 10; i++)
                {
                    float ty = trackTop + (trackH * i / 10f);
                    float tickLen = (i == 0 || i == 5 || i == 10) ? 5f : 3f;
                    e.Graphics.DrawLine(tickPen, cx - 12f - tickLen, ty, cx - 12f, ty);
                    e.Graphics.DrawLine(tickPen, cx + 12f, ty, cx + 12f + tickLen, ty);
                }
            }

            // Фоновая скруглённая дорожка
            var trackRect = new RectangleF(cx - trackW / 2f, trackTop, trackW, trackH);
            using (var trackPath = Theme.CreateRoundedRectPath(trackRect, trackW / 2f))
            using (var trackBrush = new SolidBrush(Theme.SliderTrack))
            {
                e.Graphics.FillPath(trackBrush, trackPath);
            }

            // Активная заливка дорожки
            float thumbY = ValueToY(_value);
            float activeTop = thumbY;
            float activeBottom = trackBottom;
            if (CenterOrigin && _minimum < 0 && _maximum > 0)
            {
                float zeroY = ValueToY(0);
                activeTop = Math.Min(thumbY, zeroY);
                activeBottom = Math.Max(thumbY, zeroY);
            }

            if (activeBottom - activeTop > 1f)
            {
                var actRect = new RectangleF(cx - trackW / 2f, activeTop, trackW, activeBottom - activeTop);
                using (var actPath = Theme.CreateRoundedRectPath(actRect, trackW / 2f))
                using (var actBrush = new SolidBrush(Theme.SliderActive))
                {
                    e.Graphics.FillPath(actBrush, actPath);
                }
            }

            // Бегунок (круглый thumb в стиле Windows 11)
            float outerR = _dragging ? 9.5f : (_hover ? 9.5f : 9f);
            float innerR = _dragging ? 4.2f : (_hover ? 5.6f : 4.8f);

            var outerRect = new RectangleF(cx - outerR, thumbY - outerR, outerR * 2f, outerR * 2f);
            using (var outerBrush = new SolidBrush(Theme.ThumbOuter))
            using (var outerPen = new Pen(Theme.ThumbBorder, 1.2f))
            {
                e.Graphics.FillEllipse(outerBrush, outerRect);
                e.Graphics.DrawEllipse(outerPen, outerRect);
            }

            var innerRect = new RectangleF(cx - innerR, thumbY - innerR, innerR * 2f, innerR * 2f);
            using (var innerBrush = new SolidBrush(Theme.SliderActive))
            {
                e.Graphics.FillEllipse(innerBrush, innerRect);
            }
        }
    }
}
