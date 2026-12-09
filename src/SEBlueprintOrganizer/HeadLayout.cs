using System;
using System.Drawing;
using System.Collections.Generic;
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
            AlignRows(head);   // v12c: buttons in a head row share top and height; shorter controls are centred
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
            AlignRows(head);   // v12c
        }

        static readonly HashSet<FlowLayoutPanel> _hooked = new HashSet<FlowLayoutPanel>();
        static readonly HashSet<FlowLayoutPanel> _aligning = new HashSet<FlowLayoutPanel>();

        /// <summary>
        /// v12c: controls in a head row. Every button in a left-to-right / right-to-left row shares the same top and height (the top of the
        /// row); shorter controls in that row (the search box, filter labels, combo boxes, check boxes) are vertically centred on the
        /// buttons. Applied to every button row inside a head, and again whenever the row lays out (filter labels come and go).
        /// </summary>
        public static void AlignRows(Control head)
        {
            foreach (Control c in head.Controls)
            {
                var flp = c as FlowLayoutPanel;
                if (flp != null && flp.FlowDirection != FlowDirection.TopDown && flp.FlowDirection != FlowDirection.BottomUp && HasButton(flp))
                {
                    if (_hooked.Add(flp)) flp.Layout += (o, e) => AlignRow(flp);
                    AlignRow(flp);
                }
                AlignRows(c);
            }
        }

        static bool HasButton(Control p)
        {
            foreach (Control c in p.Controls) if (c is Button) return true;
            return false;
        }

        /// <summary>The control's own Visible setting (Control.Visible is also false while the window is not shown).</summary>
        static bool OwnVisible(Control c)
        {
            var m = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return m == null || (bool)m.Invoke(c, new object[] { 2 });
        }

        /// <summary>Aligns one button row (see <see cref="AlignRows"/>).</summary>
        public static void AlignRow(FlowLayoutPanel row)
        {
            if (!_aligning.Add(row)) return;
            try
            {
                var buttons = new List<Button>();
                foreach (Control c in row.Controls) { var b = c as Button; if (b != null && OwnVisible(b)) buttons.Add(b); }
                if (buttons.Count == 0) return;
                var h = 0;
                foreach (var b in buttons) h = Math.Max(h, b.Height);
                var changed = false;
                foreach (var b in buttons)
                {
                    if (b.Height < h) { b.MinimumSize = new Size(b.MinimumSize.Width, h); changed = true; }   // keeps AutoSize width (button texts change)
                    if (b.Margin.Top != 0) { b.Margin = new Padding(b.Margin.Left, 0, b.Margin.Right, b.Margin.Bottom); changed = true; }
                }
                foreach (Control c in row.Controls)
                {
                    if (c is Button || !OwnVisible(c)) continue;
                    if (c.Height >= h) continue;   // not shorter than the buttons: leave it
                    var top = (h - c.Height) / 2;
                    if (c.Margin.Top != top) { c.Margin = new Padding(c.Margin.Left, top, c.Margin.Right, c.Margin.Bottom); changed = true; }
                }
                if (changed) row.PerformLayout();
            }
            finally { _aligning.Remove(row); }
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
