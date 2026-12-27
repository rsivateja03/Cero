using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cero.App.Controls;

/// <summary>AOT-safe attached property driving the Active/Inactive visual state on stateful OSD and caption buttons.</summary>
public static class OsdButtonState
{
    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.RegisterAttached(
            "IsActive",
            typeof(bool),
            typeof(OsdButtonState),
            new PropertyMetadata(false, OnIsActiveChanged));

    public static bool GetIsActive(DependencyObject obj) =>
        (bool)obj.GetValue(IsActiveProperty);

    public static void SetIsActive(DependencyObject obj, bool value) =>
        obj.SetValue(IsActiveProperty, value);

    public static void ApplyVisualState(Control control, bool useTransitions = false) =>
        VisualStateManager.GoToState(control, GetIsActive(control) ? "Active" : "Inactive", useTransitions);

    private static void OnIsActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Control control)
            VisualStateManager.GoToState(control, (bool)e.NewValue ? "Active" : "Inactive", useTransitions: true);
    }
}

