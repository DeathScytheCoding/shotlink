using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Views.Dialogs;

public partial class AddShotDialog : Window
{
    private readonly ShotListViewModel? _shotListVm;

    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public AddShotDialog()
    {
        InitializeComponent();
    }

    public AddShotDialog(ShotListViewModel shotList) : this()
    {
        _shotListVm = shotList;
        CreateBtn.Click += OnCreateClicked;
        CancelBtn.Click += OnCancelClicked;
    }

    private async void OnCreateClicked(object? sender, EventArgs e)
    {
        if (_shotListVm is null) return;

        var name = NameBox.Text?.Trim() ?? "";
        var notes = NotesBox.Text?.Trim();

        if (!ShotFormHelper.TryParseMinimum(MinimumClipsBox.Text, ErrorMessage, out var minimumClipsWanted))
            return;

        if (!ShotFormHelper.Validate(name, minimumClipsWanted, ErrorMessage))
            return;

        var result = await _shotListVm.CreateShotAsync(name, string.IsNullOrWhiteSpace(notes) ? null : notes, minimumClipsWanted);
        ShotFormHelper.HandleResult(result, ErrorMessage, this);
    }

    private void OnCancelClicked(object? sender, EventArgs e)
    {
        Close(null);
    }
}
