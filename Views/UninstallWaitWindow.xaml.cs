using System;
using System.Threading;
using System.Windows;
using CleanSweepUninstaller.Models;
using CleanSweepUninstaller.Services;

namespace CleanSweepUninstaller.Views
{
    public partial class UninstallWaitWindow : Window
    {
        private readonly InstalledApp _app;
        private readonly bool _quiet;
        private readonly UninstallService _uninstallService;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private bool _completedNaturally;

        public UninstallResult Result { get; private set; }
        public bool ForceScanLeftovers { get; private set; }

        public UninstallWaitWindow(InstalledApp app, bool quiet, UninstallService uninstallService)
        {
            InitializeComponent();
            _app = app;
            _quiet = quiet;
            _uninstallService = uninstallService;

            string appName = app != null ? app.DisplayName : "Application";
            Title = "Uninstalling " + appName;
            HeaderText.Text = string.Format("Uninstalling {0}", appName);

            Loaded += UninstallWaitWindow_Loaded;
            Closing += UninstallWaitWindow_Closing;
        }

        private async void UninstallWaitWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Result = await _uninstallService.UninstallAsync(
                _app,
                _quiet,
                delegate(string status)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        LiveStatusText.Text = status;
                    }));
                },
                _cts.Token,
                true);

            _completedNaturally = true;
            if (IsLoaded)
            {
                Close();
            }
        }

        private void ScanNow_Click(object sender, RoutedEventArgs e)
        {
            ForceScanLeftovers = true;
            _cts.Cancel();
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            ForceScanLeftovers = false;
            _cts.Cancel();
            Close();
        }

        private void UninstallWaitWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_completedNaturally)
            {
                _cts.Cancel();
            }
        }
    }
}
