using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Flow.Launcher.Plugin.CiscoVPN
{
    /// <summary>
    /// The login window of vpnui.exe. Its fields depend on the VPN server, so it is recognized by having
    /// exactly one password field and an OK button.
    /// </summary>
    public class LoginWindow
    {
        private const int IDOK = 1;
        private const int GWL_STYLE = -16;
        private const int ES_PASSWORD = 0x20;
        private const uint WM_SETTEXT = 0x000C;
        private const uint WM_GETTEXTLENGTH = 0x000E;
        private const uint BM_CLICK = 0x00F5;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        // Password fields of the Wi-Fi and smart card dialogs in vpnui.exe.
        private static readonly int[] OtherPasswordFields = { 1183, 1194, 1256, 1262, 1408 };

        private readonly IntPtr passwordField;
        private readonly IntPtr okButton;
        private readonly List<IntPtr> otherFields;

        public IntPtr Handle { get; }
        public string Title { get; }

        private LoginWindow(IntPtr handle, IntPtr passwordField, IntPtr okButton, List<IntPtr> otherFields)
        {
            Handle = handle;
            Title = GetText(handle);
            this.passwordField = passwordField;
            this.okButton = okButton;
            this.otherFields = otherFields;
        }

        /// <summary>
        /// Returns the open login window or null.
        /// </summary>
        public static LoginWindow Find()
        {
            var processes = Process.GetProcessesByName("vpnui");
            var ids = processes.Select(p => (uint)p.Id).ToHashSet();
            foreach (var process in processes)
                process.Dispose();

            LoginWindow result = null;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var id);
                if (ids.Contains(id) && IsWindowVisible(window))
                    result = TryCreate(window);
                return result == null;
            }, IntPtr.Zero);
            return result;
        }

        private static LoginWindow TryCreate(IntPtr window)
        {
            var passwords = new List<IntPtr>();
            var others = new List<IntPtr>();
            var ok = IntPtr.Zero;

            EnumChildWindows(window, (child, _) =>
            {
                if (!IsWindowVisible(child))
                    return true;

                var className = new StringBuilder(64);
                GetClassName(child, className, className.Capacity);
                var id = GetDlgCtrlID(child);

                if (className.ToString().Equals("Edit", StringComparison.OrdinalIgnoreCase))
                {
                    if ((GetWindowLong(child, GWL_STYLE) & ES_PASSWORD) == 0)
                        others.Add(child);
                    else if (!OtherPasswordFields.Contains(id))
                        passwords.Add(child);
                }
                else if (id == IDOK || IsOkButton(className.ToString(), child))
                {
                    ok = child;
                }
                return true;
            }, IntPtr.Zero);

            return passwords.Count == 1 && ok != IntPtr.Zero
                ? new LoginWindow(window, passwords[0], ok, others)
                : null;
        }

        /// <summary>
        /// Whether the window belongs to this VPN host. Cisco shows the host in the title.
        /// </summary>
        public bool IsFor(string host) => Title.Contains(host, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Enters the password and confirms. Returns false, without confirming, if another field such as the
        /// user name is still empty.
        /// </summary>
        public bool Submit(string password)
        {
            if (SendMessageTimeout(passwordField, WM_SETTEXT, IntPtr.Zero, password, SMTO_ABORTIFHUNG, 3000, out _) == IntPtr.Zero)
                throw new InvalidOperationException("Could not fill in the password");

            if (otherFields.Any(field => GetTextLength(field) == 0))
                return false;

            PostMessage(okButton, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            return true;
        }

        /// <summary>
        /// Cisco creates the buttons of the login window without control ids, so only the caption is left.
        /// </summary>
        private static bool IsOkButton(string className, IntPtr window) =>
            className.Equals("Button", StringComparison.OrdinalIgnoreCase) &&
            GetText(window).Replace("&", "").Trim().Equals("OK", StringComparison.OrdinalIgnoreCase);

        private static string GetText(IntPtr window)
        {
            var text = new StringBuilder(256);
            GetWindowText(window, text, text.Capacity);
            return text.ToString();
        }

        private static int GetTextLength(IntPtr field)
        {
            SendMessageTimeout(field, WM_GETTEXTLENGTH, IntPtr.Zero, null, SMTO_ABORTIFHUNG, 3000, out var length);
            return (int)length;
        }

        private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetDlgCtrlID(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, string lParam,
            uint flags, uint timeout, out IntPtr result);
    }
}
