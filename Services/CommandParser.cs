using System;
using System.IO;
using System.Text.RegularExpressions;
using CleanSweepUninstaller.Models;

namespace CleanSweepUninstaller.Services
{
    public class ParsedCommand
    {
        public string Executable { get; set; }
        public string Arguments { get; set; }
    }

    public static class CommandParser
    {
        private static readonly Regex MsiGuidRegex = new Regex(
            @"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}",
            RegexOptions.Compiled);

        public static ParsedCommand Parse(string commandLine)
        {
            ParsedCommand result = new ParsedCommand { Executable = string.Empty, Arguments = string.Empty };
            if (string.IsNullOrWhiteSpace(commandLine))
            {
                return result;
            }

            string trimmed = Environment.ExpandEnvironmentVariables(commandLine.Trim());

            if (trimmed.StartsWith("\""))
            {
                int closingQuote = trimmed.IndexOf('"', 1);
                if (closingQuote > 1)
                {
                    result.Executable = trimmed.Substring(1, closingQuote - 1).Trim();
                    result.Arguments = trimmed.Substring(closingQuote + 1).Trim();
                    return result;
                }
            }

            // Unquoted path: try matching existing .exe/.msi/.bat/.cmd/.vbs prefixes (handles spaces in Program Files)
            int exeIdx = FindExecutableSplitIndex(trimmed);
            if (exeIdx > 0)
            {
                result.Executable = trimmed.Substring(0, exeIdx).Trim();
                result.Arguments = trimmed.Substring(exeIdx).Trim();
                return result;
            }

            // Fallback: split on first space
            int spaceIdx = trimmed.IndexOf(' ');
            if (spaceIdx > 0)
            {
                result.Executable = trimmed.Substring(0, spaceIdx).Trim();
                result.Arguments = trimmed.Substring(spaceIdx + 1).Trim();
            }
            else
            {
                result.Executable = trimmed;
                result.Arguments = string.Empty;
            }

            return result;
        }

        private static int FindExecutableSplitIndex(string text)
        {
            string[] extensions = { ".exe", ".msi", ".bat", ".cmd", ".com", ".vbs", ".msc" };
            string lower = text.ToLowerInvariant();
            for (int i = 0; i < extensions.Length; i++)
            {
                string ext = extensions[i];
                int pos = 0;
                while ((pos = lower.IndexOf(ext, pos, StringComparison.Ordinal)) >= 0)
                {
                    int end = pos + ext.Length;
                    if (end == text.Length || char.IsWhiteSpace(text[end]))
                    {
                        string candidate = text.Substring(0, end).Trim();
                        if (File.Exists(candidate) || !candidate.Contains("\\"))
                        {
                            return end;
                        }
                        // Even if file doesn't exist on disk (orphaned), a rooted path ending in .exe is clearly the executable
                        if (candidate.Length > 3 && candidate[1] == ':' && candidate[2] == '\\')
                        {
                            return end;
                        }
                    }
                    pos = end;
                }
            }
            return -1;
        }

        public static InstallerKind DetectInstallerKind(string uninstallString, string quietUninstallString, bool isWindowsInstaller, string subKeyName)
        {
            string combined = ((uninstallString ?? string.Empty) + " " + (quietUninstallString ?? string.Empty)).ToLowerInvariant();

            if (isWindowsInstaller || combined.Contains("msiexec"))
            {
                return InstallerKind.MSI;
            }
            if (combined.Contains("unins000") || combined.Contains("unins001") || combined.Contains("inno") ||
                (subKeyName != null && subKeyName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase)))
            {
                return InstallerKind.InnoSetup;
            }
            if (combined.Contains("update.exe") && combined.Contains("--uninstall"))
            {
                return InstallerKind.Squirrel;
            }
            if (combined.Contains("installshield") || combined.Contains("isuninst") || combined.Contains("idriver"))
            {
                return InstallerKind.InstallShield;
            }
            if (combined.Contains("uninstall.exe") || combined.Contains("uninst.exe") || combined.Contains("nsis"))
            {
                return InstallerKind.NSIS;
            }
            if (combined.Contains("package cache") && combined.Contains("/uninstall"))
            {
                return InstallerKind.WiX;
            }
            return InstallerKind.Unknown;
        }

