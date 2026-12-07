// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderSwitch.App.Diagnostics;
using FolderSwitch.App.Views.Layout;
using FolderSwitch.Core.Layout;
using FolderSwitch.Core.Model;
using FolderSwitch.Core.Services;

namespace FolderSwitch.App.Views;

/// <summary>
/// The pictures of the items that do not come from the application: the icon Windows gives a file type
/// (<see cref="IFileTypeIcons"/>), the icon a program or a shortcut gives itself, and the icon a site gave itself (its
/// favicon, a file of the cache). They are made off the UI thread, frozen, and kept for the life of the process: one per
/// extension and size of the shell's icon, one per file and size of a program's or a shortcut's, one per favicon file.
/// A picture that cannot be made is <c>null</c>, kept as well: the item keeps its type's icon, or its drawn icon.
/// </summary>
/// <remarks>
/// <para>
/// UI thread only; the tasks it hands out complete on the thread pool and never fault.
/// </para>
/// <para>
/// The shell is asked for one extension at a time: <see cref="IFileTypeIcons"/> waits a bounded time for each answer,
/// the wait in its queue included, and keeps a timeout as its answer, so that asking for many at once could make a slow
/// one fail for the whole session. Programs and shortcuts are read one at a time as well, apart from the extensions: a
/// file on a location that does not answer holds up the other files for one wait, never the icons of the types.
/// </para>
/// <para>
/// A favicon that cannot be decoded stays undecoded for the session: the cache writes its files under a temporary
/// name and moves them into place, so a failure comes from the file itself, never from a file read half-written, and
/// trying it again would fail again.
/// </para>
/// </remarks>
internal sealed class ItemIcons
{
    /// <summary>
    /// The width a favicon is decoded at: twice its 16-DIP box, so that it stays sharp up to a 200 % scale (and is
    /// scaled down smoothly below it).
    /// </summary>
    private const int FaviconPixels = 32;

    private readonly IFileTypeIcons? _fileTypes;
    private readonly IPathResolver? _paths;
    private readonly SemaphoreSlim _shell = new(1, 1);
    private readonly SemaphoreSlim _files = new(1, 1);
    private readonly Dictionary<(string Extension, IconSize Size), Task<ImageSource?>> _types = new();
    private readonly Dictionary<(string Path, IconSize Size), Task<ImageSource?>> _owns = new();
    private readonly Dictionary<string, Task<ImageSource?>> _favicons = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="fileTypes">
    /// Where the icons of the file types, and of programs and shortcuts, come from; <c>null</c>: every file keeps its drawn
    /// icon.
    /// </param>
    /// <param name="paths">
    /// How an item's path is resolved for opening it, which gives the file whose own icon is read; <c>null</c>: programs
    /// and shortcuts keep the icon of their type.
    /// </param>
    public ItemIcons(IFileTypeIcons? fileTypes, IPathResolver? paths = null)
    {
        _fileTypes = fileTypes;
        _paths = paths;
    }

    /// <summary>
    /// The icon of <paramref name="size"/> of the files of <paramref name="extension"/> (<c>.xlsx</c>, with its dot);
    /// <c>null</c> when Windows gives none.
    /// </summary>
    public Task<ImageSource?> TypeIconAsync(string extension, IconSize size)
    {
        if (_fileTypes is not { } fileTypes)
        {
            return Task.FromResult<ImageSource?>(null);
        }

        var key = (extension.ToLowerInvariant(), size);
        if (!_types.TryGetValue(key, out var task))
        {
            task = Task.Run(() => ReadTypeIconAsync(fileTypes, extension, size));
            _types.Add(key, task);
        }

        return task;
    }

    /// <summary>
    /// The icon of <paramref name="size"/> that the program or shortcut at <paramref name="path"/> (as stored on its item:
    /// resolved here as for opening it) gives itself; <c>null</c> when there is none, the file not read included: the item
    /// keeps the icon of its type.
    /// </summary>
    public Task<ImageSource?> OwnIconAsync(string path, IconSize size)
    {
        if (_fileTypes is not { } fileTypes || _paths is not { } paths)
        {
            return Task.FromResult<ImageSource?>(null);
        }

        var key = (path.ToLowerInvariant(), size);
        if (!_owns.TryGetValue(key, out var task))
        {
            task = Task.Run(() => ReadOwnIconAsync(fileTypes, paths, path, size));
            _owns.Add(key, task);
        }

        return task;
    }

