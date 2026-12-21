using System;
using System.Diagnostics;
using System.Reflection;
using System.Security.Principal;
using Microsoft.Win32;

namespace CleanSweepUninstaller.Services
{
    public static class AdminHelper
    {
        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool RestartAsAdministrator()
        {
            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void OpenInRegEdit(string fullRegistryPath)
        {
            if (string.IsNullOrWhiteSpace(fullRegistryPath)) return;

            string expanded = fullRegistryPath;
            if (expanded.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase))
            {
                expanded = "HKEY_LOCAL_MACHINE\\" + expanded.Substring(5);
            }
            else if (expanded.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase))
            {
                expanded = "HKEY_CURRENT_USER\\" + expanded.Substring(5);
            }

            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit"))
                {
                    if (key != null)
                    {
                        key.SetValue("LastKey", "Computer\\" + expanded, RegistryValueKind.String);
                    }
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = "regedit.exe",
                    UseShellExecute = true
                });
            }
            catch
            {
            }
        }

        public static void OpenSystemRestoreDialog()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "SystemPropertiesProtection.exe",
                    UseShellExecute = true
                });
            }
            catch
            {
            }
        }
    }
}
