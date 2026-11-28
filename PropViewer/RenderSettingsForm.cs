using System;
using System.Drawing;
using System.Windows.Forms;

namespace PropViewer
{
    /// <summary>Settings of the render (P): aspect ratio, resolution, background, HDR, trimming, folder. [RENDER]</summary>
    internal class RenderSettingsForm : Form
    {
        static readonly string[] Ratios = { "1:1", "2:1", "1:2", "4:3", "3:2", "16:9", "21:9", "3:4", "2:3", "9:16", "Custom" };
        // sizes of textures in games: powers of two
        static readonly int[] Sizes = { 16, 32, 64, 128, 256, 512, 1024, 2048, 4096 };

        public const int MaxSide = 4096;

        readonly ComboBox aspectBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox resBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly NumericUpDown cw = new NumericUpDown { Minimum = 1, Maximum = 100, Value = 16 };
        readonly NumericUpDown ch = new NumericUpDown { Minimum = 1, Maximum = 100, Value = 9 };
        readonly Label sizeLabel = new Label();
        readonly RadioButton rbTransparent = new RadioButton();
        readonly RadioButton rbColor = new RadioButton();
        readonly Panel swatch = new Panel();
        readonly CheckBox hdrBox = new CheckBox();
        readonly CheckBox trimBox = new CheckBox();
        readonly TextBox folderBox = new TextBox();

        public string Aspect { get; private set; }
        public int CustomW { get; private set; }
        public int CustomH { get; private set; }
        public int LongSide { get; private set; }
        public bool Transparent { get; private set; }
        public bool Hdr { get; private set; }
        public bool Trim { get; private set; }
        public string Folder { get; private set; }

        static readonly Color ColBack = Color.FromArgb(30, 30, 34);
        static readonly Color ColField = Color.FromArgb(24, 24, 28);
        static readonly Color ColText = Color.FromArgb(230, 230, 235);
        static readonly Color ColMuted = Color.FromArgb(150, 150, 160);
        static readonly Color ColLine = Color.FromArgb(62, 62, 70);

