// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FolderSwitch.Core.Layout;

namespace FolderSwitch.App.Views.Layout;

/// <summary>
/// The zoom of a window's content (Settings › General, <see cref="ZoomLevels"/>): one layout scale, zoom / 100, on the
/// root of what the window shows (<see cref="Apply"/>), and the zoom itself, in percent, inherited by everything under
/// that root (<see cref="GetZoom"/>), for what must know the size it is drawn at.
/// </summary>
/// <remarks>
/// <para>
/// <b>Popups.</b> A popup declared in the zoomed content (the menus of <see cref="Flyout"/>, a drop-down list) is drawn
/// at the scale of where it is declared: WPF gives its window the transform of its place in the tree, and adds its
/// offsets in its placement target's units. A tooltip or a context menu is not in the tree: its popup is a window of its
/// own, drawn at 100 %. So each one, as it opens, is drawn at the zoom of its placement target (the element it belongs
/// to); one whose target is not zoomed (the notification icon's menu) is left as it is. WPF raises <c>Opened</c> as it
/// shows the popup's window, in the same dispatcher operation: the layout at the zoom comes before the popup is first
/// drawn.
/// </para>
/// <para>
/// By then, WPF has made such a popup inherit its target's values (so that it gets its owner's data context): it
/// already has the target's zoom, without its scale. What has been applied to it is told by its own, local, value.
/// </para>
/// <para>At 100 %, nothing is set: the content is laid out exactly as without a zoom.</para>
/// </remarks>
public static class WindowZoom
{
    /// <summary>The zoom an element is drawn at, in percent; inherited from the root <see cref="Apply"/> zoomed.</summary>
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.RegisterAttached(
        "Zoom",
        typeof(int),
        typeof(WindowZoom),
        new FrameworkPropertyMetadata(ZoomLevels.Default, FrameworkPropertyMetadataOptions.Inherits));

    static WindowZoom()
    {
        // Registered with the property, once for the process: whatever is zoomed has its tooltips and menus follow.
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnOutsidePopupOpened));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnOutsidePopupOpened));
    }

    /// <summary>The zoom <paramref name="element"/> is drawn at, in percent.</summary>
    public static int GetZoom(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (int)element.GetValue(ZoomProperty);
    }

    /// <summary>The scale <paramref name="element"/> is drawn at by the zoom: 1 at 100 %, 1.25 at 125 %.</summary>
    public static double ScaleOf(DependencyObject element) => GetZoom(element) / 100.0;

    /// <summary>
    /// Draws <paramref name="root"/> and everything in it at <paramref name="zoom"/> percent (a level of
    /// <see cref="ZoomLevels"/>): a layout transform, so that the window holding it grows with it.
    /// </summary>
    public static void Apply(FrameworkElement root, int zoom)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (zoom == ZoomLevels.Default)
        {
            root.ClearValue(FrameworkElement.LayoutTransformProperty);
            root.ClearValue(ZoomProperty);
            return;
        }

        var scale = zoom / 100.0;
        var transform = new ScaleTransform(scale, scale);
        transform.Freeze();
        root.LayoutTransform = transform;
        root.SetValue(ZoomProperty, zoom);
    }

    /// <summary>A tooltip or a context menu opened: it is drawn at the zoom of the element it belongs to.</summary>
    private static void OnOutsidePopupOpened(object sender, RoutedEventArgs e)
    {
        var target = sender switch
        {
            ToolTip tip => tip.PlacementTarget,
            ContextMenu menu => menu.PlacementTarget,
            _ => null,
        };

        if (sender is not FrameworkElement popup || target is null)
        {
            return;
        }

        // Not the zoom it inherits from the target, which is the target's own: the one applied to it, if any.
        var zoom = GetZoom(target);
        var applied = popup.ReadLocalValue(ZoomProperty) is int local ? local : ZoomLevels.Default;
        if (zoom != applied)
        {
            Apply(popup, zoom);
        }
    }
}
