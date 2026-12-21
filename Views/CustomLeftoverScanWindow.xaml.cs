using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CleanSweepUninstaller.Models;
using CleanSweepUninstaller.Services;

namespace CleanSweepUninstaller.Views
{
    public partial class CustomLeftoverScanWindow : Window
    {
        private readonly RecentUninstallsService _historyService;
        private readonly ObservableCollection<RecentUninstallRecord> _records;

        public InstalledApp SelectedAppToScan { get; private set; }

        public CustomLeftoverScanWindow(RecentUninstallsService historyService)
        {
            InitializeComponent();
            _historyService = historyService;
            _records = new ObservableCollection<RecentUninstallRecord>(_historyService.LoadAll());
            HistoryGrid.ItemsSource = _records;
        }

        private void HistoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            bool hasSelection = HistoryGrid.SelectedItem is RecentUninstallRecord;
            ScanSelectedBtn.IsEnabled = hasSelection;
            RemoveHistoryBtn.IsEnabled = hasSelection;
        }

        private void HistoryGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ScanSelectedHistoryItem();
        }

        private void ScanSelected_Click(object sender, RoutedEventArgs e)
        {
            ScanSelectedHistoryItem();
        }

        private void ScanSelectedHistoryItem()
        {
            RecentUninstallRecord record = HistoryGrid.SelectedItem as RecentUninstallRecord;
            if (record == null) return;
            SelectedAppToScan = record.ToInstalledApp();
            DialogResult = true;
            Close();
        }

        private void ScanCustom_Click(object sender, RoutedEventArgs e)
        {
            string appName = (AppNameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(appName))
            {
                MessageBox.Show(this, "Please enter an application name to scan (for example, WinRAR).", "App Name Required", MessageBoxButton.OK, MessageBoxImage.Information);
                AppNameBox.Focus();
                return;
            }

            SelectedAppToScan = new InstalledApp
            {
                DisplayName = appName,
                InstallLocation = (FolderBox.Text ?? string.Empty).Trim().Trim('"'),
                SourceType = AppSourceType.DesktopWin32
            };
            DialogResult = true;
            Close();
        }

        private void RemoveHistory_Click(object sender, RoutedEventArgs e)
        {
            RecentUninstallRecord record = HistoryGrid.SelectedItem as RecentUninstallRecord;
            if (record == null) return;
            _historyService.RemoveRecord(record);
            _records.Remove(record);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
