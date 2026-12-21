using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace NianExport
{
    // Small, self-contained UI kit for the Nian Export window: colours, smooth animations and a few
    // custom-painted controls. The controls keep the normal WinForms API (Checked, Enabled, Text, Click ...),
    // so the program logic does not depend on how they look.

    internal static class Ui
    {
        public static readonly Color Window = Color.FromArgb(241, 245, 249);
        public static readonly Color Surface = Color.White;
        public static readonly Color Line = Color.FromArgb(226, 232, 240);
        public static readonly Color LineStrong = Color.FromArgb(203, 213, 225);
        public static readonly Color Ink = Color.FromArgb(15, 23, 42);
        public static readonly Color Muted = Color.FromArgb(100, 116, 139);
        public static readonly Color Faint = Color.FromArgb(148, 163, 184);
        public static readonly Color Blue = Color.FromArgb(37, 99, 235);
        public static readonly Color BlueDark = Color.FromArgb(29, 78, 216);
        public static readonly Color BluePressed = Color.FromArgb(30, 64, 175);
        public static readonly Color BlueSoft = Color.FromArgb(239, 246, 255);
        public static readonly Color BlueLine = Color.FromArgb(191, 219, 254);
        public static readonly Color Green = Color.FromArgb(22, 163, 74);
        public static readonly Color Red = Color.FromArgb(220, 38, 38);
        public static readonly Color Amber = Color.FromArgb(217, 119, 6);

        public static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(Lerp(a.A, b.A, t), Lerp(a.R, b.R, t), Lerp(a.G, b.G, t), Lerp(a.B, b.B, t));
        }

        private static int Lerp(int a, int b, float t) => (int)Math.Round(a + (b - a) * t);

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(0.5f, Math.Min(radius * 2f, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Color ParentBack(Control control, Color fallback) =>
            control.Parent != null ? control.Parent.BackColor : fallback;
    }

    /// <summary>Moves a value smoothly towards a target (ease-out) with a UI timer; raises Changed on every step.</summary>
    internal sealed class Tween : IDisposable
    {
        private readonly Timer timer = new Timer { Interval = 15 };
        private readonly float ease;
        private readonly float epsilon;
        private float target;

        public float Value { get; private set; }
        public event Action Changed;

        public Tween(float initial, float ease, float epsilon)
        {
            Value = target = initial;
            this.ease = ease;
            this.epsilon = epsilon;
            timer.Tick += (s, e) => Step();
        }

        public void To(float newTarget)
        {
            target = newTarget;
            if (Math.Abs(target - Value) > 0.0001f) timer.Start();
        }

        public void Jump(float newValue)
        {
            timer.Stop();
            Value = target = newValue;
            Changed?.Invoke();
        }

        private void Step()
        {
            float diff = target - Value;
            if (Math.Abs(diff) <= epsilon)
            {
                Value = target;
                timer.Stop();
            }
            else
            {
                Value += diff * ease;
            }
            Changed?.Invoke();
        }

        public void Dispose()
        {
            timer.Stop();
            timer.Dispose();
        }
    }

    internal enum ButtonKind { Primary, Secondary, Ghost }

    /// <summary>Rounded button with smooth hover fade, press feedback and a click ripple.</summary>
    internal sealed class ModernButton : Button
    {
        private readonly Tween hover = new Tween(0f, 0.22f, 0.01f);
        private readonly Tween press = new Tween(0f, 0.35f, 0.01f);
        private readonly Tween ripple = new Tween(0f, 0.12f, 0.01f);
        private PointF ripplePoint;

        public ButtonKind Kind { get; set; } = ButtonKind.Secondary;
        public int Radius { get; set; } = 10;

        public ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 9.5F);
            hover.Changed += () => Invalidate();
            press.Changed += () => Invalidate();
            ripple.Changed += () => Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = DeviceDpi / 96f;
            Color back = Ui.ParentBack(this, Ui.Window);
            g.Clear(back);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float h = hover.Value, p = press.Value;
            bool on = Enabled;
            Color fill, border, fore;
            switch (Kind)
            {
                case ButtonKind.Primary:
                    fill = on ? Ui.Mix(Ui.Mix(Ui.Blue, Ui.BlueDark, h), Ui.BluePressed, p) : Ui.Faint;
                    border = fill;
                    fore = Color.White;
                    break;
                case ButtonKind.Ghost:
                    fill = on ? Ui.Mix(back, Ui.Line, Math.Max(h * 0.8f, p)) : back;
                    border = fill;
                    fore = on ? Ui.Mix(Ui.Muted, Ui.Ink, h) : Ui.Faint;
                    break;
                default:
                    fill = on ? Ui.Mix(Ui.Mix(Ui.Surface, Ui.BlueSoft, h), Color.FromArgb(219, 234, 254), p) : Color.FromArgb(248, 250, 252);
                    border = on ? Ui.Mix(Ui.LineStrong, Ui.Blue, h) : Ui.Line;
                    fore = on ? Ui.Mix(Ui.Ink, Ui.BlueDark, h) : Ui.Faint;
                    break;
            }

            float shadow = Kind == ButtonKind.Primary && on ? 3f * s : 0f;
            var rect = new RectangleF(0.5f, 0.5f + p * s, Width - 1f, Height - 1f - shadow);
            float radius = Radius * s;

            if (shadow > 0f)
            {
                var shadowRect = new RectangleF(rect.X + 1f * s, rect.Y + 2f * s * (1f - p) + 1f * s, rect.Width - 2f * s, rect.Height);
                using (GraphicsPath sp = Ui.RoundRect(shadowRect, radius))
                using (var sb = new SolidBrush(Color.FromArgb((int)(75 * (1f - 0.6f * p)), Ui.Blue)))
                    g.FillPath(sb, sp);
            }

            using (GraphicsPath path = Ui.RoundRect(rect, radius))
            {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                if (Kind != ButtonKind.Ghost)
                    using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);

                float r = ripple.Value;
                if (on && r > 0.001f && r < 0.999f)
                {
                    GraphicsState state = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    float rad = (float)Math.Sqrt((double)Width * Width + (double)Height * Height) * r;
                    using (var rb = new SolidBrush(Color.FromArgb((int)(80 * (1f - r)), Kind == ButtonKind.Primary ? Color.White : Ui.Blue)))
                        g.FillEllipse(rb, ripplePoint.X - rad, ripplePoint.Y - rad, rad * 2f, rad * 2f);
                    g.Restore(state);
                }
            }

            if (on && Focused && ShowFocusCues)
            {
                RectangleF ring = RectangleF.Inflate(rect, -3f * s, -3f * s);
                using (GraphicsPath rp = Ui.RoundRect(ring, Math.Max(2f, radius - 3f * s)))
                using (var pen = new Pen(Color.FromArgb(Kind == ButtonKind.Primary ? 200 : 150, Kind == ButtonKind.Primary ? Color.White : Ui.Blue), 1.5f))
                    g.DrawPath(pen, rp);
            }

            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(rect), fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover.To(1f); }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover.To(0f);
            press.To(0f);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            base.OnMouseDown(mevent);
            if (mevent.Button != MouseButtons.Left || !Enabled) return;
            press.To(1f);
            ripplePoint = mevent.Location;
            ripple.Jump(0f);
            ripple.To(1f);
        }

        protected override void OnMouseUp(MouseEventArgs mevent) { base.OnMouseUp(mevent); press.To(0f); }

        protected override void OnKeyDown(KeyEventArgs kevent)
        {
            base.OnKeyDown(kevent);
            if (kevent.KeyCode == Keys.Space) press.To(1f);
        }

        protected override void OnKeyUp(KeyEventArgs kevent) { base.OnKeyUp(kevent); press.To(0f); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); press.To(0f); Invalidate(); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            hover.Jump(0f);
            press.Jump(0f);
            ripple.Jump(0f);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                hover.Dispose();
                press.Dispose();
                ripple.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Paints a selectable "option row" (checkbox or radio) with a title, an optional hint and animations.</summary>
    internal sealed class OptionVisual : IDisposable
    {
        private readonly Control owner;
        private readonly bool radio;
        private readonly Tween hover = new Tween(0f, 0.25f, 0.01f);
        private readonly Tween check = new Tween(0f, 0.25f, 0.01f);
        private readonly Font titleFont = new Font("Segoe UI Semibold", 9.5F);
        private readonly Font hintFont = new Font("Segoe UI", 8F);

        public string Hint = "";

        public OptionVisual(Control owner, bool radio)
        {
            this.owner = owner;
            this.radio = radio;
            hover.Changed += () => owner.Invalidate();
            check.Changed += () => owner.Invalidate();
        }

        public void HoverTo(bool on) => hover.To(on ? 1f : 0f);

        public void CheckTo(bool isChecked, bool animate)
        {
            if (animate) check.To(isChecked ? 1f : 0f);
            else check.Jump(isChecked ? 1f : 0f);
        }

        public void Paint(Graphics g, bool enabled, bool focused, string text)
        {
            float s = owner.DeviceDpi / 96f;
            g.Clear(Ui.ParentBack(owner, Ui.Surface));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float c = check.Value, h = hover.Value;
            float fade = enabled ? 0f : 0.5f;
            Color F(Color color) => fade > 0f ? Ui.Mix(color, Ui.Surface, fade) : color;

            var rect = new RectangleF(0.5f, 0.5f, owner.Width - 1f, owner.Height - 1f);
            Color fill = Ui.Mix(Ui.Mix(Ui.Surface, Color.FromArgb(248, 250, 252), h), Ui.BlueSoft, c);
            Color border = Ui.Mix(Ui.Mix(Ui.Line, Ui.LineStrong, h), Ui.Blue, c);
            using (GraphicsPath path = Ui.RoundRect(rect, 10f * s))
            {
                using (var brush = new SolidBrush(F(fill))) g.FillPath(brush, path);
                using (var pen = new Pen(F(border), focused ? 1.5f : 1f)) g.DrawPath(pen, path);
            }

            float box = 18f * s;
            float bx = 14f * s;
            float by = (owner.Height - box) / 2f;
            var indicator = new RectangleF(bx, by, box, box);
            Color indicatorLine = F(Ui.Mix(Ui.LineStrong, Ui.Blue, c));
            if (radio)
            {
                using (var brush = new SolidBrush(F(Ui.Surface))) g.FillEllipse(brush, indicator);
                using (var pen = new Pen(indicatorLine, 1.5f * s)) g.DrawEllipse(pen, indicator);
                float dot = 8f * s * c;
                if (dot > 0.5f)
                    using (var brush = new SolidBrush(F(Ui.Blue)))
                        g.FillEllipse(brush, bx + (box - dot) / 2f, by + (box - dot) / 2f, dot, dot);
            }
            else
            {
                using (GraphicsPath box1 = Ui.RoundRect(indicator, 5f * s))
                {
                    using (var brush = new SolidBrush(F(Ui.Mix(Ui.Surface, Ui.Blue, c)))) g.FillPath(brush, box1);
                    using (var pen = new Pen(indicatorLine, 1.5f * s)) g.DrawPath(pen, box1);
                }
                if (c > 0.5f)
                {
                    using (var pen = new Pen(Color.White, 2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        float cy = by + box / 2f;
                        g.DrawLines(pen, new[]
                        {
                            new PointF(bx + 4.5f * s, cy),
                            new PointF(bx + 7.8f * s, cy + 3.4f * s),
                            new PointF(bx + 13.5f * s, cy - 3.6f * s)
                        });
                    }
                }
            }

            int textX = (int)Math.Round(44f * s);
            int textW = Math.Max(10, owner.Width - textX - (int)Math.Round(10f * s));
            Color titleColor = enabled ? Ui.Mix(Ui.Ink, Ui.BlueDark, c * 0.7f) : Ui.Faint;
            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            if (string.IsNullOrEmpty(Hint))
            {
                TextRenderer.DrawText(g, text, titleFont, new Rectangle(textX, 0, textW, owner.Height), titleColor, flags | TextFormatFlags.VerticalCenter);
            }
            else
            {
                int titleH = TextRenderer.MeasureText("Ag", titleFont).Height;
                int hintH = TextRenderer.MeasureText("Ag", hintFont).Height;
                int top = Math.Max(0, (owner.Height - (titleH + hintH - 2)) / 2);
                TextRenderer.DrawText(g, text, titleFont, new Rectangle(textX, top, textW, titleH), titleColor, flags);
                TextRenderer.DrawText(g, Hint, hintFont, new Rectangle(textX, top + titleH - 2, textW, hintH),
                    enabled ? Ui.Muted : Ui.Faint, flags);
            }
        }

        public void Dispose()
        {
            hover.Dispose();
            check.Dispose();
            titleFont.Dispose();
            hintFont.Dispose();
        }
    }

    internal sealed class ModernCheck : CheckBox
    {
        private readonly OptionVisual visual;

        public ModernCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            visual = new OptionVisual(this, false);
        }

        public string Hint
        {
            get => visual.Hint;
            set { visual.Hint = value ?? ""; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e) => visual.Paint(e.Graphics, Enabled, Focused && ShowFocusCues, Text);
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); visual.HoverTo(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); visual.HoverTo(false); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); visual.CheckTo(Checked, IsHandleCreated && Visible); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) visual.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class ModernRadio : RadioButton
    {
        private readonly OptionVisual visual;

        public ModernRadio()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            visual = new OptionVisual(this, true);
        }

        public string Hint
        {
            get => visual.Hint;
            set { visual.Hint = value ?? ""; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e) => visual.Paint(e.Graphics, Enabled, Focused && ShowFocusCues, Text);
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); visual.HoverTo(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); visual.HoverTo(false); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); visual.CheckTo(Checked, IsHandleCreated && Visible); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) visual.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Rounded white card with a thin border, a soft shadow line and an optional coloured accent bar.</summary>
    internal class CardPanel : Panel
    {
        private Color fill = Ui.Surface;

        public Color Line { get; set; } = Ui.Line;
        public Color Accent { get; set; } = Color.Empty;
        public int Radius { get; set; } = 14;

        public Color Fill
        {
            get => fill;
            set { fill = value; BackColor = value; Invalidate(); }
        }

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = fill;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = DeviceDpi / 96f;
            g.Clear(Ui.ParentBack(this, Ui.Window));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 2f);
            using (GraphicsPath shadow = Ui.RoundRect(new RectangleF(rect.X, rect.Y + 1f, rect.Width, rect.Height), Radius * s))
            using (var sb = new SolidBrush(Color.FromArgb(16, 15, 23, 42)))
                g.FillPath(sb, shadow);
            using (GraphicsPath path = Ui.RoundRect(rect, Radius * s))
            {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (var pen = new Pen(Line, 1f)) g.DrawPath(pen, path);
            }
            if (!Accent.IsEmpty)
            {
                var pill = new RectangleF(14f * s, 18f * s, 4f * s, Math.Max(8f, Height - 38f * s));
                using (GraphicsPath pp = Ui.RoundRect(pill, 2f * s))
                using (var ab = new SolidBrush(Accent))
                    g.FillPath(ab, pp);
            }
        }
    }

    /// <summary>Left sidebar with a thin line on its right edge.</summary>
    internal sealed class SidebarPanel : Panel
    {
        public SidebarPanel()
        {
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Ui.Line, 1f))
                e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
        }
    }

    /// <summary>Number label that briefly lights up in its accent colour when the value changes.</summary>
    internal sealed class MetricLabel : Label
    {
        private readonly Tween flash = new Tween(0f, 0.1f, 0.01f);

        public Color Accent { get; set; } = Ui.Blue;

        public MetricLabel()
        {
            ForeColor = Ui.Ink;
            flash.Changed += () => ForeColor = Ui.Mix(Ui.Ink, Accent, flash.Value);
        }

        public override string Text
        {
            get => base.Text;
            set
            {
                if (base.Text == value) return;
                base.Text = value;
                if (IsHandleCreated && value != "0")
                {
                    flash.Jump(1f);
                    flash.To(0f);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) flash.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Rounded progress bar with smooth movement, a moving highlight while busy and a green "done" state.</summary>
    internal sealed class ModernProgressBar : Control
    {
        private readonly Tween shown = new Tween(0f, 0.16f, 0.4f);
        private readonly Timer sheenTimer = new Timer { Interval = 33 };
        private readonly Font percentFont = new Font("Segoe UI Semibold", 9F);
        private float sheen;
        private int minimum;
        private int maximum = 100;
        private int current;
        private bool busy;

        public ModernProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            shown.Changed += () => Invalidate();
            sheenTimer.Tick += (s, e) => { sheen += 5f; Invalidate(); };
        }

        public int Minimum { get => minimum; set { minimum = value; Invalidate(); } }
        public int Maximum { get => maximum; set { maximum = Math.Max(value, minimum + 1); Invalidate(); } }

        public int Value
        {
            get => current;
            set
            {
                current = Math.Max(minimum, Math.Min(maximum, value));
                if (current <= minimum) shown.Jump(minimum);
                else shown.To(current);
            }
        }

        public bool Busy
        {
            get => busy;
            set
            {
                if (busy == value) return;
                busy = value;
                if (busy) sheenTimer.Start(); else sheenTimer.Stop();
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = DeviceDpi / 96f;
            g.Clear(Ui.ParentBack(this, Ui.Surface));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float textW = 52f * s;
            float trackH = 12f * s;
            var track = new RectangleF(0f, (Height - trackH) / 2f, Math.Max(20f, Width - textW - 6f * s), trackH);
            float frac = maximum > minimum ? (shown.Value - minimum) / (maximum - minimum) : 0f;
            frac = Math.Max(0f, Math.Min(1f, frac));
            bool done = current >= maximum && maximum > minimum;

            using (GraphicsPath trackPath = Ui.RoundRect(track, trackH / 2f))
            {
                using (var brush = new SolidBrush(Ui.Line)) g.FillPath(brush, trackPath);

                float fw = track.Width * frac;
                if (fw > 0.5f)
                {
                    var fillRect = new RectangleF(track.X, track.Y, Math.Max(fw, trackH), trackH);
                    Color c1 = done ? Ui.Green : Ui.Blue;
                    Color c2 = done ? Color.FromArgb(34, 197, 94) : Color.FromArgb(59, 130, 246);
                    GraphicsState state = g.Save();
                    g.SetClip(trackPath, CombineMode.Intersect);
                    using (GraphicsPath fillPath = Ui.RoundRect(fillRect, trackH / 2f))
                    using (var gradient = new LinearGradientBrush(fillRect, c1, c2, 0f))
                    {
                        g.FillPath(gradient, fillPath);
                        if (busy && !done && fw > 24f * s)
                        {
                            g.SetClip(fillPath, CombineMode.Intersect);
                            float band = 90f * s;
                            float x = track.X + (sheen * s % (fillRect.Width + band)) - band;
                            using (var sheenBrush = new LinearGradientBrush(new RectangleF(x, track.Y, band, trackH),
                                       Color.Transparent, Color.Transparent, 0f))
                            {
                                sheenBrush.InterpolationColors = new ColorBlend
                                {
                                    Positions = new[] { 0f, 0.5f, 1f },
                                    Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) }
                                };
                                g.FillRectangle(sheenBrush, x, track.Y, band, trackH);
                            }
                        }
                    }
                    g.Restore(state);
                }
            }

            int percent = (int)Math.Round(frac * 100f);
            TextRenderer.DrawText(g, percent + "%", percentFont,
                new Rectangle((int)(track.Right + 6f * s), 0, (int)textW, Height), done ? Ui.Green : Ui.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                shown.Dispose();
                sheenTimer.Stop();
                sheenTimer.Dispose();
                percentFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Activity list: coloured status dot and word, time stamp, path with "..." in the middle, zebra rows.</summary>
    internal sealed class ActivityLog : ListBox
    {
        private static readonly Regex LineFormat =
            new Regex(@"^\[(\d\d:\d\d:\d\d)\]\s+(?:\[(OK|FAIL|SKIP)\s*\]\s*\|\s*)?(.*)$", RegexOptions.Compiled);

        private readonly Font mono = new Font("Consolas", 9F);
        private readonly Font strong = new Font("Segoe UI Semibold", 9F);

        public ActivityLog()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            BackColor = Ui.Surface;
            IntegralHeight = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ItemHeight = (int)Math.Round(28f * DeviceDpi / 96f);
        }

        /// <summary>Scrolls so the newest line is at the bottom.</summary>
        public void ScrollToEnd()
        {
            int rows = Math.Max(1, ClientSize.Height / Math.Max(1, ItemHeight));
            TopIndex = Math.Max(0, Items.Count - rows);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            string text = Convert.ToString(Items[e.Index]) ?? "";
            Graphics g = e.Graphics;
            Rectangle b = e.Bounds;
            float s = DeviceDpi / 96f;
            int pad = (int)Math.Round(14f * s);
            bool header = text.StartsWith("----", StringComparison.Ordinal);
            bool selected = (e.State & DrawItemState.Selected) != 0;

            Color back = header ? Color.FromArgb(241, 245, 249)
                       : selected ? Ui.BlueSoft
                       : e.Index % 2 == 1 ? Color.FromArgb(248, 250, 252) : Ui.Surface;
            using (var brush = new SolidBrush(back)) g.FillRectangle(brush, b);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                                          TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            if (header)
            {
                TextRenderer.DrawText(g, text.Trim('-', ' '), strong, new Rectangle(b.X + pad, b.Y, b.Width - 2 * pad, b.Height),
                    Ui.Muted, flags | TextFormatFlags.EndEllipsis);
                return;
            }

            Match m = LineFormat.Match(text);
            string time = m.Success ? m.Groups[1].Value : "";
            string status = m.Success ? m.Groups[2].Value : "";
            string rest = m.Success ? m.Groups[3].Value : text;

            Color accent = Ui.Faint;
            if (status == "OK") accent = Ui.Green;
            else if (status == "FAIL") accent = Ui.Red;
            else if (status == "SKIP") accent = Ui.Amber;
            else if (rest.StartsWith("INTERRUPTED", StringComparison.Ordinal)) accent = Ui.Red;

            float dot = 8f * s;
            using (var brush = new SolidBrush(accent))
                g.FillEllipse(brush, b.X + pad, b.Y + (b.Height - dot) / 2f, dot, dot);

            int x = b.X + pad + (int)Math.Round(18f * s);
            if (time.Length > 0)
            {
                int tw = (int)Math.Round(66f * s);
                TextRenderer.DrawText(g, time, mono, new Rectangle(x, b.Y, tw, b.Height), Ui.Muted, flags);
                x += tw + (int)Math.Round(6f * s);
            }
            if (status.Length > 0)
            {
                int sw = (int)Math.Round(40f * s);
                TextRenderer.DrawText(g, status, strong, new Rectangle(x, b.Y, sw, b.Height), accent, flags);
                x += sw + (int)Math.Round(6f * s);
            }
            Color textColor = accent == Ui.Red && status.Length == 0 ? Ui.Red : Ui.Ink;
            TextRenderer.DrawText(g, rest, Font, new Rectangle(x, b.Y, Math.Max(10, b.Right - pad - x), b.Height), textColor,
                flags | TextFormatFlags.PathEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                mono.Dispose();
                strong.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
