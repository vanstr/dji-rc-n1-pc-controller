using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DjiRc
{
    /// <summary>Opens the remap window.</summary>
    static class UiCommand
    {
        const int SwHide = 0;

        [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
        [DllImport("kernel32.dll")] static extern uint GetConsoleProcessList(uint[] processes, uint count);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        public static int Run(Config cfg, Options opt)
        {
            HideOwnConsole();
            SetProcessDPIAware();       // sharp text on scaled displays; the window scales its own layout
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new MapperForm(cfg, opt)) Application.Run(form);
            return ExitCode.Ok;
        }

        /// <summary>
        /// Started by double-click, the program gets a console of its own that only clutters the screen.
        /// Started from a terminal the console belongs to that terminal and is left alone.
        /// </summary>
        static void HideOwnConsole()
        {
            var attached = new uint[2];
            if (GetConsoleProcessList(attached, (uint)attached.Length) != 1) return;
            IntPtr window = GetConsoleWindow();
            if (window != IntPtr.Zero) ShowWindow(window, SwHide);
        }
    }
}
