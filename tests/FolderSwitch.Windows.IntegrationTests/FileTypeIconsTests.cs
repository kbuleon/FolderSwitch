// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using FolderSwitch.Core.Services;
using FolderSwitch.Windows.Shell;

namespace FolderSwitch.Windows.IntegrationTests;

/// <summary>The small and large icons Windows associates with a file extension, read without touching any file.</summary>
public sealed class FileTypeIconsTests
{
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
}