        public static ParsedCommand BuildUninstallCommand(InstalledApp app, bool quiet)
        {
            if (app == null) return null;

            // If quiet mode and explicit QuietUninstallString exists, prefer it
            if (quiet && !string.IsNullOrWhiteSpace(app.QuietUninstallString))
            {
                ParsedCommand quietParsed = Parse(app.QuietUninstallString);
                if (IsMsiExec(quietParsed.Executable))
                {
                    quietParsed.Arguments = NormalizeMsiArguments(quietParsed.Arguments, true);
                }
                return quietParsed;
            }

            if (string.IsNullOrWhiteSpace(app.UninstallString))
            {
                if (!string.IsNullOrWhiteSpace(app.QuietUninstallString))
                {
                    return Parse(app.QuietUninstallString);
                }
                return null;
            }

            ParsedCommand parsed = Parse(app.UninstallString);

            if (IsMsiExec(parsed.Executable) || app.InstallerType == InstallerKind.MSI)
            {
                parsed.Executable = "msiexec.exe";
                parsed.Arguments = NormalizeMsiArguments(parsed.Arguments, quiet);
                return parsed;
            }

            if (quiet)
            {
                switch (app.InstallerType)
                {
                    case InstallerKind.InnoSetup:
                        if (!parsed.Arguments.ToLowerInvariant().Contains("silent"))
                        {
                            parsed.Arguments = (parsed.Arguments + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART").Trim();
                        }
                        break;
                    case InstallerKind.NSIS:
                        if (!parsed.Arguments.Contains("/S"))
                        {
                            parsed.Arguments = (parsed.Arguments + " /S").Trim();
                        }
                        break;
                    case InstallerKind.Squirrel:
                        if (!parsed.Arguments.ToLowerInvariant().Contains("-s"))
                        {
                            parsed.Arguments = (parsed.Arguments + " -s").Trim();
                        }
                        break;
                    case InstallerKind.WiX:
                        if (!parsed.Arguments.ToLowerInvariant().Contains("/quiet"))
                        {
                            parsed.Arguments = (parsed.Arguments + " /quiet /norestart").Trim();
                        }
                        break;
                }
            }

            return parsed;
        }

        public static bool IsMsiExec(string executable)
        {
            if (string.IsNullOrWhiteSpace(executable)) return false;
            string name = Path.GetFileName(executable).ToLowerInvariant();
            return name == "msiexec.exe" || name == "msiexec";
        }

        public static string NormalizeMsiArguments(string args, bool quiet)
        {
            string safeArgs = args ?? string.Empty;
            Match guidMatch = MsiGuidRegex.Match(safeArgs);
            if (guidMatch.Success)
            {
                string guid = guidMatch.Value;
                if (quiet)
                {
                    return string.Format("/X{0} /qn /norestart", guid);
                }
                return string.Format("/X{0}", guid);
            }

            // Replace /I with /X if present
            string updated = Regex.Replace(safeArgs, @"(?i)(^|\s)[/-]I(\s*\{)", "$1/X$2");
            if (quiet && updated.IndexOf("/qn", StringComparison.OrdinalIgnoreCase) < 0 &&
                updated.IndexOf("/quiet", StringComparison.OrdinalIgnoreCase) < 0)
            {
                updated = (updated + " /qn /norestart").Trim();
            }
            return updated;
        }

        public static string ExtractIconFilePath(string displayIcon)
        {
            if (string.IsNullOrWhiteSpace(displayIcon)) return string.Empty;
            string cleaned = Environment.ExpandEnvironmentVariables(displayIcon.Trim());

            // Strip trailing icon index like ",0" or ",-101"
            int commaIdx = cleaned.LastIndexOf(',');
            if (commaIdx > 0)
            {
                string afterComma = cleaned.Substring(commaIdx + 1).Trim().Trim('"');
                int dummy;
                if (int.TryParse(afterComma, out dummy))
                {
                    cleaned = cleaned.Substring(0, commaIdx);
                }
            }

            cleaned = cleaned.Trim().Trim('"');
            return cleaned;
        }
    }
}
