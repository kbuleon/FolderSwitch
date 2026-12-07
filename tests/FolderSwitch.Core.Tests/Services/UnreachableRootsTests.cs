// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using FolderSwitch.Core.Services;

namespace FolderSwitch.Core.Tests.Services;

public class UnreachableRootsTests
{
    [Theory]
    [InlineData(null, "C:")]
    [InlineData(@"\\server\share", null)]
    public void A_file_on_a_share_or_a_drive_may_be_read_at_first(string? share, string? drive)
    {
        Assert.True(new UnreachableRoots().MayRead(share, drive));
    }

    [Fact]
    public void A_file_on_neither_a_share_nor_a_drive_is_never_read()
    {
        Assert.False(new UnreachableRoots().MayRead(null, null));
    }

    [Fact]
    public void A_timeout_on_a_share_gives_it_up_whatever_its_case()
    {
        var roots = new UnreachableRoots();

        var givenUp = roots.TimedOut(@"\\server\share", null, driveIsRemote: false);

        Assert.Equal(@"\\server\share", givenUp);
        Assert.False(roots.MayRead(@"\\SERVER\Share", null));
        Assert.True(roots.MayRead(@"\\server\other", null));
        Assert.True(roots.MayRead(@"\\other\share", null));
        Assert.True(roots.MayRead(null, "C:"));
    }

    [Fact]
    public void A_timeout_on_a_network_drive_gives_it_up_whatever_its_case()
    {
        var roots = new UnreachableRoots();

        var givenUp = roots.TimedOut(null, "N:", driveIsRemote: true);

        Assert.Equal("N:", givenUp);
        Assert.False(roots.MayRead(null, "n:"));
        Assert.True(roots.MayRead(null, "C:"));
    }

    [Fact]
    public void A_timeout_on_a_local_drive_gives_nothing_up()
    {
        var roots = new UnreachableRoots();

        var givenUp = roots.TimedOut(null, "C:", driveIsRemote: false);

        Assert.Null(givenUp);
        Assert.True(roots.MayRead(null, "C:"));
    }

    [Fact]
    public void A_timeout_on_neither_a_share_nor_a_drive_gives_nothing_up()
    {
        var roots = new UnreachableRoots();

        Assert.Null(roots.TimedOut(null, null, driveIsRemote: true));
        Assert.True(roots.MayRead(null, "C:"));
    }

    [Fact]
    public void A_root_is_given_up_once()
    {
        var roots = new UnreachableRoots();

        var first = roots.TimedOut(@"\\server\share", null, driveIsRemote: false);
        var again = roots.TimedOut(@"\\SERVER\SHARE", null, driveIsRemote: false);

        Assert.Equal(@"\\server\share", first);
        Assert.Null(again);
    }

    [Fact]
    public void Roots_are_given_up_one_by_one()
    {
        var roots = new UnreachableRoots();

        roots.TimedOut(null, "N:", driveIsRemote: true);
        roots.TimedOut(@"\\server\share", null, driveIsRemote: false);

        Assert.False(roots.MayRead(null, "N:"));
        Assert.False(roots.MayRead(@"\\server\share", null));
        Assert.True(roots.MayRead(null, "M:"));
    }
}
