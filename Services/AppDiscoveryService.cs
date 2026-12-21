using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CleanSweepUninstaller.Models;
using Microsoft.Win32;

namespace CleanSweepUninstaller.Services
{
    public class AppDiscoveryService
    {
        private const string UninstallSubKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        private const string UninstallWow64SubKeyPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

        public List<InstalledApp> DiscoverAllApps(bool includeStoreApps)
        {
            List<InstalledApp> apps = new List<InstalledApp>();
            HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenFingerprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // HKLM\SOFTWARE is WOW64-redirected, so 64-bit and 32-bit views are distinct
            ScanRegistryHive(RegistryHive.LocalMachine, RegistryView.Registry64, UninstallSubKeyPath, "HKLM", true, apps, seenIds, seenFingerprints);
            ScanRegistryHive(RegistryHive.LocalMachine, RegistryView.Registry32, UninstallSubKeyPath, "HKLM", false, apps, seenIds, seenFingerprints);

            // HKCU\SOFTWARE\...\Uninstall is shared between 32/64-bit views in Windows, so scan it once
            // and only check HKCU\SOFTWARE\WOW6432Node\...\Uninstall explicitly if that literal key exists
            ScanRegistryHive(RegistryHive.CurrentUser, RegistryView.Registry64, UninstallSubKeyPath, "HKCU", true, apps, seenIds, seenFingerprints);
            ScanRegistryHive(RegistryHive.CurrentUser, RegistryView.Registry64, UninstallWow64SubKeyPath, "HKCU", false, apps, seenIds, seenFingerprints);

            if (includeStoreApps)
            {
                List<InstalledApp> storeApps = DiscoverStoreApps();
                for (int i = 0; i < storeApps.Count; i++)
                {
                    if (seenIds.Add(storeApps[i].Id))
                    {
                        apps.Add(storeApps[i]);
                    }
                }
            }

            apps.Sort(delegate(InstalledApp a, InstalledApp b)
            {
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            return apps;
        }

        private void ScanRegistryHive(
            RegistryHive hive,
            RegistryView view,
            string subKeyRootPath,
            string hiveLabel,
            bool is64Bit,
            List<InstalledApp> results,
            HashSet<string> seenIds,
            HashSet<string> seenFingerprints)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey uninstallKey = baseKey.OpenSubKey(subKeyRootPath))
                {
                    if (uninstallKey == null) return;

                    string[] subKeyNames = uninstallKey.GetSubKeyNames();
                    for (int i = 0; i < subKeyNames.Length; i++)
                    {
                        string subKeyName = subKeyNames[i];
                        try
                        {
                            using (RegistryKey appKey = uninstallKey.OpenSubKey(subKeyName))
                            {
                                if (appKey == null) continue;

                                string displayName = GetRegString(appKey, "DisplayName");
                                if (string.IsNullOrWhiteSpace(displayName)) continue;

                                string uninstallStr = GetRegString(appKey, "UninstallString");
                                string quietUninstallStr = GetRegString(appKey, "QuietUninstallString");
                                bool isSysComp = GetRegInt(appKey, "SystemComponent") == 1;
                                string releaseType = GetRegString(appKey, "ReleaseType");
                                string parentKeyName = GetRegString(appKey, "ParentKeyName");
                                bool isUpdate = !string.IsNullOrWhiteSpace(parentKeyName) ||
                                                (!string.IsNullOrWhiteSpace(releaseType) &&
                                                 (releaseType.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                  releaseType.IndexOf("Hotfix", StringComparison.OrdinalIgnoreCase) >= 0)) ||
                                                displayName.StartsWith("KB", StringComparison.OrdinalIgnoreCase) ||
                                                displayName.IndexOf("Security Update", StringComparison.OrdinalIgnoreCase) >= 0;

                                // Skip completely empty entries with no uninstall command unless they are system components
                                if (string.IsNullOrWhiteSpace(uninstallStr) && string.IsNullOrWhiteSpace(quietUninstallStr) && !isSysComp)
                                {
                                    continue;
                                }

                                string fullSubPath = is64Bit
                                    ? UninstallSubKeyPath + "\\" + subKeyName
                                    : UninstallWow64SubKeyPath + "\\" + subKeyName;

                                string uniqueKey = hiveLabel + "|" + (is64Bit ? "64" : "32") + "|" + subKeyName;
                                if (!seenIds.Add(uniqueKey)) continue;

                                string versionStr = (GetRegString(appKey, "DisplayVersion") ?? string.Empty).Trim();
                                string fingerprint = displayName.Trim() + "|" + versionStr + "|" + (uninstallStr ?? string.Empty).Trim();
                                if (!string.IsNullOrWhiteSpace(uninstallStr) && !seenFingerprints.Add(fingerprint))
                                {
                                    continue;
                                }

                                string installLoc = NormalizeInstallLocation(GetRegString(appKey, "InstallLocation"), uninstallStr, GetRegString(appKey, "DisplayIcon"));
                                long estimatedSizeKb = GetRegLong(appKey, "EstimatedSize");
                                long sizeBytes = estimatedSizeKb > 0 ? estimatedSizeKb * 1024L : 0L;

                                DateTime? installDate = ParseInstallDate(GetRegString(appKey, "InstallDate"));
                                if (!installDate.HasValue && !string.IsNullOrEmpty(installLoc) && Directory.Exists(installLoc))
                                {
                                    try
                                    {
                                        installDate = Directory.GetCreationTime(installLoc);
                                    }
                                    catch
                                    {
                                    }
                                }

                                bool isWinInstaller = GetRegInt(appKey, "WindowsInstaller") == 1;
                                InstallerKind kind = CommandParser.DetectInstallerKind(uninstallStr, quietUninstallStr, isWinInstaller, subKeyName);

                                bool isOrphaned = CheckIsOrphaned(uninstallStr, quietUninstallStr, kind);

                                InstalledApp app = new InstalledApp
                                {
                                    Id = uniqueKey,
                                    DisplayName = displayName.Trim(),
                                    Publisher = (GetRegString(appKey, "Publisher") ?? string.Empty).Trim(),
                                    DisplayVersion = (GetRegString(appKey, "DisplayVersion") ?? string.Empty).Trim(),
                                    InstallDate = installDate,
                                    EstimatedSizeBytes = sizeBytes,
                                    InstallLocation = installLoc,
                                    UninstallString = uninstallStr,
                                    QuietUninstallString = quietUninstallStr,
                                    DisplayIconPath = GetRegString(appKey, "DisplayIcon"),
                                    HelpLink = GetRegString(appKey, "HelpLink"),
                                    UrlInfoAbout = GetRegString(appKey, "URLInfoAbout"),
                                    RegistryHive = hiveLabel,
                                    RegistryKeyPath = fullSubPath,
                                    RegistrySubKeyName = subKeyName,
                                    Is64BitRegistryView = is64Bit,
                                    IsSystemComponent = isSysComp,
                                    IsWindowsUpdate = isUpdate,
                                    IsOrphaned = isOrphaned,
                                    SourceType = AppSourceType.DesktopWin32,
                                    InstallerType = kind
                                };

                                results.Add(app);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private List<InstalledApp> DiscoverStoreApps()
        {
            List<InstalledApp> storeApps = new List<InstalledApp>();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage -and -not $_.NonRemovable } | ForEach-Object { ($_.Name + '|' + $_.PackageFullName + '|' + $_.Version + '|' + $_.Publisher + '|' + $_.InstallLocation) }\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null) return storeApps;
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(15000);

                    string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string[] parts = lines[i].Split('|');
                        if (parts.Length < 5) continue;

                        string rawName = parts[0].Trim();
                        string fullName = parts[1].Trim();
                        string version = parts[2].Trim();
                        string publisherRaw = parts[3].Trim();
                        string installLocation = parts[4].Trim();

                        if (string.IsNullOrWhiteSpace(fullName)) continue;

                        string friendlyName = rawName;
                        string friendlyPublisher = ParsePublisherCN(publisherRaw);
                        string logoPath = string.Empty;

                        if (!string.IsNullOrEmpty(installLocation) && Directory.Exists(installLocation))
                        {
                            ReadAppxManifestMetadata(installLocation, ref friendlyName, ref friendlyPublisher, ref logoPath);
                        }

                        if (string.IsNullOrWhiteSpace(friendlyName) || friendlyName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                        {
                            friendlyName = PrettifyPackageName(rawName);
                        }
                        if (string.IsNullOrWhiteSpace(friendlyPublisher) || friendlyPublisher.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                        {
                            friendlyPublisher = ParsePublisherCN(publisherRaw);
                        }

                        DateTime? installDate = null;
                        if (!string.IsNullOrEmpty(installLocation) && Directory.Exists(installLocation))
                        {
                            try
                            {
                                installDate = Directory.GetCreationTime(installLocation);
                            }
                            catch
                            {
                            }
                        }

                        InstalledApp app = new InstalledApp
                        {
                            Id = "APPX|" + fullName,
                            DisplayName = friendlyName,
                            Publisher = friendlyPublisher,
                            DisplayVersion = version,
                            InstallDate = installDate,
                            EstimatedSizeBytes = 0,
                            InstallLocation = installLocation,
                            UninstallString = string.Format("powershell.exe -NoProfile -Command \"Remove-AppxPackage -Package '{0}'\"", fullName),
                            QuietUninstallString = string.Format("powershell.exe -NoProfile -Command \"Remove-AppxPackage -Package '{0}'\"", fullName),
                            DisplayIconPath = logoPath,
                            PackageFullName = fullName,
                            SourceType = AppSourceType.MicrosoftStore,
                            InstallerType = InstallerKind.StoreApp,
                            Is64BitRegistryView = true,
                            IsSystemComponent = rawName.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase) ||
                                                rawName.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase)
                        };

                        storeApps.Add(app);
                    }
                }
            }
            catch
            {
            }

            return storeApps;
        }

