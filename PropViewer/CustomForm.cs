using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;
using Size = System.Drawing.Size;

namespace PropViewer
{
    /// <summary>Dialog with the list of custom content sources (folders, .rpf archives, loose files).</summary>
    internal class CustomForm : Form
    {
        readonly CheckedListBox list;
        bool toggling;                    // true while the code (not the user clicking on the tick) changes a tick
        public List<string> Paths { get; private set; }
        public List<string> Disabled { get; private set; }      // sources that are switched off (the tick is removed)

        public CustomForm(IEnumerable<string> current, IEnumerable<string> disabled)
        {
            Paths = new List<string>(current ?? new string[0]);
            Disabled = new List<string>(disabled ?? new string[0]);
            var off = new HashSet<string>(Disabled, StringComparer.OrdinalIgnoreCase);

            Text = "Custom content";
            ClientSize = new Size(720, 380);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(30, 30, 34);
            ForeColor = Color.FromArgb(230, 230, 235);
            Font = new Font("Segoe UI", 9.5f);

            var info = new Label
            {
                Left = 12, Top = 10, Width = 696, Height = 54,
                ForeColor = Color.FromArgb(150, 150, 160),
                Text = "Add folders (searched with all subfolders), .rpf archives (dlc packs) or single .ytyp / .ydr / .yft / .ytd files.\r\n" +
                       "Their props appear in the category list with the [custom] mark. Models without a ytyp are grouped by source.\r\nUntick a source to switch it off without removing it."
            };

            list = new CheckedListBox
            {
                Left = 12, Top = 70, Width = 696, Height = 250,
                BackColor = Color.FromArgb(24, 24, 28),
                ForeColor = Color.FromArgb(230, 230, 235),
                BorderStyle = BorderStyle.FixedSingle,
                HorizontalScrollbar = true,
                IntegralHeight = false
            };
            foreach (var p in Paths) list.Items.Add(p, !off.Contains(p));
            if (list.Items.Count > 0) list.SelectedIndex = 0;          // the first source is selected, so Remove works at once

            // A source is switched on / off only with its tick (a click on the name just selects the row; Space also switches).
            list.ItemCheck += (s, e) => { if (!toggling) e.NewValue = e.CurrentValue; };
            list.MouseDown += (s, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                if (e.Button == MouseButtons.Left && i >= 0 && e.X < 22) Toggle(i);
            };
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Space && list.SelectedIndex >= 0)
                {
                    Toggle(list.SelectedIndex);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            var addFolder = NewButton("Add folder...", 12, 332, 120);
            var addFile = NewButton("Add file...", 140, 332, 120);
            var remove = NewButton("Remove", 268, 332, 100);
            var clear = NewButton("Clear", 376, 332, 90);
            var ok = NewButton("Apply", 500, 332, 100);
            var cancel = NewButton("Cancel", 608, 332, 100);
            ok.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;

            addFolder.Click += (s, e) =>
            {
                var picked = FolderPicker.Pick("", "Select a folder with custom props");
                if (!string.IsNullOrEmpty(picked)) AddPath(Program.NormalizePath(picked));
            };
            addFile.Click += (s, e) =>
            {
                using (var dlg = new OpenFileDialog())
                {
                    dlg.Title = "Add custom content";
                    dlg.Filter = "Custom content (*.rpf;*.ytyp;*.ydr;*.yft;*.ytd)|*.rpf;*.ytyp;*.ydr;*.yft;*.ytd|All files (*.*)|*.*";
                    dlg.Multiselect = true;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        foreach (var f in dlg.FileNames) AddPath(f);
                }
            };
            remove.Click += (s, e) =>
            {
                if (list.SelectedIndex < 0) return;
                int first = list.SelectedIndices[0];
                var sel = list.SelectedItems.Cast<object>().Select(o => o.ToString()).ToList();
                foreach (var p in sel) { Paths.Remove(p); list.Items.Remove(p); }
                // the selection moves on to the source that took the place of the removed one
                if (list.Items.Count > 0) list.SelectedIndex = Math.Min(first, list.Items.Count - 1);
            };
            clear.Click += (s, e) =>
            {
                list.Items.Clear();
                Paths.Clear();
            };
            ok.Click += (s, e) =>
            {
                Paths = list.Items.Cast<object>().Select(o => o.ToString()).ToList();
                Disabled = new List<string>();
                for (int i = 0; i < list.Items.Count; i++)
                    if (!list.GetItemChecked(i)) Disabled.Add(list.Items[i].ToString());
            };

            var tt = new ToolTip { InitialDelay = 400, AutoPopDelay = 9000, ShowAlways = true };
            tt.SetToolTip(list, "Sources of custom props. Folders are searched with all subfolders. Untick a source to switch it off without removing it.");
            tt.SetToolTip(addFolder, "Adds a folder with .ytyp / .ydr / .yft / .ytd files or .rpf archives");
            tt.SetToolTip(addFile, "Adds .rpf archives (dlc packs) or single .ytyp / .ydr / .yft / .ytd files");
            tt.SetToolTip(remove, "Removes the selected source from the list; the next one gets selected");
            tt.SetToolTip(clear, "Removes all sources from the list");
            tt.SetToolTip(ok, "Saves the list and reads the custom content");
            tt.SetToolTip(cancel, "Closes the window without changes");
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { info, list, addFolder, addFile, remove, clear, ok, cancel });
        }

        void AddPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return;
            foreach (var x in list.Items)
                if (string.Equals(x.ToString(), p, StringComparison.OrdinalIgnoreCase)) return;
            // the source that was added last is at the top
            list.Items.Insert(0, p);
            SetTick(0, true);
            list.SelectedIndex = 0;
        }

        void SetTick(int index, bool value)
        {
            toggling = true;
            try { list.SetItemChecked(index, value); }
            finally { toggling = false; }
        }

        void Toggle(int index)
        {
            SetTick(index, !list.GetItemChecked(index));
        }

        static Button NewButton(string text, int x, int y, int w)
        {
            var b = new Button
            {
                Text = text, Left = x, Top = y, Width = w, Height = 28,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(230, 230, 235),
                BackColor = Color.FromArgb(52, 52, 60),
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(62, 62, 70);
            return b;
        }
    }
}
