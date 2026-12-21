using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CleanSweepUninstaller.Models;
using Microsoft.Win32;

namespace CleanSweepUninstaller.Services
{
    public class UninstallResult
    {
        public bool Success { get; set; }
        public bool CancelledByUser { get; set; }
        public bool StillRegistered { get; set; }
        public int ExitCode { get; set; }
        public string Message { get; set; }
    }

    public class UninstallService
    {
        private const uint TH32CS_SNAPPROCESS = 0x00000002;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private static readonly HashSet<string> IgnoredWindowProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer.exe", "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe",
            "zen.exe", "vivaldi.exe", "helium.exe", "arc.exe", "waterfox.exe", "librewolf.exe",
            "floorp.exe", "thorium.exe", "iexplore.exe",
            "code.exe", "devenv.exe", "antigravity.exe", "powershell.exe", "cmd.exe",
            "windowsterminal.exe", "notepad.exe", "taskmgr.exe",
            "discord.exe", "slack.exe", "teams.exe", "ms-teams.exe", "whatsapp.exe",
            "telegram.exe", "spotify.exe", "bcu.exe", "bcuninstaller.exe"
        };

        private static readonly HashSet<string> IgnoredChildProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer.exe", "svchost.exe", "conhost.exe", "dllhost.exe", "runtimebroker.exe",
            "taskhostw.exe", "sihost.exe", "ctfmon.exe", "searchhost.exe", "searchindexer.exe",
            "startmenuexperiencehost.exe", "shellexperiencehost.exe", "applicationframehost.exe",
            "wmiprvse.exe", "werfault.exe", "backgroundtaskhost.exe", "smartscreen.exe",
            "consent.exe", "spoolsv.exe", "audiodg.exe", "dwm.exe", "csrss.exe", "services.exe",
            "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe",
            "zen.exe", "vivaldi.exe", "helium.exe", "arc.exe", "waterfox.exe", "librewolf.exe",
            "floorp.exe", "thorium.exe", "iexplore.exe", "notepad.exe", "code.exe", "antigravity.exe"
        };

        public class ProcSnapshotItem
        {
            public int Pid { get; set; }
            public int ParentPid { get; set; }
            public string ExeName { get; set; }
        }
        public Task<UninstallResult> UninstallAsync(InstalledApp app, bool quiet)
        {
            return UninstallAsync(app, quiet, null, CancellationToken.None, false);
        }

        public Task<UninstallResult> UninstallAsync(
            InstalledApp app,
            bool quiet,
            Action<string> onStatus,
            CancellationToken cancellationToken,
            bool waitUntilUnregistered)
        {
            return Task.Run(delegate
            {
                return Uninstall(app, quiet, onStatus, cancellationToken, waitUntilUnregistered);
            });
        }

        public UninstallResult Uninstall(InstalledApp app, bool quiet)
        {
            return Uninstall(app, quiet, null, CancellationToken.None, false);
        }

        public UninstallResult Uninstall(
            InstalledApp app,
            bool quiet,
            Action<string> onStatus,
            CancellationToken cancellationToken,
            bool waitUntilUnregistered)
        {
            if (app == null)
            {
                return new UninstallResult { Success = false, Message = "No application selected." };
            }

            if (app.SourceType == AppSourceType.MicrosoftStore)
            {
                ReportStatus(onStatus, "Removing Microsoft Store package...");
                return UninstallStoreApp(app);
            }

            return UninstallWin32App(app, quiet, onStatus, cancellationToken, waitUntilUnregistered);
        }

        private static void ReportStatus(Action<string> onStatus, string message)
        {
            if (onStatus != null)
            {
                try { onStatus(message); } catch { }
            }
        }

        private UninstallResult UninstallStoreApp(InstalledApp app)
        {
            if (string.IsNullOrWhiteSpace(app.PackageFullName))
            {
                return new UninstallResult { Success = false, Message = "Missing AppX PackageFullName." };
            }

            try
            {
                string escapedName = app.PackageFullName.Replace("'", "''");
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = string.Format("-NoProfile -ExecutionPolicy Bypass -Command \"Remove-AppxPackage -Package '{0}'\"", escapedName),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        return new UninstallResult { Success = false, Message = "Failed to start PowerShell." };
                    }
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();

                    if (proc.ExitCode == 0)
                    {
                        return new UninstallResult
                        {
                            Success = true,
                            ExitCode = 0,
                            Message = "Microsoft Store app removed successfully."
                        };
                    }

                    return new UninstallResult
                    {
                        Success = false,
                        ExitCode = proc.ExitCode,
                        Message = string.IsNullOrWhiteSpace(stderr)
                            ? string.Format("Remove-AppxPackage exited with code {0}.", proc.ExitCode)
                            : stderr.Trim()
                    };
                }
            }
            catch (Exception ex)
            {
                return new UninstallResult { Success = false, Message = ex.Message };
            }
        }

        private UninstallResult UninstallWin32App(
            InstalledApp app,
            bool quiet,
            Action<string> onStatus,
            CancellationToken cancellationToken,
            bool waitUntilUnregistered)
        {
            ParsedCommand cmd = CommandParser.BuildUninstallCommand(app, quiet);
            if (cmd == null || string.IsNullOrWhiteSpace(cmd.Executable))
            {
                return new UninstallResult
                {
                    Success = false,
                    Message = "No valid uninstall command found. You can use Force Remove to clean orphaned registry entries."
                };
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = cmd.Executable,
                    Arguments = cmd.Arguments ?? string.Empty,
                    UseShellExecute = true
                };

                if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation))
                {
                    psi.WorkingDirectory = app.InstallLocation;
                }

                string appDisplayName = app.DisplayName ?? string.Empty;
                string appPublisher = app.Publisher ?? string.Empty;
                int selfPid = Process.GetCurrentProcess().Id;

                HashSet<int> preExistingPids = CaptureRunningPids();
                // Only exclude windows that ALREADY matched BEFORE launch (so reused Creative Cloud / CEF HWNDs whose title changes ARE tracked!)
                HashSet<IntPtr> preExistingMatchingWindows = CaptureMatchingVisibleWindows(appDisplayName, appPublisher, selfPid);

                ReportStatus(onStatus, "Launching uninstaller...");

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        return new UninstallResult { Success = false, Message = "Failed to launch uninstaller process." };
                    }

                    int rootPid = 0;
                    try { rootPid = proc.Id; } catch { }

                    int code = WaitForUninstallerCompletion(
                        proc,
                        rootPid,
                        preExistingPids,
                        preExistingMatchingWindows,
                        app,
                        cmd.Executable,
                        onStatus,
                        cancellationToken,
                        waitUntilUnregistered);

                    if (cancellationToken.IsCancellationRequested)
                    {
                        return new UninstallResult
                        {
                            Success = false,
                            CancelledByUser = true,
                            StillRegistered = IsAppStillRegistered(app),
                            ExitCode = code,
                            Message = "Monitoring stopped by user."
                        };
                    }

                    // Short settle delay so the uninstaller finishes flushing registry & disk changes
                    Thread.Sleep(600);
                    bool stillRegistered = IsAppStillRegistered(app);

                    // Standard Windows / MSI success codes: 0 (success), 3010 (reboot required), 1641 (reboot initiated)
                    if (code == 0 || code == 3010 || code == 1641)
                    {
                        return new UninstallResult
                        {
                            Success = true,
                            StillRegistered = stillRegistered,
                            ExitCode = code,
                            Message = code == 3010
                                ? "Uninstalled successfully (restart recommended to complete cleanup)."
                                : "Uninstaller completed successfully."
                        };
                    }

                    // MSI user cancellation code = 1602
                    if (code == 1602)
                    {
                        return new UninstallResult
                        {
                            Success = false,
                            CancelledByUser = true,
                            StillRegistered = stillRegistered,
                            ExitCode = code,
                            Message = "Uninstall was cancelled by the user."
                        };
                    }

                    return new UninstallResult
                    {
                        Success = false,
                        StillRegistered = stillRegistered,
                        ExitCode = code,
                        Message = string.Format("Uninstaller exited with code {0}.", code)
                    };
                }
            }
            catch (Win32Exception wex)
            {
                // 1223 = ERROR_CANCELLED (user declined UAC prompt)
                if (wex.NativeErrorCode == 1223)
                {
                    return new UninstallResult
                    {
                        Success = false,
                        CancelledByUser = true,
                        ExitCode = 1223,
                        Message = "Elevation prompt (UAC) was cancelled."
                    };
                }
                return new UninstallResult { Success = false, Message = wex.Message };
            }
            catch (Exception ex)
            {
                return new UninstallResult { Success = false, Message = ex.Message };
            }
        }

        private static int WaitForUninstallerCompletion(
            Process rootProc,
            int rootPid,
            HashSet<int> preExistingPids,
            HashSet<IntPtr> preExistingMatchingWindows,
            InstalledApp app,
            string launchedExecutable,
            Action<string> onStatus,
            CancellationToken cancellationToken,
            bool waitUntilUnregistered)
        {
            HashSet<int> trackedPids = new HashSet<int>();
            if (rootPid > 0) trackedPids.Add(rootPid);
            Dictionary<IntPtr, string> trackedWindows = new Dictionary<IntPtr, string>();

            string installDirNorm = PathSafetyGuard.NormalizePath(app != null ? app.InstallLocation : string.Empty);
            string appDisplayName = app != null ? (app.DisplayName ?? string.Empty) : string.Empty;
            string appPublisher = app != null ? (app.Publisher ?? string.Empty) : string.Empty;
            string launchedExeName = string.IsNullOrWhiteSpace(launchedExecutable) ? string.Empty : Path.GetFileName(launchedExecutable);
            int selfPid = Process.GetCurrentProcess().Id;

            ReportStatus(onStatus, "Uninstaller is running...");

            // Phase 1: Wait while the initial launched uninstaller process is alive
            while (!rootProc.HasExited && !cancellationToken.IsCancellationRequested)
            {
                CollectDescendantAndTempUninstallerPids(trackedPids, preExistingPids, installDirNorm, launchedExeName);
                CollectUninstallerWindows(trackedWindows, preExistingMatchingWindows, appDisplayName, appPublisher, selfPid);
                ReportActiveWindowStatus(onStatus, trackedWindows);
                Thread.Sleep(200);
            }

            int exitCode = 0;
            try
            {
                if (rootProc.HasExited) exitCode = rootProc.ExitCode;
            }
            catch { }

            // Immediate exit on explicit user cancellation (MSI 1602) or explicit failure exit code
            if (cancellationToken.IsCancellationRequested || exitCode == 1602)
            {
                return exitCode;
            }

            // Phase 2: Watch for child processes, service-hosted uninstaller windows (e.g. Adobe Creative Cloud),
            // and/or registry unregistration.
            bool hadRegistryKey = app != null && app.SourceType == AppSourceType.DesktopWin32 && !string.IsNullOrWhiteSpace(app.RegistrySubKeyName);

            if (waitUntilUnregistered && hadRegistryKey)
            {
                // Interactive single-app mode: wait seamlessly until the app is unregistered AND all uninstaller
                // processes/windows have finished (or until the user cancels / clicks "Scan Leftovers Now").
                int idleTicksSinceExit = 0;
                int unregisteredNoWinTicks = 0;

                while (!cancellationToken.IsCancellationRequested)
                {
                    CollectDescendantAndTempUninstallerPids(trackedPids, preExistingPids, installDirNorm, launchedExeName);
                    CollectUninstallerWindows(trackedWindows, preExistingMatchingWindows, appDisplayName, appPublisher, selfPid);

                    string liveProcName;
                    bool hasProc = HasAnyLiveTrackedProcess(trackedPids, out liveProcName);
                    bool hasWin = HasAnyVisibleTrackedWindow(trackedWindows, appDisplayName, appPublisher);
                    bool stillReg = IsAppStillRegistered(app);

                    if (!stillReg && !hasProc && !hasWin)
                    {
                        ReportStatus(onStatus, "Uninstall completed! Preparing leftover scan...");
                        break;
                    }

                    // If already unregistered and no visible uninstaller window remains, cap waiting on lingering background processes to ~5s
                    if (!stillReg && !hasWin)
                    {
                        unregisteredNoWinTicks++;
                        if (unregisteredNoWinTicks >= 16)
                        {
                            ReportStatus(onStatus, "Uninstall completed! Preparing leftover scan...");
                            break;
                        }
                    }
                    else
                    {
                        unregisteredNoWinTicks = 0;
                    }

                    if (hasWin)
                    {
                        idleTicksSinceExit = 0;
                        ReportActiveWindowStatus(onStatus, trackedWindows);
                    }
                    else if (hasProc)
                    {
                        idleTicksSinceExit = 0;
                        string procLabel = string.IsNullOrWhiteSpace(liveProcName) ? "uninstaller background process" : liveProcName;
                        ReportStatus(onStatus, string.Format("Waiting for {0} to finish...", procLabel));
                    }
                    else if (stillReg)
                    {
                        idleTicksSinceExit++;
                        if (idleTicksSinceExit <= 16)
                        {
                            ReportStatus(onStatus, "Waiting for uninstaller window to open...");
                        }
                        else
                        {
                            ReportStatus(onStatus, "Waiting for uninstall to complete (click Cancel if you aborted the uninstaller)...");
                        }
                    }

                    Thread.Sleep(300);
                }

                return exitCode;
            }

            // Batch / non-interactive mode: grace period for stubs/IPC handoffs, then wait for tracked tree + windows
            int maxGraceTicks = (hadRegistryKey && IsAppStillRegistered(app)) ? 24 : 3;
            for (int tick = 0; tick < maxGraceTicks && !cancellationToken.IsCancellationRequested; tick++)
            {
                CollectDescendantAndTempUninstallerPids(trackedPids, preExistingPids, installDirNorm, launchedExeName);
                CollectUninstallerWindows(trackedWindows, preExistingMatchingWindows, appDisplayName, appPublisher, selfPid);

                string graceProcName;
                if (HasAnyLiveTrackedProcess(trackedPids, out graceProcName) ||
                    HasAnyVisibleTrackedWindow(trackedWindows, appDisplayName, appPublisher))
                {
                    break;
                }
                if (hadRegistryKey && !IsAppStillRegistered(app))
                {
                    break;
                }
                Thread.Sleep(250);
            }

            int batchUnregisteredNoWinTicks = 0;
            while (!cancellationToken.IsCancellationRequested)
            {
                CollectDescendantAndTempUninstallerPids(trackedPids, preExistingPids, installDirNorm, launchedExeName);
                CollectUninstallerWindows(trackedWindows, preExistingMatchingWindows, appDisplayName, appPublisher, selfPid);

                string activeProcName;
                bool hasProc = HasAnyLiveTrackedProcess(trackedPids, out activeProcName);
                bool hasWin = HasAnyVisibleTrackedWindow(trackedWindows, appDisplayName, appPublisher);

                if (!hasProc && !hasWin)
                {
                    break;
                }

                // Once the app is unregistered and no uninstaller window is open, cap lingering background process wait to ~5s
                if (hadRegistryKey && !hasWin && !IsAppStillRegistered(app))
                {
                    batchUnregisteredNoWinTicks++;
                    if (batchUnregisteredNoWinTicks >= 16)
                    {
                        break;
                    }
                }
                else
                {
                    batchUnregisteredNoWinTicks = 0;
                }

                if (hasWin)
                {
                    ReportActiveWindowStatus(onStatus, trackedWindows);
                }
                else if (hasProc)
                {
                    string procLabel = string.IsNullOrWhiteSpace(activeProcName) ? "uninstaller process" : activeProcName;
                    ReportStatus(onStatus, string.Format("Waiting for {0} to finish...", procLabel));
                }

                Thread.Sleep(300);
            }

            return exitCode;
        }

        private static void ReportActiveWindowStatus(Action<string> onStatus, Dictionary<IntPtr, string> trackedWindows)
        {
            if (onStatus == null || trackedWindows.Count == 0) return;
            foreach (KeyValuePair<IntPtr, string> kv in trackedWindows)
            {
                if (!string.IsNullOrWhiteSpace(kv.Value))
                {
                    ReportStatus(onStatus, string.Format("Waiting for \"{0}\" to finish...", kv.Value));
                    return;
                }
            }
        }

        private static void CollectDescendantAndTempUninstallerPids(
            HashSet<int> trackedPids,
            HashSet<int> preExistingPids,
            string installDirNorm,
            string launchedExeName)
        {
            List<ProcSnapshotItem> snapshot = GetProcessSnapshot();
            Dictionary<int, string> pidToExe = new Dictionary<int, string>();
            for (int i = 0; i < snapshot.Count; i++)
            {
                pidToExe[snapshot[i].Pid] = snapshot[i].ExeName;
            }

            bool addedAny = true;

            // Transitively expand parent -> child -> grandchild PIDs (ignoring long-lived OS shells/browsers/services)
            while (addedAny)
            {
                addedAny = false;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    ProcSnapshotItem p = snapshot[i];
                    if (trackedPids.Contains(p.Pid)) continue;
                    if (IsIgnoredChildProcess(p.ExeName)) continue;

                    if (trackedPids.Contains(p.ParentPid))
                    {
                        trackedPids.Add(p.Pid);
                        addedAny = true;
                        continue;
                    }

                    string parentExe;
                    pidToExe.TryGetValue(p.ParentPid, out parentExe);

                    // Catch detached temp uninstallers (e.g. NSIS Au_.exe, Inno _iu*.tmp, Adobe HDBox/Setup, UAC-reparented client msiexec)
                    // while explicitly excluding Windows SCM services (e.g. services.exe -> msiexec.exe /V msiserver daemon)
                    if (!preExistingPids.Contains(p.Pid) &&
                        ShouldTrackDetachedProcess(p, parentExe, installDirNorm, launchedExeName))
                    {
                        trackedPids.Add(p.Pid);
                        addedAny = true;
                    }
                }
            }
        }

        private static bool HasAnyLiveTrackedProcess(HashSet<int> trackedPids, out string firstLiveExeName)
        {
            firstLiveExeName = string.Empty;
            if (trackedPids.Count == 0) return false;

            List<ProcSnapshotItem> snap = GetProcessSnapshot();
            for (int i = 0; i < snap.Count; i++)
            {
                if (trackedPids.Contains(snap[i].Pid))
                {
                    firstLiveExeName = snap[i].ExeName;
                    return true;
                }
            }
            return false;
        }

        public static bool IsIgnoredChildProcess(string exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName)) return false;
            return IgnoredChildProcesses.Contains(exeName.Trim());
        }

        public static bool IsLikelyUninstallerChildName(string exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName)) return false;
            string lower = exeName.ToLowerInvariant();

            return lower == "au_.exe" ||
                   lower == "un_a.exe" ||
                   lower == "msiexec.exe" ||
                   lower == "isuninst.exe" ||
                   lower == "idriver.exe" ||
                   lower == "uninstaller.exe" ||
                   lower == "hdsetup.exe" ||
                   lower == "adobeinstaller.exe" ||
                   lower.StartsWith("_iu") ||
                   lower.StartsWith("unins") ||
                   lower.Contains("uninstall") ||
                   (lower.EndsWith(".tmp") && (lower.StartsWith("is-") || lower.StartsWith("unins") || lower.Contains("uninst")));
        }

        public static bool ShouldTrackDetachedProcess(ProcSnapshotItem item, string parentExeName, string installDirNorm, string launchedExeName)
        {
            if (item == null || IsIgnoredChildProcess(item.ExeName)) return false;

            // Never track Windows services started by SCM (most importantly services.exe -> msiexec.exe /V msiserver, which stays alive for ~10 min!)
            if (string.Equals(parentExeName, "services.exe", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (IsLikelyUninstallerChildName(item.ExeName)) return true;

            if (!string.IsNullOrWhiteSpace(launchedExeName) &&
                string.Equals(item.ExeName, launchedExeName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Also check if the newly-launched process is running from the app's install folder
            if (!string.IsNullOrEmpty(installDirNorm))
            {
                try
                {
                    using (Process p = Process.GetProcessById(item.Pid))
                    {
                        string path = p.MainModule != null ? p.MainModule.FileName : string.Empty;
                        if (!string.IsNullOrEmpty(path))
                        {
                            string norm = PathSafetyGuard.NormalizePath(path);
                            if (!string.IsNullOrEmpty(norm) &&
                                norm.StartsWith(installDirNorm + "\\", StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            return false;
        }

        public static HashSet<IntPtr> CaptureMatchingVisibleWindows(string appDisplayName, string appPublisher, int selfPid)
        {
            HashSet<IntPtr> handles = new HashSet<IntPtr>();
            Dictionary<int, string> pidToExe = BuildPidToExeMap();

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd)) return true;
                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return true;

                uint pidUint;
                GetWindowThreadProcessId(hWnd, out pidUint);
                int pid = (int)pidUint;
                if (pid == selfPid) return true;

                string exeName;
                if (pidToExe.TryGetValue(pid, out exeName) && IgnoredWindowProcesses.Contains(exeName))
                {
                    return true;
                }

                StringBuilder sb = new StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString().Trim();
                if (IsMatchingUninstallerWindowTitle(title, appDisplayName, appPublisher))
                {
                    handles.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);

            return handles;
        }

        public static HashSet<IntPtr> CaptureVisibleWindowHandles()
        {
            HashSet<IntPtr> handles = new HashSet<IntPtr>();
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (IsWindowVisible(hWnd) && GetWindowTextLength(hWnd) > 0)
                {
                    handles.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);
            return handles;
        }

        private static void CollectUninstallerWindows(
            Dictionary<IntPtr, string> trackedWindows,
            HashSet<IntPtr> preExistingMatchingWindows,
            string appDisplayName,
            string appPublisher,
            int selfPid)
        {
            Dictionary<int, string> pidToExe = BuildPidToExeMap();

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (preExistingMatchingWindows.Contains(hWnd))
                {
                    return true;
                }
                if (!IsWindowVisible(hWnd)) return true;

                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return true;

                uint pidUint;
                GetWindowThreadProcessId(hWnd, out pidUint);
                int pid = (int)pidUint;
                if (pid == selfPid) return true;

                string exeName;
                if (pidToExe.TryGetValue(pid, out exeName) && IgnoredWindowProcesses.Contains(exeName))
                {
                    return true;
                }

                StringBuilder sb = new StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString().Trim();

                if (IsMatchingUninstallerWindowTitle(title, appDisplayName, appPublisher))
                {
                    trackedWindows[hWnd] = title;
                }

                return true;
            }, IntPtr.Zero);
        }

        private static bool HasAnyVisibleTrackedWindow(Dictionary<IntPtr, string> trackedWindows, string appDisplayName, string appPublisher)
        {
            if (trackedWindows.Count == 0) return false;
            List<IntPtr> closed = null;
            List<KeyValuePair<IntPtr, string>> updatedTitles = null;
            bool anyVisible = false;

            foreach (KeyValuePair<IntPtr, string> kv in trackedWindows)
            {
                IntPtr hWnd = kv.Key;
                bool stillMatching = false;
                if (IsWindow(hWnd) && IsWindowVisible(hWnd))
                {
                    int len = GetWindowTextLength(hWnd);
                    if (len > 0)
                    {
                        StringBuilder sb = new StringBuilder(len + 1);
                        GetWindowText(hWnd, sb, sb.Capacity);
                        string currentTitle = sb.ToString().Trim();
                        if (IsMatchingUninstallerWindowTitle(currentTitle, appDisplayName, appPublisher))
                        {
                            stillMatching = true;
                            if (currentTitle != kv.Value)
                            {
                                if (updatedTitles == null) updatedTitles = new List<KeyValuePair<IntPtr, string>>();
                                updatedTitles.Add(new KeyValuePair<IntPtr, string>(hWnd, currentTitle));
                            }
                        }
                    }
                }

                if (stillMatching)
                {
                    anyVisible = true;
                }
                else
                {
                    if (closed == null) closed = new List<IntPtr>();
                    closed.Add(hWnd);
                }
            }

            if (updatedTitles != null)
            {
                for (int i = 0; i < updatedTitles.Count; i++)
                {
                    trackedWindows[updatedTitles[i].Key] = updatedTitles[i].Value;
                }
            }

            if (closed != null)
            {
                for (int i = 0; i < closed.Count; i++)
                {
                    trackedWindows.Remove(closed[i]);
                }
            }

            return anyVisible;
        }

        public static bool IsMatchingUninstallerWindowTitle(string windowTitle, string appDisplayName)
        {
            return IsMatchingUninstallerWindowTitle(windowTitle, appDisplayName, string.Empty);
        }

        public static bool IsMatchingUninstallerWindowTitle(string windowTitle, string appDisplayName, string appPublisher)
        {
            if (string.IsNullOrWhiteSpace(windowTitle)) return false;
            string titleLower = windowTitle.ToLowerInvariant();

            // Direct uninstaller / removal window keywords
            if (titleLower.Contains("uninstall") ||
                titleLower.Contains("windows installer") ||
                titleLower.Contains("installshield") ||
                titleLower.Contains("setup wizard") ||
                titleLower.Contains("maintenance") ||
                titleLower.StartsWith("removing "))
            {
                return true;
            }

            // Match cleaned product name (and product name with publisher prefix stripped, e.g. "Adobe Photoshop 2027" -> "Photoshop")
            string cleanApp = LeftoverScannerService.CleanProductName(appDisplayName);
            if (!string.IsNullOrWhiteSpace(cleanApp) && cleanApp.Length >= 4 &&
                titleLower.Contains(cleanApp.ToLowerInvariant()))
            {
                return true;
            }

            string withoutPublisher = StripPublisherPrefix(cleanApp, appPublisher);
            if (!string.IsNullOrWhiteSpace(withoutPublisher) && withoutPublisher.Length >= 4 &&
                titleLower.Contains(withoutPublisher.ToLowerInvariant()))
            {
                return true;
            }

            return false;
        }

        private static string StripPublisherPrefix(string cleanAppName, string publisher)
        {
            if (string.IsNullOrWhiteSpace(cleanAppName)) return string.Empty;
            string[] pubTokens = (publisher ?? string.Empty).Split(new[] { ' ', '.', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (pubTokens.Length > 0 && pubTokens[0].Length >= 3)
            {
                string prefix = pubTokens[0] + " ";
                if (cleanAppName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return cleanAppName.Substring(prefix.Length).Trim();
                }
            }
            return string.Empty;
        }

        private static Dictionary<int, string> BuildPidToExeMap()
        {
            Dictionary<int, string> map = new Dictionary<int, string>();
            List<ProcSnapshotItem> snap = GetProcessSnapshot();
            for (int i = 0; i < snap.Count; i++)
            {
                map[snap[i].Pid] = snap[i].ExeName;
            }
            return map;
        }

        public static List<ProcSnapshotItem> GetProcessSnapshot()
        {
            List<ProcSnapshotItem> result = new List<ProcSnapshotItem>();
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return result;

            try
            {
                PROCESSENTRY32 pe = new PROCESSENTRY32();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));

                if (Process32First(snap, ref pe))
                {
                    do
                    {
                        result.Add(new ProcSnapshotItem
                        {
                            Pid = (int)pe.th32ProcessID,
                            ParentPid = (int)pe.th32ParentProcessID,
                            ExeName = pe.szExeFile ?? string.Empty
                        });
                    }
                    while (Process32Next(snap, ref pe));
                }
            }
            finally
            {
                CloseHandle(snap);
            }

            return result;
        }

        private static HashSet<int> CaptureRunningPids()
        {
            HashSet<int> pids = new HashSet<int>();
            List<ProcSnapshotItem> snap = GetProcessSnapshot();
            for (int i = 0; i < snap.Count; i++)
            {
                pids.Add(snap[i].Pid);
            }
            return pids;
        }

        public static bool IsAppStillRegistered(InstalledApp app)
        {
            if (app == null || app.SourceType != AppSourceType.DesktopWin32) return false;
            if (string.IsNullOrWhiteSpace(app.RegistrySubKeyName)) return false;

            try
            {
                RegistryHive hive = app.RegistryHive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = app.Is64BitRegistryView ? RegistryView.Registry64 : RegistryView.Registry32;
                string subPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + app.RegistrySubKeyName;
                if (hive == RegistryHive.CurrentUser && !app.Is64BitRegistryView)
                {
                    view = RegistryView.Registry64;
                    subPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\" + app.RegistrySubKeyName;
                }

                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = baseKey.OpenSubKey(subPath))
                {
                    return key != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public bool ForceRemoveRegistryEntry(InstalledApp app, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (app == null || string.IsNullOrWhiteSpace(app.RegistrySubKeyName))
            {
                errorMessage = "This entry does not have a removable registry uninstall key.";
                return false;
            }

            try
            {
                ExportRegistryBackup(app.FullRegistryPath, app.DisplayName);

                RegistryHive hive = app.RegistryHive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = app.Is64BitRegistryView ? RegistryView.Registry64 : RegistryView.Registry32;

                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey uninstallKey = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", true))
                {
                    if (uninstallKey == null)
                    {
                        errorMessage = "Could not open Uninstall registry key for writing. Try running as Administrator.";
                        return false;
                    }
                    uninstallKey.DeleteSubKeyTree(app.RegistrySubKeyName, false);
                }

                return true;
            }
            catch (UnauthorizedAccessException)
            {
                errorMessage = "Administrator privileges are required to remove this HKLM registry entry.";
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public static string ExportRegistryBackup(string fullRegPath, string label)
        {
            if (string.IsNullOrWhiteSpace(fullRegPath)) return string.Empty;
            try
            {
                string backupDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CleanSweepUninstaller",
                    "Backups");
                Directory.CreateDirectory(backupDir);

                string safeLabel = SanitizeFileName(label);
                string fileName = string.Format("{0}_{1}.reg", DateTime.Now.ToString("yyyyMMdd_HHmmss"), safeLabel);
                string backupFile = Path.Combine(backupDir, fileName);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "reg.exe",
                    Arguments = string.Format("export \"{0}\" \"{1}\" /y", fullRegPath, backupFile),
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(5000);
                }
                return File.Exists(backupFile) ? backupFile : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "backup";
            char[] invalid = Path.GetInvalidFileNameChars();
            string result = name;
            for (int i = 0; i < invalid.Length; i++)
            {
                result = result.Replace(invalid[i], '_');
            }
            if (result.Length > 40) result = result.Substring(0, 40);
            return result.Trim();
        }
    }
}
