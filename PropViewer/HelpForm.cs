using System;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;
using Size = System.Drawing.Size;

namespace PropViewer
{
    /// <summary>Hotkeys list. F1 (or Esc) closes it.</summary>
    internal class HelpForm : Form
    {
        const string Text1 =
            "HOTKEYS\r\n" +
            "\r\n" +
            "  F          full screen preview on / off\r\n" +
            "  Ctrl+F     focus on the prop (centers it, the rotation stays)\r\n" +
            "  L          next LOD (High > Med > Low > VLow)\r\n" +
            "  R          reset the view\r\n" +
            "  W          wireframe on / off (lines over the model)\r\n" +
            "  C          collision on / off\r\n" +
            "  S          skeleton (bones) on / off\r\n" +
            "  B          bounding box on / off (black lines)\r\n" +
            "  V          vertex colour: off > 1 > 2 > 3 (instead of textures)\r\n" +
            "  H          HDR on / off (off: the background has exactly the chosen color)\r\n" +
            "  P          render the prop into a png (Shift+P: render settings)\r\n" +
            "  Ctrl+D     add / remove favorite (selected category or archetype)\r\n" +
            "  Ctrl+C     copy the name of the prop\r\n" +
            "  Ctrl+E     export the prop (opens the export window)\r\n" +
            "  Up / Down  switch props (also when the focus is elsewhere and in full screen)\r\n" +
            "  Esc        leave full screen\r\n" +
            "  F1         this window on / off\r\n" +
            "\r\n" +
            "VIEWS (numpad only, like in Blender)\r\n" +
            "\r\n" +
            "  Num 1 / Ctrl+Num 1   front / back     Num 3 / Ctrl+Num 3   right / left\r\n" +
            "  Num 7 / Ctrl+Num 7   top / bottom     Num 9   opposite view (front<->back, right<->left, top<->bottom)\r\n" +
            "  Num 5        orthographic / perspective (works for props and interiors)\r\n" +
            "  Num 4 6 8 2   turn the view by 5 degrees, keeping the projection\r\n" +
            "  mouse drag   turn the view and switch to perspective\r\n" +
            "\r\n" +
            "FREE CAMERA (Blender-style fly mode)\r\n" +
            "\r\n" +
            "  Shift + `    free camera on / off\r\n" +
            "  W A S D      move forward / left / back / right\r\n" +
            "  Q / E        move down / up\r\n" +
            "  mouse        look around (the cursor is hidden while flying)\r\n" +
            "  wheel        movement speed (+/- 0.1 per notch)\r\n" +
            "  Shift / Ctrl faster / slower while moving\r\n" +
            "  left click   leave the camera here (no reset)\r\n" +
            "  Esc          leave and frame the selected prop again\r\n" +
            "\r\n" +
            "MOUSE IN THE PREVIEW\r\n" +
            "\r\n" +
            "  left drag            rotate the model\r\n" +
            "  shift + left drag    move the view up / down / left / right\r\n" +
            "  wheel                zoom\r\n" +
            "  right drag           move the light\r\n" +
            "  double click         reset the view\r\n" +
            "\r\n" +
            "The letter keys do not work while you type in a search box.";

        public HelpForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = Color.FromArgb(24, 24, 28);
            ForeColor = Color.FromArgb(230, 230, 235);
            ClientSize = new Size(640, 700);
            Padding = new Padding(1);

            var label = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 10.5f),
                ForeColor = Color.FromArgb(230, 230, 235),
                BackColor = Color.FromArgb(38, 38, 44),
                Padding = new Padding(22, 18, 18, 12),
                Text = "PROP VIEWER " + Program.Version + "\r\n\r\n" + Text1
            };
            Controls.Add(label);
            BackColor = Color.FromArgb(70, 130, 200);   // thin accent border (the form shows through the 1 px padding)
        }

        protected override bool ProcessCmdKey(ref System.Windows.Forms.Message msg, Keys keyData)
        {
            if (keyData == Keys.F1 || keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
