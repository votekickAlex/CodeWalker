using System;
using System.IO;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;
using Size = System.Drawing.Size;

namespace PropViewer
{
    /// <summary>Asks where to export a prop and what to export with it.</summary>
    internal class ExportForm : Form
    {
        readonly TextBox folderBox;
        readonly CheckBox texBox, subBox, openBox;
        readonly ComboBox formatBox;

        public string Folder { get { return folderBox.Text.Trim(); } }
        public bool WithTextures { get { return texBox.Checked; } }
        public bool Subfolder { get { return subBox.Checked; } }
        public bool OpenAfter { get { return openBox.Checked; } }
        public bool Raw { get { return formatBox.SelectedIndex == 1; } }

        public ExportForm(string propName, string folder, bool textures, bool subfolder, bool open, bool raw)
        {
            Text = "Export prop: " + propName;
            ClientSize = new Size(640, 256);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(30, 30, 34);
            ForeColor = Color.FromArgb(230, 230, 235);
            Font = new Font("Segoe UI", 9.5f);

            var fmtLbl = new Label { Left = 14, Top = 12, Width = 80, Height = 20, Text = "Format:", ForeColor = Color.FromArgb(150, 150, 160) };
            formatBox = new ComboBox
            {
                Left = 100, Top = 8, Width = 524, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(24, 24, 28), ForeColor = Color.FromArgb(230, 230, 235), FlatStyle = FlatStyle.Flat
            };
            formatBox.Items.Add("XML + DDS textures");
            formatBox.Items.Add("Original file (ydr / yft / ydd) + DDS textures");
            formatBox.SelectedIndex = raw ? 1 : 0;

            var lbl = new Label { Left = 14, Top = 46, Width = 600, Height = 20, Text = "Export to this folder:", ForeColor = Color.FromArgb(150, 150, 160) };
            folderBox = new TextBox
            {
                Left = 14, Top = 70, Width = 500, Text = folder,
                BackColor = Color.FromArgb(24, 24, 28), ForeColor = Color.FromArgb(230, 230, 235), BorderStyle = BorderStyle.FixedSingle
            };
            var browse = NewButton("Browse...", 524, 68, 100);
            browse.Click += (s, e) =>
            {
                var picked = FolderPicker.Pick(Program.NormalizePath(folderBox.Text), "Select the export folder");
                if (!string.IsNullOrEmpty(picked)) folderBox.Text = picked;
            };

            texBox = NewCheck("Export with textures (every texture of the prop as .dds next to the model file)", 14, 110, textures);
            subBox = NewCheck("Put the files into a folder named after the prop", 14, 138, subfolder);
            openBox = NewCheck("Open the folder when done", 14, 166, open);

            var ok = NewButton("Export", 420, 208, 100);
            var cancel = NewButton("Cancel", 528, 208, 96);
            ok.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;

            var tt = new ToolTip { InitialDelay = 400, AutoPopDelay = 9000, ShowAlways = true };
            tt.SetToolTip(formatBox, "XML: readable model file. Original: a valid standalone .ydr / .yft / .ydd resource file. Textures are .dds in both cases.");
            tt.SetToolTip(folderBox, "The files are written here (the folder is created when it does not exist)");
            tt.SetToolTip(browse, "Choose the export folder");
            tt.SetToolTip(texBox, "Writes the textures the shaders of the model use: embedded ones and those from the ytd of the prop and its parents");
            tt.SetToolTip(subBox, "Keeps every prop in its own folder, so textures of different props do not mix");
            tt.SetToolTip(openBox, "Shows the exported files in Explorer");
            tt.SetToolTip(ok, "Exports the prop");
            tt.SetToolTip(cancel, "Closes the window without exporting");

            Controls.AddRange(new Control[] { fmtLbl, formatBox, lbl, folderBox, browse, texBox, subBox, openBox, ok, cancel });
        }

        static CheckBox NewCheck(string text, int x, int y, bool on)
        {
            return new CheckBox { Left = x, Top = y, Width = 610, Height = 24, Text = text, Checked = on, ForeColor = Color.FromArgb(230, 230, 235) };
        }

        static Button NewButton(string text, int x, int y, int w)
        {
            var b = new Button
            {
                Text = text, Left = x, Top = y, Width = w, Height = 28,
                FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(230, 230, 235),
                BackColor = Color.FromArgb(52, 52, 60), UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(62, 62, 70);
            return b;
        }
    }
}
