// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using FolderSwitch.Core.Services;
using FolderSwitch.Windows.SystemServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Diagnostics.Debug;
using Windows.Win32.UI.WindowsAndMessaging;

namespace FolderSwitch.Windows.Shell;

/// <summary>
/// The icon Windows associates with a file extension, and the icon a given file gives itself (<c>SHGetFileInfo</c>), small
/// or large, as pixels.
/// </summary>
/// <remarks>
/// <para>
/// <b>Types: no file is touched.</b> The icon of an extension is asked for a dummy name (<c>x</c> followed by the
/// extension) with <c>SHGFI_USEFILEATTRIBUTES</c>: the shell looks the extension up in the registry only. An extension
/// Windows does not know gets the generic file icon.
/// </para>
/// <para>
/// <b>Files: the file is read.</b> The icon of a file is asked for its path, without <c>SHGFI_USEFILEATTRIBUTES</c>: the
/// shell reads a program's icon from it, and a shortcut's chosen icon or its target's. It is taken from the system image
/// list, where a shortcut's icon has no arrow. A missing file has none.
/// </para>
/// <para>
/// <b>Threads.</b> Any thread; the shell is called on single-threaded apartment threads owned by this object, one for the
/// types and one for the files (started at the first file), and the caller waits for the shell at most
/// <see cref="Timeout"/>. One answer is kept per extension in lower case and size, and per path in lower case and size,
/// a failure included (nothing is asked twice, so an extension whose icon handler hangs costs one wait per size).
/// Nothing is thrown.
/// </para>
/// <para>
/// <b>Unreachable locations.</b> Files are read one at a time (a caller waits for the read under way first), each on a
/// thread that is free, so that the wait for the shell is only ever for the file asked. Only a fully qualified path is
/// read. A file is located as the path resolver locates its hung shares: its UNC share, else its drive letter, whose type
/// (<c>GetDriveType</c>) is asked on the thread of the files before the read, so that the question cannot hold the
/// caller; a path with neither (a device path to a drive) is not read. The thread of a read that times out is left to
/// end on its own, once the shell call returns, and the next file gets a new one. A timeout on a network location (a UNC
/// share, a network drive, or a drive whose type question itself hangs) gives it up for the session
/// (<see cref="UnreachableRoots"/>), logged once: its other files get no icon, at once, so it costs one such thread. A
/// timeout on a local drive fails that file only; while <see cref="DefaultMaxAbandoned"/> such reads are still running,
/// no file is read, and each gets no icon, at once.
/// </para>
/// </remarks>
public sealed class FileTypeIcons : IFileTypeIcons, IDisposable
{
    /// <summary>The longest the caller waits for the shell to give one icon.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>How many reads of local files that timed out may still run before no file is read any more.</summary>
    internal const int DefaultMaxAbandoned = 4;

    private const int MaxExtensionLength = 64;
    private const string FileWorkerName = "FolderSwitch file icons";

    private readonly ConcurrentDictionary<(string Extension, IconSize Size), Lazy<IconPixels?>> _icons = new();
    private readonly StaWorker _worker = new("FolderSwitch file type icons");

    private readonly TimeSpan _fileTimeout;
    private readonly Func<string, IconSize, IconPixels?> _readFile;
    private readonly Func<string, bool> _isRemoteDrive;
    private readonly int _maxAbandoned;
    private readonly Action<string>? _log;
    private readonly ConcurrentDictionary<(string Path, IconSize Size), Lazy<IconPixels?>> _files = new();
    private readonly UnreachableRoots _unreachable = new();

    // ---- Guarded by _fileGate ----
    private readonly Lock _fileGate = new();
    private readonly List<StaWorker> _abandoned = [];
    private StaWorker? _fileWorker;

    /// <summary>
    /// Set before the gate is taken, so that reads waiting for it give up instead of holding up the disposal.
    /// </summary>
    private volatile bool _disposed;

    /// <param name="log">Where a network location given up is told, once per location; <c>null</c>: nowhere.</param>
    public FileTypeIcons(Action<string>? log = null)
        : this(Timeout, ReadFileOnShellThread, PathResolver.IsRemoteDrive, DefaultMaxAbandoned, log)
    {
    }

    /// <summary>
    /// Test seam: another wait for the icon of a file, another way to read it (given the path and the size, run on the
    /// thread of the files in place of the shell), another drive-type question (given a drive root such as <c>H:\</c>,
    /// whether it is a network drive; <c>null</c>: no drive is), and another bound on the reads of local files that hung.
    /// </summary>
    internal FileTypeIcons(
        TimeSpan fileTimeout,
        Func<string, IconSize, IconPixels?> readFile,
        Func<string, bool>? isRemoteDrive = null,
        int maxAbandoned = DefaultMaxAbandoned,
        Action<string>? log = null)
    {
        _fileTimeout = fileTimeout;
        _readFile = readFile;
        _isRemoteDrive = isRemoteDrive ?? (static _ => false);
        _maxAbandoned = maxAbandoned;
        _log = log;
    }

