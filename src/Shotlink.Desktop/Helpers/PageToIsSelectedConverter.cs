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
                _ => false,
            };
        }

        return false;
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
