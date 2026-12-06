using System.Windows;
using System.Windows.Controls;

namespace CleanHS.App;

public static class Dialogs
{
    private static Wpf.Ui.Controls.MessageBox Create(string title, string text) => new()
    {
        Owner = Application.Current?.MainWindow,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Title = title,
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
    };

    public static async Task<bool> ConfirmAsync(string title, string text, string primary, string close)
    {
        var box = Create(title, text);
        box.PrimaryButtonText = primary;
        box.CloseButtonText = close;
        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }

    public enum BlockingChoice { AllClosed, SkipBlocked, Cancel }

    public sealed record BlockingEntry(string Name, string HowToClose, string Affects);

    /// <summary>
    /// Lists the open programs and polls <paramref name="stillOpen"/> (names of the entries still open)
    /// every 2 seconds: closed entries are crossed out and the dialog closes by itself when none is left.
    /// </summary>
    public static async Task<BlockingChoice> BlockingAsync(
        string title, string intro, string waiting, string closed, IReadOnlyList<BlockingEntry> apps,
        Func<IReadOnlyCollection<string>> stillOpen, string? skipBlocked, string cancel)
    {
        var panel = new StackPanel { MaxWidth = 460 };
        panel.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var rows = new List<(BlockingEntry App, TextBlock Name, TextBlock Hint, StackPanel Row)>();
        foreach (var app in apps)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var name = new TextBlock { Text = app.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            var hint = new TextBlock { Text = app.HowToClose, TextWrapping = TextWrapping.Wrap };
            row.Children.Add(name);
            row.Children.Add(hint);
            row.Children.Add(new TextBlock { Text = app.Affects, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
            panel.Children.Add(row);
            rows.Add((app, name, hint, row));
        }
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Wpf.Ui.Controls.ProgressRing { IsIndeterminate = true, Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) },
                new TextBlock { Text = waiting, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap },
            },
        });

        var box = new Wpf.Ui.Controls.MessageBox
        {
            Owner = Application.Current?.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Title = title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            CloseButtonText = cancel,
        };
        if (skipBlocked is not null) box.PrimaryButtonText = skipBlocked;

        var allClosed = false;
        var polling = false;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += async (_, _) =>
        {
            if (polling) return;
            polling = true;
            try
            {
                var open = await Task.Run(stillOpen);
                foreach (var (app, name, hint, row) in rows)
                {
                    var isOpen = open.Contains(app.Name);
                    name.TextDecorations = isOpen ? null : TextDecorations.Strikethrough;
                    hint.Text = isOpen ? app.HowToClose : closed;
                    row.Opacity = isOpen ? 1 : 0.5;
                }
                if (open.Count == 0 && box.IsVisible)
                {
                    allClosed = true;
                    timer.Stop();
                    box.TemplateButtonCommand.Execute(Wpf.Ui.Controls.MessageBoxButton.Close);
                }
            }
            finally
            {
                polling = false;
            }
        };
        timer.Start();

        var result = await box.ShowDialogAsync();
        timer.Stop();
        if (allClosed) return BlockingChoice.AllClosed;
        return result == Wpf.Ui.Controls.MessageBoxResult.Primary ? BlockingChoice.SkipBlocked : BlockingChoice.Cancel;
    }

    public static async Task InfoAsync(string title, string text)
    {
        var box = Create(title, text);
        box.CloseButtonText = "OK";
        await box.ShowDialogAsync();
    }
}
