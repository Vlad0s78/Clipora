using Clipora.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Clipora.App.Views;

public sealed partial class SettingsDialog : UserControl
{
    public SettingsDialog()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        InitializeComponent();
    }

    public event EventHandler? CloseRequested;

    public SettingsViewModel ViewModel { get; }

    public void FocusFirst()
    {
        CloseButton.Focus(FocusState.Programmatic);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnOutputNearClick(object sender, RoutedEventArgs e)
    {
        ViewModel.UseSourceFolderCommand.Execute(null);
    }

    private void OnOutputFixedClick(object sender, RoutedEventArgs e)
    {
        ViewModel.UseFixedFolderCommand.Execute(null);
    }

    private void OnShortcutClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is ShortcutOption option)
        {
            ViewModel.ToggleRecordingCommand.Execute(option);
        }
    }
}
