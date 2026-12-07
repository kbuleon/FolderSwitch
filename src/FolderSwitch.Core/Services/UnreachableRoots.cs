// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Collections.Concurrent;

namespace FolderSwitch.Core.Services;

/// <summary>
/// The network locations given up for a session, where reading a file's own icon timed out (an offline share, a mapped
/// drive whose server does not answer): no other file under the same root is read any more, so that one unreachable
/// location costs one wait, not one per file. A root is a UNC share (<c>\\server\share</c>) or a drive letter
/// (<c>H:</c>), as the path resolver tells them for its hung shares; roots are the same whatever their case. Only a
/// network root is given up: a timeout on a local drive (fixed, removable, of unknown type) fails that one file, and a
/// read that fails at once (a missing file, a file without an icon) gives nothing up. A file on neither a share nor a
/// drive is never read. Thread-safe.
/// </summary>
public sealed class UnreachableRoots
{
    private readonly ConcurrentDictionary<string, bool> _givenUp = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a file on the UNC share <paramref name="share"/>, else on the drive <paramref name="drive"/>, may be read:
    /// it has one of them, and it has not been given up.
    /// </summary>
    public bool MayRead(string? share, string? drive) => (share ?? drive) is { } root && !_givenUp.ContainsKey(root);

    /// <summary>
    /// Reading a file on the UNC share <paramref name="share"/>, else on the drive <paramref name="drive"/>, timed out:
    /// the share is given up, and the drive when it is a network drive (<paramref name="driveIsRemote"/>, which the caller
    /// asked of the system). Returns the root this call gave up, <c>null</c> when it gave none up (a local drive, no root,
    /// a root already given up).
    /// </summary>
    public string? TimedOut(string? share, string? drive, bool driveIsRemote)
    {
        var root = share ?? (driveIsRemote ? drive : null);
        return root is not null && _givenUp.TryAdd(root, true) ? root : null;
    }
}
