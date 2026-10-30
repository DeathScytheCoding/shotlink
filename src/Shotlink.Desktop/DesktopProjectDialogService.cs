using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Projects;
using Shotlink.Desktop.Views.Dialogs;

namespace Shotlink.Desktop;

/// <summary>
/// Desktop-side orchestration of the Project menu dialogs. The Core project view model
/// (<see cref="ProjectBarViewModel"/>) owns all command logic and reporting; it only needs the
/// DialogService to surface the right dialog and return the user's choice. This service is
/// registered as a singleton and wires each dialog's buttons to its <see cref="Result"/> without
/// touching the project lifecycle.
/// </summary>
public sealed class DesktopProjectDialogService : IDesktopProjectDialogService
{
    private readonly ILogger<DesktopProjectDialogService> _logger;

    /// <summary>
    /// The pending New Project dialog (set when the New command opens it, cleared on completion).
    /// </summary>
    public Window? Dialog { get; private set; }

    /// <summary>
    /// The pending Save-As dialog (set when the Save-As command opens it, cleared on completion).
    /// </summary>
    public Window? SaveAsDialog { get; private set; }

    public DesktopProjectDialogService(ILogger<DesktopProjectDialogService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Opens the New Project dialog and returns the absolute <c>.shotlink</c> destination, or
    /// <c>null</c> when the user cancels.
    /// </summary>
    public async Task<string?> ShowNewProjectDialogAsync(Window owner)
    {
        var dialog = new NewProjectDialog();
        Dialog = dialog;

        try
        {
            var path = await dialog.ShowDialog<string?>(owner);
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open the New Project dialog.");
            return null;
        }
        finally
        {
            Dialog = null;
        }
    }

    /// <summary>
    /// Opens the Open Project dialog and returns the chosen project path, or <c>null</c> when the
    /// user cancels.
    /// </summary>
    public async Task<string?> ShowOpenProjectDialogAsync(Window owner)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(owner);
            if (topLevel is null)
                return null;

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Project",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Shotlink Project") { Patterns = new[] { "*.shotlink" } },
                },
            });

            return files.Count > 0 ? files[0].Path.LocalPath : null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open the Open Project dialog.");
            return null;
        }
    }

    /// <summary>
    /// Opens the Save-As dialog and returns the destination path, or <c>null</c> when the user
    /// cancels.
    /// </summary>
    public async Task<string?> ShowSaveAsDialogAsync(Window owner)
    {
        _logger.LogInformation("ShowSaveAsDialogAsync invoked. OwnerIsNull={OwnerIsNull}", owner is null);
        try
        {
            var topLevel = TopLevel.GetTopLevel(owner);
            if (topLevel is null)
            {
                _logger.LogWarning("Could not open Save As folder picker because the owner has no TopLevel.");
                return null;
            }

            var activeProject = (owner!.DataContext as Shotlink.Core.ViewModels.MainWindowViewModel)?.ProjectBar;
            var suggestedName = activeProject?.ActiveProjectName ?? "Project";
            if (string.IsNullOrWhiteSpace(suggestedName))
                suggestedName = "Project";
            if (!suggestedName.EndsWith(".shotlink", StringComparison.OrdinalIgnoreCase))
                suggestedName += ".shotlink";

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Project As",
                SuggestedFileName = suggestedName,
                DefaultExtension = "shotlink",
                ShowOverwritePrompt = true,
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Shotlink Project") { Patterns = new[] { "*.shotlink" } },
                },
            });

            if (file is null)
                return null;

            var path = System.IO.Path.GetFullPath(file.Path.LocalPath);
            _logger.LogInformation("ShowSaveAsDialogAsync completed. ReturnedPath={ReturnedPath}", path);
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open the Save-As dialog.");
            return null;
        }
    }

    /// <inheritdoc />
    public async Task ShowProjectNotFoundDialogAsync(string message)
    {
        try
        {
            var dialog = new ProjectNotFoundModal();
            await dialog.ShowAsync(message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to show the project-not-found dialog.");
        }
    }

    /// <inheritdoc />
    public async Task ShowDuplicateProjectNameDialogAsync(string message)
    {
        try
        {
            var dialog = new ProjectNotFoundModal();
            await dialog.ShowAsync(message, "Duplicate Project Name");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to show the duplicate-project-name dialog.");
        }
    }
}