        // Size of the picture for an aspect ratio ("16:9" or "Custom"), the longer side in pixels
        public static void ImageSize(string aspect, int customW, int customH, int longSide, out int w, out int h)
        {
            double rw = 1.0, rh = 1.0;
            try
            {
                if (aspect == "Custom") { rw = Math.Max(1, customW); rh = Math.Max(1, customH); }
                else
                {
                    var p = aspect.Split(':');
                    rw = double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture);
                    rh = double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            catch { rw = 1.0; rh = 1.0; }
            if (rw <= 0 || rh <= 0) { rw = 1.0; rh = 1.0; }

            longSide = Math.Max(16, Math.Min(MaxSide, longSide));
            double r = rw / rh;
            if (r >= 1.0) { w = longSide; h = Math.Max(1, (int)Math.Round(longSide / r)); }
            else { h = longSide; w = Math.Max(1, (int)Math.Round(longSide * r)); }
        }

        public RenderSettingsForm(AppSettings st, Color background)
        {
            Text = "Render settings";
            ClientSize = new Size(560, 440);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = ColBack;
            ForeColor = ColText;
            Font = new Font("Segoe UI", 9.5f);

            int x0 = 16, x1 = 190;

            // ----- aspect ratio and resolution -----
            Controls.Add(Cap("Aspect ratio", x0, 22));
            aspectBox.SetBounds(x1, 18, 100, 26);
            Style(aspectBox);
            aspectBox.Items.AddRange(Ratios);
            aspectBox.SelectedItem = Array.IndexOf(Ratios, st.renderAspect) >= 0 ? st.renderAspect : "1:1";
            Controls.Add(aspectBox);

            cw.SetBounds(x1 + 112, 18, 56, 26);
            ch.SetBounds(x1 + 190, 18, 56, 26);
            Style(cw);
            Style(ch);
            cw.Value = Math.Max(1, Math.Min(100, st.renderCustomW));
            ch.Value = Math.Max(1, Math.Min(100, st.renderCustomH));
            Controls.Add(cw);
            Controls.Add(new Label { Left = x1 + 172, Top = 22, Width = 14, Text = ":", ForeColor = ColText });
            Controls.Add(ch);

            Controls.Add(Cap("Resolution (longer side, px)", x0, 62));
            int snapped = Nearest(st.renderSide);
            resBox.SetBounds(x1, 58, 100, 26);
            Style(resBox);
            foreach (var sz in Sizes) resBox.Items.Add(sz.ToString());
            resBox.SelectedItem = snapped.ToString();
            Controls.Add(resBox);
            Controls.Add(new Label { Left = x1 + 112, Top = 62, Width = 220, Text = "powers of two, 16 ... " + MaxSide, ForeColor = ColMuted });

            sizeLabel.SetBounds(x0, 98, 520, 22);
            sizeLabel.ForeColor = ColText;
            sizeLabel.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            Controls.Add(sizeLabel);

            // ----- background -----
            Controls.Add(Cap("Background", x0, 140));
            rbTransparent.SetBounds(x1, 136, 300, 24);
            rbTransparent.Text = "Transparent";
            rbColor.SetBounds(x1, 164, 300, 24);
            rbColor.Text = "Color of the Background button  #" + background.R.ToString("X2") + background.G.ToString("X2") + background.B.ToString("X2");
            rbTransparent.ForeColor = ColText;
            rbColor.ForeColor = ColText;
            if (st.renderTransparent) rbTransparent.Checked = true; else rbColor.Checked = true;
            swatch.SetBounds(x1 + 330, 166, 30, 20);
            swatch.BackColor = background;
            swatch.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(rbTransparent);
            Controls.Add(rbColor);
            Controls.Add(swatch);

            // ----- HDR, trimming -----
            hdrBox.SetBounds(x0, 204, 520, 24);
            hdrBox.Text = "Render with HDR (the colors of the model look as in the preview with HDR on)";
            hdrBox.Checked = st.renderHdr;
            hdrBox.ForeColor = ColText;
            trimBox.SetBounds(x0, 232, 520, 24);
            trimBox.Text = "Trim the empty edges (the picture then ignores the aspect ratio)";
            trimBox.Checked = st.renderTrim;
            trimBox.ForeColor = ColText;
            Controls.Add(hdrBox);
            Controls.Add(trimBox);

            // ----- folder -----
            Controls.Add(Cap("Save to", x0, 278));
            folderBox.SetBounds(x1, 274, 262, 26);
            folderBox.Text = st.renderFolder ?? "";
            Style(folderBox);
            Controls.Add(folderBox);
            var browse = NewButton("Browse...", x1 + 272, 273, 90);
            browse.Click += (a, e) =>
            {
                var picked = FolderPicker.Pick(folderBox.Text, "Select the folder for the renders");
                if (!string.IsNullOrEmpty(picked)) folderBox.Text = picked;
            };
            Controls.Add(browse);

            Controls.Add(new Label
            {
                Left = x0, Top = 318, Width = 528, Height = 70, ForeColor = ColMuted,
                Text = "File names: prop_render_front.png, _back, _left, _right, _top, _bottom for the views from one side (numpad), " +
                       "prop_render_1.png, _2, ... for a free view. Existing files are never overwritten.\r\n" +
                       "The prop is framed so that its widest side touches the edge of the picture."
            });

            var ok = NewButton("Save", 360, 400, 90);
            var cancel = NewButton("Cancel", 458, 400, 90);
            ok.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;
            ok.Click += (a, e) => Collect();
            Controls.Add(ok);
            Controls.Add(cancel);

            var tt = new ToolTip { InitialDelay = 400, AutoPopDelay = 9000, ShowAlways = true };
            tt.SetToolTip(aspectBox, "Aspect ratio of the picture");
            tt.SetToolTip(cw, "Width part of a custom aspect ratio");
            tt.SetToolTip(ch, "Height part of a custom aspect ratio");
            tt.SetToolTip(resBox, "Pixels of the longer side of the picture: sizes of game textures (powers of two)");
            tt.SetToolTip(rbTransparent, "The picture has a transparent background (png with alpha)");
            tt.SetToolTip(rbColor, "The picture has the exact color of the Background button");
            tt.SetToolTip(hdrBox, "ON: HDR, the colors of the model look as in the preview with HDR on. The background is exact in both cases.");
            tt.SetToolTip(trimBox, "Cuts off the transparent edges around the prop");
            tt.SetToolTip(folderBox, "Folder for the pictures (created when it does not exist)");
            tt.SetToolTip(browse, "Choose the folder");
            tt.SetToolTip(ok, "Saves the settings. P renders with them.");
            tt.SetToolTip(cancel, "Closes the window without changes");

            aspectBox.SelectedIndexChanged += (a, e) => UpdateSize();
            cw.ValueChanged += (a, e) => UpdateSize();
            ch.ValueChanged += (a, e) => UpdateSize();
            resBox.SelectedIndexChanged += (a, e) => UpdateSize();
            trimBox.CheckedChanged += (a, e) => UpdateSize();
            UpdateSize();
        }

        static Label Cap(string text, int x, int y)
        {
            return new Label { Left = x, Top = y, Width = 172, Text = text, ForeColor = ColText };
        }

        static void Style(Control c)
        {
            c.BackColor = ColField;
            c.ForeColor = ColText;
            if (c is TextBox) ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
            if (c is NumericUpDown) ((NumericUpDown)c).BorderStyle = BorderStyle.FixedSingle;
            if (c is ComboBox) ((ComboBox)c).FlatStyle = FlatStyle.Flat;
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

        // the preset that is nearest to a size
        static int Nearest(int v)
        {
            int best = Sizes[0];
            foreach (var s in Sizes)
                if (Math.Abs(s - v) < Math.Abs(best - v)) best = s;
            return best;
        }

        static bool IsPowerOfTwo(int v)
        {
            return v > 0 && (v & (v - 1)) == 0;
        }

        int ReadLongSide()
        {
            int v;
            if (resBox.SelectedItem == null || !int.TryParse((string)resBox.SelectedItem, out v)) v = 2048;
            return Math.Max(16, Math.Min(MaxSide, v));
        }

        void UpdateSize()
        {
            bool custom = (string)aspectBox.SelectedItem == "Custom";
            cw.Enabled = custom;
            ch.Enabled = custom;
            int w, h;
            ImageSize((string)aspectBox.SelectedItem, (int)cw.Value, (int)ch.Value, ReadLongSide(), out w, out h);
            sizeLabel.Text = "Picture size: " + w + " x " + h + " px" + (IsPowerOfTwo(w) && IsPowerOfTwo(h) ? "  (both sides are powers of two)" : "") +
                             (trimBox.Checked ? "  (before trimming)" : "");
        }

        void Collect()
        {
            Aspect = (string)aspectBox.SelectedItem;
            CustomW = (int)cw.Value;
            CustomH = (int)ch.Value;
            LongSide = ReadLongSide();
            Transparent = rbTransparent.Checked;
            Hdr = hdrBox.Checked;
            Trim = trimBox.Checked;
            Folder = folderBox.Text.Trim();
        }
    }
}
