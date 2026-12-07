// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Karl BULEON
// Additional terms under GPLv3 section 7: see the License section of README.md.

using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FolderSwitch.App.Views.Layout;

namespace FolderSwitch.App.Tests;

/// <summary>
/// The zoom of a window's content: the scale of its root, the zoom its elements inherit, the device pixel of
/// <see cref="TextRoom"/> and <see cref="ItemRowPanel"/> in their own units, and the tooltips and context menus drawn at
/// the zoom of their target, opened through WPF's own steps. Laid out on an STA thread, without a window.
/// </summary>
public sealed class WindowZoomTests
{
    private const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly Size Unbounded = new(double.PositiveInfinity, double.PositiveInfinity);

    [Fact]
    public void The_root_is_scaled_and_its_content_inherits_the_zoom() => OnSta(() =>
    {
        var child = new Border { Width = 100, Height = 20 };
        var root = new Border { Child = child };

        WindowZoom.Apply(root, 125);
        root.Measure(Unbounded);

        var scale = Assert.IsType<ScaleTransform>(root.LayoutTransform);
        Assert.Equal(1.25, scale.ScaleX);
        Assert.Equal(1.25, scale.ScaleY);
        Assert.Equal(125, WindowZoom.GetZoom(child));
        Assert.Equal(1.25, WindowZoom.ScaleOf(child));
        Assert.Equal(new Size(125, 25), root.DesiredSize);
    });

    [Fact]
    public void At_100_nothing_is_left_set() => OnSta(() =>
    {
        var child = new Border();
        var root = new Border { Child = child };
        WindowZoom.Apply(root, 150);

        WindowZoom.Apply(root, 100);

        Assert.Equal(DependencyProperty.UnsetValue, root.ReadLocalValue(FrameworkElement.LayoutTransformProperty));
        Assert.Equal(DependencyProperty.UnsetValue, root.ReadLocalValue(WindowZoom.ZoomProperty));
        Assert.Equal(100, WindowZoom.GetZoom(child));
    });

    [Fact]
    public void TextRoom_asks_for_one_device_pixel_of_the_zoom_and_follows_a_change() => OnSta(() =>
    {
        var room = new TextRoom { Child = new Border { Width = 60, Height = 16 } };
        var root = new Border { Child = room };
        var dpi = VisualTreeHelper.GetDpi(room).DpiScaleX;

        WindowZoom.Apply(root, 125);
        root.Measure(Unbounded);

        // A device pixel is smaller than a DIP of the zoomed content.
        Assert.Equal(60 + 1 / (dpi * 1.25), room.DesiredSize.Width, 6);

        // Nothing else asks for a new layout of the room: the zoom it inherits does.
        WindowZoom.Apply(root, 100);
        root.Measure(Unbounded);

        Assert.Equal(60 + 1 / dpi, room.DesiredSize.Width, 6);
    });

    [Fact]
    public void ItemRowPanel_gives_the_name_one_device_pixel_of_the_zoom_and_follows_a_change() => OnSta(() =>
    {
        var panel = new ItemRowPanel { Spacing = 8 };
        panel.Children.Add(new Border { Width = 16, Height = 16 });
        panel.Children.Add(new Border { Width = 60, Height = 16 });
        var root = new Border { Child = panel };
        var dpi = VisualTreeHelper.GetDpi(panel).DpiScaleX;

        WindowZoom.Apply(root, 150);
        root.Measure(Unbounded);

        Assert.Equal(16 + 8 + 60 + 1 / (dpi * 1.5), panel.DesiredSize.Width, 6);

        WindowZoom.Apply(root, 110);
        root.Measure(Unbounded);

        Assert.Equal(16 + 8 + 60 + 1 / (dpi * 1.1), panel.DesiredSize.Width, 6);
    });

    [Fact]
    public void A_tooltip_is_drawn_at_the_zoom_of_its_target_as_it_opens() => OnSta(() =>
    {
        var owner = new Border();
        var root = new Border { Child = owner };
        WindowZoom.Apply(root, 150);
        var tip = new ToolTip { PlacementTarget = owner };

        var popup = OpenAsWpfDoes(tip, owner, ToolTip.OpenedEvent);

        // By then it has inherited its target's zoom: what counts is the transform it is drawn with.
        Assert.Equal(1.5, Assert.IsType<ScaleTransform>(tip.LayoutTransform).ScaleX);

        // The same tooltip, opened again once the zoom is back to 100 %.
        CloseAsWpfDoes(popup, owner);
        WindowZoom.Apply(root, 100);
        OpenAsWpfDoes(tip, owner, ToolTip.OpenedEvent);

        Assert.Equal(DependencyProperty.UnsetValue, tip.ReadLocalValue(FrameworkElement.LayoutTransformProperty));
        Assert.True(tip.LayoutTransform.Value.IsIdentity);
    });

    [Fact]
    public void A_context_menu_is_drawn_at_the_zoom_of_its_target_as_it_opens() => OnSta(() =>
    {
        // A text box's menu (cut, copy, paste), say.
        var owner = new TextBox();
        var root = new Border { Child = owner };
        WindowZoom.Apply(root, 110);
        var menu = new ContextMenu { PlacementTarget = owner };

        OpenAsWpfDoes(menu, owner, ContextMenu.OpenedEvent);

        Assert.Equal(1.1, Assert.IsType<ScaleTransform>(menu.LayoutTransform).ScaleX);
    });

    [Fact]
    public void A_context_menu_whose_target_is_not_zoomed_is_left_alone() => OnSta(() =>
    {
        // The notification icon's menu, say.
        var owner = new Border();
        var menu = new ContextMenu { PlacementTarget = owner };

        OpenAsWpfDoes(menu, owner, ContextMenu.OpenedEvent);

        Assert.Equal(DependencyProperty.UnsetValue, menu.ReadLocalValue(FrameworkElement.LayoutTransformProperty));
        Assert.Equal(DependencyProperty.UnsetValue, menu.ReadLocalValue(WindowZoom.ZoomProperty));
    });

    /// <summary>
    /// What WPF does as a tooltip or a context menu opens, up to its <c>Opened</c> event, without showing a window: the
    /// element gets a root popup of its own (<c>HookupParentPopup</c>), which is registered with the placement target
    /// (<c>Popup.UpdatePlacementTargetRegistration</c>, called by <c>Popup.CreateWindow</c> before it shows the window):
    /// from then on the element inherits the target's values, its zoom included. Then <c>Opened</c>.
    /// </summary>
    /// <remarks>Both are internal members of WPF, reached by reflection: should this fail, WPF changed how it opens them.</remarks>
    private static Popup OpenAsWpfDoes(Control content, UIElement target, RoutedEvent opened)
    {
        if (content.GetType().GetField("_parentPopup", Internal)!.GetValue(content) is not Popup popup)
        {
            content.GetType().GetMethod("HookupParentPopup", Internal)!.Invoke(content, null);
            popup = (Popup)content.GetType().GetField("_parentPopup", Internal)!.GetValue(content)!;
        }

        RegisterWithTarget(popup, null, target);
        content.RaiseEvent(new RoutedEventArgs(opened, content));
        return popup;
    }

    /// <summary>What WPF does as the popup closes: it leaves its placement target.</summary>
    private static void CloseAsWpfDoes(Popup popup, UIElement target) => RegisterWithTarget(popup, target, null);

    private static void RegisterWithTarget(Popup popup, UIElement? oldTarget, UIElement? newTarget) =>
        typeof(Popup).GetMethod("UpdatePlacementTargetRegistration", Internal)!.Invoke(popup, [oldTarget, newTarget]);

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
