using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Shotlink.Core.Projects;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Previews relink matches (V1-11): matched files are preselected, ambiguous files require an
/// explicit choice (nothing is bound silently), unmatched files are listed and left alone. Returns
/// the chosen id-to-path map, or <c>null</c> when cancelled.
/// </summary>
public partial class RelinkDialog : Window
{
    private readonly List<(RelinkProposal Proposal, ComboBox? Combo)> _rows = new();

    public RelinkDialog()
    {
        InitializeComponent();
        CancelButton.Click += (_, _) => Close(null);
        ApplyButton.Click += (_, _) => Close((IReadOnlyDictionary<Guid, string>)Collect());
    }

    public RelinkDialog(IReadOnlyList<RelinkProposal> proposals) : this()
    {
        var matched = proposals.Count(p => p.Kind == RelinkMatchKind.Matched);
        var ambiguous = proposals.Count(p => p.Kind == RelinkMatchKind.Ambiguous);
        var unmatched = proposals.Count(p => p.Kind == RelinkMatchKind.Unmatched);
        SummaryText.Text = $"{matched} matched, {ambiguous} need a choice, {unmatched} not found. " +
                           "Select one replacement per entry to keep its shot links.";

        foreach (var p in proposals)
        {
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(new TextBlock { Text = p.FileName, FontWeight = Avalonia.Media.FontWeight.SemiBold });
            panel.Children.Add(new TextBlock { Text = $"Was: {p.OldPath}", FontSize = 11, Opacity = 0.65, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
            ComboBox? combo = null;
            switch (p.Kind)
            {
                case RelinkMatchKind.Unmatched:
                    panel.Children.Add(new TextBlock { Text = "Not found in the chosen folder.", Foreground = Avalonia.Media.Brushes.IndianRed, FontSize = 12 });
                    break;
                default:
                    if (p.SharesCandidates)
                        panel.Children.Add(new TextBlock { Text = "Other missing entries share these replacements.", FontSize = 12 });
                    combo = new ComboBox
                    {
                        ItemsSource = p.Candidates.Prepend("Leave missing").ToList(),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        PlaceholderText = "Choose the correct file…",
                    };
                    if (p.Kind == RelinkMatchKind.Matched)
                        combo.SelectedIndex = 1;
                    combo.SelectionChanged += (_, _) => UpdateApplyState();
                    panel.Children.Add(combo);
                    break;
            }

            RowsPanel.Children.Add(panel);
            _rows.Add((p, combo));
        }

        UpdateApplyState();
    }

    private void UpdateApplyState()
    {
        var choices = Collect();
        var hasConflict = choices.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() < choices.Count;
        ConflictText.IsVisible = hasConflict;
        ApplyButton.IsEnabled = choices.Count > 0 && !hasConflict;
    }

    private Dictionary<Guid, string> Collect()
        => _rows.Where(r => r.Combo is { SelectedIndex: > 0 })
                .ToDictionary(r => r.Proposal.FileId, r => (string)r.Combo!.SelectedItem!);
}
