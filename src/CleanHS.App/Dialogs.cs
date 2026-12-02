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

    public static async Task InfoAsync(string title, string text)
    {
        var box = Create(title, text);
        box.CloseButtonText = "OK";
        await box.ShowDialogAsync();
    }
}
