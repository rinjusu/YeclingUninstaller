using System.ComponentModel;

namespace CleanSweepUninstaller.Models
{
    public enum StartupLocationType
    {
        RegistryCurrentUser,
        RegistryLocalMachine,
        RegistryLocalMachineWow64,
        StartupFolderUser,
        StartupFolderCommon
    }

    public class StartupEntry : INotifyPropertyChanged
    {
        private bool _isEnabled;

        public string Name { get; set; }
        public string Command { get; set; }
        public string LocationLabel { get; set; }
        public StartupLocationType LocationType { get; set; }
        public string RegistryKeyPath { get; set; }
        public string ApprovedKeyPath { get; set; }
        public string FilePath { get; set; }
        public string Publisher { get; set; }

        public bool IsEnabled
        {
            get { return _isEnabled; }
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    OnPropertyChanged("IsEnabled");
                    OnPropertyChanged("StatusText");
                }
            }
        }

        public string StatusText
        {
            get { return _isEnabled ? "Enabled" : "Disabled"; }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(name));
            }
        }
    }
}
