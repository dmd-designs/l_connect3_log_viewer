using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace Lc3LogViewer;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        ViewModel = new MainViewModel();
        DataContext = ViewModel;
        InitializeComponent();
        AllowDrop = true;
        Drop += OnDrop;
        DragOver += OnDragOver;
    }

    public MainViewModel ViewModel { get; }

    public void OpenPath(string path) => _ = ViewModel.OpenAsync(path);

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Open an L-Connect 3 log folder"
        };
        if (dialog.ShowDialog(this) == true)
            OpenPath(dialog.FolderName);
    }

    private void OpenZip_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open an L-Connect 3 log zip",
            Filter = "Zip archive (*.zip)|*.zip"
        };
        if (dialog.ShowDialog(this) == true)
            OpenPath(dialog.FileName);
    }

    private void OpenLast_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ViewModel.LastPath))
            OpenPath(ViewModel.LastPath);
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedLog != null)
            Clipboard.SetText(ViewModel.SelectedLog.Detail);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            OpenPath(files[0]);
    }
}
