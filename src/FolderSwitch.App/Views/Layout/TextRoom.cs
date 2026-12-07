// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FolderSwitch.Core.Layout;

namespace FolderSwitch.App.Views.Layout;

/// <summary>
/// Hosts a text with an ellipsis that layout rounding could cut short. At a scale such as 150 %, every desired width
/// is rounded to the nearest device pixel, sometimes under the text's own width; laid out at that width, the text then
/// shows an ellipsis with room to spare. This asks for one device pixel more than its text and gives the text all of
/// it. Given less room than the text needs, it passes the limit on, and the text is ellipsized as it should be.
/// </summary>
/// <remarks>
/// The device pixel is measured in the room's own units: the display's scale and the window's zoom
/// (<see cref="WindowZoom"/>) both make it smaller. A change of zoom lays the room out again.
/// </remarks>
public sealed class TextRoom : Decorator
{
    static TextRoom() => FollowZoom(typeof(TextRoom));

    /// <summary>
    /// One device pixel, in the units <paramref name="element"/> is laid out in: DIPs divided by the scale of the display
    /// and by the zoom of the window.
    /// </summary>
    public static double DevicePixel(Visual element) =>
        1 / (VisualTreeHelper.GetDpi(element).DpiScaleX * WindowZoom.ScaleOf(element));

    /// <summary>Lays the elements of <paramref name="type"/> out again when their zoom changes (they use <see cref="DevicePixel"/>).</summary>
    internal static void FollowZoom(Type type) =>
        WindowZoom.ZoomProperty.OverrideMetadata(type, new FrameworkPropertyMetadata(
            ZoomLevels.Default,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is not { } child)
        {
            return default;
        }

        child.Measure(constraint);
        var desired = child.DesiredSize;
        return new Size(Math.Min(constraint.Width, desired.Width + DevicePixel(this)), desired.Height);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }
}
