using System;
using System.ComponentModel;
using System.Windows.Media;

namespace CleanSweepUninstaller.Models
{
    public enum AppSourceType
    {
        DesktopWin32,
        MicrosoftStore
    }

    public enum InstallerKind
    {
        Unknown,
        MSI,
        InnoSetup,
        NSIS,
        InstallShield,
        Squirrel,
        WiX,
        StoreApp
    }

    public class InstalledApp : INotifyPropertyChanged
    {
        private bool _isSelected;
        private ImageSource _icon;
        private long _estimatedSizeBytes;

        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Publisher { get; set; }
        public string DisplayVersion { get; set; }
        public DateTime? InstallDate { get; set; }
        public string InstallLocation { get; set; }
        public string UninstallString { get; set; }
        public string QuietUninstallString { get; set; }
        public string DisplayIconPath { get; set; }
        public string HelpLink { get; set; }
        public string UrlInfoAbout { get; set; }
        public string RegistryHive { get; set; }
        public string RegistryKeyPath { get; set; }
        public string RegistrySubKeyName { get; set; }
        public bool Is64BitRegistryView { get; set; }
        public bool IsSystemComponent { get; set; }
        public bool IsWindowsUpdate { get; set; }
        public bool IsOrphaned { get; set; }
        public string PackageFullName { get; set; }
        public AppSourceType SourceType { get; set; }
        public InstallerKind InstallerType { get; set; }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged("IsSelected");
                }
            }
        }

        public ImageSource Icon
        {
            get { return _icon; }
            set
            {
                if (_icon != value)
                {
                    _icon = value;
                    OnPropertyChanged("Icon");
                }
            }
        }

        public long EstimatedSizeBytes
        {
            get { return _estimatedSizeBytes; }
            set
            {
                if (_estimatedSizeBytes != value)
                {
                    _estimatedSizeBytes = value;
                    OnPropertyChanged("EstimatedSizeBytes");
                    OnPropertyChanged("FormattedSize");
                }
            }
        }

        public string FormattedSize
        {
            get { return FormatBytes(_estimatedSizeBytes); }
        }

        public string FormattedInstallDate
        {
            get
            {
                return InstallDate.HasValue
                    ? InstallDate.Value.ToString("yyyy-MM-dd")
                    : "—";
            }
        }

        public string SourceLabel
        {
            get
            {
                if (SourceType == AppSourceType.MicrosoftStore)
                {
                    return "Store";
                }
                if (RegistryHive == "HKCU")
                {
                    return "Win32 (User)";
                }
                return Is64BitRegistryView ? "Win32 (64-bit)" : "Win32 (32-bit)";
            }
        }

        public string InstallerBadge
        {
            get
            {
                switch (InstallerType)
                {
                    case InstallerKind.MSI: return "MSI";
                    case InstallerKind.InnoSetup: return "Inno";
                    case InstallerKind.NSIS: return "NSIS";
                    case InstallerKind.InstallShield: return "InstallShield";
                    case InstallerKind.Squirrel: return "Squirrel";
                    case InstallerKind.WiX: return "WiX";
                    case InstallerKind.StoreApp: return "AppX";
                    default: return "EXE";
                }
            }
        }

        public bool SupportsQuietUninstall
        {
            get
            {
                if (SourceType == AppSourceType.MicrosoftStore) return true;
                if (!string.IsNullOrWhiteSpace(QuietUninstallString)) return true;
                return InstallerType == InstallerKind.MSI ||
                       InstallerType == InstallerKind.InnoSetup ||
                       InstallerType == InstallerKind.NSIS ||
                       InstallerType == InstallerKind.Squirrel;
            }
        }

        public string FullRegistryPath
        {
            get
            {
                if (string.IsNullOrEmpty(RegistryHive) || string.IsNullOrEmpty(RegistryKeyPath))
                {
                    return string.Empty;
                }
                return RegistryHive + "\\" + RegistryKeyPath;
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "—";
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double size = bytes;
            int idx = 0;
            while (size >= 1024.0 && idx < units.Length - 1)
            {
                size /= 1024.0;
                idx++;
            }
            if (idx == 0) return string.Format("{0:0} {1}", size, units[idx]);
            return string.Format("{0:0.##} {1}", size, units[idx]);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }
}
