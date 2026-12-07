// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Collections.Concurrent;
using FolderSwitch.Core.Services;
using FolderSwitch.Windows.IntegrationTests.Support;
using FolderSwitch.Windows.Shell;
using FolderSwitch.Windows.SystemServices;

namespace FolderSwitch.Windows.IntegrationTests;

/// <summary>
/// The small and large icons Windows associates with a file extension, read without touching any file; the own icon of a
/// program or a shortcut, read from the file, and the location given up after a timeout.
/// </summary>
public sealed class FileTypeIconsTests
{
    private static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    [Theory]
    [InlineData(IconSize.Small)]
    [InlineData(IconSize.Large)]
    public void Known_extension_gives_pixels(IconSize size)
    {
        using var icons = new FileTypeIcons();

        var pixels = icons.IconFor(".txt", size);

        Assert.NotNull(pixels);
        Assert.True(pixels.Width > 0);
        Assert.True(pixels.Height > 0);
        Assert.Equal(pixels.Width * pixels.Height * 4, pixels.Bgra32.Length);
        Assert.Contains(pixels.Bgra32.Where((_, i) => i % 4 == 3), alpha => alpha != 0);
    }

    [Fact]
    public void The_large_icon_is_larger_than_the_small_one()
    {
        using var icons = new FileTypeIcons();

        var small = icons.IconFor(".txt", IconSize.Small);
        var large = icons.IconFor(".txt", IconSize.Large);

        Assert.NotNull(small);
        Assert.NotNull(large);
        Assert.True(large.Width > small.Width, $"large {large.Width} px, small {small.Width} px");
    }

