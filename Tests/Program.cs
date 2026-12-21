using System;
using System.Collections.Generic;
using System.IO;
using CleanSweepUninstaller.Models;
using CleanSweepUninstaller.Services;

namespace CleanSweepTests
{
    internal class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            Console.WriteLine("Running CleanSweep Uninstaller verification tests...");

            TestCommandParser();
            TestPathSafetyGuard();
            TestLeftoverScannerAndCleaner();
            TestRecentUninstallsService();
            TestUninstallerProcessTracking();
            TestExportService();
            TestLiveDiscoverySmoke();

            Console.WriteLine("--------------------------------------------------");
            Console.WriteLine("Tests passed: {0}, failed: {1}", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void Assert(bool condition, string testName)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("[PASS] " + testName);
            }
            else
            {
                _failed++;
                Console.WriteLine("[FAIL] " + testName);
            }
        }

        private static void TestCommandParser()
        {
            ParsedCommand p1 = CommandParser.Parse("\"C:\\Program Files\\MyApp\\unins000.exe\" /SILENT");
            Assert(p1.Executable == @"C:\Program Files\MyApp\unins000.exe" && p1.Arguments == "/SILENT",
                "CommandParser parses quoted executable with arguments");

            ParsedCommand p2 = CommandParser.Parse(@"C:\Program Files (x86)\Sample App\uninstall.exe /S");
            Assert(p2.Executable == @"C:\Program Files (x86)\Sample App\uninstall.exe" && p2.Arguments == "/S",
                "CommandParser parses unquoted path with spaces");

            InstalledApp msiApp = new InstalledApp
            {
                DisplayName = "Test MSI",
                UninstallString = "MsiExec.exe /I{12345678-1234-1234-1234-1234567890AB}",
                InstallerType = InstallerKind.MSI
            };
            ParsedCommand msiQuiet = CommandParser.BuildUninstallCommand(msiApp, true);
            Assert(msiQuiet.Executable == "msiexec.exe" &&
                   msiQuiet.Arguments == "/X{12345678-1234-1234-1234-1234567890AB} /qn /norestart",
                "CommandParser converts MSI /I to /X and adds quiet flags");

            InstallerKind innoKind = CommandParser.DetectInstallerKind(@"C:\App\unins000.exe", "", false, "MyApp_is1");
            Assert(innoKind == InstallerKind.InnoSetup, "CommandParser detects Inno Setup");

            InstalledApp innoApp = new InstalledApp
            {
                DisplayName = "Inno App",
                UninstallString = "\"C:\\App\\unins000.exe\"",
                InstallerType = InstallerKind.InnoSetup
            };
            ParsedCommand innoQuiet = CommandParser.BuildUninstallCommand(innoApp, true);
            Assert(innoQuiet.Arguments.Contains("/VERYSILENT"), "CommandParser adds Inno silent flags");

            string iconPath = CommandParser.ExtractIconFilePath("\"C:\\Program Files\\Foo\\foo.exe\",-101");
            Assert(iconPath == @"C:\Program Files\Foo\foo.exe", "CommandParser strips DisplayIcon index and quotes");
        }

        private static void TestPathSafetyGuard()
        {
            Assert(!PathSafetyGuard.IsSafeToDeleteFileSystemPath(@"C:\"), "SafetyGuard blocks drive root");
            Assert(!PathSafetyGuard.IsSafeToDeleteFileSystemPath(@"C:\Windows"), "SafetyGuard blocks Windows dir");
            Assert(!PathSafetyGuard.IsSafeToDeleteFileSystemPath(@"C:\Windows\System32\drivers"), "SafetyGuard blocks System32 subdir");
            Assert(!PathSafetyGuard.IsSafeToDeleteFileSystemPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)), "SafetyGuard blocks Program Files");
            Assert(!PathSafetyGuard.IsSafeToDeleteFileSystemPath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)), "SafetyGuard blocks AppData Roaming");
            Assert(!PathSafetyGuard.IsSafeToDeleteFileSystemPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "SafetyGuard blocks UserProfile");

            Assert(PathSafetyGuard.IsSafeToDeleteFileSystemPath(@"C:\Program Files\AcmeWidget"), "SafetyGuard allows specific app folder");

            Assert(!PathSafetyGuard.IsSafeToDeleteRegistryKey(@"SOFTWARE"), "SafetyGuard blocks SOFTWARE root");
            Assert(!PathSafetyGuard.IsSafeToDeleteRegistryKey(@"SOFTWARE\Microsoft"), "SafetyGuard blocks SOFTWARE\\Microsoft");
            Assert(!PathSafetyGuard.IsSafeToDeleteRegistryKey(@"SOFTWARE\Google"), "SafetyGuard blocks generic vendor root");
            Assert(!PathSafetyGuard.IsSafeToDeleteRegistryKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"), "SafetyGuard blocks Uninstall root");

            Assert(PathSafetyGuard.IsSafeToDeleteRegistryKey(@"SOFTWARE\AcmeWidget"), "SafetyGuard allows app registry key");
            Assert(PathSafetyGuard.IsSafeToDeleteRegistryKey(@"SOFTWARE\AcmeCorp\AcmeWidget"), "SafetyGuard allows vendor/app registry key");
        }

        private static void TestLeftoverScannerAndCleaner()
        {
            string cleaned = LeftoverScannerService.CleanProductName("SuperEditor 4.2.1 (64-bit)");
            Assert(cleaned == "SuperEditor", "LeftoverScanner cleans version & architecture suffixes");

            // Create isolated temp folder simulating leftover install dir
            string tempInstallDir = Path.Combine(Path.GetTempPath(), "CleanSweepUnitTestApp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempInstallDir);
            File.WriteAllText(Path.Combine(tempInstallDir, "dummy.txt"), "leftover data");

            try
            {
                InstalledApp fakeApp = new InstalledApp
                {
                    DisplayName = "CleanSweepUnitTestApp 1.0",
                    Publisher = "CleanSweepTests",
                    InstallLocation = tempInstallDir,
                    SourceType = AppSourceType.DesktopWin32
                };

                LeftoverScannerService scanner = new LeftoverScannerService();
                List<LeftoverItem> found = scanner.ScanLeftovers(fakeApp);

                bool foundInstallDir = false;
                for (int i = 0; i < found.Count; i++)
                {
                    if (string.Equals(found[i].Path, PathSafetyGuard.NormalizePath(tempInstallDir), StringComparison.OrdinalIgnoreCase))
                    {
                        foundInstallDir = true;
                        break;
                    }
                }
                Assert(foundInstallDir, "LeftoverScanner detects remaining install directory");

                // Clean permanently in temp so we don't pollute Recycle Bin during unit tests
                LeftoverCleanReport report = scanner.CleanSelected(found, false);
                Assert(report.DeletedCount >= 1 && !Directory.Exists(tempInstallDir), "LeftoverScanner deletes selected leftover folder");
            }
            finally
            {
                if (Directory.Exists(tempInstallDir))
                {
                    Directory.Delete(tempInstallDir, true);
                }
            }
        }

        private static void TestRecentUninstallsService()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "cleansweep_recent_" + Guid.NewGuid().ToString("N") + ".tsv");
            try
            {
                RecentUninstallsService svc = new RecentUninstallsService(tempFile);
                svc.RecordUninstall(new InstalledApp
                {
                    DisplayName = "WinRAR 7.13 (64-bit)",
                    Publisher = "win.rar GmbH",
                    InstallLocation = @"C:\Program Files\WinRAR",
                    RegistryHive = "HKLM",
                    Is64BitRegistryView = true
                });

                List<RecentUninstallRecord> loaded = svc.LoadAll();
                Assert(loaded.Count == 1 && loaded[0].DisplayName == "WinRAR 7.13 (64-bit)" && loaded[0].InstallLocation == @"C:\Program Files\WinRAR",
                    "RecentUninstallsService persists and reloads uninstalled apps");
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        private static void TestUninstallerProcessTracking()
        {
            List<UninstallService.ProcSnapshotItem> snap = UninstallService.GetProcessSnapshot();
            Assert(snap != null && snap.Count > 5, "UninstallService Toolhelp32 process snapshot works (" + (snap != null ? snap.Count : 0) + " processes)");
            Assert(UninstallService.IsLikelyUninstallerChildName("Au_.exe"), "Recognizes NSIS temp child Au_.exe");
            Assert(UninstallService.IsLikelyUninstallerChildName("_iu14D2N.tmp"), "Recognizes Inno Setup temp child _iu*.tmp");
            Assert(UninstallService.IsLikelyUninstallerChildName("unins000.exe"), "Recognizes unins000.exe");
            Assert(!UninstallService.IsLikelyUninstallerChildName("notepad.exe"), "Does not misclassify unrelated process notepad.exe");
            Assert(!UninstallService.IsLikelyUninstallerChildName("random_helper.tmp"), "Does not match arbitrary unrelated .tmp processes");
            Assert(UninstallService.IsIgnoredChildProcess("explorer.exe"), "Ignores explorer.exe child processes");
            Assert(UninstallService.IsIgnoredChildProcess("chrome.exe"), "Ignores browser child processes");
            Assert(!UninstallService.ShouldTrackDetachedProcess(
                new UninstallService.ProcSnapshotItem { Pid = 99999, ParentPid = 500, ExeName = "msiexec.exe" },
                "services.exe", "", "uninstall.exe"),
                "Ignores Windows Installer SCM service (services.exe -> msiexec.exe)");
            Assert(UninstallService.ShouldTrackDetachedProcess(
                new UninstallService.ProcSnapshotItem { Pid = 99999, ParentPid = 1234, ExeName = "msiexec.exe" },
                "setup.exe", "", "uninstall.exe"),
                "Tracks user/client msiexec.exe launched by an uninstaller");
            Assert(!UninstallService.ShouldTrackDetachedProcess(
                new UninstallService.ProcSnapshotItem { Pid = 99999, ParentPid = 1234, ExeName = "explorer.exe" },
                "uninstall.exe", "", "uninstall.exe"),
                "Never tracks restarted explorer.exe from shell extension uninstallers");
            Assert(UninstallService.IsMatchingUninstallerWindowTitle("UXP WebView Support Uninstaller", "UXP WebView Support"),
                "Recognizes Adobe service-hosted uninstaller window title");
            Assert(UninstallService.IsMatchingUninstallerWindowTitle("UXP WebView Support Preferences", "UXP WebView Support"),
                "Recognizes app-named uninstaller dialog title");
            Assert(UninstallService.IsMatchingUninstallerWindowTitle("Photoshop Preferences", "Adobe Photoshop 2027", "Adobe Inc."),
                "Recognizes publisher-stripped dialog title (Photoshop Preferences)");
            Assert(UninstallService.IsMatchingUninstallerWindowTitle("Photoshop Uninstaller", "Adobe Photoshop 2027", "Adobe Inc."),
                "Recognizes Photoshop Uninstaller title");
            Assert(!UninstallService.IsMatchingUninstallerWindowTitle("Google Chrome", "UXP WebView Support"),
                "Ignores unrelated window titles");
            Assert(UninstallService.CaptureVisibleWindowHandles() != null, "EnumWindows visible window snapshot succeeds");
        }

        private static void TestExportService()
        {
            string csvPath = Path.Combine(Path.GetTempPath(), "cleansweep_test.csv");
            string jsonPath = Path.Combine(Path.GetTempPath(), "cleansweep_test.json");
            try
            {
                List<InstalledApp> sample = new List<InstalledApp>
                {
                    new InstalledApp
                    {
                        DisplayName = "Demo \"Quoted\" App",
                        Publisher = "Acme, Inc.",
                        DisplayVersion = "1.2.3",
                        EstimatedSizeBytes = 1048576,
                        SourceType = AppSourceType.DesktopWin32,
                        InstallerType = InstallerKind.NSIS
                    }
                };

                ExportService.ExportToCsv(sample, csvPath);
                ExportService.ExportToJson(sample, jsonPath);

                string csv = File.ReadAllText(csvPath);
                string json = File.ReadAllText(jsonPath);

                Assert(csv.Contains("\"Demo \"\"Quoted\"\" App\"") && csv.Contains("\"Acme, Inc.\""), "ExportService escapes CSV correctly");
                Assert(json.Contains("\"name\": \"Demo \\\"Quoted\\\" App\""), "ExportService escapes JSON correctly");
            }
            finally
            {
                if (File.Exists(csvPath)) File.Delete(csvPath);
                if (File.Exists(jsonPath)) File.Delete(jsonPath);
            }
        }

        private static void TestLiveDiscoverySmoke()
        {
            AppDiscoveryService discovery = new AppDiscoveryService();
            List<InstalledApp> win32Apps = discovery.DiscoverAllApps(false);
            Assert(win32Apps != null && win32Apps.Count > 0, "Live AppDiscoveryService discovers installed Win32 apps (" + (win32Apps != null ? win32Apps.Count : 0) + " found)");

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasDuplicates = false;
            if (win32Apps != null)
            {
                for (int i = 0; i < win32Apps.Count; i++)
                {
                    InstalledApp a = win32Apps[i];
                    if (string.IsNullOrWhiteSpace(a.UninstallString)) continue;
                    string fp = a.DisplayName + "|" + a.DisplayVersion + "|" + a.UninstallString.Trim();
                    if (!seen.Add(fp))
                    {
                        hasDuplicates = true;
                        break;
                    }
                }
            }
            Assert(!hasDuplicates, "Live AppDiscoveryService returns zero duplicate Win32 entries");

            StartupManagerService startup = new StartupManagerService();
            List<StartupEntry> entries = startup.LoadStartupEntries();
            Assert(entries != null, "Live StartupManagerService loads startup entries (" + (entries != null ? entries.Count : 0) + " found)");
        }
    }
}
