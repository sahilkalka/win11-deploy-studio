using System;
using System.Windows;

namespace Win11DeployStudio
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool autoBuild = false;
            bool exitOnComplete = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--auto-build", StringComparison.OrdinalIgnoreCase)) { autoBuild = true; }
                    if (string.Equals(a, "--exit-on-complete", StringComparison.OrdinalIgnoreCase)) { exitOnComplete = true; }
                }
            }

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var win = new MainWindow(autoBuild, exitOnComplete);
            app.MainWindow = win;
            return app.Run(win);
        }
    }
}
