// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using FolderSwitch.App.Views;
using FolderSwitch.Core.Services;

namespace FolderSwitch.App.Tests;

/// <summary>The pictures of the file types: one per extension, whatever its case, and size; the shell asked once for each.</summary>
public sealed class ItemIconsTests
{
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

    /// <summary>Gives a 16-pixel picture for the small size and a 32-pixel one for the large; records what is asked.</summary>
    private sealed class FakeTypeIcons : IFileTypeIcons
    {
        public ConcurrentQueue<(string Extension, IconSize Size)> Asked { get; } = new();

        public IconPixels? IconFor(string extension, IconSize size)
        {
            Asked.Enqueue((extension, size));
            var side = size == IconSize.Large ? 32 : 16;
            return new IconPixels(side, side, new byte[side * side * 4]);
        }
    }
}
