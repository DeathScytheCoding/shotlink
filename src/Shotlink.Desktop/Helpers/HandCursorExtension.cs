using Avalonia.Input;
using Avalonia.Markup.Xaml;
using System;

namespace Shotlink.Desktop.Helpers;

/// <summary>
/// Markup extension that yields the built-in hand <see cref="StandardCursorType"/> so XAML can
/// set a button's <c>Cursor</c> without relying on <c>{x:Static}</c>, which the compiled-binding
/// compiler in this project cannot resolve for the <see cref="StandardCursorType"/> enum members
/// (AVLN2000). Reference it as <c>{local:HandCursor}</c>.
/// </summary>
public class HandCursorExtension : MarkupExtension
{
    /// <inheritdoc/>
    public override object ProvideValue(IServiceProvider serviceProvider) => new Cursor(StandardCursorType.Hand);
}
