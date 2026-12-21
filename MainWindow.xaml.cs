using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CleanSweepUninstaller.Models;
using CleanSweepUninstaller.Services;
using CleanSweepUninstaller.Views;
using Microsoft.Win32;

namespace CleanSweepUninstaller
{
    public partial class MainWindow : Window
    {
        private readonly AppDiscoveryService _discoveryService = new AppDiscoveryService();
        private readonly UninstallService _uninstallService = new UninstallService();
        private readonly LeftoverScannerService _leftoverScanner = new LeftoverScannerService();
        private readonly RecentUninstallsService _recentUninstalls = new RecentUninstallsService();
        private readonly StartupManagerService _startupService = new StartupManagerService();

        private List<InstalledApp> _allApps = new List<InstalledApp>();
        private readonly ObservableCollection<InstalledApp> _visibleApps = new ObservableCollection<InstalledApp>();
        private readonly ObservableCollection<StartupEntry> _startupEntries = new ObservableCollection<StartupEntry>();

        private bool _isLoading;
        private bool _isInitialized;
        private int _loadGeneration;

        public MainWindow()
        {
            InitializeComponent();
            _isInitialized = true;
            AppsGrid.ItemsSource = _visibleApps;
            StartupGrid.ItemsSource = _startupEntries;

            UpdateAdminIndicator();
            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadAllDataAsync();
        }

        private void UpdateAdminIndicator()
        {
            if (AdminHelper.IsAdministrator())
            {
                Title = "CleanSweep Uninstaller (Administrator)";
                AdminBtnText.Text = "Administrator";
                AdminBtn.IsEnabled = false;
                MenuRunAsAdmin.IsEnabled = false;
            }
            else
            {
                Title = "CleanSweep Uninstaller";
                AdminBtnText.Text = "Run as Admin";
                AdminBtn.IsEnabled = true;
                MenuRunAsAdmin.IsEnabled = true;
            }
        }

        private async Task LoadAllDataAsync()
        {
            if (_isLoading) return;
            _isLoading = true;
            LoadingProgress.Visibility = Visibility.Visible;
            StatusText.Text = "Scanning installed applications...";

            Stopwatch sw = Stopwatch.StartNew();

            try
            {
                List<InstalledApp> discovered = await Task.Run(delegate
                {
                    return _discoveryService.DiscoverAllApps(true);
                });

                List<StartupEntry> startup = await Task.Run(delegate
                {
                    return _startupService.LoadStartupEntries();
                });

                _allApps = discovered;

                _startupEntries.Clear();
                for (int i = 0; i < startup.Count; i++)
                {
                    _startupEntries.Add(startup[i]);
                }
                StartupSubtitle.Text = string.Format("{0} startup item(s)", _startupEntries.Count);

                ApplyFilters();
                sw.Stop();

                StatusText.Text = string.Format("Loaded {0} applications in {1:0.0}s.", _allApps.Count, sw.Elapsed.TotalSeconds);

                int generation = ++_loadGeneration;
                LoadIconsInBackground(_allApps);
                LoadMissingSizesInBackground(_allApps, generation);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Error scanning applications: " + ex.Message;
            }
            finally
            {
                LoadingProgress.Visibility = Visibility.Collapsed;
                _isLoading = false;
            }
        }

