using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CleanSweepUninstaller.Models;

namespace CleanSweepUninstaller.Services
{
    public static class ExportService
    {
        public static void ExportToCsv(IEnumerable<InstalledApp> apps, string filePath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Name,Publisher,Version,InstallDate,SizeBytes,FormattedSize,Source,InstallerType,InstallLocation,UninstallString,RegistryPath");

            foreach (InstalledApp app in apps)
            {
                sb.Append(CsvEscape(app.DisplayName)).Append(',');
                sb.Append(CsvEscape(app.Publisher)).Append(',');
                sb.Append(CsvEscape(app.DisplayVersion)).Append(',');
                sb.Append(CsvEscape(app.FormattedInstallDate)).Append(',');
                sb.Append(app.EstimatedSizeBytes).Append(',');
                sb.Append(CsvEscape(app.FormattedSize)).Append(',');
                sb.Append(CsvEscape(app.SourceLabel)).Append(',');
                sb.Append(CsvEscape(app.InstallerBadge)).Append(',');
                sb.Append(CsvEscape(app.InstallLocation)).Append(',');
                sb.Append(CsvEscape(app.UninstallString)).Append(',');
                sb.AppendLine(CsvEscape(app.FullRegistryPath));
            }

            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
        }

        public static void ExportToJson(IEnumerable<InstalledApp> apps, string filePath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[");
            bool first = true;
            foreach (InstalledApp app in apps)
            {
                if (!first) sb.AppendLine(",");
                first = false;
                sb.AppendLine("  {");
                sb.AppendFormat("    \"name\": {0},\r\n", JsonEscape(app.DisplayName));
                sb.AppendFormat("    \"publisher\": {0},\r\n", JsonEscape(app.Publisher));
                sb.AppendFormat("    \"version\": {0},\r\n", JsonEscape(app.DisplayVersion));
                sb.AppendFormat("    \"installDate\": {0},\r\n", JsonEscape(app.FormattedInstallDate));
                sb.AppendFormat("    \"sizeBytes\": {0},\r\n", app.EstimatedSizeBytes);
                sb.AppendFormat("    \"source\": {0},\r\n", JsonEscape(app.SourceLabel));
                sb.AppendFormat("    \"installerType\": {0},\r\n", JsonEscape(app.InstallerBadge));
                sb.AppendFormat("    \"installLocation\": {0},\r\n", JsonEscape(app.InstallLocation));
                sb.AppendFormat("    \"uninstallString\": {0},\r\n", JsonEscape(app.UninstallString));
                sb.AppendFormat("    \"registryPath\": {0}\r\n", JsonEscape(app.FullRegistryPath));
                sb.Append("  }");
            }
            sb.AppendLine();
            sb.AppendLine("]");
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        }

        private static string CsvEscape(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string JsonEscape(string value)
        {
            if (value == null) return "null";
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32)
                        {
                            sb.AppendFormat("\\u{0:X4}", (int)c);
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
