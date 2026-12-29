using System;
using System.Runtime.InteropServices;

namespace Flow.Launcher.Plugin.CiscoVPN
{
    /// <summary>
    /// Makes windows of another program fully transparent while the plugin operates them.
    /// </summary>
    public static class WindowOpacity
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_LAYERED = 0x80000;
        private const uint LWA_ALPHA = 2;
        private const uint RDW_INVALIDATE_ALL = 0x0001 | 0x0080 | 0x0400; // Window, children and frame.

        public static bool IsConcealed(IntPtr window) =>
            (GetWindowLong(window, GWL_EXSTYLE) & WS_EX_LAYERED) != 0 &&
            GetLayeredWindowAttributes(window, out _, out var alpha, out var flags) &&
            (flags & LWA_ALPHA) != 0 && alpha == 0;

        public static void Conceal(IntPtr window)
        {
            SetWindowLong(window, GWL_EXSTYLE, GetWindowLong(window, GWL_EXSTYLE) | WS_EX_LAYERED);
            SetLayeredWindowAttributes(window, 0, 0, LWA_ALPHA);
        }

        /// <summary>
        /// Undoes <see cref="Conceal"/>. Leaves other windows alone.
        /// </summary>
        public static void Reveal(IntPtr window)
        {
            if (!IsConcealed(window))
                return;
            SetLayeredWindowAttributes(window, 0, 255, LWA_ALPHA);
            SetWindowLong(window, GWL_EXSTYLE, GetWindowLong(window, GWL_EXSTYLE) & ~WS_EX_LAYERED);
            RedrawWindow(window, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE_ALL);
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr window, int index, int value);

        [DllImport("user32.dll")]
        private static extern bool GetLayeredWindowAttributes(IntPtr window, out uint colorKey, out byte alpha, out uint flags);

        [DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr window, IntPtr rectangle, IntPtr region, uint flags);
    }
}
