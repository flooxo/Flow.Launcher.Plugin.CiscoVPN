using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Flow.Launcher.Plugin.CiscoVPN
{
    /// <summary>
    /// Keeps one password per VPN host in the Windows Credential Manager, where Windows encrypts it for the
    /// current user. The entries are visible in Control Panel > Credential Manager > Windows Credentials.
    /// </summary>
    public static class PasswordStore
    {
        private const int CRED_TYPE_GENERIC = 1;
        private const int CRED_PERSIST_LOCAL_MACHINE = 2; // This computer only, does not roam.
        private const int ERROR_NOT_FOUND = 1168;
        private const int ERROR_CANCELLED = 1223;
        private const int CREDUIWIN_GENERIC = 1;

        private static string Target(string host) => $"Flow.Launcher.Plugin.CiscoVPN:{host}";

        public static bool Exists(string host)
        {
            if (!CredRead(Target(host), CRED_TYPE_GENERIC, 0, out var pointer))
                return false;
            CredFree(pointer);
            return true;
        }

        /// <summary>
        /// Returns the saved password or null.
        /// </summary>
        public static string Read(string host)
        {
            if (!CredRead(Target(host), CRED_TYPE_GENERIC, 0, out var pointer))
                return null;
            try
            {
                var credential = Marshal.PtrToStructure<CREDENTIAL>(pointer);
                return Marshal.PtrToStringUni(credential.CredentialBlob, credential.CredentialBlobSize / 2);
            }
            finally
            {
                CredFree(pointer);
            }
        }

        public static void Save(string host, string user, string password)
        {
            var blob = Marshal.StringToCoTaskMemUni(password);
            try
            {
                var credential = new CREDENTIAL
                {
                    Type = CRED_TYPE_GENERIC,
                    TargetName = Target(host),
                    UserName = user,
                    CredentialBlob = blob,
                    CredentialBlobSize = password.Length * 2,
                    Persist = CRED_PERSIST_LOCAL_MACHINE
                };
                if (!CredWrite(ref credential, 0))
                    throw new Win32Exception();
            }
            finally
            {
                Marshal.ZeroFreeCoTaskMemUnicode(blob);
            }
        }

        public static void Delete(string host)
        {
            if (!CredDelete(Target(host), CRED_TYPE_GENERIC, 0) && Marshal.GetLastWin32Error() != ERROR_NOT_FOUND)
                throw new Win32Exception();
        }

        /// <summary>
        /// Asks for the password in the Windows credential dialog. Returns null if the user cancels.
        /// </summary>
        public static (string User, string Password)? Prompt(string host, string user)
        {
            var input = IntPtr.Zero;
            var inputSize = 0;
            var output = IntPtr.Zero;
            var outputSize = 0;
            try
            {
                if (!string.IsNullOrEmpty(user))
                {
                    // The first call only returns the needed size.
                    CredPackAuthenticationBuffer(0, user, "", IntPtr.Zero, ref inputSize);
                    input = Marshal.AllocCoTaskMem(inputSize);
                    if (!CredPackAuthenticationBuffer(0, user, "", input, ref inputSize))
                        throw new Win32Exception();
                }

                var info = new CREDUI_INFO
                {
                    Size = Marshal.SizeOf<CREDUI_INFO>(),
                    Caption = "Cisco VPN",
                    Message = $"Password for {host}. It is saved in the Windows Credential Manager."
                };
                var package = 0;
                var save = false;
                var error = CredUIPromptForWindowsCredentials(ref info, 0, ref package, input, inputSize,
                    out output, out outputSize, ref save, CREDUIWIN_GENERIC);
                if (error == ERROR_CANCELLED)
                    return null;
                if (error != 0)
                    throw new Win32Exception(error);

                var name = new StringBuilder(514);
                var domain = new StringBuilder(338);
                var password = new StringBuilder(514);
                int nameSize = name.Capacity, domainSize = domain.Capacity, passwordSize = password.Capacity;
                if (!CredUnPackAuthenticationBuffer(0, output, outputSize, name, ref nameSize, domain, ref domainSize, password, ref passwordSize))
                    throw new Win32Exception();

                var result = (name.ToString(), password.ToString());
                password.Clear();
                return result;
            }
            finally
            {
                Marshal.FreeCoTaskMem(input);
                if (output != IntPtr.Zero)
                {
                    Marshal.Copy(new byte[outputSize], 0, output, outputSize);
                    Marshal.FreeCoTaskMem(output);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public int Flags;
            public int Type;
            public string TargetName;
            public string Comment;
            public long LastWritten;
            public int CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist;
            public int AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDUI_INFO
        {
            public int Size;
            public IntPtr Parent;
            public string Message;
            public string Caption;
            public IntPtr Banner;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWrite(ref CREDENTIAL credential, int flags);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDelete(string target, int type, int flags);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);

        [DllImport("credui.dll", EntryPoint = "CredUIPromptForWindowsCredentialsW", CharSet = CharSet.Unicode)]
        private static extern int CredUIPromptForWindowsCredentials(ref CREDUI_INFO info, int authError, ref int package,
            IntPtr input, int inputSize, out IntPtr output, out int outputSize, ref bool save, int flags);

        [DllImport("credui.dll", EntryPoint = "CredPackAuthenticationBufferW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredPackAuthenticationBuffer(int flags, string user, string password, IntPtr buffer, ref int size);

        [DllImport("credui.dll", EntryPoint = "CredUnPackAuthenticationBufferW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredUnPackAuthenticationBuffer(int flags, IntPtr buffer, int size, StringBuilder user, ref int userSize,
            StringBuilder domain, ref int domainSize, StringBuilder password, ref int passwordSize);
    }
}