    [Fact]
    public void Unknown_extension_gives_generic_or_null_without_throwing()
    {
        using var icons = new FileTypeIcons();

        var pixels = icons.IconFor(".zzzqqq", IconSize.Small);

        if (pixels is not null)
        {
            Assert.True(pixels.Width > 0);
            Assert.Equal(pixels.Width * pixels.Height * 4, pixels.Bgra32.Length);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("txt")]
    [InlineData(".")]
    [InlineData("..\\x")]
    public void An_odd_extension_never_throws(string extension)
    {
        using var icons = new FileTypeIcons();

        _ = icons.IconFor(extension, IconSize.Small);
    }

    [Fact]
    public void An_unknown_size_gives_nothing()
    {
        using var icons = new FileTypeIcons();

        Assert.Null(icons.IconFor(".txt", (IconSize)42));
    }

    [Fact]
    public void The_extension_is_cached_in_lower_case_and_per_size()
    {
        using var icons = new FileTypeIcons();

        var upper = icons.IconFor(".TXT", IconSize.Small);
        var lower = icons.IconFor(".txt", IconSize.Small);
        var large = icons.IconFor(".Txt", IconSize.Large);

        Assert.Same(upper, lower);
        Assert.NotSame(lower, large);
        Assert.Same(large, icons.IconFor(".txt", IconSize.Large));
    }

    [Fact]
    public async Task Concurrent_calls_agree()
    {
        using var icons = new FileTypeIcons();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => icons.IconFor(".docx", IconSize.Large))));

        Assert.All(results, r => Assert.NotNull(r));
        Assert.All(results, r => Assert.Same(results[0], r));
    }

    [Theory]
    [InlineData(IconSize.Small)]
    [InlineData(IconSize.Large)]
    public void A_program_gives_its_own_icon_not_the_one_of_its_type(IconSize size)
    {
        using var icons = new FileTypeIcons();

        var own = icons.IconOfFile(Explorer, size);
        var type = icons.IconFor(".exe", size);

        AssertPixels(own);
        Assert.NotNull(type);
        Assert.Equal(type.Width, own.Width);
        Assert.NotEqual(type.Bgra32, own.Bgra32);
    }

    [Theory]
    [InlineData(IconSize.Small)]
    [InlineData(IconSize.Large)]
    public void A_shortcut_gives_the_icon_of_its_target_without_the_arrow(IconSize size)
    {
        using var folder = new TempFolder();
        var link = Path.Combine(folder.Path, "Explorer.lnk");
        Shortcut.Create(link, Explorer);
        using var icons = new FileTypeIcons();

        var own = icons.IconOfFile(link, size);
        var target = icons.IconOfFile(Explorer, size);

        AssertPixels(own);
        Assert.NotNull(target);
        Assert.Equal(target.Bgra32, own.Bgra32);
    }

    [Fact]
    public void A_missing_file_gives_no_icon_and_gives_nothing_up()
    {
        using var folder = new TempFolder();
        using var icons = new FileTypeIcons();

        var missing = icons.IconOfFile(Path.Combine(folder.Path, "missing.exe"), IconSize.Small);
        var link = Path.Combine(folder.Path, "Explorer.lnk");
        Shortcut.Create(link, Explorer);
        var beside = icons.IconOfFile(link, IconSize.Small);

        Assert.Null(missing);
        AssertPixels(beside);
    }

    [Fact]
    public void The_own_icon_is_kept_per_path_whatever_its_case_and_per_size()
    {
        using var icons = new FileTypeIcons();

        var small = icons.IconOfFile(Explorer, IconSize.Small);
        var upper = icons.IconOfFile(Explorer.ToUpperInvariant(), IconSize.Small);
        var large = icons.IconOfFile(Explorer, IconSize.Large);

        Assert.NotNull(small);
        Assert.Same(small, upper);
        Assert.NotSame(small, large);
    }

    [Fact]
    public void After_a_timeout_a_share_is_given_up_and_logged_once_and_other_roots_are_still_read()
    {
        using var release = new ManualResetEventSlim();
        var asked = new ConcurrentQueue<string>();
        var log = new ConcurrentQueue<string>();

        // A bound of one hung local read: a share given up takes no room in it.
        using var icons = new FileTypeIcons(TimeSpan.FromMilliseconds(300), HangingUnder(@"\\offline\", release, asked), maxAbandoned: 1, log: log.Enqueue);

        try
        {
            var hung = icons.IconOfFile(@"\\offline\share\app.exe", IconSize.Small);
            var sameShare = icons.IconOfFile(@"\\OFFLINE\Share\Other\mail.lnk", IconSize.Small);
            var sameFileLarger = icons.IconOfFile(@"\\offline\share\app.exe", IconSize.Large);

            // Read on a new thread: not queued behind the call still hanging.
            var otherRoot = icons.IconOfFile(@"C:\Tools\app.exe", IconSize.Small);

            Assert.Null(hung);
            Assert.Null(sameShare);
            Assert.Null(sameFileLarger);
            Assert.NotNull(otherRoot);
            Assert.Equal([@"\\offline\share\app.exe", @"C:\Tools\app.exe"], asked);
            Assert.Contains(@"\\offline\share", Assert.Single(log), StringComparison.Ordinal);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void After_a_timeout_a_network_drive_is_given_up_and_logged()
    {
        using var release = new ManualResetEventSlim();
        var asked = new ConcurrentQueue<string>();
        var log = new ConcurrentQueue<string>();
        using var icons = new FileTypeIcons(
            TimeSpan.FromMilliseconds(300),
            HangingUnder(@"N:\", release, asked),
            isRemoteDrive: root => root == @"N:\",
            log: log.Enqueue);

        try
        {
            var hung = icons.IconOfFile(@"N:\Apps\slow.exe", IconSize.Small);
            var sameDrive = icons.IconOfFile(@"n:\Other\mail.lnk", IconSize.Small);
            var otherDrive = icons.IconOfFile(@"C:\Tools\app.exe", IconSize.Small);

            Assert.Null(hung);
            Assert.Null(sameDrive);
            Assert.NotNull(otherDrive);
            Assert.Equal([@"N:\Apps\slow.exe", @"C:\Tools\app.exe"], asked);
            Assert.Contains("N:", Assert.Single(log), StringComparison.Ordinal);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void A_drive_whose_type_question_hangs_counts_as_a_network_drive()
    {
        using var release = new ManualResetEventSlim();
        var asked = new ConcurrentQueue<string>();
        var log = new ConcurrentQueue<string>();
        using var icons = new FileTypeIcons(
            TimeSpan.FromMilliseconds(300),
            HangingUnder(@"\\nowhere\", release, asked),
            isRemoteDrive: root =>
            {
                if (root == @"Q:\")
                {
                    release.Wait();
                }

                return false;
            },
            log: log.Enqueue);

        try
        {
            var hung = icons.IconOfFile(@"Q:\Apps\slow.exe", IconSize.Small);
            var sameDrive = icons.IconOfFile(@"Q:\Other\mail.lnk", IconSize.Small);

            Assert.Null(hung);
            Assert.Null(sameDrive);
            Assert.Empty(asked);
            Assert.Contains("Q:", Assert.Single(log), StringComparison.Ordinal);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void A_timeout_on_a_local_drive_fails_that_file_only()
    {
        using var release = new ManualResetEventSlim();
        var asked = new ConcurrentQueue<string>();
        var log = new ConcurrentQueue<string>();
        using var icons = new FileTypeIcons(TimeSpan.FromMilliseconds(300), HangingUnder(@"C:\Slow\", release, asked), isRemoteDrive: _ => false, log: log.Enqueue);

        try
        {
            var hung = icons.IconOfFile(@"C:\Slow\app.exe", IconSize.Small);
            var sameDrive = icons.IconOfFile(@"C:\Tools\app.exe", IconSize.Small);

            Assert.Null(hung);
            Assert.NotNull(sameDrive);
            Assert.Equal([@"C:\Slow\app.exe", @"C:\Tools\app.exe"], asked);
            Assert.Empty(log);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void No_file_is_read_while_too_many_local_reads_hang()
    {
        using var release = new ManualResetEventSlim();
        var asked = new ConcurrentQueue<string>();
        using var icons = new FileTypeIcons(TimeSpan.FromMilliseconds(300), HangingUnder(@"C:\Slow\", release, asked), isRemoteDrive: _ => false, maxAbandoned: 1);

        IconPixels? hung;
        IconPixels? whileHung;
        try
        {
            hung = icons.IconOfFile(@"C:\Slow\app.exe", IconSize.Small);
            whileHung = icons.IconOfFile(@"D:\Tools\app.exe", IconSize.Small);
        }
        finally
        {
            release.Set();
        }

        // Once the hung read has returned, its thread ends and files are read again.
        Assert.True(SpinWait.SpinUntil(() => icons.AbandonedReads == 0, TimeSpan.FromSeconds(5)));
        var afterwards = icons.IconOfFile(@"D:\Tools\other.exe", IconSize.Small);

        Assert.Null(hung);
        Assert.Null(whileHung);
        Assert.NotNull(afterwards);
        Assert.Equal([@"C:\Slow\app.exe", @"D:\Tools\other.exe"], asked);
    }

    [Fact]
    public void A_failure_is_kept_without_giving_its_root_up()
    {
        var asked = new ConcurrentQueue<string>();
        using var icons = new FileTypeIcons(TimeSpan.FromSeconds(2), (path, _) =>
        {
            asked.Enqueue(path);
            return path.EndsWith("missing.exe", StringComparison.Ordinal) ? null : OnePixel();
        });

        var missing = icons.IconOfFile(@"D:\missing.exe", IconSize.Small);
        var again = icons.IconOfFile(@"D:\MISSING.EXE", IconSize.Small);
        var beside = icons.IconOfFile(@"D:\app.exe", IconSize.Small);

        Assert.Null(missing);
        Assert.Null(again);
        Assert.NotNull(beside);
        Assert.Equal([@"D:\missing.exe", @"D:\app.exe"], asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("explorer.exe")]
    [InlineData(@"Tools\app.exe")]
    [InlineData(@"\Tools\app.exe")]
    [InlineData(@"C:app.exe")]
    [InlineData(@"C:Tools\app.exe")]
    [InlineData(@"\\?\C:\Tools\app.exe")]
    [InlineData(@"\\.\C:\Tools\app.exe")]
    [InlineData("shell:Desktop")]
    public void A_path_not_fully_qualified_or_on_neither_a_share_nor_a_drive_is_not_read(string path)
    {
        var asked = new ConcurrentQueue<string>();
        using var icons = new FileTypeIcons(TimeSpan.FromSeconds(2), (file, _) =>
        {
            asked.Enqueue(file);
            return OnePixel();
        });

        Assert.Null(icons.IconOfFile(path, IconSize.Small));
        Assert.Empty(asked);
    }

    [Theory]
    [InlineData(@"C:\Tools\app.exe")]
    [InlineData(@"c:/tools/app.exe")]
    [InlineData(@"\\server\share\app.exe")]
    [InlineData(@"//server/share/app.exe")]
    [InlineData(@"\\?\UNC\server\share\app.exe")]
    public void A_full_path_on_a_share_or_a_drive_is_read(string path)
    {
        var asked = new ConcurrentQueue<string>();
        using var icons = new FileTypeIcons(TimeSpan.FromSeconds(2), (file, _) =>
        {
            asked.Enqueue(file);
            return OnePixel();
        });

        Assert.NotNull(icons.IconOfFile(path, IconSize.Small));
        Assert.Equal([path], asked);
    }

    // The share and the drive a file is located by are the path resolver's own (its hung shares), shared as they are.

    [Theory]
    [InlineData(@"\\server\share\Tools\app.exe", @"\\server\share")]
    [InlineData(@"\\Server\Share\app.exe", @"\\Server\Share")]
    [InlineData(@"//server/share/app.exe", @"\\server\share")]
    [InlineData(@"\\server\share", @"\\server\share")]
    [InlineData(@"\\10.0.0.5\c$\app.exe", @"\\10.0.0.5\c$")]
    [InlineData(@"\\?\UNC\server\share\app.exe", @"\\?\UNC\server\share")]
    [InlineData(@"\\.\UNC\server\share\app.exe", @"\\.\UNC\server\share")]
    public void The_share_of_a_path_on_a_share(string path, string share)
    {
        Assert.Equal(share, PathResolver.UncShareOf(path));
    }

    [Theory]
    [InlineData(@"C:\Tools\app.exe")]
    [InlineData(@"C:app.exe")]
    [InlineData("app.exe")]
    [InlineData(@"\Tools\app.exe")]
    [InlineData(@"\\?\C:\Tools\app.exe")]
    [InlineData(@"\\.\C:\Tools\app.exe")]
    [InlineData("shell:Desktop")]
    public void No_share_for_a_path_elsewhere(string path)
    {
        Assert.Null(PathResolver.UncShareOf(path));
    }

    [Theory]
    [InlineData(@"C:\Tools\app.exe", "C:")]
    [InlineData(@"c:\tools\app.exe", "C:")]
    [InlineData(@"D:/Tools/app.lnk", "D:")]
    [InlineData(@"D:\", "D:")]
    [InlineData(@"C:app.exe", "C:")]
    public void The_drive_of_a_path_on_a_drive(string path, string drive)
    {
        Assert.Equal(drive, PathResolver.DriveOf(path));
    }

    [Theory]
    [InlineData(@"\\server\share\app.exe")]
    [InlineData(@"\\?\C:\Tools\app.exe")]
    [InlineData("app.exe")]
    [InlineData(@"1:\app.exe")]
    [InlineData("shell:Desktop")]
    public void No_drive_for_a_path_elsewhere(string path)
    {
        Assert.Null(PathResolver.DriveOf(path));
    }

    [Fact]
    public void The_drive_of_windows_is_not_a_network_drive()
    {
        Assert.False(PathResolver.IsRemoteDrive(Path.GetPathRoot(Environment.SystemDirectory)!));
    }

    [Fact]
    public void Nothing_is_read_after_dispose_or_for_an_unknown_size()
    {
        var asked = new ConcurrentQueue<string>();
        var icons = new FileTypeIcons(TimeSpan.FromSeconds(2), (file, _) =>
        {
            asked.Enqueue(file);
            return OnePixel();
        });

        var unknownSize = icons.IconOfFile(@"C:\Tools\app.exe", (IconSize)42);
        icons.Dispose();
        var disposed = icons.IconOfFile(@"C:\Tools\app.exe", IconSize.Small);

        Assert.Null(unknownSize);
        Assert.Null(disposed);
        Assert.Empty(asked);
    }

    private static IconPixels OnePixel() => new(1, 1, [0, 0, 0, 255]);

    /// <summary>
    /// A reader that records every path it is asked for and hangs, until <paramref name="release"/> is set, on those that
    /// start with <paramref name="prefix"/> (a location that does not answer); one pixel for the others.
    /// </summary>
    private static Func<string, IconSize, IconPixels?> HangingUnder(string prefix, ManualResetEventSlim release, ConcurrentQueue<string> asked) =>
        (path, _) =>
        {
            asked.Enqueue(path);
            if (path.StartsWith(prefix, StringComparison.Ordinal))
            {
                release.Wait();
            }

            return OnePixel();
        };

    private static void AssertPixels([System.Diagnostics.CodeAnalysis.NotNull] IconPixels? pixels)
    {
        Assert.NotNull(pixels);
        Assert.True(pixels.Width > 0);
        Assert.Equal(pixels.Width * pixels.Height * 4, pixels.Bgra32.Length);
        Assert.Contains(pixels.Bgra32.Where((_, i) => i % 4 == 3), alpha => alpha != 0);
    }
}
