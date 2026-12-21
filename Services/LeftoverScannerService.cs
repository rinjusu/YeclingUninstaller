using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CleanSweepUninstaller.Models;
using Microsoft.Win32;

namespace CleanSweepUninstaller.Services
{
    public class LeftoverCleanReport
    {
        public int DeletedCount { get; set; }
        public int FailedCount { get; set; }
        public int LockedCount { get; set; }
        public int ScheduledRebootCount { get; set; }
        public long ReclaimedBytes { get; set; }
        public List<string> Errors { get; set; }

        public LeftoverCleanReport()
        {
            Errors = new List<string>();
        }
    }

    public class LeftoverScannerService
    {
        private const int FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;
        private const uint MOVEFILE_DELAY_UNTIL_REBOOT = 0x00000004;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public int wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileEx(string lpExistingFileName, string lpNewFileName, uint dwFlags);
        private static readonly Regex VersionSuffixRegex = new Regex(
            @"\s+(v?\d+(\.\d+)+.*|\(?(x64|x86|64-bit|32-bit|win64|win32)\)?|\b20\d{2}\b)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public Task<List<LeftoverItem>> ScanLeftoversAsync(InstalledApp app)
        {
            return Task.Run(delegate
            {
                return ScanLeftovers(app);
            });
        }

        public List<LeftoverItem> ScanLeftovers(InstalledApp app)
        {
            List<LeftoverItem> results = new List<LeftoverItem>();
            if (app == null || string.IsNullOrWhiteSpace(app.DisplayName))
            {
                return results;
            }

            HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string cleanAppName = CleanProductName(app.DisplayName);
            string compactAppName = CompactToken(cleanAppName);
            string cleanPublisher = PathSafetyGuard.IsGenericPublisher(app.Publisher)
                ? string.Empty
                : CleanProductName(app.Publisher);

            // 1. Check InstallLocation if it still exists on disk
            if (!string.IsNullOrWhiteSpace(app.InstallLocation))
            {
                string normInstall = PathSafetyGuard.NormalizePath(app.InstallLocation);
                if (!string.IsNullOrEmpty(normInstall) &&
                    Directory.Exists(normInstall) &&
                    PathSafetyGuard.IsSafeToDeleteFileSystemPath(normInstall) &&
                    seenPaths.Add("FS|" + normInstall))
                {
                    results.Add(new LeftoverItem
                    {
                        Path = normInstall,
                        ItemType = LeftoverType.Folder,
                        Confidence = LeftoverConfidence.Safe,
                        Reason = "Remaining application install folder",
                        SizeBytes = CalculateDirectorySizeSafe(normInstall, 4000),
                        IsSelected = true
                    });
                }
            }

            // 2. Scan Program Files (64 & 32) in case InstallLocation was blank (e.g. custom leftover scan)
            List<string> programRoots = new List<string>();
            AddIfValid(programRoots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            AddIfValid(programRoots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            for (int i = 0; i < programRoots.Count; i++)
            {
                ScanFolderRoot(programRoots[i], cleanAppName, compactAppName, cleanPublisher, results, seenPaths);
            }

            // 3. Scan AppData\Local, AppData\Roaming, AppData\LocalLow, ProgramData
            List<string> dataRoots = new List<string>();
            AddIfValid(dataRoots, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            AddIfValid(dataRoots, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile))
            {
                AddIfValid(dataRoots, Path.Combine(userProfile, "AppData", "LocalLow"));
            }
            AddIfValid(dataRoots, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

            for (int i = 0; i < dataRoots.Count; i++)
            {
                ScanFolderRoot(dataRoots[i], cleanAppName, compactAppName, cleanPublisher, results, seenPaths);
            }

            // 3. Scan Start Menu & Desktop shortcuts
            List<string> shortcutRoots = new List<string>();
            AddIfValid(shortcutRoots, Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            AddIfValid(shortcutRoots, Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
            AddIfValid(shortcutRoots, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddIfValid(shortcutRoots, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

            for (int i = 0; i < shortcutRoots.Count; i++)
            {
                ScanShortcutRoot(shortcutRoots[i], cleanAppName, compactAppName, results, seenPaths);
            }

            // 4. Scan Registry leftovers
            ScanRegistrySoftware(RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU", "SOFTWARE", cleanAppName, compactAppName, cleanPublisher, results, seenPaths);
            ScanRegistrySoftware(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM", "SOFTWARE", cleanAppName, compactAppName, cleanPublisher, results, seenPaths);
            ScanRegistrySoftware(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM", @"SOFTWARE\WOW6432Node", cleanAppName, compactAppName, cleanPublisher, results, seenPaths);

            // 5. Check if original Uninstall registry key is still lingering
            if (app.SourceType == AppSourceType.DesktopWin32 && !string.IsNullOrWhiteSpace(app.RegistrySubKeyName))
            {
                RegistryHive hive = app.RegistryHive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = app.Is64BitRegistryView ? RegistryView.Registry64 : RegistryView.Registry32;
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey sub = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + app.RegistrySubKeyName))
                    {
                        if (sub != null)
                        {
                            string fullPath = app.FullRegistryPath;
                            if (seenPaths.Add("REG|" + fullPath))
                            {
                                results.Add(new LeftoverItem
                                {
                                    Path = fullPath,
                                    ItemType = LeftoverType.RegistryKey,
                                    Confidence = LeftoverConfidence.Safe,
                                    Reason = "Remaining uninstall registry entry",
                                    RegistryHive = app.RegistryHive,
                                    RegistrySubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + app.RegistrySubKeyName,
                                    Is64BitRegistryView = app.Is64BitRegistryView,
                                    IsSelected = true
                                });
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            return results;
        }

        private void ScanFolderRoot(
            string rootPath,
            string cleanAppName,
            string compactAppName,
            string cleanPublisher,
            List<LeftoverItem> results,
            HashSet<string> seenPaths)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath)) return;

            try
            {
                string[] dirs = Directory.GetDirectories(rootPath);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string dir = dirs[i];
                    string dirName = Path.GetFileName(dir);
                    if (string.IsNullOrWhiteSpace(dirName)) continue;

                    LeftoverConfidence? match = MatchName(dirName, cleanAppName, compactAppName);
                    if (match.HasValue)
                    {
                        AddFolderCandidate(dir, match.Value, "Matching app data folder", results, seenPaths);
                        continue;
                    }

                    // Check Publisher\AppName nested folder
                    if (!string.IsNullOrEmpty(cleanPublisher) &&
                        string.Equals(CompactToken(dirName), CompactToken(cleanPublisher), StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            string[] childDirs = Directory.GetDirectories(dir);
                            for (int j = 0; j < childDirs.Length; j++)
                            {
                                string childName = Path.GetFileName(childDirs[j]);
                                LeftoverConfidence? childMatch = MatchName(childName, cleanAppName, compactAppName);
                                if (childMatch.HasValue)
                                {
                                    AddFolderCandidate(childDirs[j], LeftoverConfidence.Safe, "Matching publisher/app data folder", results, seenPaths);
                                }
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

        private void ScanShortcutRoot(
            string rootPath,
            string cleanAppName,
            string compactAppName,
            List<LeftoverItem> results,
            HashSet<string> seenPaths)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath)) return;

            try
            {
                // Matching Start Menu folder
                string[] dirs = Directory.GetDirectories(rootPath);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string dirName = Path.GetFileName(dirs[i]);
                    LeftoverConfidence? match = MatchName(dirName, cleanAppName, compactAppName);
                    if (match.HasValue)
                    {
                        AddFolderCandidate(dirs[i], match.Value, "Remaining Start Menu folder", results, seenPaths);
                    }
                }

                // Matching .lnk shortcuts
                string[] lnks = Directory.GetFiles(rootPath, "*.lnk");
                for (int i = 0; i < lnks.Length; i++)
                {
                    string stem = Path.GetFileNameWithoutExtension(lnks[i]);
                    LeftoverConfidence? match = MatchName(stem, cleanAppName, compactAppName);
                    if (match.HasValue)
                    {
                        string norm = PathSafetyGuard.NormalizePath(lnks[i]);
                        if (PathSafetyGuard.IsSafeToDeleteFileSystemPath(norm) && seenPaths.Add("FS|" + norm))
                        {
                            long fileLen = 0;
                            try { fileLen = new FileInfo(norm).Length; } catch { }
                            results.Add(new LeftoverItem
                            {
                                Path = norm,
                                ItemType = LeftoverType.Shortcut,
                                Confidence = match.Value,
                                Reason = "Remaining application shortcut",
                                SizeBytes = fileLen,
                                IsSelected = match.Value == LeftoverConfidence.Safe
                            });
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private void ScanRegistrySoftware(
            RegistryHive hive,
            RegistryView view,
            string hiveLabel,
            string displayPrefix,
            string cleanAppName,
            string compactAppName,
            string cleanPublisher,
            List<LeftoverItem> results,
            HashSet<string> seenPaths)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey swKey = baseKey.OpenSubKey("SOFTWARE"))
                {
                    if (swKey == null) return;
                    string[] subKeys = swKey.GetSubKeyNames();
                    for (int i = 0; i < subKeys.Length; i++)
                    {
                        string subName = subKeys[i];
                        LeftoverConfidence? match = MatchName(subName, cleanAppName, compactAppName);
                        if (match.HasValue)
                        {
                            string internalPath = "SOFTWARE\\" + subName;
                            string displayPath = hiveLabel + "\\" + displayPrefix + "\\" + subName;
                            if (PathSafetyGuard.IsSafeToDeleteRegistryKey(displayPrefix + "\\" + subName) &&
                                seenPaths.Add("REG|" + displayPath))
                            {
                                results.Add(new LeftoverItem
                                {
                                    Path = displayPath,
                                    ItemType = LeftoverType.RegistryKey,
                                    Confidence = match.Value,
                                    Reason = "Matching software registry key",
                                    RegistryHive = hiveLabel,
                                    RegistrySubKey = internalPath,
                                    Is64BitRegistryView = view == RegistryView.Registry64,
                                    IsSelected = match.Value == LeftoverConfidence.Safe
                                });
                            }
                            continue;
                        }

                        if (!string.IsNullOrEmpty(cleanPublisher) &&
                            string.Equals(CompactToken(subName), CompactToken(cleanPublisher), StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                using (RegistryKey pubKey = swKey.OpenSubKey(subName))
                                {
                                    if (pubKey == null) continue;
                                    string[] childKeys = pubKey.GetSubKeyNames();
                                    for (int j = 0; j < childKeys.Length; j++)
                                    {
                                        LeftoverConfidence? childMatch = MatchName(childKeys[j], cleanAppName, compactAppName);
                                        if (childMatch.HasValue)
                                        {
                                            string internalPath = "SOFTWARE\\" + subName + "\\" + childKeys[j];
                                            string displayPath = hiveLabel + "\\" + displayPrefix + "\\" + subName + "\\" + childKeys[j];
                                            if (PathSafetyGuard.IsSafeToDeleteRegistryKey(displayPrefix + "\\" + subName + "\\" + childKeys[j]) &&
                                                seenPaths.Add("REG|" + displayPath))
                                            {
                                                results.Add(new LeftoverItem
                                                {
                                                    Path = displayPath,
                                                    ItemType = LeftoverType.RegistryKey,
                                                    Confidence = LeftoverConfidence.Safe,
                                                    Reason = "Matching publisher/app registry key",
                                                    RegistryHive = hiveLabel,
                                                    RegistrySubKey = internalPath,
                                                    Is64BitRegistryView = view == RegistryView.Registry64,
                                                    IsSelected = true
                                                });
                                            }
                                        }
                                    }
                                }
                            }
                            catch
                            {
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private void AddFolderCandidate(string dirPath, LeftoverConfidence confidence, string reason, List<LeftoverItem> results, HashSet<string> seenPaths)
        {
            string norm = PathSafetyGuard.NormalizePath(dirPath);
            if (string.IsNullOrEmpty(norm) || !PathSafetyGuard.IsSafeToDeleteFileSystemPath(norm)) return;
            if (!seenPaths.Add("FS|" + norm)) return;

            results.Add(new LeftoverItem
            {
                Path = norm,
                ItemType = LeftoverType.Folder,
                Confidence = confidence,
                Reason = reason,
                SizeBytes = CalculateDirectorySizeSafe(norm, 2000),
                IsSelected = confidence == LeftoverConfidence.Safe
            });
        }

        public LeftoverCleanReport CleanSelected(IEnumerable<LeftoverItem> items, bool sendToRecycleBin)
        {
            LeftoverCleanReport report = new LeftoverCleanReport();
            foreach (LeftoverItem item in items)
            {
                if (!item.IsSelected) continue;
                item.IsLocked = false;

                try
                {
                    if (item.ItemType == LeftoverType.RegistryKey)
                    {
                        if (!PathSafetyGuard.IsSafeToDeleteRegistryKey(item.RegistrySubKey))
                        {
                            item.Status = "Blocked (Protected)";
                            report.FailedCount++;
                            continue;
                        }

                        UninstallService.ExportRegistryBackup(item.Path, "leftover");
                        RegistryHive hive = item.RegistryHive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                        RegistryView view = item.Is64BitRegistryView ? RegistryView.Registry64 : RegistryView.Registry32;
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                        {
                            baseKey.DeleteSubKeyTree(item.RegistrySubKey, false);
                        }

                        item.Status = "Deleted";
                        report.DeletedCount++;
                    }
                    else
                    {
                        if (!PathSafetyGuard.IsSafeToDeleteFileSystemPath(item.Path))
                        {
                            item.Status = "Blocked (Protected)";
                            report.FailedCount++;
                            continue;
                        }

                        bool exists = item.ItemType == LeftoverType.Folder
                            ? Directory.Exists(item.Path)
                            : File.Exists(item.Path);

                        if (!exists)
                        {
                            item.Status = "Already gone";
                            report.DeletedCount++;
                            continue;
                        }

                        int opResult = DeleteSilentShell(item.Path, sendToRecycleBin);

                        bool stillExists = item.ItemType == LeftoverType.Folder
                            ? Directory.Exists(item.Path)
                            : File.Exists(item.Path);

                        if (opResult == 0 && !stillExists)
                        {
                            report.ReclaimedBytes += item.SizeBytes;
                            item.Status = sendToRecycleBin ? "Recycled" : "Deleted";
                            report.DeletedCount++;
                        }
                        else
                        {
                            // Try cleaning unlocked files inside a locked folder so only locked DLLs remain
                            if (item.ItemType == LeftoverType.Folder && Directory.Exists(item.Path))
                            {
                                DeleteUnlockedChildrenBestEffort(item.Path, sendToRecycleBin);
                            }

                            stillExists = item.ItemType == LeftoverType.Folder
                                ? Directory.Exists(item.Path)
                                : File.Exists(item.Path);

                            if (!stillExists)
                            {
                                report.ReclaimedBytes += item.SizeBytes;
                                item.Status = sendToRecycleBin ? "Recycled" : "Deleted";
                                report.DeletedCount++;
                            }
                            else
                            {
                                item.IsLocked = true;
                                item.Status = "Locked (in use)";
                                report.LockedCount++;
                                report.FailedCount++;
                                report.Errors.Add(item.Path + ": File or folder is in use by another process (e.g. Explorer shell extension).");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    item.Status = "Failed: " + ex.Message;
                    report.FailedCount++;
                    report.Errors.Add(item.Path + ": " + ex.Message);
                }
            }

            return report;
        }

        public LeftoverCleanReport ScheduleDeleteOnReboot(IEnumerable<LeftoverItem> items)
        {
            LeftoverCleanReport report = new LeftoverCleanReport();

            foreach (LeftoverItem item in items)
            {
                if (!item.IsSelected || item.ItemType == LeftoverType.RegistryKey) continue;
                if (!PathSafetyGuard.IsSafeToDeleteFileSystemPath(item.Path)) continue;

                bool exists = item.ItemType == LeftoverType.Folder
                    ? Directory.Exists(item.Path)
                    : File.Exists(item.Path);

                if (!exists) continue;

                try
                {
                    bool ok;
                    if (item.ItemType == LeftoverType.Folder)
                    {
                        ok = ScheduleDirectoryDeleteOnReboot(item.Path);
                    }
                    else
                    {
                        ok = MoveFileEx(item.Path, null, MOVEFILE_DELAY_UNTIL_REBOOT);
                    }

                    if (ok)
                    {
                        item.IsLocked = false;
                        item.Status = "Delete on Reboot";
                        report.ScheduledRebootCount++;
                    }
                    else
                    {
                        int err = Marshal.GetLastWin32Error();
                        item.Status = err == 5 ? "Needs Admin" : ("Reboot schedule err " + err);
                        report.FailedCount++;
                    }
                }
                catch (Exception ex)
                {
                    item.Status = "Failed: " + ex.Message;
                    report.FailedCount++;
                }
            }

            return report;
        }

        private static bool ScheduleDirectoryDeleteOnReboot(string dirPath)
        {
            bool allOk = true;
            try
            {
                string[] files = Directory.GetFiles(dirPath);
                for (int i = 0; i < files.Length; i++)
                {
                    if (!MoveFileEx(files[i], null, MOVEFILE_DELAY_UNTIL_REBOOT))
                    {
                        allOk = false;
                    }
                }

                string[] subDirs = Directory.GetDirectories(dirPath);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    if (!ScheduleDirectoryDeleteOnReboot(subDirs[i]))
                    {
                        allOk = false;
                    }
                }
            }
            catch
            {
            }

            if (!MoveFileEx(dirPath, null, MOVEFILE_DELAY_UNTIL_REBOOT))
            {
                allOk = false;
            }
            return allOk;
        }

        private static int DeleteSilentShell(string path, bool sendToRecycleBin)
        {
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                pFrom = path + "\0\0",
                pTo = null,
                fFlags = (ushort)(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | (sendToRecycleBin ? FOF_ALLOWUNDO : 0))
            };
            return SHFileOperation(ref op);
        }

        private static void DeleteUnlockedChildrenBestEffort(string dirPath, bool sendToRecycleBin)
        {
            try
            {
                string[] files = Directory.GetFiles(dirPath);
                for (int i = 0; i < files.Length; i++)
                {
                    try { DeleteSilentShell(files[i], sendToRecycleBin); } catch { }
                }
                string[] subDirs = Directory.GetDirectories(dirPath);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    try
                    {
                        if (DeleteSilentShell(subDirs[i], sendToRecycleBin) != 0 && Directory.Exists(subDirs[i]))
                        {
                            DeleteUnlockedChildrenBestEffort(subDirs[i], sendToRecycleBin);
                        }
                    }
                    catch { }
                }
                try { DeleteSilentShell(dirPath, sendToRecycleBin); } catch { }
            }
            catch
            {
            }
        }

        public static string CleanProductName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return string.Empty;
            string cleaned = rawName.Trim();
            for (int i = 0; i < 3; i++)
            {
                string next = VersionSuffixRegex.Replace(cleaned, string.Empty).Trim();
                if (next == cleaned) break;
                cleaned = next;
            }
            return cleaned;
        }

        public static string CompactToken(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            char[] buffer = new char[input.Length];
            int idx = 0;
            for (int i = 0; i < input.Length; i++)
            {
                if (char.IsLetterOrDigit(input[i]))
                {
                    buffer[idx++] = char.ToLowerInvariant(input[i]);
                }
            }
            return new string(buffer, 0, idx);
        }

        private static LeftoverConfidence? MatchName(string candidateName, string cleanAppName, string compactAppName)
        {
            if (string.IsNullOrWhiteSpace(candidateName) || string.IsNullOrWhiteSpace(compactAppName)) return null;
            if (compactAppName.Length < 4) return null;

            string candidateCompact = CompactToken(candidateName);
            if (candidateCompact.Length < 4) return null;

            if (string.Equals(candidateName, cleanAppName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidateCompact, compactAppName, StringComparison.OrdinalIgnoreCase))
            {
                return LeftoverConfidence.Safe;
            }

            // Strong prefix/containment match when token is distinctive (>= 6 chars)
            if (compactAppName.Length >= 6 &&
                candidateCompact.StartsWith(compactAppName, StringComparison.OrdinalIgnoreCase) &&
                candidateCompact.Length <= compactAppName.Length + 8)
            {
                return LeftoverConfidence.Moderate;
            }

            return null;
        }

        private static long CalculateDirectorySizeSafe(string dirPath, int maxFiles)
        {
            long total = 0;
            int visited = 0;
            try
            {
                Stack<string> stack = new Stack<string>();
                stack.Push(dirPath);
                while (stack.Count > 0 && visited < maxFiles)
                {
                    string current = stack.Pop();
                    try
                    {
                        string[] files = Directory.GetFiles(current);
                        for (int i = 0; i < files.Length && visited < maxFiles; i++)
                        {
                            visited++;
                            try { total += new FileInfo(files[i]).Length; } catch { }
                        }
                        string[] subDirs = Directory.GetDirectories(current);
                        for (int i = 0; i < subDirs.Length; i++)
                        {
                            stack.Push(subDirs[i]);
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

        private static void AddIfValid(List<string> list, string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            {
                list.Add(path);
            }
        }
    }
}
