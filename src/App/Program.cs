using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MCHostSwitcher.Core;

namespace MCHostSwitcher
{
    internal static class Program
    {
        private static readonly IntPtr DpiAwarenessPerMonitorAwareV2 = new IntPtr(-4);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static void EnableHighDpi()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(DpiAwarenessPerMonitorAwareV2))
                {
                    return;
                }
            }
            catch (Exception)
            {
            }

            try
            {
                SetProcessDPIAware();
            }
            catch (Exception)
            {
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            EnableHighDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string startDir = (args != null && args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
                ? args[0]
                : AppDomain.CurrentDomain.BaseDirectory;

            WorkspaceContext context = WorkspaceLocator.Resolve(startDir);
            Application.Run(new MainForm(context));
        }
    }
}
