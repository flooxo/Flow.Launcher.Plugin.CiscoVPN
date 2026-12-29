using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Flow.Launcher.Plugin.CiscoVPN
{
    /// <summary>
    /// Keeps Cisco's main window and the login window for a host invisible while the plugin connects. Other
    /// windows, such as certificate warnings, are not touched. Disposing makes both windows visible again.
    /// </summary>
    public sealed class LoginConcealer : IDisposable
    {
        private readonly string host;
        private readonly Thread thread;
        private readonly HashSet<IntPtr> windows = new();
        private readonly bool mainWindowWasOpen;
        private IntPtr mainWindow;
        private readonly Stopwatch sinceFirst = new();
        private volatile bool stopped;
        private const uint WM_CLOSE = 0x0010;

        public LoginConcealer(string host)
        {
            this.host = host;
            mainWindow = CiscoClient.FindMainWindow();
            mainWindowWasOpen = mainWindow != IntPtr.Zero && IsWindowVisible(mainWindow);
            thread = new Thread(Watch) { IsBackground = true, Name = "Cisco login concealer" };
            thread.Start();
        }

        /// <summary>
        /// How long ago the login window appeared, or zero.
        /// </summary>
        public TimeSpan Elapsed => sinceFirst.Elapsed;

        /// <summary>
        /// Stops concealing new windows, so a second login prompt is visible.
        /// </summary>
        public void Stop()
        {
            stopped = true;
            if (Thread.CurrentThread != thread)
                thread.Join();
        }

        /// <summary>
        /// Waits until Cisco moved its main window back to the tray, which it does after connecting.
        /// </summary>
        public void ReturnToTray()
        {
            if (mainWindowWasOpen || mainWindow == IntPtr.Zero)
                return;
            for (var attempt = 0; attempt < 60 && IsWindowVisible(mainWindow); attempt++)
            {
                if (attempt == 30)
                    PostMessage(mainWindow, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                Thread.Sleep(100);
            }
        }

        public void Dispose()
        {
            Stop();
            foreach (var window in windows)
                WindowOpacity.Reveal(window);
            windows.Clear();
        }

        private void Watch()
        {
            var ids = new HashSet<uint>();
            var refresh = Stopwatch.StartNew();
            while (!stopped)
            {
                if (mainWindow == IntPtr.Zero)
                    mainWindow = CiscoClient.FindMainWindow();
                if (mainWindow != IntPtr.Zero && !mainWindowWasOpen && windows.Add(mainWindow))
                    WindowOpacity.Conceal(mainWindow);

                if (ids.Count == 0 || refresh.ElapsedMilliseconds > 500)
                {
                    var processes = Process.GetProcessesByName("vpnui");
                    ids = processes.Select(p => (uint)p.Id).ToHashSet();
                    foreach (var process in processes)
                        process.Dispose();
                    refresh.Restart();
                }

                // Also finds windows that were created but not shown yet, so they usually never become visible.
                EnumWindows((window, _) =>
                {
                    GetWindowThreadProcessId(window, out var id);
                    if (ids.Contains(id) && !windows.Contains(window))
                    {
                        var title = new StringBuilder(256);
                        GetWindowText(window, title, title.Capacity);
                        if (title.ToString().Contains(host, StringComparison.OrdinalIgnoreCase))
                        {
                            WindowOpacity.Conceal(window);
                            windows.Add(window);
                            sinceFirst.Start();
                        }
                    }
                    return !stopped;
                }, IntPtr.Zero);

                Thread.Sleep(5);
            }
        }

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    }
}
