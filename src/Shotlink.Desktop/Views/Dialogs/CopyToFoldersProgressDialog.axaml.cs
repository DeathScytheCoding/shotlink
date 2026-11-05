using System;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal progress window shown while the Core <c>ClipFolderExporter</c> copies clips into folders.
/// Reports the copy percentage and offers a Cancel button that cancels the underlying operation.
/// </summary>
public partial class CopyToFoldersProgressDialog : Window
{
    private readonly CancellationTokenSource _cts = new();
    private bool _isClosing;

    public CopyToFoldersProgressDialog()
    {
        InitializeComponent();
        CancelButton.Click += OnCancelClicked;
    }

    /// <summary>
    /// Token cancelled when the user cancels or the dialog closes. Passed to the Core exporter.
    /// </summary>
    public CancellationToken CancellationToken => _cts.Token;

    /// <summary>
    /// Updates the progress bar and percentage label. Invoked from the Core exporter on a
    /// background thread; Progress<int> marshals this back to the UI thread.
    /// </summary>
    public void ReportProgress(int percent)
    {
        Progress.Value = percent;
        PercentText.Text = $"{percent}%";
    }

    /// <summary>
    /// Sets the descriptive status line (e.g. the shot currently being copied).
    /// </summary>
    public void SetStatus(string message)
    {
        StatusText.Text = message;
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        _cts.Cancel();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_isClosing)
        {
            _isClosing = true;
            _cts.Cancel();
        }

        _cts.Dispose();
        base.OnClosed(e);
    }
}
