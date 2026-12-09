using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v12: the one prompt for "do this?" questions (replaces the Yes/No and OK/Cancel message boxes that offer an action). It always has an explicit
    /// Cancel button, at the right end of the button row (the app's existing order), and Esc and the title-bar ✕ are Cancel. Cancel does nothing.
    /// Cancel is never the default button, except when the action is destructive (then Enter must not delete anything).
    /// </summary>
    sealed class ChoiceDialog : QuietForm
    {
        public DialogResult Choice = DialogResult.Cancel;
        readonly List<Button> _buttons = new List<Button>();
        public Button CancelBtn;

        ChoiceDialog(string title, string text, bool destructive, params KeyValuePair<string, DialogResult>[] actions)
        {
            Text = title;
            Theme.Dialog(this);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            var lbl = new Label { AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = Theme.Txt, Font = new Font("Segoe UI", 9.5f), Text = text, Location = new Point(18, 16) };
            Controls.Add(lbl);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 0), BackColor = Theme.Bg };
            CancelBtn = Theme.Button("Cancel");
            CancelBtn.AccessibleName = "Cancel";
            CancelBtn.DialogResult = DialogResult.Cancel;
            CancelBtn.Margin = new Padding(8, 0, 0, 0);
            bar.Controls.Add(CancelBtn);   // right-to-left flow: first added = rightmost
            var first = true;
            foreach (var a in actions)
            {
                var b = Theme.Button(a.Key, first && !destructive);
                b.Margin = new Padding(8, 0, 0, 0);
                b.AccessibleName = a.Key;
                var res = a.Value;
                b.Click += (o, e) => { Choice = res; DialogResult = res; };
                bar.Controls.Add(b);
                _buttons.Add(b);
                first = false;
            }
            Controls.Add(bar);
            CancelButton = CancelBtn;
            AcceptButton = destructive || _buttons.Count == 0 ? CancelBtn : _buttons[0];
            var w = Math.Max(420, Math.Min(620, lbl.PreferredWidth + 40));
            ClientSize = new Size(w, lbl.PreferredHeight + 16 + 48 + 14);
            lbl.MaximumSize = new Size(w - 36, 0);
        }

        /// <summary>Shows the prompt. Returns the chosen action's result, or Cancel (button, Esc, ✕).</summary>
        public static DialogResult Ask(IWin32Window owner, string text, string title, bool destructive, params KeyValuePair<string, DialogResult>[] actions)
        {
            using (var d = new ChoiceDialog(title, text, destructive, actions))
            {
                d.ShowDialog(owner);
                return d.Choice;
            }
        }

        public static KeyValuePair<string, DialogResult> Action(string text, DialogResult r) { return new KeyValuePair<string, DialogResult>(text, r); }

        /// <summary>Yes / Cancel. True only for Yes.</summary>
        public static bool YesCancel(IWin32Window owner, string text, string title, bool destructive = false, string yes = "Yes")
        {
            return Ask(owner, text, title, destructive, Action(yes, DialogResult.Yes)) == DialogResult.Yes;
        }

        /// <summary>OK / Cancel. True only for OK.</summary>
        public static bool OkCancel(IWin32Window owner, string text, string title, bool destructive = false, string ok = "OK")
        {
            return Ask(owner, text, title, destructive, Action(ok, DialogResult.OK)) == DialogResult.OK;
        }
    }
}
