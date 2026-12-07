using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

[SupportedOSPlatform("windows")]
internal static class WindowsCredentialStore
{
    private const uint Generic = 1;
    private const uint LocalMachine = 2;
    private const uint MaxBlobBytes = 2560;
    private const int NotFound = 1168;

    public static string? Read(string target)
    {
        if (!CredRead(target, Generic, 0, out var pointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == NotFound)
            {
                return null;
            }

            throw new Win32Exception(error);
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.BlobSize is 0 or > MaxBlobBytes || credential.BlobSize % sizeof(char) != 0 ||
                credential.Blob == IntPtr.Zero)
            {
                throw new InvalidOperationException("The stored credential has an invalid format.");
            }

            return Marshal.PtrToStringUni(credential.Blob, (int)(credential.BlobSize / sizeof(char)));
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public static void Save(string target, string value)
    {
        var bytes = checked((uint)value.Length * sizeof(char));
        if (bytes is 0 or > MaxBlobBytes)
        {
            throw new InvalidOperationException("The credential has an invalid length.");
        }

        var blob = Marshal.StringToCoTaskMemUni(value);
        try
        {
            var credential = new Credential
            {
                Type = Generic,
                TargetName = target,
                BlobSize = bytes,
                Blob = blob,
                Persist = LocalMachine
            };
            if (!CredWrite(ref credential, 0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(blob);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public IntPtr Comment;
        public FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern void CredFree(IntPtr credential);
}