        private static void ReadAppxManifestMetadata(string installLocation, ref string displayName, ref string publisher, ref string logoPath)
        {
            try
            {
                string manifestPath = Path.Combine(installLocation, "AppxManifest.xml");
                if (!File.Exists(manifestPath)) return;

                XDocument doc = XDocument.Load(manifestPath);
                XElement props = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Properties");
                if (props != null)
                {
                    XElement nameEl = props.Elements().FirstOrDefault(e => e.Name.LocalName == "DisplayName");
                    if (nameEl != null && !string.IsNullOrWhiteSpace(nameEl.Value) && !nameEl.Value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                    {
                        displayName = nameEl.Value.Trim();
                    }

                    XElement pubEl = props.Elements().FirstOrDefault(e => e.Name.LocalName == "PublisherDisplayName");
                    if (pubEl != null && !string.IsNullOrWhiteSpace(pubEl.Value) && !pubEl.Value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                    {
                        publisher = pubEl.Value.Trim();
                    }

                    XElement logoEl = props.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo");
                    if (logoEl != null && !string.IsNullOrWhiteSpace(logoEl.Value))
                    {
                        string relLogo = logoEl.Value.Trim();
                        string candidate = Path.Combine(installLocation, relLogo);
                        if (File.Exists(candidate))
                        {
                            logoPath = candidate;
                        }
                        else
                        {
                            string dir = Path.GetDirectoryName(candidate);
                            string stem = Path.GetFileNameWithoutExtension(candidate);
                            string ext = Path.GetExtension(candidate);
                            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                            {
                                string[] matches = Directory.GetFiles(dir, stem + "*" + ext);
                                if (matches.Length > 0)
                                {
                                    logoPath = matches[0];
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static string PrettifyPackageName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return rawName;
            string cleaned = rawName;
            if (cleaned.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) && cleaned.Length > 10)
            {
                cleaned = cleaned.Substring(10);
            }
            return cleaned.Replace('.', ' ');
        }

        private static string ParsePublisherCN(string publisherRaw)
        {
            if (string.IsNullOrWhiteSpace(publisherRaw)) return string.Empty;
            string[] tokens = publisherRaw.Split(',');
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i].Trim();
                if (t.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                {
                    return t.Substring(3).Trim();
                }
            }
            return publisherRaw;
        }

        private static string NormalizeInstallLocation(string installLocation, string uninstallString, string displayIcon)
        {
            if (!string.IsNullOrWhiteSpace(installLocation))
            {
                string clean = PathSafetyGuard.NormalizePath(installLocation);
                if (!string.IsNullOrEmpty(clean) && Directory.Exists(clean))
                {
                    return clean;
                }
            }

            // Try deriving install folder from DisplayIcon or UninstallString if it lives under Program Files / AppData
            string[] candidates = { CommandParser.ExtractIconFilePath(displayIcon), CommandParser.Parse(uninstallString).Executable };
            for (int i = 0; i < candidates.Length; i++)
            {
                string file = candidates[i];
                if (string.IsNullOrWhiteSpace(file) || CommandParser.IsMsiExec(file)) continue;
                try
                {
                    string dir = PathSafetyGuard.NormalizePath(Path.GetDirectoryName(file));
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && PathSafetyGuard.IsSafeToDeleteFileSystemPath(dir))
                    {
                        return dir;
                    }
                }
                catch
                {
                }
            }

            return (installLocation ?? string.Empty).Trim().Trim('"');
        }

        private static bool CheckIsOrphaned(string uninstallStr, string quietStr, InstallerKind kind)
        {
            if (kind == InstallerKind.MSI || kind == InstallerKind.StoreApp) return false;
            string cmd = !string.IsNullOrWhiteSpace(uninstallStr) ? uninstallStr : quietStr;
            if (string.IsNullOrWhiteSpace(cmd)) return true;

            ParsedCommand parsed = CommandParser.Parse(cmd);
            if (string.IsNullOrWhiteSpace(parsed.Executable)) return true;

            string exeName = Path.GetFileName(parsed.Executable).ToLowerInvariant();
            if (exeName == "msiexec.exe" || exeName == "rundll32.exe" || exeName == "cmd.exe" || exeName == "powershell.exe")
            {
                return false;
            }

            // If it's a rooted path and doesn't exist, mark as orphaned
            if (parsed.Executable.Length > 3 && parsed.Executable[1] == ':')
            {
                return !File.Exists(parsed.Executable);
            }

            return false;
        }

        private static DateTime? ParseInstallDate(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string trimmed = raw.Trim();
            DateTime dt;
            if (DateTime.TryParseExact(trimmed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                return dt;
            }
            if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                return dt;
            }
            return null;
        }

        public static long CalculateInstallSizeBytes(InstalledApp app, int maxFiles = 25000)
        {
            if (app == null || string.IsNullOrWhiteSpace(app.InstallLocation))
            {
                return 0L;
            }

            string normalized = PathSafetyGuard.NormalizePath(app.InstallLocation);
            if (string.IsNullOrEmpty(normalized) || !Directory.Exists(normalized))
            {
                return 0L;
            }

            // Skip protected/shared roots (e.g. Program Files, System32, Windows, UserProfile)
            if (!PathSafetyGuard.IsSafeToDeleteFileSystemPath(normalized))
            {
                return 0L;
            }

            return CalculateDirectorySizeSafe(normalized, maxFiles);
        }

        public static long CalculateDirectorySizeSafe(string dirPath, int maxFiles)
        {
            long total = 0L;
            int visited = 0;

            try
            {
                Stack<DirectoryInfo> stack = new Stack<DirectoryInfo>();
                DirectoryInfo root = new DirectoryInfo(dirPath);
                if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return 0L;
                }

                stack.Push(root);
                while (stack.Count > 0 && visited < maxFiles)
                {
                    DirectoryInfo current = stack.Pop();
                    try
                    {
                        foreach (FileInfo file in current.EnumerateFiles())
                        {
                            if (visited >= maxFiles) break;
                            visited++;
                            try
                            {
                                total += file.Length;
                            }
                            catch
                            {
                            }
                        }

                        foreach (DirectoryInfo subDir in current.EnumerateDirectories())
                        {
                            try
                            {
                                if ((subDir.Attributes & FileAttributes.ReparsePoint) == 0)
                                {
                                    stack.Push(subDir);
                                }
                            }
                            catch
                            {
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            return total;
        }

        private static string GetRegString(RegistryKey key, string valueName)
        {
            object val = key.GetValue(valueName);
            return val != null ? val.ToString() : string.Empty;
        }

        private static int GetRegInt(RegistryKey key, string valueName)
        {
            object val = key.GetValue(valueName);
            if (val == null) return 0;
            int result;
            if (int.TryParse(val.ToString(), out result)) return result;
            return 0;
        }

        private static long GetRegLong(RegistryKey key, string valueName)
        {
            object val = key.GetValue(valueName);
            if (val == null) return 0;
            long result;
            if (long.TryParse(val.ToString(), out result)) return result;
            return 0;
        }
    }
}
