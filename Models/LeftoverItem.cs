using System.ComponentModel;

namespace CleanSweepUninstaller.Models
{
    public enum LeftoverType
    {
        Folder,
        File,
        RegistryKey,
        Shortcut
    }

    public enum LeftoverConfidence
    {
        Safe,
        Moderate,
        Review
    }

    public class LeftoverItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private string _status;

        public string Path { get; set; }
        public LeftoverType ItemType { get; set; }
        public LeftoverConfidence Confidence { get; set; }
        public string Reason { get; set; }
        public long SizeBytes { get; set; }
        public string RegistryHive { get; set; }
        public string RegistrySubKey { get; set; }
        public bool Is64BitRegistryView { get; set; }
        public bool IsLocked { get; set; }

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

        public string Status
        {
            get { return _status; }
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged("Status");
                }
            }
        }

        public string TypeLabel
        {
            get
            {
                switch (ItemType)
                {
                    case LeftoverType.Folder: return "Folder";
                    case LeftoverType.File: return "File";
                    case LeftoverType.RegistryKey: return "Registry";
                    case LeftoverType.Shortcut: return "Shortcut";
                    default: return "Item";
                }
            }
        }

        public string ConfidenceLabel
        {
            get
            {
                switch (Confidence)
                {
                    case LeftoverConfidence.Safe: return "Safe";
                    case LeftoverConfidence.Moderate: return "Moderate";
                    default: return "Review";
                }
            }
        }

        public string FormattedSize
        {
            get
            {
                if (ItemType == LeftoverType.RegistryKey) return "Reg Key";
                return InstalledApp.FormatBytes(SizeBytes);
            }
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
