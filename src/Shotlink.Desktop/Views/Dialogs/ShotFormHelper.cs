using Avalonia.Controls;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Shared validation and DB-call plumbing for the shot dialogs (<see cref="AddShotDialog"/>
/// and <see cref="EditShotDialog"/>). Both forms collect the same three fields — a required
/// name, optional notes, and an optional non-negative minimum-clip count — and both present
/// validation failures the same way (an inline error TextBlock). This centralizes that shared
/// logic so validation rules and result handling stay in one place instead of being duplicated.
/// </summary>
internal static class ShotFormHelper
{
    /// <summary>
    /// Validates the parsed form inputs and renders any validation failure on the dialog's
    /// error TextBlock. Must be called before persisting.
    /// </summary>
    /// <param name="name">Trimmed shot name from the form.</param>
    /// <param name="minimumClipsWanted">
    /// Optional minimum clip count (null = no minimum). Must be non-negative when set.
    /// </param>
    /// <param name="errorMessage">The dialog's error TextBlock used to surface the failure.</param>
    /// <returns>True when the inputs are valid; otherwise false and an error message is displayed.</returns>
    public static bool Validate(string name, int? minimumClipsWanted, TextBlock errorMessage)
    {
        if (string.IsNullOrEmpty(name))
        {
            errorMessage.Text = "Shot name is required";
            errorMessage.IsVisible = true;
            return false;
        }

        if (minimumClipsWanted is not null && minimumClipsWanted < 0)
        {
            errorMessage.Text = "Minimum clips wanted must be a non-negative whole number.";
            errorMessage.IsVisible = true;
            return false;
        }

        errorMessage.IsVisible = false;
        return true;
    }

    /// <summary>
    /// Resolves the parsed minimum-clip field: empty/whitespace means no minimum, an invalid
    /// or negative value renders an error and returns false, otherwise the parsed value is returned.
    /// </summary>
    /// <param name="rawText">The raw text from the minimum-clip TextBox.</param>
    /// <param name="errorMessage">The dialog's error TextBlock used to surface the failure.</param>
    /// <param name="result">The parsed minimum when valid; otherwise null.</param>
    /// <returns>True when the field is empty or holds a valid non-negative integer.</returns>
    public static bool TryParseMinimum(string? rawText, TextBlock errorMessage, out int? result)
    {
        var minText = rawText?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(minText))
        {
            result = null;
            return true;
        }

        if (!int.TryParse(minText, out var parsed) || parsed < 0)
        {
            errorMessage.Text = "Minimum clips wanted must be a non-negative whole number.";
            errorMessage.IsVisible = true;
            result = null;
            return false;
        }

        result = parsed;
        return true;
    }

    /// <summary>
    /// Normalizes the parsed form values and dispatches the dialog result: a successful
    /// persistence closes the dialog with true, a validation or persistence failure shows the
    /// error message and keeps the dialog open.
    /// </summary>
    /// <param name="result">The outcome returned by the view model's create/update call.</param>
    /// <param name="errorMessage">The dialog's error TextBlock used to surface the failure.</param>
    /// <param name="dialog">The owning dialog used to close it.</param>
    public static void HandleResult((bool Success, string Message) result, TextBlock errorMessage, Window dialog)
    {
        if (result.Success)
        {
            dialog.Close(true);
        }
        else
        {
            errorMessage.Text = result.Message;
            errorMessage.IsVisible = true;
        }
    }
}
