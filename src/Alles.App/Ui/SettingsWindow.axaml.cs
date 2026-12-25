using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Alles.App.Ui;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        PauseSlider.AddHandler(PointerReleasedEvent, (_, _) => (DataContext as SettingsModel)?.PauseSettled(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        PauseSlider.KeyUp += (_, e) => { if (e.Key is Key.Left or Key.Right or Key.Home or Key.End) (DataContext as SettingsModel)?.PauseSettled(); };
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