    /// <summary>The favicon kept in the file <paramref name="path"/>; <c>null</c> when it cannot be read or decoded.</summary>
    public Task<ImageSource?> FaviconAsync(string path)
    {
        if (!_favicons.TryGetValue(path, out var task))
        {
            task = Task.Run(() => DecodeFavicon(path));
            _favicons.Add(path, task);
        }

        return task;
    }

    /// <summary>The snapshots: waits for every picture asked for so far, at most <paramref name="timeout"/>.</summary>
    internal void WaitForPending(TimeSpan timeout) =>
        Task.WhenAll(_types.Values.Concat(_owns.Values).Concat(_favicons.Values)).Wait(timeout);

    /// <summary>
    /// The picture an item shows from those made so far: a program's or a shortcut's own icon once it is there, else the
    /// other picture (the icon of its type, a favicon) once it is there, else none (the drawn icon). A file whose own icon
    /// cannot be made keeps the icon of its type. Never waits.
    /// </summary>
    internal static ImageSource? Choose(Task<ImageSource?>? own, Task<ImageSource?>? other)
    {
        if (own is not null && own.IsCompletedSuccessfully && own.Result is { } picture)
        {
            return picture;
        }

        return other is not null && other.IsCompletedSuccessfully ? other.Result : null;
    }

    private async Task<ImageSource?> ReadTypeIconAsync(IFileTypeIcons fileTypes, string extension, IconSize size)
    {
        await _shell.WaitAsync().ConfigureAwait(false);
        try
        {
            return ToBitmap(fileTypes.IconFor(extension, size));
        }
        catch (Exception e) when (!ExceptionPolicy.IsCritical(e))
        {
            DebugLog.Warn($"The icon of the {extension} files could not be made", e);
            return null;
        }
        finally
        {
            _shell.Release();
        }
    }

    private async Task<ImageSource?> ReadOwnIconAsync(IFileTypeIcons fileTypes, IPathResolver paths, string path, IconSize size)
    {
        await _files.WaitAsync().ConfigureAwait(false);
        try
        {
            var file = paths.Resolve(new Item { Kind = ItemKind.File, Path = path });
            return file is null ? null : ToBitmap(fileTypes.IconOfFile(file, size));
        }
        catch (Exception e) when (!ExceptionPolicy.IsCritical(e))
        {
            DebugLog.Warn($"The icon of the file {Path.GetFileName(path)} could not be made", e);
            return null;
        }
        finally
        {
            _files.Release();
        }
    }

    /// <summary>
    /// The pixels of a shell icon as a bitmap. They are straight (not premultiplied) BGRA, as an icon's color bitmap
    /// holds them: drawn as premultiplied, the half-transparent pixels of the edges would come out too light.
    /// </summary>
    private static ImageSource? ToBitmap(IconPixels? pixels)
    {
        if (pixels is not { Width: > 0, Height: > 0 } || pixels.Bgra32.Length < pixels.Width * pixels.Height * 4)
        {
            return null;
        }

        var bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null, pixels.Bgra32, pixels.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static ImageSource? DecodeFavicon(string path)
    {
        try
        {
            // Read whole first: the file is never held open (the cache may replace it), and the decoder works in memory.
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = FaviconPixels;
            image.StreamSource = new MemoryStream(File.ReadAllBytes(path), writable: false);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (!ExceptionPolicy.IsCritical(e))
        {
            DebugLog.Info($"The favicon {Path.GetFileName(path)} could not be shown: {e.Message}");
            return null;
        }
    }
}

/// <summary>
/// The picture of an item that is not drawn by the application (<see cref="ItemIcons"/>, found through the
/// <see cref="MainView"/> it is in): a file's type icon (<see cref="Extension"/>), replaced by a program's or a
/// shortcut's own icon (<see cref="OwnIconPath"/>) once it is made, a site's favicon (<see cref="FaviconPath"/>, first
/// when it is set). Empty, <see cref="HasPicture"/> false, for anything else, until the picture arrives, and when there
/// is none: the item's drawn icon shows in its place (see <see cref="ItemView"/>).
/// </summary>
/// <remarks>
/// A file's icon is the shell's small one at 100 %; above it (<see cref="WindowZoom"/>), the large one, drawn smoothly
/// in the same 16-DIP box, so that it stays sharp (<see cref="ZoomLevels.IconSizeAt"/>). A change of zoom asks again.
/// </remarks>
public sealed class ItemIcon : Image
{
    public static readonly DependencyProperty ExtensionProperty = DependencyProperty.Register(
        nameof(Extension), typeof(string), typeof(ItemIcon), new PropertyMetadata(null, OnSourceChanged));

    public static readonly DependencyProperty OwnIconPathProperty = DependencyProperty.Register(
        nameof(OwnIconPath), typeof(string), typeof(ItemIcon), new PropertyMetadata(null, OnSourceChanged));

    public static readonly DependencyProperty FaviconPathProperty = DependencyProperty.Register(
        nameof(FaviconPath), typeof(string), typeof(ItemIcon), new PropertyMetadata(null, OnSourceChanged));

    private static readonly DependencyPropertyKey HasPicturePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasPicture), typeof(bool), typeof(ItemIcon), new PropertyMetadata(false));

