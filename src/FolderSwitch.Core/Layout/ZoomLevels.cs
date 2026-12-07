// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using FolderSwitch.Core.Services;

namespace FolderSwitch.Core.Layout;

/// <summary>
/// The zoom of the whole window, in percent: one of <see cref="Levels"/>, <see cref="Default"/> at first. The window's
/// content is drawn at zoom / 100 of its size; what is stored in DIPs (the widths of the columns) is not changed by it.
/// </summary>
public static class ZoomLevels
{
    public const int Default = 100;

    /// <summary>The levels offered, from the smallest.</summary>
    public static IReadOnlyList<int> Levels { get; } = [100, 110, 125, 150];

    /// <summary>
    /// The level nearest to <paramref name="requested"/>: below the first, the first; above the last, the last; halfway
    /// between two levels, the lower one.
    /// </summary>
    public static int Nearest(int requested)
    {
        var nearest = Levels[0];
        foreach (var level in Levels)
        {
            // Strictly nearer only: the levels go up, so a tie keeps the lower one. In long: no overflow at the extremes.
            if (Math.Abs((long)requested - level) < Math.Abs((long)requested - nearest))
            {
                nearest = level;
            }
        }

        return nearest;
    }

    /// <summary>
    /// The size of the shell's icons that stays sharp at <paramref name="zoom"/> in the 16-DIP box of an item: the small
    /// one at 100 %, the large one, drawn smaller, above it.
    /// </summary>
    public static IconSize IconSizeAt(int zoom) => zoom > Default ? IconSize.Large : IconSize.Small;
}
