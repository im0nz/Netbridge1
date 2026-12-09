using System.ComponentModel;
using NetBridge.ViewModels;
using Wpf.Ui.Controls;

namespace NetBridge.Views;

public partial class MainWindow : FluentWindow
{
    private readonly Action _hideToTray;

    public MainWindow(MainViewModel viewModel, Action hideToTray)
    {
        InitializeComponent();
        DataContext = viewModel;
        _hideToTray = hideToTray;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Minimize to System Tray instead of killing active sharing accidentally
        e.Cancel = true;
        _hideToTray();
    }
}