        private void LoadIconsInBackground(List<InstalledApp> appsSnapshot)
        {
            Task.Run(delegate
            {
                for (int i = 0; i < appsSnapshot.Count; i++)
                {
                    InstalledApp app = appsSnapshot[i];
                    try
                    {
                        ImageSource icon = IconHelper.GetAppIcon(app);
                        if (icon != null)
                        {
                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                app.Icon = icon;
                            }));
                        }
                    }
                    catch
                    {
                    }
                }
            });
        }

        private void LoadMissingSizesInBackground(List<InstalledApp> appsSnapshot, int generation)
        {
            Task.Run(delegate
            {
                bool anyUpdated = false;
                for (int i = 0; i < appsSnapshot.Count; i++)
                {
                    if (generation != _loadGeneration) return;

                    InstalledApp app = appsSnapshot[i];
                    if (app.EstimatedSizeBytes > 0) continue;

                    long computed = AppDiscoveryService.CalculateInstallSizeBytes(app);
                    if (computed > 0)
                    {
                        anyUpdated = true;
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (generation != _loadGeneration) return;
                            app.EstimatedSizeBytes = computed;
                        }));
                    }
                }

                if (anyUpdated)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (generation != _loadGeneration) return;
                        long visibleBytes = 0;
                        for (int i = 0; i < _visibleApps.Count; i++)
                        {
                            visibleBytes += _visibleApps[i].EstimatedSizeBytes;
                        }
                        StatusTotals.Text = string.Format("{0} apps, {1}", _visibleApps.Count, InstalledApp.FormatBytes(visibleBytes));
                        UpdateInspector();
                    }));
                }
            });
        }

        private void ApplyFilters()
        {
            if (!_isInitialized) return;

            string query = (AppSearchBox.Text ?? string.Empty).Trim();
            bool showSys = ShowSystemCheck.IsChecked == true;
            bool showUpdates = ShowUpdatesCheck.IsChecked == true;
            DateTime recentCutoff = DateTime.Now.AddDays(-30);

            _visibleApps.Clear();
            long visibleBytes = 0;

            for (int i = 0; i < _allApps.Count; i++)
            {
                InstalledApp app = _allApps[i];

                if (!showSys && app.IsSystemComponent) continue;
                if (!showUpdates && app.IsWindowsUpdate) continue;

                if (FilterWin32.IsChecked == true && app.SourceType != AppSourceType.DesktopWin32) continue;
                if (FilterStore.IsChecked == true && app.SourceType != AppSourceType.MicrosoftStore) continue;
                if (FilterLarge.IsChecked == true && app.EstimatedSizeBytes < 100L * 1024L * 1024L) continue;
                if (FilterRecent.IsChecked == true && (!app.InstallDate.HasValue || app.InstallDate.Value < recentCutoff)) continue;
                if (FilterOrphaned.IsChecked == true && !app.IsOrphaned) continue;

                if (!string.IsNullOrEmpty(query))
                {
                    bool matches =
                        ContainsCI(app.DisplayName, query) ||
                        ContainsCI(app.Publisher, query) ||
                        ContainsCI(app.InstallLocation, query) ||
                        ContainsCI(app.RegistryKeyPath, query) ||
                        ContainsCI(app.DisplayVersion, query);
                    if (!matches) continue;
                }

                _visibleApps.Add(app);
                visibleBytes += app.EstimatedSizeBytes;
            }

            StatusTotals.Text = string.Format("{0} apps, {1}", _visibleApps.Count, InstalledApp.FormatBytes(visibleBytes));
            UpdateSelectionSummary();
            UpdateInspector();
        }

        private static bool ContainsCI(string source, string term)
        {
            if (string.IsNullOrEmpty(source)) return false;
            return source.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void UpdateSelectionSummary()
        {
            if (!_isInitialized) return;
            int selectedCount = _allApps.Count(a => a.IsSelected);
            SummarySelectedCount.Text = string.Format("Selected: {0}", selectedCount);
            BatchUninstallText.Text = string.Format("Batch Uninstall ({0})", selectedCount);
            BatchUninstallBtn.IsEnabled = selectedCount > 0;
            UninstallBtn.IsEnabled = AppsGrid.SelectedItem != null || selectedCount > 0;
        }

        private void UpdateInspector()
        {
            if (!_isInitialized) return;
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            bool hasApp = app != null;

            UninstallBtn.IsEnabled = hasApp || _allApps.Any(a => a.IsSelected);
            QuietUninstallBtn.IsEnabled = hasApp && app.SupportsQuietUninstall;
            ScanLeftoversBtn.IsEnabled = hasApp;
            ForceRemoveBtn.IsEnabled = hasApp && app.SourceType == AppSourceType.DesktopWin32;
            OpenFolderBtn.IsEnabled = hasApp && !string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation);
            OpenRegEditBtn.IsEnabled = hasApp && !string.IsNullOrEmpty(app.FullRegistryPath);

            if (!hasApp)
            {
                StatusSelectedApp.Text = "No app selected";
                DetailInstallLocation.Text = "Install Folder: —";
                DetailRegistryPath.Text = "Registry Key: —";
                DetailUninstallCmd.Text = "Uninstall Command: —";
                return;
            }

            StatusSelectedApp.Text = string.Format("{0} ({1})", app.DisplayName, app.FormattedSize);
            DetailInstallLocation.Text = "Install Folder: " + (string.IsNullOrEmpty(app.InstallLocation) ? "—" : app.InstallLocation);
            DetailRegistryPath.Text = "Registry Key: " + (string.IsNullOrEmpty(app.FullRegistryPath) ? "AppX (" + app.PackageFullName + ")" : app.FullRegistryPath);
            DetailUninstallCmd.Text = "Uninstall Command: " + (string.IsNullOrEmpty(app.UninstallString) ? "—" : app.UninstallString);
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            ApplyFilters();
        }

        private void AppSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilters();
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            AppSearchBox.Text = string.Empty;
            AppSearchBox.Focus();
        }

        private void AppsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateInspector();
        }

        private async void AppsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (AppsGrid.SelectedItem is InstalledApp)
            {
                await RunSingleUninstallAsync(false);
            }
        }

        private void RowCheckBox_Click(object sender, RoutedEventArgs e)
        {
            UpdateSelectionSummary();
        }

        private void SelectAllVisible_Click(object sender, RoutedEventArgs e)
        {
            for (int i = 0; i < _visibleApps.Count; i++)
            {
                _visibleApps[i].IsSelected = true;
            }
            UpdateSelectionSummary();
        }

        private void ClearSelection_Click(object sender, RoutedEventArgs e)
        {
            for (int i = 0; i < _allApps.Count; i++)
            {
                _allApps[i].IsSelected = false;
            }
            UpdateSelectionSummary();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await LoadAllDataAsync();
        }

        private async void UninstallSelected_Click(object sender, RoutedEventArgs e)
        {
            List<InstalledApp> checkedApps = _allApps.Where(a => a.IsSelected).ToList();
            if (checkedApps.Count >= 2)
            {
                await RunBatchUninstallAsync(checkedApps);
                return;
            }
            await RunSingleUninstallAsync(false);
        }

        private async void QuietUninstallSelected_Click(object sender, RoutedEventArgs e)
        {
            await RunSingleUninstallAsync(true);
        }

        private async Task RunSingleUninstallAsync(bool quiet)
        {
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            if (app == null)
            {
                List<InstalledApp> checkedApps = _allApps.Where(a => a.IsSelected).ToList();
                if (checkedApps.Count == 1)
                {
                    app = checkedApps[0];
                }
            }
            if (app == null) return;

            string modeLabel = quiet ? "quietly uninstall" : "uninstall";
            if (MessageBox.Show(this,
                string.Format("Are you sure you want to {0} \"{1}\"?", modeLabel, app.DisplayName),
                "Confirm Uninstall",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            StatusText.Text = string.Format("Uninstalling {0}...", app.DisplayName);

            UninstallWaitWindow waitDialog = new UninstallWaitWindow(app, quiet, _uninstallService);
            waitDialog.Owner = this;
            waitDialog.ShowDialog();

            UninstallResult result = waitDialog.Result;

            if (waitDialog.ForceScanLeftovers || (result != null && result.Success))
            {
                _recentUninstalls.RecordUninstall(app);
                StatusText.Text = string.Format("Scanning leftovers for {0}...", app.DisplayName);
                string cleanupSummary = await RunLeftoverScanAndShowDialogAsync(app, true);
                await LoadAllDataAsync();
                if (!string.IsNullOrEmpty(cleanupSummary))
                {
                    StatusText.Text = cleanupSummary;
                }
            }
            else if (result == null || result.CancelledByUser)
            {
                StatusText.Text = (result != null && !string.IsNullOrEmpty(result.Message))
                    ? result.Message
                    : "Uninstall monitoring cancelled.";
                await LoadAllDataAsync();
            }
            else
            {
                StatusText.Text = "Uninstall failed: " + result.Message;
                MessageBox.Show(this,
                    result.Message + "\n\nTip: If this program was already removed or its uninstaller is broken, try 'Force Remove' or 'Scan Leftovers'.",
                    "Uninstall Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private async void ScanLeftovers_Click(object sender, RoutedEventArgs e)
        {
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            if (app == null) return;

            bool isStillInstalled = app.SourceType == AppSourceType.MicrosoftStore ||
                                    (!app.IsOrphaned && UninstallService.IsAppStillRegistered(app));
            if (isStillInstalled)
            {
                MessageBoxResult answer = MessageBox.Show(this,
                    string.Format("\"{0}\" is still installed.\n\n\"Scan Leftovers\" is intended for cleaning files left behind after uninstalling an app. Deleting these items while it is installed can break or remove the program.\n\nDo you still want to inspect its files and registry entries?", app.DisplayName),
                    "Application Still Installed",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            string summary = await RunLeftoverScanAndShowDialogAsync(app, false, isStillInstalled);
            if (!string.IsNullOrEmpty(summary))
            {
                await LoadAllDataAsync();
                StatusText.Text = summary;
            }
        }

        private async Task<string> RunLeftoverScanAndShowDialogAsync(InstalledApp app, bool postUninstall, bool isStillInstalled = false)
        {
            LoadingProgress.Visibility = Visibility.Visible;
            StatusText.Text = isStillInstalled
                ? string.Format("Inspecting files and registry for {0}...", app.DisplayName)
                : string.Format("Scanning leftovers for {0}...", app.DisplayName);

            List<LeftoverItem> items = await _leftoverScanner.ScanLeftoversAsync(app);
            LoadingProgress.Visibility = Visibility.Collapsed;

            if (items.Count == 0)
            {
                StatusText.Text = string.Format("No leftovers found for {0}.", app.DisplayName);
                if (!postUninstall)
                {
                    MessageBox.Show(this,
                        string.Format("No leftover files or registry entries were detected for \"{0}\".", app.DisplayName),
                        "Clean",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                return string.Empty;
            }

            StatusText.Text = string.Format("Found {0} item(s) for {1}.", items.Count, app.DisplayName);
            LeftoverReviewWindow dialog = new LeftoverReviewWindow(app.DisplayName, items, _leftoverScanner, isStillInstalled);
            dialog.Owner = this;
            dialog.ShowDialog();
            if (!string.IsNullOrEmpty(dialog.ResultSummary))
            {
                StatusText.Text = dialog.ResultSummary;
                return dialog.ResultSummary;
            }
            return string.Empty;
        }

        private async void LeftoverHistory_Click(object sender, RoutedEventArgs e)
        {
            CustomLeftoverScanWindow picker = new CustomLeftoverScanWindow(_recentUninstalls);
            picker.Owner = this;
            if (picker.ShowDialog() == true && picker.SelectedAppToScan != null)
            {
                string summary = await RunLeftoverScanAndShowDialogAsync(picker.SelectedAppToScan, false);
                if (!string.IsNullOrEmpty(summary))
                {
                    await LoadAllDataAsync();
                    StatusText.Text = summary;
                }
            }
        }

        private async void BatchUninstall_Click(object sender, RoutedEventArgs e)
        {
            List<InstalledApp> selected = _allApps.Where(a => a.IsSelected).ToList();
            if (selected.Count == 0) return;

            await RunBatchUninstallAsync(selected);
        }

        private async Task RunBatchUninstallAsync(List<InstalledApp> selected)
        {
            BatchUninstallWindow batchWindow = new BatchUninstallWindow(selected, _uninstallService, _leftoverScanner, _recentUninstalls);
            batchWindow.Owner = this;
            batchWindow.ShowDialog();

            if (batchWindow.AnyUninstalled)
            {
                await LoadAllDataAsync();
            }
        }

        private async void ForceRemove_Click(object sender, RoutedEventArgs e)
        {
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            if (app == null || app.SourceType != AppSourceType.DesktopWin32) return;

            string warning = string.Format(
                "Force Remove will back up and delete the Windows Uninstall registry entry for \"{0}\", then scan for leftover folders and registry keys.\n\nUse this when the original uninstaller is missing or broken. Continue?",
                app.DisplayName);

            if (MessageBox.Show(this, warning, "Confirm Force Remove", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }

            string err;
            if (_uninstallService.ForceRemoveRegistryEntry(app, out err))
            {
                _recentUninstalls.RecordUninstall(app);
                StatusText.Text = string.Format("Removed registry entry for {0}. Scanning leftovers...", app.DisplayName);
                await RunLeftoverScanAndShowDialogAsync(app, true);
                await LoadAllDataAsync();
            }
            else
            {
                MessageBox.Show(this, err, "Force Remove Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            if (app == null || string.IsNullOrEmpty(app.InstallLocation) || !Directory.Exists(app.InstallLocation)) return;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = "\"" + app.InstallLocation + "\"", UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void OpenRegEdit_Click(object sender, RoutedEventArgs e)
        {
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            if (app == null || string.IsNullOrEmpty(app.FullRegistryPath)) return;
            AdminHelper.OpenInRegEdit(app.FullRegistryPath);
        }

        private void CopyUninstallCmd_Click(object sender, RoutedEventArgs e)
        {
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            if (app == null || string.IsNullOrEmpty(app.UninstallString)) return;
            Clipboard.SetText(app.UninstallString);
            StatusText.Text = "Copied uninstall command to clipboard.";
        }

        private void SearchOnline_Click(object sender, RoutedEventArgs e)
        {
            InstalledApp app = AppsGrid.SelectedItem as InstalledApp;
            if (app == null) return;
            try
            {
                string query = Uri.EscapeDataString(app.DisplayName + " " + app.Publisher);
                Process.Start(new ProcessStartInfo { FileName = "https://www.google.com/search?q=" + query, UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "Export Installed Applications",
                Filter = "CSV File (*.csv)|*.csv|JSON File (*.json)|*.json",
                FileName = "InstalledApps_" + DateTime.Now.ToString("yyyyMMdd")
            };

            if (dlg.ShowDialog(this) != true) return;

            try
            {
                if (dlg.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    ExportService.ExportToJson(_visibleApps, dlg.FileName);
                }
                else
                {
                    ExportService.ExportToCsv(_visibleApps, dlg.FileName);
                }
                StatusText.Text = string.Format("Exported {0} applications to {1}", _visibleApps.Count, dlg.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Export failed: " + ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SystemRestore_Click(object sender, RoutedEventArgs e)
        {
            AdminHelper.OpenSystemRestoreDialog();
        }

        private void AdminBtn_Click(object sender, RoutedEventArgs e)
        {
            if (AdminHelper.RestartAsAdministrator())
            {
                Application.Current.Shutdown();
            }
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(this,
                "CleanSweep Uninstaller v1.0\n\nNative Windows software uninstaller with batch uninstall, leftover cleanup, and startup management.",
                "About CleanSweep Uninstaller",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void StartupGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            StartupEntry entry = StartupGrid.SelectedItem as StartupEntry;
            bool hasEntry = entry != null;
            ToggleStartupBtn.IsEnabled = hasEntry;
            DeleteStartupBtn.IsEnabled = hasEntry;
            OpenStartupLocBtn.IsEnabled = hasEntry && !string.IsNullOrEmpty(entry.FilePath) && File.Exists(entry.FilePath);
            if (hasEntry)
            {
                ToggleStartupBtn.Content = entry.IsEnabled ? "Disable" : "Enable";
            }
        }

        private void ToggleStartup_Click(object sender, RoutedEventArgs e)
        {
            StartupEntry entry = StartupGrid.SelectedItem as StartupEntry;
            if (entry == null) return;

            bool nextState = !entry.IsEnabled;
            string err;
            if (_startupService.SetStartupEnabled(entry, nextState, out err))
            {
                ToggleStartupBtn.Content = entry.IsEnabled ? "Disable" : "Enable";
                StatusText.Text = string.Format("{0} startup entry \"{1}\".", nextState ? "Enabled" : "Disabled", entry.Name);
            }
            else
            {
                MessageBox.Show(this, err, "Startup Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteStartup_Click(object sender, RoutedEventArgs e)
        {
            StartupEntry entry = StartupGrid.SelectedItem as StartupEntry;
            if (entry == null) return;

            if (MessageBox.Show(this,
                string.Format("Permanently remove startup entry \"{0}\" from {1}?", entry.Name, entry.LocationLabel),
                "Confirm Delete Startup Entry",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }

            string err;
            if (_startupService.DeleteStartupEntry(entry, out err))
            {
                _startupEntries.Remove(entry);
                StatusText.Text = string.Format("Removed startup entry \"{0}\".", entry.Name);
            }
            else
            {
                MessageBox.Show(this, err, "Startup Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OpenStartupLocation_Click(object sender, RoutedEventArgs e)
        {
            StartupEntry entry = StartupGrid.SelectedItem as StartupEntry;
            if (entry == null || string.IsNullOrEmpty(entry.FilePath) || !File.Exists(entry.FilePath)) return;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = "/select,\"" + entry.FilePath + "\"", UseShellExecute = true });
            }
            catch
            {
            }
        }

        private async void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5)
            {
                await LoadAllDataAsync();
                e.Handled = true;
            }
            else if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                AppSearchBox.Focus();
                AppSearchBox.SelectAll();
                e.Handled = true;
            }
        }
    }
}
