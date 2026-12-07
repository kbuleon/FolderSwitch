// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using FolderSwitch.Core.Services;

namespace FolderSwitch.Core.Tests.Services;

public class FileIconRulesTests
{
    [Theory]
    [InlineData(@"C:\Tools\app.exe")]
    [InlineData(@"C:\Tools\APP.EXE")]
    [InlineData(@"%WINDIR%\notepad.exe")]
    [InlineData(@"C:\Users\me\Desktop\Mail.lnk")]
    [InlineData(@"\\server\share\Mail.Lnk")]
    [InlineData("app.exe")]
    public void Programs_and_shortcuts_show_their_own_icon(string path)
    {
        Assert.True(FileIconRules.ShowsOwnIcon(path));
    }

    [Theory]
    [InlineData(@"C:\Docs\notes.txt")]
    [InlineData(@"C:\Docs\setup.exe.txt")]
    [InlineData(@"C:\Docs\site.url")]
    [InlineData(@"C:\Docs\link.lnk2")]
    [InlineData(@"C:\Docs\noexe")]
    [InlineData(@"C:\Docs\exe")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_files_show_the_icon_of_their_type(string? path)
    {
        Assert.False(FileIconRules.ShowsOwnIcon(path));
    }
}
