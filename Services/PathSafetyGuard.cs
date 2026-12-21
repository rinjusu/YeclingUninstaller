using System;
using System.Collections.Generic;
using System.IO;

namespace CleanSweepUninstaller.Services
{
    public static class PathSafetyGuard
    {
        private static readonly HashSet<string> ProtectedFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "windows", "system32", "syswow64", "winsxs", "program files", "program files (x86)",
            "programdata", "users", "appdata", "local", "roaming", "locallow", "temp", "tmp",
            "desktop", "documents", "downloads", "pictures", "videos", "music", "favorites",
            "common files", "microsoft", "windowsapps", "packages", "start menu", "programs",
            "startup", "accessories", "administrative tools", "system tools", "drivers",
            "boot", "recovery", "perflogs", "inetpub", "config", "default", "public", "all users"
        };

        private static readonly HashSet<string> GenericPublisherNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "microsoft", "microsoft corporation", "windows", "google", "google llc", "google inc",
            "adobe", "adobe systems", "adobe inc", "apple", "apple inc", "intel", "intel corporation",
            "nvidia", "nvidia corporation", "amd", "advanced micro devices", "oracle", "oracle corporation",
            "mozilla", "valve", "jetbrains", "autodesk", "realtek", "qualcomm", "dell", "hp", "lenovo", "asus",
            "unknown", "inc", "corp", "ltd", "llc", "software", "app", "application", "tools", "utilities"
        };

        private static readonly HashSet<string> ProtectedRegistryRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "software",
            "software\\microsoft",
            "software\\microsoft\\windows",
            "software\\microsoft\\windows\\currentversion",
            "software\\microsoft\\windows\\currentversion\\uninstall",
            "software\\microsoft\\windows\\currentversion\\run",
            "software\\classes",
            "software\\policies",
            "software\\wow6432node",
            "software\\wow6432node\\microsoft",
            "software\\wow6432node\\microsoft\\windows",
            "software\\wow6432node\\microsoft\\windows\\currentversion",
            "software\\wow6432node\\microsoft\\windows\\currentversion\\uninstall",
            "system",
            "system\\currentcontrolset",
            "hardware",
            "sam",
            "security"
        };

        public static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                string expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                string full = Path.GetFullPath(expanded);
                if (full.Length > 3)
                {
                    full = full.TrimEnd('\\', '/');
                }
                return full;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static bool IsSafeToDeleteFileSystemPath(string path)
        {
            string normalized = NormalizePath(path);
            if (string.IsNullOrWhiteSpace(normalized)) return false;

            // Never allow drive roots (e.g. C:\)
            string root = Path.GetPathRoot(normalized);
            if (string.IsNullOrEmpty(root) || string.Equals(normalized.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Never allow anything inside Windows directory
            string winDir = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            if (!string.IsNullOrEmpty(winDir) &&
                (normalized.Equals(winDir, StringComparison.OrdinalIgnoreCase) ||
                 normalized.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            // Check exact matches against critical special folders
            Environment.SpecialFolder[] criticalFolders =
            {
                Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.CommonProgramFiles,
                Environment.SpecialFolder.CommonProgramFilesX86,
                Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.UserProfile,
                Environment.SpecialFolder.Desktop,
                Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyDocuments,
                Environment.SpecialFolder.StartMenu,
                Environment.SpecialFolder.CommonStartMenu,
                Environment.SpecialFolder.Programs,
                Environment.SpecialFolder.CommonPrograms,
                Environment.SpecialFolder.Startup,
                Environment.SpecialFolder.CommonStartup
            };

            for (int i = 0; i < criticalFolders.Length; i++)
            {
                string special = NormalizePath(Environment.GetFolderPath(criticalFolders[i]));
                if (!string.IsNullOrEmpty(special) && normalized.Equals(special, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            // Never allow direct deletion of C:\Users or C:\Users\<user>
            string userProfile = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            if (!string.IsNullOrEmpty(userProfile))
            {
                string usersParent = NormalizePath(Path.GetDirectoryName(userProfile));
                if (!string.IsNullOrEmpty(usersParent) && normalized.Equals(usersParent, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            // Check leaf directory/file name isn't a protected system root name
            string leaf = Path.GetFileName(normalized);
            if (string.IsNullOrWhiteSpace(leaf) || ProtectedFolderNames.Contains(leaf))
            {
                return false;
            }

            // Require at least depth 2 from root (e.g. C:\Program Files\MyApp -> parts: C:, Program Files, MyApp)
            string[] parts = normalized.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
            {
                // Allow a custom top-level folder like C:\MyApp ONLY if it's not protected — actually safer to disallow depth < 3 unless explicitly checked;
                // Wait: some apps install directly into C:\Python311 or C:\Tools\Foo. If depth == 2, make sure it's not a protected folder or Users/Windows.
                if (parts.Length < 2) return false;
            }

            return true;
        }

        public static bool IsSafeToDeleteRegistryKey(string subKeyPath)
        {
            if (string.IsNullOrWhiteSpace(subKeyPath)) return false;
            string cleaned = subKeyPath.Trim().Trim('\\');
            if (ProtectedRegistryRoots.Contains(cleaned)) return false;

            string lower = cleaned.ToLowerInvariant();
            if (!lower.StartsWith("software\\"))
            {
                return false;
            }

            // Require at least SOFTWARE\<VendorOrApp> (2 segments), and if under Microsoft/WOW6432Node require deeper path
            string[] parts = cleaned.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return false;

            if (parts[1].Equals("microsoft", StringComparison.OrdinalIgnoreCase) && parts.Length < 4)
            {
                return false;
            }
            if (parts[1].Equals("wow6432node", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 3) return false;
                if (parts[2].Equals("microsoft", StringComparison.OrdinalIgnoreCase) && parts.Length < 5)
                {
                    return false;
                }
            }

            // Never delete broad publisher root directly (e.g., SOFTWARE\Google or SOFTWARE\Adobe)
            if (parts.Length == 2 && GenericPublisherNames.Contains(parts[1]))
            {
                return false;
            }
            if (parts.Length == 3 && parts[1].Equals("wow6432node", StringComparison.OrdinalIgnoreCase) && GenericPublisherNames.Contains(parts[2]))
            {
                return false;
            }

            return true;
        }

        public static bool IsGenericPublisher(string publisher)
        {
            if (string.IsNullOrWhiteSpace(publisher)) return true;
            string cleaned = publisher.Trim().TrimEnd('.', ',');
            if (cleaned.Length < 3) return true;
            return GenericPublisherNames.Contains(cleaned);
        }
    }
}
