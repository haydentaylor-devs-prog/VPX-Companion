using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace VPXCompanion
{
    // A picture of the monitors as Windows arranges them. Click one to include or
    // exclude it; the dashed outline is where the game window will go.
    public class MonitorMap : Control
    {
        static readonly Color PickedFill = Color.FromArgb(38, 98, 180);
        static readonly Color PickedEdge = Color.FromArgb(20, 60, 120);
        static readonly Color OtherFill = Color.FromArgb(205, 209, 215);
        static readonly Color OtherEdge = Color.FromArgb(150, 155, 165);
        static readonly Color Outline = Color.FromArgb(230, 160, 20);

        List<Rectangle> screens = new List<Rectangle>();
        readonly List<Rectangle> picked = new List<Rectangle>();
        Rectangle primary;

        public event EventHandler SelectionChanged;

        public MonitorMap()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Hand;
            BackColor = Color.FromArgb(244, 245, 247);
        }

        // In left-to-right order.
        public List<Rectangle> Selected { get { return screens.Where(picked.Contains).ToList(); } }
        public List<Rectangle> Screens { get { return screens.ToList(); } }

        public void SetScreens(IEnumerable<Rectangle> all, Rectangle primaryScreen, IEnumerable<Rectangle> selection)
        {
            screens = all.OrderBy(r => r.X).ThenBy(r => r.Y).ToList();
            primary = primaryScreen;
            picked.Clear();
            picked.AddRange(selection.Where(screens.Contains));
            Invalidate();
        }

        RectangleF View(Rectangle r, Rectangle all, float scale, PointF origin)
        {
            return new RectangleF(origin.X + (r.X - all.X) * scale, origin.Y + (r.Y - all.Y) * scale, r.Width * scale, r.Height * scale);
        }

        void Fit(out Rectangle all, out float scale, out PointF origin)
        {
            all = SpanEngine.Union(screens);
            float margin = Font.Height;
            scale = all.Width == 0 ? 1 : Math.Min((Width - 2 * margin) / all.Width, (Height - 2 * margin) / all.Height);
            origin = new PointF((Width - all.Width * scale) / 2, (Height - all.Height * scale) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            if (screens.Count == 0) return;

            Rectangle all; float scale; PointF origin;
            Fit(out all, out scale, out origin);
            float gap = Math.Max(2, Font.Height / 6f);

            using (var bold = new Font(Font.FontFamily, Font.Size * 1.6f, FontStyle.Bold))
            using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                for (int i = 0; i < screens.Count; i++)
                {
                    Rectangle s = screens[i];
                    bool on = picked.Contains(s);
                    RectangleF v = View(s, all, scale, origin);
                    v.Inflate(-gap, -gap);
                    using (var fill = new SolidBrush(on ? PickedFill : OtherFill))
                    using (var edge = new Pen(on ? PickedEdge : OtherEdge, 2))
                    {
                        g.FillRectangle(fill, v);
                        g.DrawRectangle(edge, v.X, v.Y, v.Width, v.Height);
                    }
                    Color ink = on ? Color.White : Color.FromArgb(60, 64, 72);
                    using (var brush = new SolidBrush(ink))
                    {
                        float mid = v.Y + v.Height / 2;
                        g.DrawString((i + 1).ToString(), bold, brush, new RectangleF(v.X, mid - bold.Height, v.Width, bold.Height), center);
                        string detail = s.Width + " x " + s.Height + (s == primary ? "\nmain" : "");
                        g.DrawString(detail, Font, brush, new RectangleF(v.X, mid, v.Width, Font.Height * 2.2f), center);
                    }
                }

                List<Rectangle> chosen = Selected;
                if (chosen.Count > 0)
                {
                    RectangleF t = View(SpanEngine.Union(chosen), all, scale, origin);
                    using (var pen = new Pen(Outline, 3) { DashStyle = DashStyle.Dash })
                        g.DrawRectangle(pen, t.X + 1, t.Y + 1, t.Width - 2, t.Height - 2);
                }
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            Rectangle all; float scale; PointF origin;
            Fit(out all, out scale, out origin);
            foreach (Rectangle s in screens)
            {
                if (!View(s, all, scale, origin).Contains(e.Location)) continue;
                if (!picked.Remove(s)) picked.Add(s);
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                return;
            }
        }
    }
}
