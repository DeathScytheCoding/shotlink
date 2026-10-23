using System;
using System.IO;
using System.Threading.Tasks;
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
        var path = await ShowSavePickerAsync(null, NameBox.Text?.Trim() ?? _defaultName);
        if (!string.IsNullOrWhiteSpace(path))
        {
            _location = Path.GetDirectoryName(path);
            LocationBox.Text = _location;
            SaveBtn.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
        }
    }

    private async void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
        {
            ErrorMessage.Text = "Project name is required.";
            ErrorMessage.IsVisible = true;
            return;
        }

        // Prefer the save-file picker; fall back to the chosen location when no StorageProvider
        // is available (e.g. in tests or headless environments).
        var file = await ShowSavePickerAsync(TopLevel.GetTopLevel(this), name);
        if (string.IsNullOrWhiteSpace(file))
        {
            file = _location is not null
                ? Path.GetFullPath(Path.Combine(_location, Sanitize(name)))
                : null;
        }

        if (string.IsNullOrWhiteSpace(file))
            return;

        Close(file);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }

    private async Task<string?> ShowSavePickerAsync(TopLevel? topLevel, string fileName)
    {
        if (topLevel is null)
            return null;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Project As",
            SuggestedFileName = Sanitize(fileName),
            DefaultExtension = ".shotlink",
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { ShotlinkFileFilter },
        });

        return file is not null ? NormalizePath(file.Path.LocalPath) : null;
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

    private static string NormalizePath(string path)
    {
        var dir = Path.GetDirectoryName(path);
        var file = Path.GetFileName(path);
        return dir is null ? file : Path.Combine(dir, file);
    }

    private static readonly FilePickerFileType ShotlinkFileFilter = new("Shotlink Project")
    {
        Patterns = new[] { "*.shotlink" },
    };
}