    public static readonly DependencyProperty HasPictureProperty = HasPicturePropertyKey.DependencyProperty;

    /// <summary>Tells a picture that arrives for an older request from the current one.</summary>
    private int _request;

    static ItemIcon() =>
        WindowZoom.ZoomProperty.OverrideMetadata(typeof(ItemIcon), new FrameworkPropertyMetadata(
            ZoomLevels.Default, FrameworkPropertyMetadataOptions.Inherits, OnSourceChanged));

    public ItemIcon()
    {
        Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => Refresh();
    }

    /// <summary>The extension of a file, with its dot; <c>null</c> for anything else.</summary>
    public string? Extension
    {
        get => (string?)GetValue(ExtensionProperty);
        set => SetValue(ExtensionProperty, value);
    }

    /// <summary>The path of a program or a shortcut, as stored on its item, whose own icon is shown; <c>null</c> for anything else.</summary>
    public string? OwnIconPath
    {
        get => (string?)GetValue(OwnIconPathProperty);
        set => SetValue(OwnIconPathProperty, value);
    }

    /// <summary>The file of a site's favicon in the cache; <c>null</c> when there is none.</summary>
    public string? FaviconPath
    {
        get => (string?)GetValue(FaviconPathProperty);
        set => SetValue(FaviconPathProperty, value);
    }

    /// <summary>True while a picture is shown.</summary>
    public bool HasPicture
    {
        get => (bool)GetValue(HasPictureProperty);
        private set => SetValue(HasPicturePropertyKey, value);
    }

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ItemIcon)d).Refresh();

    private void Refresh()
    {
        var request = ++_request;
        var icons = MainView.Of(this)?.Icons;
        Task<ImageSource?>? own = null;
        Task<ImageSource?>? picture = null;
        if (icons is not null)
        {
            if (FaviconPath is { Length: > 0 } path)
            {
                picture = icons.FaviconAsync(path);
            }
            else if (Extension is { Length: > 0 } extension)
            {
                var size = ZoomLevels.IconSizeAt(WindowZoom.GetZoom(this));
                picture = icons.TypeIconAsync(extension, size);
                own = OwnIconPath is { Length: > 0 } file ? icons.OwnIconAsync(file, size) : null;
            }
        }

        // Better as each picture still to make is made, unless another one was asked for since; then what is made so far
        // (the drawn icon while nothing is). In that order: a picture made between the two is shown by the second, one
        // made after it by the first, so that none is missed.
        ShowWhenMade(request, own, own, picture);
        ShowWhenMade(request, picture, own, picture);
        Show(ItemIcons.Choose(own, picture));
    }

    /// <summary>
    /// Once <paramref name="pending"/> is made, shows the best of <paramref name="own"/> and <paramref name="picture"/>,
    /// unless a newer request came. Nothing for a task already made: the caller shows it.
    /// </summary>
    private void ShowWhenMade(int request, Task<ImageSource?>? pending, Task<ImageSource?>? own, Task<ImageSource?>? picture)
    {
        if (pending is null || pending.IsCompleted)
        {
            return;
        }

        pending.ContinueWith(
            _ => Dispatcher.BeginInvoke(() =>
            {
                if (request == _request)
                {
                    Show(ItemIcons.Choose(own, picture));
                }
            }),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void Show(ImageSource? picture)
    {
        Source = picture;
        HasPicture = picture is not null;
    }
}
