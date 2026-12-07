// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FolderSwitch.App.Views.Layout;

namespace FolderSwitch.App.Tests;

/// <summary>
/// The row of an item: a collapsed secondary text (the paths are hidden in the settings) takes no room, and leaves
/// the icon and the name where they are. Laid out on an STA thread, without a window.
/// </summary>
public sealed class ItemRowPanelTests
{
    [Fact]
    public void The_secondary_text_takes_what_is_left_when_it_is_shown() => OnSta(() =>
    {
        var panel = Row(out var secondary);

        Lay(panel, width: 400);

        // The icon (16) and the name (60), each followed by 8 (the name gets a device pixel more); the rest is the secondary text's.
        Assert.InRange(secondary.RenderSize.Width, 400 - 16 - 8 - 60 - 8 - 2, 400 - 16 - 8 - 60 - 8);
    });

    [Fact]
    public void A_collapsed_secondary_text_takes_no_room() => OnSta(() =>
    {
        var panel = Row(out var secondary);
        secondary.Visibility = Visibility.Collapsed;

        Lay(panel, width: 400);

        Assert.Equal(0, LayoutInformation.GetLayoutSlot(secondary).Width);
        Assert.Equal(0, secondary.RenderSize.Width);
        // Measured without a width limit, or with one, the row asks for the icon and the name only.
        panel.Measure(new Size(400, double.PositiveInfinity));
        Assert.True(panel.DesiredSize.Width <= 16 + 8 + 60 + 1);
    });

    /// <summary>An icon (16 × 16), a name (60 × 16), then a secondary text (14 high, as wide as the room it is given).</summary>
    private static ItemRowPanel Row(out Border secondary)
    {
        secondary = new Border { Height = 14 };
        var panel = new ItemRowPanel { Spacing = 8 };
        panel.Children.Add(new Border { Width = 16, Height = 16 });
        panel.Children.Add(new Border { Width = 60, Height = 16 });
        panel.Children.Add(secondary);
        return panel;
    }

    private static void Lay(FrameworkElement element, double width)
    {
        element.Measure(new Size(width, double.PositiveInfinity));
        element.Arrange(new Rect(0, 0, width, element.DesiredSize.Height));
        element.UpdateLayout();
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
}
