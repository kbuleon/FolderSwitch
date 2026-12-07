// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using FolderSwitch.Core.Layout;
using FolderSwitch.Core.Services;

namespace FolderSwitch.Core.Tests.Layout;

public class ZoomLevelsTests
{
    [Fact]
    public void Levels_match_the_specification()
    {
        Assert.Equal([100, 110, 125, 150], ZoomLevels.Levels);
    }

    [Fact]
    public void Default_is_100_and_one_of_the_levels()
    {
        Assert.Equal(100, ZoomLevels.Default);
        Assert.Contains(ZoomLevels.Default, ZoomLevels.Levels);
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(110, 110)]
    [InlineData(125, 125)]
    [InlineData(150, 150)]
    [InlineData(104, 100)]
    [InlineData(106, 110)]
    [InlineData(117, 110)]
    [InlineData(118, 125)]
    [InlineData(137, 125)]
    [InlineData(138, 150)]
    public void Nearest_gives_the_closest_level(int requested, int expected)
    {
        Assert.Equal(expected, ZoomLevels.Nearest(requested));
    }

    [Theory]
    [InlineData(99, 100)]
    [InlineData(0, 100)]
    [InlineData(-125, 100)]
    [InlineData(151, 150)]
    [InlineData(300, 150)]
    public void Nearest_stays_within_the_limits(int requested, int expected)
    {
        Assert.Equal(expected, ZoomLevels.Nearest(requested));
    }

    [Fact]
    public void A_tie_goes_to_the_lower_level()
    {
        // 105 is as far from 100 as from 110.
        Assert.Equal(100, ZoomLevels.Nearest(105));
    }

    [Theory]
    [InlineData(int.MinValue, 100)]
    [InlineData(int.MaxValue, 150)]
    public void Nearest_survives_extreme_values(int requested, int expected)
    {
        Assert.Equal(expected, ZoomLevels.Nearest(requested));
    }

    [Theory]
    [InlineData(100, IconSize.Small)]
    [InlineData(110, IconSize.Large)]
    [InlineData(125, IconSize.Large)]
    [InlineData(150, IconSize.Large)]
    public void The_shell_icon_is_the_large_one_above_100(int zoom, IconSize expected)
    {
        Assert.Equal(expected, ZoomLevels.IconSizeAt(zoom));
    }
}
