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
        SummaryText.Text = $"{matched} matched, {ambiguous} ambiguous (choose one), {unmatched} not found. " +
                           "Only files with a selected replacement are relinked; shot links are kept.";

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
                    combo = new ComboBox
                    {
                        ItemsSource = p.Candidates.ToList(),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        PlaceholderText = "Choose the correct file…",
                    };
                    if (p.Kind == RelinkMatchKind.Matched)
                        combo.SelectedIndex = 0;
                    panel.Children.Add(combo);
                    break;
            }

            RowsPanel.Children.Add(panel);
            _rows.Add((p, combo));
        }
    }

    private Dictionary<Guid, string> Collect()
        => _rows.Where(r => r.Combo?.SelectedItem is string)
                .ToDictionary(r => r.Proposal.FileId, r => (string)r.Combo!.SelectedItem!);
}
