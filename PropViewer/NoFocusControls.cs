using System.Windows.Forms;

namespace PropViewer
{
    // Buttons that do not take the keyboard focus when they are clicked, so the arrow keys keep working in the lists
    internal class NoFocusButton : Button
    {
        public NoFocusButton()
        {
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }
    }

    internal class NoFocusCheckBox : CheckBox
    {
        public NoFocusCheckBox()
        {
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }
    }
}
