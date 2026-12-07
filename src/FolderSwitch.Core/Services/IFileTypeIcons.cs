// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

namespace FolderSwitch.Core.Services;

/// <summary>An icon as pixels: <paramref name="Bgra32"/> holds <c>Width * Height</c> pixels, top row first, 4 bytes each (blue, green, red, alpha; the colors are not premultiplied).</summary>
public sealed record IconPixels(int Width, int Height, byte[] Bgra32);

/// <summary>
/// Which of its icons Windows gives: the small one (16 pixels at 100 % of the system's scale) or the large one (32
/// pixels at 100 %). Which one an item needs follows the zoom (<see cref="Layout.ZoomLevels.IconSizeAt"/>).
/// </summary>
public enum IconSize
{
    Small,
    Large,
}

/// <summary>
/// The icons Windows shows for files: the icon it associates with a file type, and the icon a given file gives itself
/// (a program's, a shortcut's).
/// </summary>
public interface IFileTypeIcons
{
    /// <summary>
    /// The icon of <paramref name="size"/> Windows shows for files of <paramref name="extension"/> (<c>.xlsx</c>, with its
    /// dot), read without touching any file; the generic file icon for an extension Windows does not know. <c>null</c>
    /// when there is no icon to give (an unusable extension or size, a failure): never throws. One answer per extension,
    /// whatever its case, and size.
    /// </summary>
    IconPixels? IconFor(string extension, IconSize size);

    /// <summary>
    /// The icon of <paramref name="size"/> Windows shows for the file at <paramref name="path"/> (a full path, its
    /// environment variables expanded): a program's own icon, a shortcut's chosen icon or its target's, without the
    /// shortcut arrow. The file is read, within a bounded wait. <c>null</c> when there is no icon to give (a missing
    /// file, a failure, a timeout, an unusable size) or when the file is not read: its path is not fully qualified
    /// (<c>C:app.exe</c>) or is on neither a UNC share nor a drive, a read on its network share or drive timed out before
    /// (<see cref="UnreachableRoots"/>), or too many reads that hung are still running. Never throws. One answer per
    /// path, whatever its case, and size.
    /// </summary>
    IconPixels? IconOfFile(string path, IconSize size);
}
