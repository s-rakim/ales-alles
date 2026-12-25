using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Alles.App.Ui;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        Closing += (_, _) => (DataContext as SettingsModel)?.StopTest();
    }

    async void CopyText(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HistoryRow row } button && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(row.Text);
            if (button.Content is Icon icon)
            {
                icon.Kind = "check";
                await Task.Delay(1200);
                icon.Kind = "copy";
            }
        }
    }
}
