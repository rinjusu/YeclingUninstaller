using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CleanSweepUninstaller.Models;

namespace CleanSweepUninstaller.Services
{
    public static class IconHelper
    {
        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern uint ExtractIconEx(string szFileName, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly ConcurrentDictionary<string, ImageSource> Cache =
            new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        private static ImageSource _defaultWin32Icon;
        private static ImageSource _defaultStoreIcon;

        public static ImageSource GetAppIcon(InstalledApp app)
        {
            if (app == null) return GetDefaultIcon(AppSourceType.DesktopWin32);

            string iconPath = CommandParser.ExtractIconFilePath(app.DisplayIconPath);
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
            {
                ImageSource fromDisplay = LoadFromFile(iconPath);
                if (fromDisplay != null) return fromDisplay;
            }

            if (app.SourceType == AppSourceType.DesktopWin32 && !string.IsNullOrEmpty(app.UninstallString))
            {
                ParsedCommand parsed = CommandParser.Parse(app.UninstallString);
                if (!string.IsNullOrEmpty(parsed.Executable) &&
                    !CommandParser.IsMsiExec(parsed.Executable) &&
                    File.Exists(parsed.Executable))
                {
                    ImageSource fromUninst = LoadFromFile(parsed.Executable);
                    if (fromUninst != null) return fromUninst;
                }
            }

            if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation))
            {
                try
                {
                    string[] exes = Directory.GetFiles(app.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < exes.Length; i++)
                    {
                        string name = Path.GetFileName(exes[i]).ToLowerInvariant();
                        if (!name.Contains("unins") && !name.Contains("setup") && !name.Contains("crash"))
                        {
                            ImageSource fromExe = LoadFromFile(exes[i]);
                            if (fromExe != null) return fromExe;
                        }
                    }
                }
                catch
                {
                }
            }

            return GetDefaultIcon(app.SourceType);
        }

        public static ImageSource LoadFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

            ImageSource cached;
            if (Cache.TryGetValue(filePath, out cached))
            {
                return cached;
            }

            ImageSource loaded = null;
            string ext = Path.GetExtension(filePath).ToLowerInvariant();

            try
            {
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 32;
                    bmp.UriSource = new Uri(filePath, UriKind.Absolute);
                    bmp.EndInit();
                    bmp.Freeze();
                    loaded = bmp;
                }
                else if (ext == ".ico")
                {
                    using (Icon ico = new Icon(filePath, 32, 32))
                    {
                        loaded = ConvertIconToImageSource(ico.Handle);
                    }
                }
                else
                {
                    IntPtr[] largeIcons = new IntPtr[1];
                    uint count = ExtractIconEx(filePath, 0, largeIcons, null, 1);
                    if (count > 0 && largeIcons[0] != IntPtr.Zero)
                    {
                        try
                        {
                            loaded = ConvertIconToImageSource(largeIcons[0]);
                        }
                        finally
                        {
                            DestroyIcon(largeIcons[0]);
                        }
                    }

                    if (loaded == null)
                    {
                        using (Icon assoc = Icon.ExtractAssociatedIcon(filePath))
                        {
                            if (assoc != null)
                            {
                                loaded = ConvertIconToImageSource(assoc.Handle);
                            }
                        }
                    }
                }
            }
            catch
            {
                loaded = null;
            }

            if (loaded != null)
            {
                Cache[filePath] = loaded;
            }

            return loaded;
        }

        private static ImageSource ConvertIconToImageSource(IntPtr hIcon)
        {
            if (hIcon == IntPtr.Zero) return null;
            BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            src.Freeze();
            return src;
        }

        public static ImageSource GetDefaultIcon(AppSourceType sourceType)
        {
            if (sourceType == AppSourceType.MicrosoftStore)
            {
                if (_defaultStoreIcon == null)
                {
                    _defaultStoreIcon = GetSystemDefaultAppIcon();
                }
                return _defaultStoreIcon;
            }

            if (_defaultWin32Icon == null)
            {
                _defaultWin32Icon = GetSystemDefaultAppIcon();
            }
            return _defaultWin32Icon;
        }

        private static ImageSource GetSystemDefaultAppIcon()
        {
            try
            {
                ImageSource src = ConvertIconToImageSource(SystemIcons.Application.Handle);
                if (src != null) return src;
            }
            catch
            {
            }

            return null;
        }
    }
}
