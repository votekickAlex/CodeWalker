using SharpDX;
using System;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;
using Pen = System.Drawing.Pen;
using SolidBrush = System.Drawing.SolidBrush;
using PointF = System.Drawing.PointF;
using StringAlignment = System.Drawing.StringAlignment;
using StringFormat = System.Drawing.StringFormat;

namespace PropViewer
{
    /// <summary>
    /// Small axes gizmo: shows how the model axes (X red, Y green, Z blue) are turned in the preview.
    /// Z is up in the game world.
    /// </summary>
    internal class GizmoPanel : Panel
    {
        Vector3 vx = Vector3.UnitX, vy = Vector3.UnitY, vz = Vector3.UnitZ;   // camera axes in model space
        bool have;

        public GizmoPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        // Called from a UI timer; redraws only when the view changed
        public void Poll(PreviewForm preview)
        {
            Vector3 x, y, z;
            if (preview == null || !preview.TryGetViewBasis(out x, out y, out z)) return;
            if (have && (x - vx).LengthSquared() < 1e-6f && (y - vy).LengthSquared() < 1e-6f && (z - vz).LengthSquared() < 1e-6f) return;
            vx = x; vy = y; vz = z;
            have = true;
            Invalidate();
        }

        struct Axis
        {
            public string Label;
            public Vector3 Dir;
            public Color Col;
            public float Depth;
            public float Sx, Sy;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (!have) return;

            float cx = Width * 0.5f, cy = Height * 0.5f;
            float r = Math.Min(Width, Height) * 0.5f - 18.0f;
            if (r < 10) return;

            var axes = new Axis[6];
            var dirs = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
            var labels = new[] { "X", "Y", "Z" };
            var cols = new[] { Color.FromArgb(235, 80, 80), Color.FromArgb(90, 200, 90), Color.FromArgb(90, 150, 240) };
            for (int i = 0; i < 3; i++)
            {
                for (int s = 0; s < 2; s++)
                {
                    var d = s == 0 ? dirs[i] : -dirs[i];
                    axes[i * 2 + s] = new Axis
                    {
                        Label = s == 0 ? labels[i] : "-" + labels[i],
                        Dir = d,
                        Col = cols[i],
                        Sx = Vector3.Dot(d, vx),
                        Sy = Vector3.Dot(d, vy),
                        Depth = Vector3.Dot(d, vz)      // > 0 = points towards the viewer
                    };
                }
            }
            Array.Sort(axes, (a, b) => a.Depth.CompareTo(b.Depth));   // far axes first, near ones on top

            using (var font = new Font("Segoe UI", 8.5f, System.Drawing.FontStyle.Bold))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                // faint ring
                using (var ring = new Pen(Color.FromArgb(60, 60, 68), 1f))
                    g.DrawEllipse(ring, cx - r, cy - r, r * 2, r * 2);

                foreach (var a in axes)
                {
                    bool positive = !a.Label.StartsWith("-");
                    float k = a.Depth >= 0 ? 1.0f : 0.55f;           // axes pointing away are dimmer
                    var col = Color.FromArgb((int)(255 * (positive ? k : k * 0.7f)), a.Col);
                    float tx = cx + a.Sx * r, ty = cy - a.Sy * r;

                    if (positive)
                    {
                        using (var pen = new Pen(col, 2.5f))
                            g.DrawLine(pen, cx, cy, tx, ty);
                        using (var br = new SolidBrush(col))
                            g.FillEllipse(br, tx - 8, ty - 8, 16, 16);
                        using (var tb = new SolidBrush(Color.FromArgb(20, 20, 24)))
                            g.DrawString(a.Label, font, tb, new PointF(tx, ty + 0.5f), fmt);
                    }
                    else
                    {
                        using (var br = new SolidBrush(Color.FromArgb(Math.Max(60, col.A / 2), a.Col)))
                            g.FillEllipse(br, tx - 4, ty - 4, 8, 8);
                    }
                }

                using (var br = new SolidBrush(Color.FromArgb(150, 150, 160)))
                    g.DrawString("Z up", font, br, new PointF(Width - 24, Height - 10), fmt);
            }
        }
    }
}
