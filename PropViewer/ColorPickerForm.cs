using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PropViewer
{
    /// <summary>
    /// Color picker with a hex field: saturation / brightness square, hue bar, RGB and HSB numbers,
    /// presets, and old / new swatches. The color is passed on while it changes (live preview).
    /// </summary>
    internal class ColorPickerForm : Form
    {
        public Color SelectedColor { get; private set; }

        readonly Color oldColor;
        readonly Action<Color> live;

        Color cur;
        float h, s, v;                 // hue 0..360, saturation 0..1, brightness 0..1
        bool updating;

        const int SvSize = 256;
        const int BarW = 26;

        readonly Panel svPanel = new Panel { Width = SvSize, Height = SvSize };
        readonly Panel huePanel = new Panel { Width = BarW, Height = SvSize };
        readonly Panel newSwatch = new Panel();
        readonly Panel oldSwatch = new Panel();
        readonly NumericUpDown nR = Num(255), nG = Num(255), nB = Num(255), nH = Num(360), nS = Num(100), nV = Num(100);
        readonly TextBox hexBox = new TextBox();
        Bitmap svBmp;
        float svBmpHue = -1.0f;
        Bitmap hueBmp;

        static readonly Color ColBack = Color.FromArgb(30, 30, 34);
        static readonly Color ColField = Color.FromArgb(24, 24, 28);
        static readonly Color ColText = Color.FromArgb(230, 230, 235);
        static readonly Color ColMuted = Color.FromArgb(150, 150, 160);
        static readonly Color ColLine = Color.FromArgb(62, 62, 70);

        public ColorPickerForm(Color start, string[] presetHex, Action<Color> liveCallback)
        {
            oldColor = start;
            cur = start;
            live = liveCallback;
            SelectedColor = start;

            Text = "Background color";
            ClientSize = new Size(640, 430);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = ColBack;
            ForeColor = ColText;
            Font = new Font("Segoe UI", 9.5f);

            float ch, cs, cv;
            RgbToHsv(start, out ch, out cs, out cv);
            h = ch; s = cs; v = cv;

            // ----- square and hue bar -----
            svPanel.Location = new Point(14, 14);
            huePanel.Location = new Point(14 + SvSize + 10, 14);
            EnableDoubleBuffer(svPanel);
            EnableDoubleBuffer(huePanel);
            svPanel.Paint += PaintSv;
            huePanel.Paint += PaintHue;
            svPanel.MouseDown += SvMouse;
            svPanel.MouseMove += SvMouse;
            huePanel.MouseDown += HueMouse;
            huePanel.MouseMove += HueMouse;
            svPanel.Cursor = Cursors.Cross;
            huePanel.Cursor = Cursors.Hand;

            // ----- numbers -----
            int x1 = 330, x2 = 440, y0 = 16;
            AddRow("Red", nR, x1, y0 + 0 * 32);
            AddRow("Green", nG, x1, y0 + 1 * 32);
            AddRow("Blue", nB, x1, y0 + 2 * 32);
            AddRow("Hue", nH, x1, y0 + 3 * 32);
            AddRow("Saturation", nS, x1, y0 + 4 * 32);
            AddRow("Brightness", nV, x1, y0 + 5 * 32);
            Controls.Add(new Label { Left = x2 + 76, Top = y0 + 3 * 32 + 5, Width = 20, Text = "\u00B0", ForeColor = ColMuted });
            Controls.Add(new Label { Left = x2 + 76, Top = y0 + 4 * 32 + 5, Width = 20, Text = "%", ForeColor = ColMuted });
            Controls.Add(new Label { Left = x2 + 76, Top = y0 + 5 * 32 + 5, Width = 20, Text = "%", ForeColor = ColMuted });

            Controls.Add(new Label { Left = x1, Top = y0 + 6 * 32 + 5, Width = 100, Text = "Hex", ForeColor = ColText });
            hexBox.Left = x2;
            hexBox.Top = y0 + 6 * 32 + 1;
            hexBox.Width = 76;
            hexBox.MaxLength = 9;
            hexBox.BackColor = ColField;
            hexBox.ForeColor = ColText;
            hexBox.BorderStyle = BorderStyle.FixedSingle;
            hexBox.CharacterCasing = CharacterCasing.Upper;
            Controls.Add(hexBox);
            Controls.Add(new Label { Left = x2 + 82, Top = y0 + 6 * 32 + 3, Width = 160, Text = "paste a color code here", ForeColor = ColMuted });

            // ----- new / old -----
            Controls.Add(new Label { Left = x1, Top = 240, Width = 60, Text = "New", ForeColor = ColText });
            Controls.Add(new Label { Left = x1, Top = 276, Width = 60, Text = "Old", ForeColor = ColText });
            newSwatch.SetBounds(x2, 234, 120, 32);
            oldSwatch.SetBounds(x2, 270, 120, 32);
            newSwatch.BorderStyle = BorderStyle.FixedSingle;
            oldSwatch.BorderStyle = BorderStyle.FixedSingle;
            oldSwatch.BackColor = oldColor;
            Controls.Add(newSwatch);
            Controls.Add(oldSwatch);

            // clicking the old swatch goes back to the old color
            oldSwatch.Cursor = Cursors.Hand;
            oldSwatch.Click += (a, b) => SetFromRgb(oldColor, true);

            // ----- presets -----
            Controls.Add(new Label { Left = 14, Top = 282, Width = 200, Text = "Presets", ForeColor = ColMuted });
            var tt = new ToolTip { InitialDelay = 300, AutoPopDelay = 9000, ShowAlways = true };
            for (int i = 0; i < presetHex.Length; i++)
            {
                Color pc;
                if (!TryParseHex(presetHex[i], out pc)) continue;
                var b = new Button
                {
                    Left = 14 + (i % 5) * 62,
                    Top = 306 + (i / 5) * 34,
                    Width = 56,
                    Height = 28,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = pc,
                    UseVisualStyleBackColor = false,
                    Cursor = Cursors.Hand
                };
                b.FlatAppearance.BorderColor = ColLine;
                var pcCopy = pc;
                b.Click += (a, e) => SetFromRgb(pcCopy, true);
                tt.SetToolTip(b, "#" + pc.R.ToString("X2") + pc.G.ToString("X2") + pc.B.ToString("X2"));
                Controls.Add(b);
            }

            // ----- note and buttons -----
            Controls.Add(new Label
            {
                Left = x1, Top = 316, Width = 296, Height = 64, ForeColor = ColMuted,
                Text = "With HDR switched on the brightness adjusts itself to the scene, so the color in the preview can look different. Switch HDR off for the exact color."
            });

            var ok = NewButton("OK", 440, 388, 90);
            var cancel = NewButton("Cancel", 538, 388, 90);
            ok.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;
            ok.Click += (a, e) => { SelectedColor = cur; };
            Controls.Add(ok);
            Controls.Add(cancel);

            tt.SetToolTip(svPanel, "Saturation (left to right) and brightness (bottom to top)");
            tt.SetToolTip(huePanel, "Hue");
            tt.SetToolTip(hexBox, "Color code: #RRGGBB, RRGGBB or #RGB");
            tt.SetToolTip(oldSwatch, "The color before the change. Click to go back to it.");
            tt.SetToolTip(newSwatch, "The new color");
            tt.SetToolTip(ok, "Uses the new color");
            tt.SetToolTip(cancel, "Keeps the old color");

            Controls.Add(svPanel);
            Controls.Add(huePanel);

            nR.ValueChanged += (a, e) => { if (!updating) SetFromRgb(Color.FromArgb((int)nR.Value, (int)nG.Value, (int)nB.Value), false); };
            nG.ValueChanged += (a, e) => { if (!updating) SetFromRgb(Color.FromArgb((int)nR.Value, (int)nG.Value, (int)nB.Value), false); };
            nB.ValueChanged += (a, e) => { if (!updating) SetFromRgb(Color.FromArgb((int)nR.Value, (int)nG.Value, (int)nB.Value), false); };
            nH.ValueChanged += (a, e) => { if (!updating) SetFromHsv((float)nH.Value % 360.0f, (float)nS.Value / 100.0f, (float)nV.Value / 100.0f); };
            nS.ValueChanged += (a, e) => { if (!updating) SetFromHsv((float)nH.Value % 360.0f, (float)nS.Value / 100.0f, (float)nV.Value / 100.0f); };
            nV.ValueChanged += (a, e) => { if (!updating) SetFromHsv((float)nH.Value % 360.0f, (float)nS.Value / 100.0f, (float)nV.Value / 100.0f); };
            hexBox.TextChanged += (a, e) =>
            {
                if (updating) return;
                Color c;
                if (TryParseHex(hexBox.Text, out c))
                {
                    hexBox.ForeColor = ColText;
                    SetFromRgb(c, false);       // the text the user typed stays as it is
                }
                else hexBox.ForeColor = Color.FromArgb(255, 120, 120);
            };

            SetFromRgb(start, true);
        }

        // ---------------------------------------------------------------- helpers

        static NumericUpDown Num(int max)
        {
            return new NumericUpDown
            {
                Minimum = 0,
                Maximum = max,
                Width = 70,
                BackColor = Color.FromArgb(24, 24, 28),
                ForeColor = Color.FromArgb(230, 230, 235),
                BorderStyle = BorderStyle.FixedSingle
            };
        }

        void AddRow(string caption, NumericUpDown n, int x, int y)
        {
            Controls.Add(new Label { Left = x, Top = y + 5, Width = 100, Text = caption, ForeColor = ColText });
            n.Left = 440;
            n.Top = y + 1;
            Controls.Add(n);
        }

        static Button NewButton(string text, int x, int y, int w)
        {
            var b = new Button
            {
                Text = text, Left = x, Top = y, Width = w, Height = 28,
                FlatStyle = FlatStyle.Flat, ForeColor = ColText,
                BackColor = Color.FromArgb(52, 52, 60), UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = ColLine;
            return b;
        }

        static void EnableDoubleBuffer(Control c)
        {
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(c, true, null);
        }

        public static bool TryParseHex(string text, out Color c)
        {
            c = Color.Black;
            if (text == null) return false;
            var t = text.Trim().TrimStart('#');
            if (t.Length == 3) t = "" + t[0] + t[0] + t[1] + t[1] + t[2] + t[2];
            if (t.Length != 6) return false;
            int rgb;
            if (!int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)) return false;
            c = Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            return true;
        }

        static int ToByte(float f)
        {
            return (int)Math.Round(Math.Max(0.0f, Math.Min(1.0f, f)) * 255.0f);
        }

        static Color HsvToRgb(float hue, float sat, float val)
        {
            hue = hue % 360.0f;
            if (hue < 0) hue += 360.0f;
            float c = val * sat;
            float x = c * (1.0f - Math.Abs((hue / 60.0f) % 2.0f - 1.0f));
            float m = val - c;
            float r, g, b;
            if (hue < 60) { r = c; g = x; b = 0; }
            else if (hue < 120) { r = x; g = c; b = 0; }
            else if (hue < 180) { r = 0; g = c; b = x; }
            else if (hue < 240) { r = 0; g = x; b = c; }
            else if (hue < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromArgb(ToByte(r + m), ToByte(g + m), ToByte(b + m));
        }

        static void RgbToHsv(Color c, out float hue, out float sat, out float val)
        {
            float r = c.R / 255.0f, g = c.G / 255.0f, b = c.B / 255.0f;
            float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            float d = max - min;
            val = max;
            sat = max <= 0.0f ? 0.0f : d / max;
            if (d <= 0.0f) hue = 0.0f;
            else if (max == r) hue = 60.0f * (((g - b) / d) % 6.0f);
            else if (max == g) hue = 60.0f * ((b - r) / d + 2.0f);
            else hue = 60.0f * ((r - g) / d + 4.0f);
            if (hue < 0) hue += 360.0f;
        }

        // ---------------------------------------------------------------- state

        // the color was given as RGB (numbers, hex, preset)
        void SetFromRgb(Color c, bool writeHex)
        {
            cur = c;
            float nh, ns, nv;
            RgbToHsv(c, out nh, out ns, out nv);
            if (ns > 0.0f && nv > 0.0f) h = nh;      // gray and black have no hue: keep the old one
            s = ns;
            v = nv;
            UpdateUi(writeHex);
        }

        // the color was given as hue / saturation / brightness (square, bar, numbers)
        void SetFromHsv(float hue, float sat, float val)
        {
            h = hue; s = sat; v = val;
            cur = HsvToRgb(h, s, v);
            UpdateUi(true);
        }

        void UpdateUi(bool writeHex)
        {
            updating = true;
            try
            {
                SetNum(nR, cur.R); SetNum(nG, cur.G); SetNum(nB, cur.B);
                SetNum(nH, (int)Math.Round(h) % 360); SetNum(nS, (int)Math.Round(s * 100.0f)); SetNum(nV, (int)Math.Round(v * 100.0f));
                if (writeHex)
                {
                    hexBox.Text = "#" + cur.R.ToString("X2") + cur.G.ToString("X2") + cur.B.ToString("X2");
                    hexBox.ForeColor = ColText;
                }
                newSwatch.BackColor = cur;
                svPanel.Invalidate();
                huePanel.Invalidate();
            }
            finally { updating = false; }

            if (live != null) live(cur);
        }

        static void SetNum(NumericUpDown n, int value)
        {
            value = Math.Max((int)n.Minimum, Math.Min((int)n.Maximum, value));
            if ((int)n.Value != value) n.Value = value;
        }

        // ---------------------------------------------------------------- drawing and mouse

        static Bitmap MakeSv(float hue)
        {
            var bmp = new Bitmap(SvSize, SvSize, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, SvSize, SvSize), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var buf = new byte[data.Stride * SvSize];
                for (int y = 0; y < SvSize; y++)
                {
                    for (int x = 0; x < SvSize; x++)
                    {
                        var c = HsvToRgb(hue, x / (float)(SvSize - 1), 1.0f - y / (float)(SvSize - 1));
                        int o = y * data.Stride + x * 4;
                        buf[o] = c.B; buf[o + 1] = c.G; buf[o + 2] = c.R; buf[o + 3] = 255;
                    }
                }
                Marshal.Copy(buf, 0, data.Scan0, buf.Length);
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        static Bitmap MakeHue()
        {
            var bmp = new Bitmap(BarW, SvSize, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                for (int y = 0; y < SvSize; y++)
                {
                    using (var p = new Pen(HsvToRgb(y / (float)(SvSize - 1) * 360.0f, 1.0f, 1.0f)))
                        g.DrawLine(p, 0, y, BarW, y);
                }
            }
            return bmp;
        }

        void PaintSv(object sender, PaintEventArgs e)
        {
            if (svBmp == null || Math.Abs(svBmpHue - h) > 0.01f)
            {
                if (svBmp != null) svBmp.Dispose();
                svBmp = MakeSv(h);
                svBmpHue = h;
            }
            e.Graphics.DrawImageUnscaled(svBmp, 0, 0);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float px = s * (SvSize - 1), py = (1.0f - v) * (SvSize - 1);
            using (var p1 = new Pen(Color.Black, 3.0f)) e.Graphics.DrawEllipse(p1, px - 6, py - 6, 12, 12);
            using (var p2 = new Pen(Color.White, 1.5f)) e.Graphics.DrawEllipse(p2, px - 6, py - 6, 12, 12);
        }

        void PaintHue(object sender, PaintEventArgs e)
        {
            if (hueBmp == null) hueBmp = MakeHue();
            e.Graphics.DrawImageUnscaled(hueBmp, 0, 0);
            float y = h / 360.0f * (SvSize - 1);
            using (var p1 = new Pen(Color.Black, 3.0f)) e.Graphics.DrawRectangle(p1, 0, y - 3, BarW - 1, 6);
            using (var p2 = new Pen(Color.White, 1.5f)) e.Graphics.DrawRectangle(p2, 0, y - 3, BarW - 1, 6);
        }

        void SvMouse(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            float ns = Math.Max(0.0f, Math.Min(1.0f, e.X / (float)(SvSize - 1)));
            float nv = Math.Max(0.0f, Math.Min(1.0f, 1.0f - e.Y / (float)(SvSize - 1)));
            SetFromHsv(h, ns, nv);
        }

        void HueMouse(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            float nh = Math.Max(0.0f, Math.Min(359.99f, e.Y / (float)(SvSize - 1) * 360.0f));
            SetFromHsv(nh, s, v);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (svBmp != null) svBmp.Dispose();
                if (hueBmp != null) hueBmp.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
