using System;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;
using RectangleF = System.Drawing.RectangleF;
using SolidBrush = System.Drawing.SolidBrush;
using StringAlignment = System.Drawing.StringAlignment;
using StringFormat = System.Drawing.StringFormat;
using StringFormatFlags = System.Drawing.StringFormatFlags;
using StringTrimming = System.Drawing.StringTrimming;

namespace PropViewer
{
    /// <summary>Prop details as a grid of cells: small caption on top, the value under it.</summary>
    internal class StatsPanel : Panel
    {
        string[] captions = new string[0];
        string[] values = new string[0];
        Color[] valueColors = new Color[0];      // Color.Empty = the normal color of the values
        const int Columns = 4;
        readonly ToolTip tip = new ToolTip { InitialDelay = 350, ReshowDelay = 100, AutoPopDelay = 12000, ShowAlways = true };
        int tipIndex = -1;

        public StatsPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        int CellAt(int mx, int my)
        {
            if (captions.Length == 0) return -1;
            int rows = (captions.Length + Columns - 1) / Columns;
            float cw = (Width - 16.0f) / Columns;
            float ch = (Height - 8.0f) / rows;
            int col = (int)((mx - 10.0f) / cw), row = (int)((my - 6.0f) / ch);
            if (col < 0 || col >= Columns || row < 0 || row >= rows) return -1;
            int i = row * Columns + col;
            return i < captions.Length ? i : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = CellAt(e.X, e.Y);
            if (i == tipIndex) return;
            tipIndex = i;
            var v = i >= 0 && i < values.Length ? values[i] : null;
            tip.SetToolTip(this, string.IsNullOrEmpty(v) ? "Details of the selected prop" : captions[i] + ": " + v);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            tipIndex = -1;
        }

        public void SetCaptions(string[] c)
        {
            captions = c;
            values = new string[c.Length];
            valueColors = new Color[c.Length];
            Invalidate();
        }

        public void SetValues(string[] v)
        {
            values = v;
            valueColors = new Color[v.Length];
            Invalidate();
        }

        // a value shown in its own color (Color.Empty = the normal one)
        public void SetValueColor(int index, Color color)
        {
            if (index < 0 || index >= valueColors.Length) return;
            valueColors[index] = color;
            Invalidate();
        }

        public void SetValue(int index, string v)
        {
            if (index < 0 || index >= values.Length) return;
            values[index] = v;
            Invalidate();
        }

        public void Clear()
        {
            values = new string[captions.Length];
            valueColors = new Color[captions.Length];
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (captions.Length == 0) return;

            int rows = (captions.Length + Columns - 1) / Columns;
            float cw = (Width - 16.0f) / Columns;
            float ch = (Height - 8.0f) / rows;

            using (var capFont = new Font("Segoe UI", 8f))
            using (var valFont = new Font("Segoe UI", 10f, System.Drawing.FontStyle.Bold))
            using (var capBrush = new SolidBrush(Color.FromArgb(135, 135, 148)))
            using (var valBrush = new SolidBrush(Color.FromArgb(232, 232, 238)))
            using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Near })
            {
                for (int i = 0; i < captions.Length; i++)
                {
                    int col = i % Columns, row = i / Columns;
                    float x = 10.0f + col * cw, y = 6.0f + row * ch;
                    g.DrawString(captions[i], capFont, capBrush, new RectangleF(x, y, cw - 8, 16), fmt);
                    var v = values[i];
                    var vc = i < valueColors.Length ? valueColors[i] : Color.Empty;
                    if (vc.IsEmpty)
                        g.DrawString(string.IsNullOrEmpty(v) ? "-" : v, valFont, valBrush, new RectangleF(x, y + 14, cw - 8, 22), fmt);
                    else
                        using (var own = new SolidBrush(vc))
                            g.DrawString(string.IsNullOrEmpty(v) ? "-" : v, valFont, own, new RectangleF(x, y + 14, cw - 8, 22), fmt);
                }
            }
        }
    }
}
