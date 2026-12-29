using CORE.Library;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage.Pickers;

namespace StrataUI;

public sealed record LibraryRow(string Name, string Path, bool IsGame)
{
    public string Kind => IsGame ? "Игра" : "Программа";
    public string Glyph => IsGame ? "\uE7FC" : "\uECAA";
}

public sealed partial class MainWindow : Window
{
    private LibraryRow[] rows = [];
    private string? root;

    public MainWindow() => InitializeComponent();

    private async void PathKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && Open.IsEnabled)
        {
            e.Handled = true;
            await LoadAsync(CollectionPath.Text.Trim().Trim('"'));
        }
    }

    private async void OpenPath(object sender, RoutedEventArgs e) =>
        await LoadAsync(CollectionPath.Text.Trim().Trim('"'));

    private async void PickFolder(object sender, RoutedEventArgs e) => await LoadAsync(null);
    private async void RefreshFolder(object sender, RoutedEventArgs e) => await LoadAsync(root);

    private async Task LoadAsync(string? path)
    {
        Open.IsEnabled = CollectionPath.IsEnabled = Pick.IsEnabled = Refresh.IsEnabled = false;
        Error.IsOpen = false;
        try
        {
            if (path == null)
            {
                var picker = new FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                var folder = await picker.PickSingleFolderAsync();
                if (folder == null)
                    return;
                path = folder.Path;
            }

            if (!System.IO.Path.IsPathFullyQualified(path))
                throw new ArgumentException("Введите полный путь к папке.");
            path = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
            Busy.IsActive = true;
            rows = await Task.Run(() => ApplicationDiscovery.Discover(path).Products.Values
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => new LibraryRow(p.Name, p.Key, p.Type == TypeEntity.Game)).ToArray());
            if (root != path)
            {
                Search.Text = "";
                Category.SelectedIndex = 0;
            }
            root = path;
            CollectionPath.Text = path;
            SourcePath.Text = path;
            Search.IsEnabled = Category.IsEnabled = true;
            ApplyFilter();
        }
        catch (Exception ex)
        {
            Error.Message = ex.Message;
            Error.IsOpen = true;
        }
        finally
        {
            Busy.IsActive = false;
            Open.IsEnabled = CollectionPath.IsEnabled = Pick.IsEnabled = true;
            Refresh.IsEnabled = root != null;
        }
    }

    private void FilterChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void CategoryChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (root == null)
            return;
        var query = Search.Text.Trim();
        var category = Category.SelectedIndex;
        var visible = rows.Where(r => (category <= 0 || r.IsGame == (category == 2)) &&
            (r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.Path.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        Results.ItemsSource = visible;
        Empty.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = rows.Length == 0 ? "В подпапках не найдены приложения." : "По заданным условиям ничего нет.";
        Status.Text = $"Показано {visible.Length} из {rows.Length}";
    }
}
