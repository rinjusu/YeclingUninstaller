using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using CleanSweepUninstaller.Models;
using CleanSweepUninstaller.Services;

namespace CleanSweepUninstaller.Views
{
    public class BatchQueueItem : INotifyPropertyChanged
    {
        private string _status;

        public InstalledApp App { get; set; }
        public string AppName { get { return App.DisplayName; } }
        public string InstallerType { get { return App.InstallerBadge; } }
        public string QuietReady { get { return App.SupportsQuietUninstall ? "Yes" : "Interactive"; } }

        public string Status
        {
            get { return _status; }
            set
            {
                if (_status != value)
                {
                    _status = value;
                    PropertyChangedEventHandler handler = PropertyChanged;
                    if (handler != null) handler(this, new PropertyChangedEventArgs("Status"));
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class BatchUninstallWindow : Window
    {
        private readonly ObservableCollection<BatchQueueItem> _queue;
        private readonly UninstallService _uninstallService;
        private readonly LeftoverScannerService _leftoverScanner;
        private readonly RecentUninstallsService _recentUninstalls;
        private CancellationTokenSource _currentAppCts;
        private bool _cancelRequested;
        private bool _skipRequested;
        private bool _isRunning;

        public bool AnyUninstalled { get; private set; }

        public BatchUninstallWindow(List<InstalledApp> selectedApps, UninstallService uninstallService, LeftoverScannerService leftoverScanner, RecentUninstallsService recentUninstalls)
        {
            InitializeComponent();
            _uninstallService = uninstallService;
            _leftoverScanner = leftoverScanner;
            _recentUninstalls = recentUninstalls;
            _queue = new ObservableCollection<BatchQueueItem>();

            for (int i = 0; i < selectedApps.Count; i++)
            {
                _queue.Add(new BatchQueueItem
                {
                    App = selectedApps[i],
                    Status = "Queued"
                });
            }

            QueueGrid.ItemsSource = _queue;
            HeaderTitle.Text = string.Format("Batch Uninstall Queue ({0} apps)", _queue.Count);
            Closing += BatchUninstallWindow_Closing;
        }

        private async void Start_Click(object sender, RoutedEventArgs e)
        {
            if (_isRunning) return;
            if (MessageBox.Show(this,
                string.Format("Uninstall all {0} queued application(s)?", _queue.Count),
                "Confirm Batch Uninstall",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }

            _isRunning = true;
            _cancelRequested = false;
            _skipRequested = false;
            StartButton.IsEnabled = false;
            CloseButton.IsEnabled = false;
            SkipButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            QuietModeCheck.IsEnabled = false;
            ScanLeftoversCheck.IsEnabled = false;

            bool useQuiet = QuietModeCheck.IsChecked == true;
            bool scanLeftovers = ScanLeftoversCheck.IsChecked == true;
            List<InstalledApp> succeededApps = new List<InstalledApp>();

            int total = _queue.Count;
            for (int i = 0; i < total; i++)
            {
                BatchQueueItem item = _queue[i];
                if (_cancelRequested)
                {
                    item.Status = "Skipped (Stopped)";
                    continue;
                }

                _skipRequested = false;
                CancellationTokenSource cts = new CancellationTokenSource();
                _currentAppCts = cts;

                int currentIndex = i + 1;
                item.Status = "Uninstalling...";
                ProgressStatusText.Text = string.Format("Uninstalling {0} of {1}: {2}", currentIndex, total, item.AppName);
                BatchProgress.Value = (double)i / total * 100.0;

                UninstallResult result = await _uninstallService.UninstallAsync(
                    item.App,
                    useQuiet,
                    delegate(string status)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (!cts.IsCancellationRequested && _isRunning)
                            {
                                ProgressStatusText.Text = string.Format("({0}/{1}) {2} — {3}", currentIndex, total, item.AppName, status);
                            }
                        }));
                    },
                    cts.Token,
                    false);

                _currentAppCts = null;
                cts.Dispose();

                if (result.Success)
                {
                    item.Status = "Completed";
                    succeededApps.Add(item.App);
                    if (_recentUninstalls != null) _recentUninstalls.RecordUninstall(item.App);
                    AnyUninstalled = true;
                }
                else if (_skipRequested || _cancelRequested)
                {
                    // If the user clicked Skip/Stop after the app had already unregistered, still record it as completed
                    bool alreadyRemoved = item.App.SourceType == AppSourceType.DesktopWin32 &&
                                          !string.IsNullOrWhiteSpace(item.App.RegistrySubKeyName) &&
                                          !UninstallService.IsAppStillRegistered(item.App);
                    if (alreadyRemoved)
                    {
                        item.Status = "Completed";
                        succeededApps.Add(item.App);
                        if (_recentUninstalls != null) _recentUninstalls.RecordUninstall(item.App);
                        AnyUninstalled = true;
                    }
                    else
                    {
                        item.Status = _cancelRequested ? "Stopped" : "Skipped";
                    }
                }
                else if (result.CancelledByUser)
                {
                    item.Status = "Cancelled by user";
                }
                else
                {
                    item.Status = "Failed: " + result.Message;
                }
            }

            BatchProgress.Value = 100.0;
            ProgressStatusText.Text = string.Format("Finished: {0} of {1} uninstalled.", succeededApps.Count, total);

            if (scanLeftovers && succeededApps.Count > 0 && IsLoaded)
            {
                ProgressStatusText.Text = "Scanning leftovers for uninstalled apps...";
                List<LeftoverItem> combinedLeftovers = new List<LeftoverItem>();
                for (int i = 0; i < succeededApps.Count; i++)
                {
                    List<LeftoverItem> found = await _leftoverScanner.ScanLeftoversAsync(succeededApps[i]);
                    combinedLeftovers.AddRange(found);
                }

                if (combinedLeftovers.Count > 0 && IsLoaded)
                {
                    LeftoverReviewWindow review = new LeftoverReviewWindow(
                        string.Format("{0} Uninstalled App(s)", succeededApps.Count),
                        combinedLeftovers,
                        _leftoverScanner);
                    review.Owner = this;
                    review.ShowDialog();
                }
                else
                {
                    ProgressStatusText.Text = string.Format("Finished: {0} uninstalled. No leftovers detected!", succeededApps.Count);
                }
            }

            _isRunning = false;
            SkipButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            CloseButton.IsEnabled = true;
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            _skipRequested = true;
            CancellationTokenSource cts = _currentAppCts;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
            ProgressStatusText.Text = "Skipping current item and moving to next...";
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _cancelRequested = true;
            SkipButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            CancellationTokenSource cts = _currentAppCts;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
            ProgressStatusText.Text = "Stopping batch uninstall...";
        }

        private void BatchUninstallWindow_Closing(object sender, CancelEventArgs e)
        {
            if (_isRunning)
            {
                _cancelRequested = true;
                CancellationTokenSource cts = _currentAppCts;
                if (cts != null)
                {
                    try { cts.Cancel(); } catch { }
                }
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (!_isRunning)
            {
                Close();
            }
        }
    }
}
