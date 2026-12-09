using System;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v10: the one spacing rule for the window. A row of buttons that sits above a table, list or tree keeps
    /// <see cref="ButtonGap"/> px of free space between the bottom of its buttons and the top of what follows; the two never touch or overlap.
    /// The window code (Layout in the exe) uses these numbers on every tab and dialog, so no tab invents its own head height.
    /// </summary>
    public static class UiLayout
    {
        /// <summary>Free space below a button row, above the grid (px).</summary>
        public const int ButtonGap = 12;

        /// <summary>Height of a head (title, notes, button row) whose lowest control ends at <paramref name="contentBottom"/>.</summary>
        public static int HeadHeight(int contentBottom) { return Math.Max(0, contentBottom) + ButtonGap; }

        /// <summary>The free space between a button row's bottom edge and the next control's top edge (negative = overlap).</summary>
        public static int GapBetween(int barBottom, int nextTop) { return nextTop - barBottom; }

        /// <summary>True when the gap is at least <see cref="ButtonGap"/> px.</summary>
        public static bool HasGap(int barBottom, int nextTop) { return GapBetween(barBottom, nextTop) >= ButtonGap; }
    }
}
