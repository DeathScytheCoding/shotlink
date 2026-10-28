using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal dialog for saving the active project as a new <c>.shotlink</c> file. Collects the file
/// name and location; the actual save is performed by the Desktop project dialog service so the
/// save location and project lifecycle stay consistent. Returns the destination path, or
/// <c>null</c> when cancelled.
/// </summary>
public partial class SaveAsDialog : Window
{
    private readonly string _defaultName;
    private string? _location;

    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public SaveAsDialog() : this("My Project")
    {
    }

    public SaveAsDialog(string defaultName)
    {
        System.Diagnostics.Debug.WriteLine($"SaveAsDialog ctor called: {defaultName}");
        _defaultName = defaultName;
        InitializeComponent();
        NameBox.Text = defaultName;
        RefreshDefaultLocation();
    }

    private void InitializeComponent()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
        SaveBtn.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
        NameBox.TextChanged += OnTextChanged;
        BrowseBtn.Click += OnBrowseClicked;
        SaveBtn.Click += OnSaveClicked;
        CancelBtn.Click += OnCancelClicked;
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        SaveBtn.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
        ErrorMessage.IsVisible = false;
    }

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
            return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose Project Location",
            AllowMultiple = false,
        });

        if (folders.Count == 0)
            return;

        _location = folders[0].Path.LocalPath;
        LocationBox.Text = _location;
    }

    private void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
        {
            ErrorMessage.Text = "Project name is required.";
            ErrorMessage.IsVisible = true;
            return;
        }

        var safeName = Sanitize(name);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            ErrorMessage.Text = "Project name must contain at least one valid character.";
            ErrorMessage.IsVisible = true;
            return;
        }

        if (!safeName.EndsWith(".shotlink", StringComparison.OrdinalIgnoreCase))
            safeName += ".shotlink";

        Close(Path.GetFullPath(Path.Combine(_location!, safeName)));
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }

    private void RefreshDefaultLocation()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _location = Path.Combine(appData, "Shotlink", "Projects");
        LocationBox.Text = _location;
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim('.', ' ');
    }

}
