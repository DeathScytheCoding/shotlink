using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;

namespace Shotlink.Desktop.Views.Dialogs;

public partial class MediaRootsApprovalDialog : Window
{
    public MediaRootsApprovalDialog() : this(Array.Empty<string>(), _ => false) { }

    public MediaRootsApprovalDialog(IReadOnlyList<string> roots, Func<string, bool> isAlreadyApproved)
    {
        InitializeComponent();

        foreach (var root in roots)
        {
            RootsPanel.Children.Add(new CheckBox
            {
                Content = root,
                Tag = root,
                IsChecked = isAlreadyApproved(root),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                MaxWidth = 570,
            });
        }

        DeclineButton.Click += (_, _) => Close((IReadOnlyList<string>)Array.Empty<string>());
        ApproveButton.Click += (_, _) => Close((IReadOnlyList<string>)RootsPanel.Children
            .OfType<CheckBox>()
            .Where(checkBox => checkBox.IsChecked == true)
            .Select(checkBox => (string)checkBox.Tag!)
            .ToArray());
    }
}
