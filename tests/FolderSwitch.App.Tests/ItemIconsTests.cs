// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FolderSwitch.App.Views;
using FolderSwitch.Core.Model;
using FolderSwitch.Core.Services;

namespace FolderSwitch.App.Tests;

/// <summary>
/// The pictures of the file types: one per extension, whatever its case, and size; the own pictures of programs and
/// shortcuts: one per file and size, read from the path resolved as for opening it; the shell asked once for each. And
/// what an <see cref="ItemIcon"/> in a <see cref="MainView"/> shows of them as they are made (on an STA thread, no window).
/// </summary>
public sealed class ItemIconsTests
{
    private const string Tool = @"C:\Apps\Tool.exe";

    [Fact]
    public void A_program_shows_the_icon_of_its_type_then_its_own_once_made() => OnSta(() =>
    {
        using var ownIconRead = new ManualResetEventSlim();
        var icons = new ItemIcons(new FakeTypeIcons { FileGate = ownIconRead }, new FakePaths());
        var icon = InMainView(icons);

        icon.Extension = ".exe";
        icon.OwnIconPath = Tool;
        var type = icons.TypeIconAsync(".exe", IconSize.Small);
        var own = icons.OwnIconAsync(Tool, IconSize.Small);

        Assert.True(PumpUntil(() => type.IsCompleted && ReferenceEquals(icon.Source, type.Result)));
        Assert.True(icon.HasPicture);
        Assert.False(own.IsCompleted);

        ownIconRead.Set();
        Assert.True(PumpUntil(() => own.IsCompleted && ReferenceEquals(icon.Source, own.Result)));
        Assert.NotSame(type.Result, own.Result);
        Assert.True(icon.HasPicture);
    });

    [Fact]
    public void A_program_without_its_own_icon_keeps_the_icon_of_its_type() => OnSta(() =>
    {
        var icons = new ItemIcons(new FakeTypeIcons { FileIcons = false }, new FakePaths());
        var icon = InMainView(icons);

        icon.Extension = ".exe";
        icon.OwnIconPath = @"C:\Apps\Missing.exe";
        var type = icons.TypeIconAsync(".exe", IconSize.Small);
        var own = icons.OwnIconAsync(@"C:\Apps\Missing.exe", IconSize.Small);

        Assert.True(PumpUntil(() => own.IsCompleted && type.IsCompleted && ReferenceEquals(icon.Source, type.Result)));
        Assert.Null(own.Result);

        // Whatever is still to come from the dispatcher keeps the type's icon.
        PumpUntil(() => false, TimeSpan.FromMilliseconds(100));
        Assert.Same(type.Result, icon.Source);
    });

    [Fact]
    public async Task One_picture_is_kept_per_extension_and_size()
    {
        var shell = new FakeTypeIcons();
        var icons = new ItemIcons(shell);

        var small = await icons.TypeIconAsync(".TXT", IconSize.Small);
        var again = await icons.TypeIconAsync(".txt", IconSize.Small);
        var large = await icons.TypeIconAsync(".txt", IconSize.Large);
        var largeAgain = await icons.TypeIconAsync(".Txt", IconSize.Large);

        Assert.Same(small, again);
        Assert.Same(large, largeAgain);
        Assert.NotSame(small, large);
        Assert.Equal(16, Assert.IsAssignableFrom<BitmapSource>(small).PixelWidth);
        Assert.Equal(32, Assert.IsAssignableFrom<BitmapSource>(large).PixelWidth);
        Assert.Equal([IconSize.Small, IconSize.Large], shell.Asked.Select(asked => asked.Size).Order());
    }

    [Fact]
    public async Task The_own_icon_is_read_from_the_resolved_path_once_per_file_and_size()
    {
        var shell = new FakeTypeIcons();
        var icons = new ItemIcons(shell, new FakePaths());

        var small = await icons.OwnIconAsync(@"%APPS%\Tool.exe", IconSize.Small);
        var again = await icons.OwnIconAsync(@"%apps%\TOOL.EXE", IconSize.Small);
        var large = await icons.OwnIconAsync(@"%APPS%\Tool.exe", IconSize.Large);

        Assert.Same(small, again);
        Assert.NotSame(small, large);
        Assert.Equal(16, Assert.IsAssignableFrom<BitmapSource>(small).PixelWidth);
        Assert.Equal(32, Assert.IsAssignableFrom<BitmapSource>(large).PixelWidth);
        Assert.Equal([(@"C:\Apps\Tool.exe", IconSize.Small), (@"C:\Apps\Tool.exe", IconSize.Large)], shell.Files.Order());
    }

