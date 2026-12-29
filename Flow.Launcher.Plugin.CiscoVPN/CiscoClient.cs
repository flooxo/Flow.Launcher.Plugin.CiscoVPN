using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Flow.Launcher.Plugin.CiscoVPN
{
    /// <summary>
    /// Controls the installed Cisco client. State and disconnect use vpncli.exe. vpncli refuses to connect
    /// while the Cisco window (vpnui.exe) is running, so connecting presses the button in that window.
    /// </summary>
    public class CiscoClient
    {
        public const string Connected = "Connected";
        public const string Disconnected = "Disconnected";

        // Control id of the Connect/Disconnect button in vpnui.exe. The caption is translated, the id is not.
        private const int ConnectButtonId = 1313;
        private const uint BM_CLICK = 0x00F5;
        private const uint GA_ROOT = 2;

        private static readonly string[] ProductNames =
        {
            "Cisco Secure Client",
            "Cisco AnyConnect Secure Mobility Client"
        };

        private readonly string directory;

        public string ProductName { get; }

        private CiscoClient(string directory, string productName)
        {
            this.directory = directory;
            ProductName = productName;
        }

        /// <summary>
        /// Returns the installed client or null.
        /// </summary>
        public static CiscoClient Find()
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return ProductNames
                .Select(name => new CiscoClient(Path.Combine(root, "Cisco", name), name))
                .FirstOrDefault(client => File.Exists(Path.Combine(client.directory, "vpncli.exe")));
        }

        /// <summary>
        /// Returns the current state ("Connected", "Disconnected", "Connecting", ...) or null if unavailable.
        /// </summary>
        public string GetState()
        {
            try
            {
                return ParseState(Execute("state", timeoutMs: 3000));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// vpncli prints several state lines; the last one is current.
        /// </summary>
        public static string ParseState(string output)
        {
            var match = Regex.Matches(output, @">> state:\s*(\w+)").LastOrDefault();
            return match?.Groups[1].Value;
        }

        public bool WaitForState(string expected, TimeSpan timeout)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                if (GetState() == expected)
                    return true;
                if (watch.Elapsed > timeout)
                    return false;
                Thread.Sleep(1000);
            }
        }

        public string Execute(string arguments, int timeoutMs)
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(directory, "vpncli.exe"),
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            // Without input vpncli can't stay in its interactive prompt.
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(timeoutMs))
            {
                process.Kill();
                throw new TimeoutException($"vpncli {arguments} timed out");
            }

            return (stdout.Result + stderr.Result).Trim();
        }

        /// <summary>
        /// Starts the client, or brings up its window if it is already running.
        /// </summary>
        public void ShowWindow() => Launch("");

        private void Launch(string arguments) =>
            Process.Start(new ProcessStartInfo(Path.Combine(directory, "vpnui.exe"), arguments) { UseShellExecute = true })?.Dispose();

        /// <summary>
        /// Presses the Connect button in the Cisco window. In the background, the window stays in the tray; the
        /// button works there as well.
        /// </summary>
        public void PressConnect(TimeSpan timeout, bool inBackground)
        {
            if (!inBackground)
                ShowWindow();
            else if (FindConnectButton() == IntPtr.Zero)
                Launch("-minimized");

            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < timeout)
            {
                // The same button disconnects an active tunnel, so only press it while disconnected.
                // This also covers clients that connect by themselves on start.
                var state = GetState();
                if (state != null && state != Disconnected)
                    return;

                var button = FindConnectButton();
                if (state == Disconnected && button != IntPtr.Zero && IsWindowEnabled(button))
                {
                    PostMessage(button, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                Thread.Sleep(300);
            }

            throw new TimeoutException("The Connect button is not available. Check the Cisco window.");
        }

        /// <summary>
        /// Returns the handle of the button in the main window of vpnui.exe, or zero.
        /// </summary>
        public static IntPtr FindConnectButton()
        {
            var processes = Process.GetProcessesByName("vpnui");
            var ids = processes.Select(p => (uint)p.Id).ToHashSet();
            foreach (var process in processes)
                process.Dispose();

            var button = IntPtr.Zero;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var id);
                if (!ids.Contains(id))
                    return true;

                EnumChildWindows(window, (child, _) =>
                {
                    if (GetDlgCtrlID(child) == ConnectButtonId)
                        button = child;
                    return button == IntPtr.Zero;
                }, IntPtr.Zero);
                return button == IntPtr.Zero;
            }, IntPtr.Zero);
            return button;
        }

        /// <summary>
        /// Returns the main window of vpnui.exe even if it is in the tray, or zero.
        /// </summary>
        public static IntPtr FindMainWindow()
        {
            var button = FindConnectButton();
            return button == IntPtr.Zero ? IntPtr.Zero : GetAncestor(button, GA_ROOT);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        private static extern int GetDlgCtrlID(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    }
}