    /// <summary>Test seam: how many reads of local files that timed out are still running.</summary>
    internal int AbandonedReads
    {
        get
        {
            lock (_fileGate)
            {
                _abandoned.RemoveAll(worker => !worker.IsAlive);
                return _abandoned.Count;
            }
        }
    }

    /// <inheritdoc/>
    public IconPixels? IconFor(string extension, IconSize size)
    {
        if (!IsExtension(extension) || !Enum.IsDefined(size))
        {
            return null;
        }

        var key = (extension.ToLowerInvariant(), size);
        return _icons.GetOrAdd(key, k => new Lazy<IconPixels?>(() => Read(k.Extension, k.Size))).Value;
    }

    /// <inheritdoc/>
    public IconPixels? IconOfFile(string path, IconSize size)
    {
        if (string.IsNullOrEmpty(path) || !Enum.IsDefined(size))
        {
            return null;
        }

        var key = (path.ToLowerInvariant(), size);
        return _files.GetOrAdd(key, _ => new Lazy<IconPixels?>(() => ReadFile(path, size))).Value;
    }

    /// <summary>
    /// Stops the shell threads; what is kept stays available, and no file is read any more. Waits for a read under way, if
    /// any (<see cref="Timeout"/> at most), not for the reads queued behind it.
    /// </summary>
    public void Dispose()
    {
        _disposed = true;
        _worker.Dispose();
        lock (_fileGate)
        {
            _fileWorker?.Dispose();
            _fileWorker = null;
        }
    }

    private static bool IsExtension(string? extension) =>
        extension is { Length: > 1 and <= MaxExtensionLength }
        && extension[0] == '.'
        && extension.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    /// <summary>
    /// The flag that asks the shell for an icon of <paramref name="size"/>, with <c>SHGFI_ICON</c>, or for the system image
    /// list of that size, with <c>SHGFI_SYSICONINDEX</c>.
    /// </summary>
    private static uint SizeFlag(IconSize size) => size == IconSize.Large ? ShellNative.ShgfiLargeIcon : ShellNative.ShgfiSmallIcon;

    private IconPixels? Read(string extension, IconSize size)
    {
        try
        {
            return _worker.TryRun(() => ReadOnShellThread("x" + extension, size), Timeout, out var pixels) ? pixels : null;
        }
        catch (Exception)
        {
            // A disposed worker, a failed interop call: no icon.
            return null;
        }
    }

