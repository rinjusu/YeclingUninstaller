using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CleanSweepUninstaller.Models;

namespace CleanSweepUninstaller.Services
{
    public class RecentUninstallRecord
    {
        public DateTime UninstalledAt { get; set; }
        public string DisplayName { get; set; }
        public string Publisher { get; set; }
        public string InstallLocation { get; set; }
        public string RegistryHive { get; set; }
        public string RegistryKeyPath { get; set; }
        public string RegistrySubKeyName { get; set; }
        public bool Is64BitRegistryView { get; set; }

        public string FormattedDate
        {
            get { return UninstalledAt.ToString("yyyy-MM-dd HH:mm"); }
        }

        public InstalledApp ToInstalledApp()
        {
            return new InstalledApp
            {
                DisplayName = DisplayName,
                Publisher = Publisher,
                InstallLocation = InstallLocation,
                RegistryHive = RegistryHive,
                RegistryKeyPath = RegistryKeyPath,
                RegistrySubKeyName = RegistrySubKeyName,
                Is64BitRegistryView = Is64BitRegistryView,
                SourceType = AppSourceType.DesktopWin32
            };
        }
    }

    public class RecentUninstallsService
    {
        private readonly string _storageFile;
        private const int MaxRecords = 30;

        public RecentUninstallsService()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CleanSweepUninstaller");
            _storageFile = Path.Combine(dir, "recent_uninstalls.tsv");
        }

        public RecentUninstallsService(string customStorageFile)
        {
            _storageFile = customStorageFile;
        }

        public void RecordUninstall(InstalledApp app)
        {
            if (app == null || string.IsNullOrWhiteSpace(app.DisplayName)) return;

            try
            {
                List<RecentUninstallRecord> list = LoadAll();
                list.RemoveAll(r => string.Equals(r.DisplayName, app.DisplayName, StringComparison.OrdinalIgnoreCase));

                list.Insert(0, new RecentUninstallRecord
                {
                    UninstalledAt = DateTime.Now,
                    DisplayName = app.DisplayName ?? string.Empty,
                    Publisher = app.Publisher ?? string.Empty,
                    InstallLocation = app.InstallLocation ?? string.Empty,
                    RegistryHive = app.RegistryHive ?? string.Empty,
                    RegistryKeyPath = app.RegistryKeyPath ?? string.Empty,
                    RegistrySubKeyName = app.RegistrySubKeyName ?? string.Empty,
                    Is64BitRegistryView = app.Is64BitRegistryView
                });

                if (list.Count > MaxRecords)
                {
                    list.RemoveRange(MaxRecords, list.Count - MaxRecords);
                }

                SaveAll(list);
            }
            catch
            {
            }
        }

        public List<RecentUninstallRecord> LoadAll()
        {
            List<RecentUninstallRecord> list = new List<RecentUninstallRecord>();
            if (!File.Exists(_storageFile)) return list;

            try
            {
                string[] lines = File.ReadAllLines(_storageFile, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    string[] cols = lines[i].Split('\t');
                    if (cols.Length < 8) continue;

                    DateTime dt;
                    if (!DateTime.TryParse(cols[0], out dt)) dt = DateTime.Now;
                    bool is64;
                    bool.TryParse(cols[7], out is64);

                    list.Add(new RecentUninstallRecord
                    {
                        UninstalledAt = dt,
                        DisplayName = Unescape(cols[1]),
                        Publisher = Unescape(cols[2]),
                        InstallLocation = Unescape(cols[3]),
                        RegistryHive = Unescape(cols[4]),
                        RegistryKeyPath = Unescape(cols[5]),
                        RegistrySubKeyName = Unescape(cols[6]),
                        Is64BitRegistryView = is64
                    });
                }
            }
            catch
            {
            }

            return list;
        }

        public void RemoveRecord(RecentUninstallRecord record)
        {
            if (record == null) return;
            try
            {
                List<RecentUninstallRecord> list = LoadAll();
                list.RemoveAll(r => string.Equals(r.DisplayName, record.DisplayName, StringComparison.OrdinalIgnoreCase));
                SaveAll(list);
            }
            catch
            {
            }
        }

        private void SaveAll(List<RecentUninstallRecord> list)
        {
            string dir = Path.GetDirectoryName(_storageFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                RecentUninstallRecord r = list[i];
                sb.Append(r.UninstalledAt.ToString("o")).Append('\t')
                  .Append(Escape(r.DisplayName)).Append('\t')
                  .Append(Escape(r.Publisher)).Append('\t')
                  .Append(Escape(r.InstallLocation)).Append('\t')
                  .Append(Escape(r.RegistryHive)).Append('\t')
                  .Append(Escape(r.RegistryKeyPath)).Append('\t')
                  .Append(Escape(r.RegistrySubKeyName)).Append('\t')
                  .Append(r.Is64BitRegistryView ? "True" : "False")
                  .AppendLine();
            }
            File.WriteAllText(_storageFile, sb.ToString(), new UTF8Encoding(false));
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\t", " ").Replace("\r", "").Replace("\n", "");
        }

        private static string Unescape(string s)
        {
            return s ?? string.Empty;
        }
    }
}
