using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Microsoft.Win32;

namespace DynamicIsland.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private readonly Action<AppSettings> _apply;
    private bool _loadingPassword;
    private CancellationTokenSource? _testCts;

    private readonly UpdateService? _updates;

    public SettingsWindow(AppSettings current, Action<AppSettings> apply, UpdateService? updates = null, string? tab = null)
    {
        InitializeComponent();
        _updates = updates;
        _vm = new SettingsViewModel(current, updates);
        _apply = apply;
        DataContext = _vm;
        _vm.PropertyChanged += OnVmPropertyChanged;
        LoadRouterPassword();
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/island.ico")); }
        catch { /* icon is optional */ }
        if (tab != null) SelectTab(tab);
    }

    /// <summary>Tag of the selected tab ("general", "appearance", ...).</summary>
    public string CurrentTab => (Tabs.SelectedItem as TabItem)?.Tag as string ?? "general";

    public void SelectTab(string tag)
    {
        var item = Tabs.Items.OfType<TabItem>().FirstOrDefault(t => string.Equals(t.Tag as string, tag, StringComparison.OrdinalIgnoreCase));
        if (item != null) Tabs.SelectedItem = item;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SelectedRouter)) LoadRouterPassword();
    }

    private void LoadRouterPassword()
    {
        _loadingPassword = true;
        try
        {
            RouterPassword.Password = _vm.SelectedRouter == null ? "" : SecretProtector.Unprotect(_vm.SelectedRouter.PasswordProtected);
            TestRouterResult.Text = "";
        }
        finally
        {
            _loadingPassword = false;
        }
    }

    private void RouterPassword_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingPassword || _vm.SelectedRouter == null) return;
        _vm.SelectedRouter.PasswordProtected = SecretProtector.Protect(RouterPassword.Password);
    }

    private async void TestRouter_Click(object sender, RoutedEventArgs e)
    {
        var r = _vm.SelectedRouter;
        if (r == null) return;
        _testCts?.Cancel();
        _testCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = _testCts.Token;
        TestRouterButton.IsEnabled = false;
        TestRouterResult.Foreground = System.Windows.Media.Brushes.Gray;
        TestRouterResult.Text = L.T("Menghubungkan…");
        var copy = new MikroTikRouter
        {
            Host = r.Host, Port = r.Port, UseSsl = r.UseSsl, AllowInvalidCertificate = r.AllowInvalidCertificate,
            Username = r.Username, Interface = r.Interface,
        };
        var password = RouterPassword.Password;
        try
        {
            var result = await Task.Run(() => MikroTikService.TestAsync(copy, password, ct), ct);
            TestRouterResult.Foreground = System.Windows.Media.Brushes.SeaGreen;
            TestRouterResult.Text = result;
        }
        catch (Exception ex)
        {
            TestRouterResult.Foreground = System.Windows.Media.Brushes.Firebrick;
            TestRouterResult.Text = L.T("Gagal: ") + (ex is OperationCanceledException ? "timeout" : ex.Message);
        }
        finally
        {
            TestRouterButton.IsEnabled = true;
        }
    }

    private void BgSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string hex)
        {
            _vm.CustomBackground = true;
            BgColorBox.Text = hex;
        }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string hex) AccentColorBox.Text = hex;
    }

    private void AddLauncherFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("Pilih aplikasi atau file"),
            Filter = L.T("Aplikasi & shortcut|*.exe;*.lnk;*.url;*.bat;*.cmd|Semua file|*.*"),
            Multiselect = true,
            DereferenceLinks = false,
        };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FileNames)
            _vm.Launcher.Add(new LauncherItem { Name = Path.GetFileNameWithoutExtension(f), Path = f });
    }

    private void AddLauncherFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("Pilih folder") };
        if (dlg.ShowDialog(this) != true) return;
        var name = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
        _vm.Launcher.Add(new LauncherItem { Name = string.IsNullOrEmpty(name) ? dlg.FolderName : name, Path = dlg.FolderName });
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) => Shell.Open(AppPaths.DataDirectory);

    private void OpenLogFolder_Click(object sender, RoutedEventArgs e) => Shell.Open(Log.Directory);

    private void ReportIssue_Click(object sender, RoutedEventArgs e)
        => Shell.Open($"https://github.com/{AppPaths.UpdateRepository}/issues");

    // ------------------------------------------------------------------ updates

    private void CheckUpdate_Click(object sender, RoutedEventArgs e)
        => _ = _updates?.CheckAsync(manual: true, includePrereleases: _vm.S.IncludePrereleases);

    private void OpenReleases_Click(object sender, RoutedEventArgs e)
        => Shell.Open(_updates?.ReleasesPage ?? $"https://github.com/{AppPaths.UpdateRepository}/releases");

    private void OpenUpdatePage_Click(object sender, RoutedEventArgs e) => _updates?.OpenReleasePage();

    private void SkipUpdate_Click(object sender, RoutedEventArgs e) => _updates?.SkipAvailable();

    private void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updates?.Available == null) return;
        var answer = MessageBox.Show(this,
            L.F("Perbarui ke versi {0} sekarang? Aplikasi akan ditutup sebentar lalu dibuka lagi.", _updates.AvailableVersion),
            "Dynamic Island", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _ = _updates.InstallAsync();
    }

    private bool ApplyNow()
    {
        // Pressing Enter (default button) does not move focus, so push the focused TextBox value first.
        if (System.Windows.Input.Keyboard.FocusedElement is TextBox focused)
            focused.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

        // Commit pending edits in DataGrids.
        foreach (var grid in new[] { PingGrid, SiteGrid, LauncherGrid })
        {
            try
            {
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch { /* ignore */ }
        }
        var problems = _vm.Validate();
        if (problems.Count > 0)
        {
            ValidationText.Text = string.Join("  ", problems.Take(3));
            return false;
        }
        ValidationText.Text = "";
        try
        {
            _apply(SettingsStore.Clone(_vm.BuildResult()));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Gagal menerapkan pengaturan", ex);
            ValidationText.Text = L.T("Gagal menyimpan: ") + ex.Message;
            return false;
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => ApplyNow();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ApplyNow()) Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _testCts?.Cancel();
        base.OnClosed(e);
    }
}
