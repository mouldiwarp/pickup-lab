using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PickupLab.App.Services;

namespace PickupLab.App.Views;

/// Small modal windows built in code: the updates prompt, the two delete confirmations and a multiple-choice question
/// (Mac: the "Data change detected" alert, LibraryDeleteSheet, DeleteConfirmSheet and confirmationDialog).
static class PromptWindows
{
    static Brush Res(string key, Brush fallback) => Application.Current?.TryFindResource(key) as Brush ?? fallback;
    static Brush Secondary => Res("SteelBrush", Brushes.Gray);
    static Brush Warn => Res("WarnBrush", Brushes.Orange);

    static Window Make(Window owner, string title, double width) => new()
    {
        Title = title,
        Owner = owner,
        Width = width,
        SizeToContent = SizeToContent.Height,
        ResizeMode = ResizeMode.NoResize,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
    };

    static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
    };

    static TextBlock Body(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Secondary, Margin = new Thickness(0, 0, 0, 10),
    };

    static Button MakeButton(string text, bool accent = false)
    {
        var b = new Button { Content = text, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        if (accent && Application.Current?.TryFindResource("AccentButtonStyle") is Style s) b.Style = s;
        return b;
    }

    static ScrollViewer List(IEnumerable<PromptLine> lines)
    {
        var panel = new StackPanel();
        var mono = Application.Current?.TryFindResource("MonoFont") as FontFamily ?? new FontFamily("Consolas");
        foreach (var l in lines)
        {
            var t = new TextBlock { Text = l.Text, FontFamily = mono, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            if (l.Warn) t.Foreground = Warn;
            panel.Children.Add(t);
        }
        return new ScrollViewer
        {
            Content = panel, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 12),
        };
    }

    static StackPanel ButtonRow(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var b in buttons) row.Children.Add(b);
        return row;
    }

    public static UpdatePromptChoice AskAboutUpdates(Window owner, string title, string message, string acceptLabel)
    {
        var w = Make(owner, "Pickup Lab", 480);
        var choice = UpdatePromptChoice.Later;
        var later = MakeButton("Later");
        later.IsCancel = true;
        var review = MakeButton("Review…");
        review.Click += (_, _) => { choice = UpdatePromptChoice.Review; w.Close(); };
        var accept = MakeButton(acceptLabel, accent: true);
        accept.IsDefault = true;
        accept.Click += (_, _) => { choice = UpdatePromptChoice.Accept; w.Close(); };
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Heading(title));
        root.Children.Add(Body(message));
        root.Children.Add(ButtonRow(later, review, accept));
        w.Content = root;
        w.ShowDialog();
        return choice;
    }

    /// Cancel plus one button per choice. No default button, so Enter doesn't pick one by accident (Esc cancels).
    public static string? Choose(Window owner, string title, string message, IReadOnlyList<string> choices)
    {
        var w = Make(owner, "Pickup Lab", 480);
        string? result = null;
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;
        var buttons = new List<Button> { cancel };
        foreach (var c in choices)
        {
            var b = MakeButton(c);
            b.Click += (_, _) => { result = c; w.Close(); };
            buttons.Add(b);
        }
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Heading(title));
        root.Children.Add(Body(message));
        root.Children.Add(ButtonRow([.. buttons]));
        w.Content = root;
        w.ShowDialog();
        return result;
    }

    public static bool? ConfirmLibraryDelete(Window owner, string title, string message, IReadOnlyList<string> lines)
    {
        var w = Make(owner, "Delete from library", 500);
        bool? result = null;
        var trash = new CheckBox { Content = "Also move the raw backup files to the Recycle Bin", Margin = new Thickness(0, 0, 0, 4), ToolTip = Tips.HiddenRemoveRawFiles };
        const string keep = "Raw backup files stay in the data folder (recommended), so Import can bring a capture back later.";
        const string bin = "The raw .txt files go to the Windows Recycle Bin and can be put back until you empty it.";
        var hint = new TextBlock { Text = keep, FontSize = 11, Foreground = Secondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        trash.Checked += (_, _) => hint.Text = bin;
        trash.Unchecked += (_, _) => hint.Text = keep;
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;
        var delete = MakeButton("Delete from library", accent: true);
        delete.Click += (_, _) => { result = trash.IsChecked == true; w.Close(); };
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Heading(title));
        root.Children.Add(Body(message));
        root.Children.Add(List(lines.Select(l => new PromptLine(l))));
        root.Children.Add(trash);
        root.Children.Add(hint);
        root.Children.Add(ButtonRow(cancel, delete));
        w.Content = root;
        w.ShowDialog();
        return result;
    }

    public static int? ConfirmDeviceDelete(Window owner, string title, string message, IReadOnlyList<PromptLine> lines,
                                           IReadOnlyList<string> thenOptions, int thenIndex, bool canDelete)
    {
        var w = Make(owner, "Delete from device", 480);
        int? result = null;
        var then = new ComboBox { ItemsSource = thenOptions, SelectedIndex = Math.Clamp(thenIndex, 0, thenOptions.Count - 1), Width = 220, ToolTip = Tips.DeviceFilesThen };
        var thenRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        thenRow.Children.Add(new TextBlock { Text = "Then", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        thenRow.Children.Add(then);
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;
        var delete = MakeButton("Delete from device", accent: true);
        delete.IsEnabled = canDelete;
        delete.Click += (_, _) => { result = Math.Max(0, then.SelectedIndex); w.Close(); };
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Heading(title));
        root.Children.Add(Body(message));
        root.Children.Add(List(lines));
        root.Children.Add(thenRow);
        root.Children.Add(ButtonRow(cancel, delete));
        w.Content = root;
        w.ShowDialog();
        return result;
    }
}
