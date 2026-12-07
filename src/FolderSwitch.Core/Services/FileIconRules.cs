// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

namespace FolderSwitch.Core.Services;

/// <summary>Which files show the icon they give themselves (<see cref="IFileTypeIcons.IconOfFile"/>) rather than the icon of their type.</summary>
public static class FileIconRules
{
    /// <summary>
    /// Whether the file at <paramref name="path"/> shows its own icon: a program (<c>.exe</c>) or a shortcut
    /// (<c>.lnk</c>), whatever the case. Any other file shows the icon of its type, read without touching it.
    /// </summary>
    public static bool ShowsOwnIcon(string? path) =>
        path is not null
        && (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));
}
