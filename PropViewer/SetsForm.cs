using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace PropViewer
{
    // Small modeless window: entity sets of an MLO or individual models of a YDD.
    internal class SetsForm : Form
    {
        public delegate void ToggleHandler(int index, bool on);

        readonly CheckedListBox list;
        readonly ToggleHandler onToggle;
        bool filling;

        public SetsForm(string title, IEnumerable<string> names, IEnumerable<bool> states, ToggleHandler toggle)
        {
            onToggle = toggle;
            Text = title;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(360, 420);
            BackColor = Color.FromArgb(34, 34, 38);
            ForeColor = Color.FromArgb(232, 232, 238);
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;

            list = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(42, 42, 48),
                ForeColor = ForeColor,
                BorderStyle = BorderStyle.None,
                CheckOnClick = true
            };
            list.ItemCheck += (s, e) =>
            {
                if (filling || onToggle == null) return;
                try { onToggle(e.Index, e.NewValue == CheckState.Checked); } catch { }
            };

            var close = new Button
            {
                Text = "Close",
                Dock = DockStyle.Bottom,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(52, 52, 60),
                ForeColor = ForeColor
            };
            close.Click += (s, e) => Close();

            var st = states as bool[] ?? (states != null ? new List<bool>(states).ToArray() : null);
            filling = true;
            int i = 0;
            foreach (var name in names)
            {
                list.Items.Add(name ?? ("item " + (i + 1)));
                list.SetItemChecked(i, st != null && i < st.Length && st[i]);   // null states = all unchecked
                i++;
            }
            filling = false;

            Controls.Add(list);
            Controls.Add(close);
        }
    }
}
