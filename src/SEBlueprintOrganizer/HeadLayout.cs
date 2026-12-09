using System.Drawing;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v10: the one place that decides the space under a head (title, notes, button row) that sits above a table. Every tab and every
    /// dialog with a button row over a grid calls <see cref="Head"/> or <see cref="FitHead"/>; none sets its own height.
    /// The rule (see <see cref="UiLayout"/>): <see cref="Gap"/> px free between the bottom of the buttons and the top of the table.
    /// </summary>
    static class HeadLayout
    {
        public const int Gap = UiLayout.ButtonGap;

        /// <summary>
        /// A top-docked flow panel (children stacked top to bottom): it sizes itself to its content plus <see cref="Gap"/> below.
        /// Call it after the last child is added. The last child's own bottom margin is dropped so the gap is exactly <see cref="Gap"/>.
        /// </summary>
        public static void Head(FlowLayoutPanel head)
        {
            head.AutoSize = true;
            head.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            head.Padding = new Padding(head.Padding.Left, head.Padding.Top, head.Padding.Right, Gap);
            if (head.Controls.Count > 0)
            {
                var last = head.Controls[head.Controls.Count - 1];
                last.Margin = new Padding(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
            }
        }

        /// <summary>A top-docked panel whose children are placed by hand: its height becomes the lowest visible child plus <see cref="Gap"/>.</summary>
        public static void FitHead(Control head)
        {
            var bottom = 0;
            foreach (Control c in head.Controls)
            {
                if (!c.Visible) continue;
                var h = c.AutoSize ? c.GetPreferredSize(Size.Empty).Height : c.Height;
                if (c.Top + h > bottom) bottom = c.Top + h;
            }
            head.Height = UiLayout.HeadHeight(bottom);
        }

        /// <summary>The free space between a button row and the control below it, in px (negative = they overlap). Used by the checks.</summary>
        public static int GapBelow(Control bar, Control below)
        {
            var b = bar.Parent == null ? bar.Bottom : bar.Parent.RectangleToScreen(bar.Bounds).Bottom;
            var t = below.Parent == null ? below.Top : below.Parent.RectangleToScreen(below.Bounds).Top;
            return UiLayout.GapBetween(b, t);
        }
    }
}
