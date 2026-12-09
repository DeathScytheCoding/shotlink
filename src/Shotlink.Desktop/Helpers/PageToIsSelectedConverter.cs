using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Helpers;

/// <summary>
/// Bridges the Core <see cref="AppPage"/> enum to per-<c>TabItem</c> <c>IsSelected</c> bindings in
/// <c>MainWindow.axaml</c>. A <see cref="AppPage"/> enum never equals a <see cref="Avalonia.Controls.TabItem"/>,
/// so the original <c>SelectedItem</c> binding could not select a tab. This converter compares the
/// bound <see cref="AppPage"/> against the <c>ConverterParameter</c> ("Shot"/"Link"/"Transfer") and
/// returns a boolean for the corresponding tab's <c>IsSelected</c>.
/// </summary>
public sealed class PageToIsSelectedConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // The parameter is the tab name ("Shot", "Link", or "Transfer"); the bound value is the
        // current AppPage. They match when the bound page is the one this tab represents.
        if (value is AppPage page && parameter is string tabName)
        {
            return tabName switch
            {
                "Shot" => page == AppPage.Shot,
                "Link" => page == AppPage.Link,
                "Transfer" => page == AppPage.Transfer,
                "Media" => page == AppPage.Media,
                _ => false,
            };
        }

        return false;
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // IsSelected is two-way by default, so a tab click writes back through here. Map a
        // *selected* tab (value == true) to its AppPage so SelectedPage tracks the visible tab.
        // On *deselection* (value == false) return DoNothing: the tab the user switched *to* sets
        // SelectedPage via its own binding, so writing the current tab's enum here would clobber
        // it and leave SelectedPage pointing at the tab being left.
        if (value is bool isSelected && parameter is string tabName)
        {
            if (!isSelected)
                return BindingOperations.DoNothing;

            return tabName switch
            {
                "Shot" => AppPage.Shot,
                "Link" => AppPage.Link,
                "Transfer" => AppPage.Transfer,
                "Media" => AppPage.Media,
                _ => BindingOperations.DoNothing,
            };
        }

        return BindingOperations.DoNothing;
    }
}
