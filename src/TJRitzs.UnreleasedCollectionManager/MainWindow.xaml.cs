using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;

namespace TJRitzs.UnreleasedCollectionManager;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _vm.OnExit();
        base.OnClosing(e);
    }

    private string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private void AddLibraryFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = PickFolder("Add a library folder");
        if (folder is null) return;
        var existing = _vm.SettingsLibraryFolders.Trim();
        _vm.SettingsLibraryFolders = existing.Length == 0 ? folder : existing + Environment.NewLine + folder;
    }

    private void BrowseDownloads_Click(object sender, RoutedEventArgs e)
    {
        var folder = PickFolder("Choose your Downloads folder");
        if (folder is not null) _vm.SettingsDownloads = folder;
    }

    private void BrowseCollection_Click(object sender, RoutedEventArgs e)
    {
        var folder = PickFolder("Choose the collection folder");
        if (folder is not null) _vm.SettingsCollection = folder;
    }

    private void BrowseFpcalc_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose fpcalc.exe", Filter = "fpcalc|fpcalc.exe|Executables|*.exe" };
        if (dialog.ShowDialog() == true) _vm.SettingsFpcalc = dialog.FileName;
    }

    private void BrowseChecklist_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose tracker-master.json", Filter = "JSON|*.json" };
        if (dialog.ShowDialog() == true) _vm.SettingsChecklist = dialog.FileName;
    }
}