    [Fact]
    public async Task No_own_icon_without_a_resolver_a_resolved_path_or_an_icon()
    {
        var shell = new FakeTypeIcons { FileIcons = false };

        var noResolver = await new ItemIcons(shell).OwnIconAsync(@"C:\Apps\Tool.exe", IconSize.Small);
        var unresolved = await new ItemIcons(shell, new FakePaths()).OwnIconAsync(@"%UNKNOWN%\Tool.exe", IconSize.Small);
        var noIcon = await new ItemIcons(shell, new FakePaths()).OwnIconAsync(@"C:\Apps\Missing.exe", IconSize.Small);

        Assert.Null(noResolver);
        Assert.Null(unresolved);
        Assert.Null(noIcon);
        Assert.Equal([(@"C:\Apps\Missing.exe", IconSize.Small)], shell.Files);
    }

    [Fact]
    public void The_own_icon_shows_once_made_and_the_type_icon_until_then_or_without_it()
    {
        var own = Picture();
        var type = Picture();
        var pending = new TaskCompletionSource<ImageSource?>().Task;

        Assert.Same(own, ItemIcons.Choose(Task.FromResult<ImageSource?>(own), Task.FromResult<ImageSource?>(type)));
        Assert.Same(own, ItemIcons.Choose(Task.FromResult<ImageSource?>(own), pending));
        Assert.Same(type, ItemIcons.Choose(pending, Task.FromResult<ImageSource?>(type)));
        Assert.Same(type, ItemIcons.Choose(Task.FromResult<ImageSource?>(null), Task.FromResult<ImageSource?>(type)));
        Assert.Same(type, ItemIcons.Choose(null, Task.FromResult<ImageSource?>(type)));
        Assert.Null(ItemIcons.Choose(pending, pending));
        Assert.Null(ItemIcons.Choose(Task.FromResult<ImageSource?>(null), pending));
        Assert.Null(ItemIcons.Choose(null, null));
    }

    /// <summary>
    /// A new <see cref="ItemIcon"/> inside a <see cref="MainView"/> whose pictures are <paramref name="icons"/>, with the
    /// application's shared styles the view asks for.
    /// </summary>
    private static ItemIcon InMainView(ItemIcons icons)
    {
        var application = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/FolderSwitch;component/Themes/Generic.xaml", UriKind.Relative),
        });

        var icon = new ItemIcon();
        _ = new MainView { Icons = icons, Content = new Grid { Children = { icon } } };
        return icon;
    }

    /// <summary>
    /// Runs the dispatcher of this thread until <paramref name="done"/> holds, at most <paramref name="timeout"/> (5 s by
    /// default).
    /// </summary>
    private static bool PumpUntil(Func<bool> done, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!done() && DateTime.UtcNow < deadline)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }

        return done();
    }

    private static void OnSta(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                failure = ExceptionDispatchInfo.Capture(e);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    private static BitmapSource Picture()
    {
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// Gives a 16-pixel picture for the small size and a 32-pixel one for the large, for a type and for a file (unless
    /// <see cref="FileIcons"/> is off, and once <see cref="FileGate"/>, if any, is set); records what is asked.
    /// </summary>
    private sealed class FakeTypeIcons : IFileTypeIcons
    {
        public ConcurrentQueue<(string Extension, IconSize Size)> Asked { get; } = new();

        public ConcurrentQueue<(string Path, IconSize Size)> Files { get; } = new();

        public bool FileIcons { get; init; } = true;

        public ManualResetEventSlim? FileGate { get; init; }

        public IconPixels? IconFor(string extension, IconSize size)
        {
            Asked.Enqueue((extension, size));
            return Pixels(size);
        }

        public IconPixels? IconOfFile(string path, IconSize size)
        {
            Files.Enqueue((path, size));
            FileGate?.Wait(TimeSpan.FromSeconds(10));
            return FileIcons ? Pixels(size) : null;
        }

        private static IconPixels Pixels(IconSize size)
        {
            var side = size == IconSize.Large ? 32 : 16;
            return new IconPixels(side, side, new byte[side * side * 4]);
        }
    }

    /// <summary>Expands <c>%APPS%</c> (any case) to <c>C:\Apps</c>; any other variable leaves the path unresolved.</summary>
    private sealed class FakePaths : IPathResolver
    {
        public string? Resolve(Item item)
        {
            var path = item.Path ?? string.Empty;
            if (path.Contains("%UNKNOWN%", StringComparison.Ordinal))
            {
                return null;
            }

            return path.Replace("%APPS%", @"C:\Apps", StringComparison.OrdinalIgnoreCase);
        }

        public Task<bool> ExistsAsync(string path, TimeSpan timeout) => Task.FromResult(true);
    }
}