    private IconPixels? ReadFile(string path, IconSize size)
    {
        // Only a full path: a drive-relative one (C:app.exe) would be read from the process's current folder.
        if (_disposed || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        var share = PathResolver.UncShareOf(path);
        var drive = share is null ? PathResolver.DriveOf(path) : null;

        // A location given up answers at once, without waiting for a read under way.
        if (!_unreachable.MayRead(share, drive))
        {
            return null;
        }

        lock (_fileGate)
        {
            // Asked again under the gate: the read before this one may have given the location up.
            if (_disposed || !_unreachable.MayRead(share, drive))
            {
                return null;
            }

            // Local reads that hung are bounded: past the bound, no other thread is started that might hang the same way.
            _abandoned.RemoveAll(abandoned => !abandoned.IsAlive);
            if (_abandoned.Count >= _maxAbandoned)
            {
                return null;
            }

            // A worker whose last call returned: the wait below is for this file only.
            var worker = _fileWorker ??= new StaWorker(FileWorkerName);
            var driveType = new DriveQuestion();
            bool done;
            IconPixels? pixels;
            try
            {
                done = worker.TryRun(
                    () =>
                    {
                        if (drive is not null)
                        {
                            driveType.Ask(_isRemoteDrive, drive);
                        }

                        return _readFile(path, size);
                    },
                    _fileTimeout,
                    out pixels);
            }
            catch (Exception)
            {
                // A failed read: no icon, and the location may well be reachable.
                return null;
            }

            if (done)
            {
                return pixels;
            }

            // Timed out: the worker, still in the shell call, ends once it returns; the next file gets a new one.
            worker.Dispose();
            _fileWorker = null;
            if (_unreachable.TimedOut(share, drive, driveType.MayBeRemote) is { } root)
            {
                _log?.Invoke($"File icons: {root} did not answer in time; its programs and shortcuts keep the icon of their type for the session");
            }
            else
            {
                _abandoned.Add(worker);
            }

            return null;
        }
    }

    private static IconPixels? ReadOnShellThread(string dummyName, IconSize size)
    {
        try
        {
            var info = default(ShFileInfo);
            var result = ShellNative.SHGetFileInfo(
                dummyName,
                ShellNative.FileAttributeNormal,
                ref info,
                (uint)Marshal.SizeOf<ShFileInfo>(),
                ShellNative.ShgfiUseFileAttributes | ShellNative.ShgfiIcon | SizeFlag(size));
            if (result == 0 || info.hIcon == 0)
            {
                return null;
            }

            return TakePixels(info.hIcon);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The icon of the file at <paramref name="path"/>, taken from the system image list: asked with <c>SHGFI_ICON</c>, a
    /// shortcut's icon comes with the arrow drawn on it even without <c>SHGFI_LINKOVERLAY</c> (measured on Windows 11),
    /// where the list holds it without (the arrow is an overlay there, drawn only when asked for). <c>null</c> for a
    /// missing file, or when the shell gives no icon or fails.
    /// </summary>
    private static IconPixels? ReadFileOnShellThread(string path, IconSize size)
    {
        try
        {
            // A drive without media (an empty card reader, say) would make Windows show its own critical-error box, and wait
            // for an answer, instead of failing the call. The mode belongs to this thread, which is ours alone.
            PInvoke.SetThreadErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS, out _);
            var info = default(ShFileInfo);
            var imageList = (nint)ShellNative.SHGetFileInfo(
                path,
                0,
                ref info,
                (uint)Marshal.SizeOf<ShFileInfo>(),
                ShellNative.ShgfiSysIconIndex | SizeFlag(size));
            return imageList == 0 ? null : TakePixels(ShellNative.ImageList_GetIcon(imageList, info.iIcon, ShellNative.IldNormal));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The pixels of an icon handle the caller owns, which is destroyed; <c>null</c> for no handle.</summary>
    private static IconPixels? TakePixels(nint handle)
    {
        if (handle == 0)
        {
            return null;
        }

        var icon = new HICON(handle);
        try
        {
            return ToPixels(icon);
        }
        finally
        {
            PInvoke.DestroyIcon(icon);
        }
    }

    /// <summary>
    /// The color bitmap of the icon as top-down 32-bit pixels. An icon without an alpha channel (older, 24-bit ones)
    /// takes its transparency from its mask.
    /// </summary>
    private static unsafe IconPixels? ToPixels(HICON icon)
    {
        var iconInfo = default(ICONINFO);
        if (!PInvoke.GetIconInfo(icon, &iconInfo))
        {
            return null;
        }

        var screen = PInvoke.GetDC(HWND.Null);
        try
        {
            if (iconInfo.hbmColor.IsNull || screen.IsNull)
            {
                // A monochrome icon (no color bitmap): not worth drawing.
                return null;
            }

            var bitmap = default(BITMAP);
            if (PInvoke.GetObject(iconInfo.hbmColor, sizeof(BITMAP), &bitmap) == 0 || bitmap.bmWidth <= 0 || bitmap.bmHeight <= 0)
            {
                return null;
            }

            var width = bitmap.bmWidth;
            var height = bitmap.bmHeight;
            var pixels = ReadBits(screen, iconInfo.hbmColor, width, height);
            if (pixels is null)
            {
                return null;
            }

            if (!HasAlpha(pixels) && !iconInfo.hbmMask.IsNull && ReadBits(screen, iconInfo.hbmMask, width, height) is { } mask)
            {
                // The mask is black where the icon is drawn and white where it is transparent.
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i + 3] = mask[i] == 0 ? (byte)255 : (byte)0;
                }
            }

            return new IconPixels(width, height, pixels);
        }
        finally
        {
            if (!screen.IsNull)
            {
                PInvoke.ReleaseDC(HWND.Null, screen);
            }

            if (!iconInfo.hbmColor.IsNull)
            {
                PInvoke.DeleteObject(iconInfo.hbmColor);
            }

            if (!iconInfo.hbmMask.IsNull)
            {
                PInvoke.DeleteObject(iconInfo.hbmMask);
            }
        }
    }

    private static unsafe byte[]? ReadBits(HDC screen, HBITMAP bitmap, int width, int height)
    {
        var info = default(BITMAPINFO);
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height; // top-down
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = 0; // BI_RGB

        var pixels = new byte[checked(width * height * 4)];
        fixed (byte* buffer = pixels)
        {
            var lines = PInvoke.GetDIBits(screen, bitmap, 0, (uint)height, buffer, &info, DIB_USAGE.DIB_RGB_COLORS);
            return lines == height ? pixels : null;
        }
    }

    private static bool HasAlpha(byte[] pixels)
    {
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The type of a file's drive, asked on the thread of the files before the read and looked at by the caller once
    /// the read has timed out, by the path resolver's rule: a drive whose question is still unanswered is one where the
    /// question itself hangs, which no local drive does; one not asked yet proves nothing.
    /// </summary>
    private sealed class DriveQuestion
    {
        private const int NotAsked = 0;
        private const int Asking = 1;
        private const int Local = 2;
        private const int Remote = 3;

        private int _state = NotAsked;

        /// <summary>Whether the drive is a network drive, or may be one.</summary>
        public bool MayBeRemote => Volatile.Read(ref _state) is Asking or Remote;

        /// <param name="isRemoteDrive">The question, given the drive's root (<c>H:\</c>).</param>
        /// <param name="drive">The drive (<c>H:</c>).</param>
        public void Ask(Func<string, bool> isRemoteDrive, string drive)
        {
            Volatile.Write(ref _state, Asking);
            Volatile.Write(ref _state, isRemoteDrive(drive + @"\") ? Remote : Local);
        }
    }
}
