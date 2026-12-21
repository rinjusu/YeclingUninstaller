using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using CleanSweepUninstaller.Models;
using Microsoft.Win32;

namespace CleanSweepUninstaller.Services
{
    public class StartupManagerService
    {
        private const string RunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedRunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string ApprovedRun32Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
        private const string ApprovedFolderKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

        public List<StartupEntry> LoadStartupEntries()
        {
            List<StartupEntry> entries = new List<StartupEntry>();

            ReadRegistryRun(RegistryHive.CurrentUser, RegistryView.Registry64, StartupLocationType.RegistryCurrentUser, "HKCU\\Run", ApprovedRunKey, entries);
            ReadRegistryRun(RegistryHive.LocalMachine, RegistryView.Registry64, StartupLocationType.RegistryLocalMachine, "HKLM\\Run", ApprovedRunKey, entries);
            ReadRegistryRun(RegistryHive.LocalMachine, RegistryView.Registry32, StartupLocationType.RegistryLocalMachineWow64, "HKLM\\Run (32-bit)", ApprovedRun32Key, entries);

            ReadStartupFolder(
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                StartupLocationType.StartupFolderUser,
                "Startup Folder (User)",
                RegistryHive.CurrentUser,
                entries);

            ReadStartupFolder(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                StartupLocationType.StartupFolderCommon,
                "Startup Folder (All Users)",
                RegistryHive.LocalMachine,
                entries);

            entries.Sort(delegate(StartupEntry a, StartupEntry b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            return entries;
        }

        private void ReadRegistryRun(
            RegistryHive hive,
            RegistryView view,
            StartupLocationType locType,
            string label,
            string approvedPath,
            List<StartupEntry> results)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey runKey = baseKey.OpenSubKey(RunSubKey))
                {
                    if (runKey == null) return;
                    string[] names = runKey.GetValueNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        string valueName = names[i];
                        if (string.IsNullOrWhiteSpace(valueName)) continue;
                        object rawVal = runKey.GetValue(valueName);
                        string command = rawVal != null ? rawVal.ToString() : string.Empty;

                        ParsedCommand parsed = CommandParser.Parse(command);
                        string publisher = ReadFilePublisher(parsed.Executable);
                        bool enabled = IsApprovedEnabled(hive, view, approvedPath, valueName);

                        results.Add(new StartupEntry
                        {
                            Name = valueName,
                            Command = command,
                            FilePath = parsed.Executable,
                            Publisher = publisher,
                            LocationType = locType,
                            LocationLabel = label,
                            RegistryKeyPath = RunSubKey,
                            ApprovedKeyPath = approvedPath,
                            IsEnabled = enabled
                        });
                    }
                }
            }
            catch
            {
            }
        }

        private void ReadStartupFolder(
            string folderPath,
            StartupLocationType locType,
            string label,
            RegistryHive approvedHive,
            List<StartupEntry> results)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;

            try
            {
                string[] files = Directory.GetFiles(folderPath);
                for (int i = 0; i < files.Length; i++)
                {
                    string file = files[i];
                    string fileName = Path.GetFileName(file);
                    if (string.Equals(fileName, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

                    bool enabled = IsApprovedEnabled(approvedHive, RegistryView.Registry64, ApprovedFolderKey, fileName);

                    results.Add(new StartupEntry
                    {
                        Name = Path.GetFileNameWithoutExtension(file),
                        Command = file,
                        FilePath = file,
                        Publisher = ReadFilePublisher(file),
                        LocationType = locType,
                        LocationLabel = label,
                        ApprovedKeyPath = ApprovedFolderKey,
                        IsEnabled = enabled
                    });
                }
            }
            catch
            {
            }
        }

        public bool SetStartupEnabled(StartupEntry entry, bool enable, out string error)
        {
            error = string.Empty;
            if (entry == null) return false;

            try
            {
                RegistryHive hive = (entry.LocationType == StartupLocationType.RegistryCurrentUser ||
                                     entry.LocationType == StartupLocationType.StartupFolderUser)
                    ? RegistryHive.CurrentUser
                    : RegistryHive.LocalMachine;

                RegistryView view = entry.LocationType == StartupLocationType.RegistryLocalMachineWow64
                    ? RegistryView.Registry32
                    : RegistryView.Registry64;

                string valueKeyName = (entry.LocationType == StartupLocationType.StartupFolderUser ||
                                       entry.LocationType == StartupLocationType.StartupFolderCommon)
                    ? Path.GetFileName(entry.FilePath)
                    : entry.Name;

                byte[] data = new byte[12];
                data[0] = enable ? (byte)0x02 : (byte)0x03;

                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey approvedKey = baseKey.CreateSubKey(entry.ApprovedKeyPath))
                {
                    if (approvedKey == null)
                    {
                        error = "Unable to update StartupApproved registry key. Try running as Administrator.";
                        return false;
                    }
                    approvedKey.SetValue(valueKeyName, data, RegistryValueKind.Binary);
                }

                entry.IsEnabled = enable;
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                error = "Administrator privileges are required to modify machine-wide startup items.";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public bool DeleteStartupEntry(StartupEntry entry, out string error)
        {
            error = string.Empty;
            if (entry == null) return false;

            try
            {
                if (entry.LocationType == StartupLocationType.StartupFolderUser ||
                    entry.LocationType == StartupLocationType.StartupFolderCommon)
                {
                    if (File.Exists(entry.FilePath))
                    {
                        File.Delete(entry.FilePath);
                    }
                    return true;
                }

                RegistryHive hive = entry.LocationType == StartupLocationType.RegistryCurrentUser
                    ? RegistryHive.CurrentUser
                    : RegistryHive.LocalMachine;
                RegistryView view = entry.LocationType == StartupLocationType.RegistryLocalMachineWow64
                    ? RegistryView.Registry32
                    : RegistryView.Registry64;

                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey runKey = baseKey.OpenSubKey(RunSubKey, true))
                {
                    if (runKey == null)
                    {
                        error = "Cannot open registry key for writing. Try running as Administrator.";
                        return false;
                    }
                    runKey.DeleteValue(entry.Name, false);
                }

                return true;
            }
            catch (UnauthorizedAccessException)
            {
                error = "Administrator privileges are required to remove machine-wide startup items.";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool IsApprovedEnabled(RegistryHive hive, RegistryView view, string approvedPath, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = baseKey.OpenSubKey(approvedPath))
                {
                    if (key == null) return true;
                    byte[] bytes = key.GetValue(valueName) as byte[];
                    if (bytes == null || bytes.Length == 0) return true;
                    // Even low nibble (0x02, 0x06) = enabled; odd (0x03, 0x07) = disabled
                    return (bytes[0] & 0x01) == 0;
                }
            }
            catch
            {
                return true;
            }
        }

        private static string ReadFilePublisher(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return string.Empty;
            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(filePath);
                return fvi.CompanyName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
