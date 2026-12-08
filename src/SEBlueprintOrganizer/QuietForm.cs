using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// Base of every window of the app. Normally it behaves like a Form. When the process was started with
    /// <c>--no-activate</c> (a test-only switch, also set by tools\bpo-gui-shots.ps1) windows are shown without being
    /// activated, so automated runs never take the keyboard focus from whatever the user is doing.
    /// </summary>
    public class QuietForm : Form
    {
        protected override bool ShowWithoutActivation { get { return Program.NoActivate; } }
    }
}
