using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;

namespace YeclingUninstaller.Views
{
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
            LoadAssemblyMetadata();
        }

        private void LoadAssemblyMetadata()
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            Version version = assembly.GetName().Version;
            if (version != null)
            {
                VersionText.Text = string.Format("Version {0}.{1}.{2}", version.Major, version.Minor, version.Build);
            }

            object[] copyrightAttrs = assembly.GetCustomAttributes(typeof(AssemblyCopyrightAttribute), false);
            if (copyrightAttrs.Length > 0)
            {
                AssemblyCopyrightAttribute attr = copyrightAttrs[0] as AssemblyCopyrightAttribute;
                if (attr != null && !string.IsNullOrWhiteSpace(attr.Copyright))
                {
                    CopyrightText.Text = attr.Copyright;
                }
            }
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = e.Uri.AbsoluteUri,
                    UseShellExecute = true
                });
                e.Handled = true;
            }
            catch
            {
            }
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
