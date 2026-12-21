using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CleanSweepUninstaller.Models;
using CleanSweepUninstaller.Services;

namespace CleanSweepUninstaller.Views
{
    public partial class LeftoverReviewWindow : Window
    {
        private readonly string _appLabel;
        private readonly ObservableCollection<LeftoverItem> _items;
        private readonly LeftoverScannerService _scanner;
        private readonly bool _isStillInstalled;

        public string ResultSummary { get; private set; }

        public LeftoverReviewWindow(string appLabel, List<LeftoverItem> items, LeftoverScannerService scanner, bool isStillInstalled = false)
        {
            InitializeComponent();
            _appLabel = appLabel;
            _scanner = scanner;
            _isStillInstalled = isStillInstalled;
            _items = new ObservableCollection<LeftoverItem>(items ?? new List<LeftoverItem>());

            if (_isStillInstalled)
            {
                foreach (LeftoverItem item in _items)
                {
                    item.IsSelected = false;
                }
                Title = "Inspect App Files & Registry";
                TitleText.Text = string.Format("Installed Files & Registry for {0}", appLabel);
                SubtitleText.Text = "WARNING: This application is still installed. Deleting these items may break or remove the program — uninstall it first to safely clean leftovers.";
                SubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(164, 38, 44));
                CleanButton.Content = "Remove Selected";
            }
            else
            {
                TitleText.Text = string.Format("Leftovers for {0}", appLabel);
            }

            LeftoversGrid.ItemsSource = _items;
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            int selectedCount = _items.Count(i => i.IsSelected);
            long selectedBytes = _items.Where(i => i.IsSelected && i.ItemType != LeftoverType.RegistryKey).Sum(i => i.SizeBytes);

            if (selectedBytes > 0)
            {
                SummaryText.Text = string.Format("{0} item(s) found — {1} selected ({2})",
                    _items.Count,
                    selectedCount,
                    InstalledApp.FormatBytes(selectedBytes));
            }
            else
            {
                SummaryText.Text = string.Format("{0} item(s) found — {1} selected",
                    _items.Count,
                    selectedCount);
            }
        }

        private void RowCheckBox_Click(object sender, RoutedEventArgs e)
        {
            UpdateSummary();
        }

        private void SelectSafe_Click(object sender, RoutedEventArgs e)
        {
            foreach (LeftoverItem item in _items)
            {
                item.IsSelected = item.Confidence == LeftoverConfidence.Safe;
            }
            UpdateSummary();
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (LeftoverItem item in _items)
            {
                item.IsSelected = true;
            }
            UpdateSummary();
        }

        private void SelectNone_Click(object sender, RoutedEventArgs e)
        {
            foreach (LeftoverItem item in _items)
            {
                item.IsSelected = false;
            }
            UpdateSummary();
        }

        private async void CleanSelected_Click(object sender, RoutedEventArgs e)
        {
            List<LeftoverItem> selected = _items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Please select at least one item to clean.", "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool useRecycleBin = RecycleBinCheckBox.IsChecked == true;
            string prefix = _isStillInstalled
                ? string.Format("WARNING: \"{0}\" is still installed! Deleting these items may break or remove it.\n\n", _appLabel)
                : string.Empty;
            string msg = string.Format("{0}Remove {1} selected {2} item(s)?{3}",
                prefix,
                selected.Count,
                _isStillInstalled ? "application" : "leftover",
                useRecycleBin ? "\nFiles and folders will be sent to the Recycle Bin." : "\nWARNING: Files and folders will be permanently deleted.");

            if (MessageBox.Show(this, msg, _isStillInstalled ? "Confirm Removal (App Still Installed)" : "Confirm Leftover Cleanup", MessageBoxButton.YesNo, MessageBoxImage.Warning, _isStillInstalled ? MessageBoxResult.No : MessageBoxResult.Yes) != MessageBoxResult.Yes)
            {
                return;
            }

            CleanButton.IsEnabled = false;
            SummaryText.Text = "Cleaning selected leftovers...";

            LeftoverCleanReport report = await Task.Run(delegate
            {
                return _scanner.CleanSelected(selected, useRecycleBin);
            });

            string reclaimedPart = report.ReclaimedBytes > 0
                ? string.Format(" ({0} reclaimed)", InstalledApp.FormatBytes(report.ReclaimedBytes))
                : string.Empty;

            if (report.FailedCount == 0)
            {
                ResultSummary = string.Format("Cleaned {0} leftover item(s) for {1}{2}.",
                    report.DeletedCount,
                    _appLabel,
                    reclaimedPart);
                DialogResult = true;
                Close();
                return;
            }

            SummaryText.Text = string.Format("Cleaned {0} item(s), {1} failed{2}.",
                report.DeletedCount,
                report.FailedCount,
                reclaimedPart);

            CleanButton.IsEnabled = true;
            RebootDeleteButton.IsEnabled = _items.Any(i => i.IsLocked);

            if (report.LockedCount > 0)
            {
                MessageBox.Show(this,
                    string.Format("Cleaned {0} item(s), but {1} item(s) are locked by another program (such as a Windows Explorer shell extension).\n\nYou can click \"Delete Locked on Reboot\" to remove them automatically the next time Windows restarts.",
                        report.DeletedCount, report.LockedCount),
                    "Some Items Are In Use",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(this,
                    string.Format("Cleaned {0} item(s), but {1} could not be removed (some may require Administrator privileges).",
                        report.DeletedCount, report.FailedCount),
                    "Cleanup Completed with Warnings",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private async void ScheduleRebootDelete_Click(object sender, RoutedEventArgs e)
        {
            List<LeftoverItem> lockedItems = _items.Where(i => i.IsLocked && i.IsSelected).ToList();
            if (lockedItems.Count == 0)
            {
                lockedItems = _items.Where(i => i.IsLocked).ToList();
            }
            if (lockedItems.Count == 0) return;

            if (!AdminHelper.IsAdministrator())
            {
                MessageBox.Show(this,
                    "Scheduling file deletion on reboot requires Administrator privileges.\n\nClick \"Run as Admin\" in the main window, then open \"Leftover History\" to return to this app and schedule deletion on reboot.",
                    "Administrator Required",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (MessageBox.Show(this,
                string.Format("Schedule {0} locked item(s) to be automatically deleted on the next Windows restart?", lockedItems.Count),
                "Confirm Delete on Reboot",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            RebootDeleteButton.IsEnabled = false;
            CleanButton.IsEnabled = false;
            SummaryText.Text = "Scheduling locked items for deletion on next restart...";

            LeftoverCleanReport report = await Task.Run(delegate
            {
                return _scanner.ScheduleDeleteOnReboot(lockedItems);
            });

            if (report.FailedCount == 0 && report.ScheduledRebootCount > 0)
            {
                ResultSummary = string.Format("Scheduled {0} locked leftover item(s) for {1} to delete on next reboot.",
                    report.ScheduledRebootCount,
                    _appLabel);
                MessageBox.Show(this,
                    ResultSummary,
                    "Scheduled for Reboot",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                DialogResult = true;
                Close();
                return;
            }

            SummaryText.Text = string.Format("Scheduled {0} item(s) on reboot, {1} failed.",
                report.ScheduledRebootCount,
                report.FailedCount);
            CleanButton.IsEnabled = true;
            RebootDeleteButton.IsEnabled = _items.Any(i => i.IsLocked);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
