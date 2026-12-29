using System.Runtime.InteropServices;

namespace DiscordEmbedBuilder.Core;

internal static class ExtensionPaths
{
    private const uint GetModuleHandleExFlagFromAddress = 0x00000004;
    private const uint GetModuleHandleExFlagUnchangedRefcount = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct DlInfo
    {
        public IntPtr dli_fname;
        public IntPtr dli_fbase;
        public IntPtr dli_sname;
        public IntPtr dli_saddr;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetModuleHandleExW(uint dwFlags, IntPtr lpModuleName, out IntPtr phModule);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetModuleFileNameW(IntPtr hModule, [Out] char[] lpFilename, uint nSize);

    [DllImport("libc.so.6", EntryPoint = "dladdr")]
    private static extern int DlAddrLibc(IntPtr addr, out DlInfo info);

    [DllImport("libdl.so.2", EntryPoint = "dladdr")]
    private static extern int DlAddrLibdl(IntPtr addr, out DlInfo info);

    private static readonly Lazy<string> ResolvedDirectory = new(ResolveLibraryDirectory);

    public static string BaseDirectory => ResolvedDirectory.Value;

    public static string DataDirectory => Path.Combine(BaseDirectory, "DiscordEmbedBuilder");

    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

    private static string ResolveLibraryDirectory()
    {
        string? nativeDir = OperatingSystem.IsWindows()
            ? TryResolveWindowsDirectory()
            : (OperatingSystem.IsLinux() ? TryResolveLinuxDirectory() : null);

        if (!string.IsNullOrWhiteSpace(nativeDir) && Directory.Exists(nativeDir))
        {
            return nativeDir;
        }

        string appBase = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(appBase) && Directory.Exists(appBase))
        {
            return appBase.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        return Directory.GetCurrentDirectory();
    }

    private static string? TryResolveWindowsDirectory()
    {
        try
        {
            IntPtr probe = NativeEntry.GetNativeSymbolProbeAddress();
            if (probe == IntPtr.Zero) return null;

            if (!GetModuleHandleExW(GetModuleHandleExFlagFromAddress | GetModuleHandleExFlagUnchangedRefcount, probe, out IntPtr module) || module == IntPtr.Zero)
            {
                return null;
            }

            char[] buffer = new char[1024];
            uint len = GetModuleFileNameW(module, buffer, (uint)buffer.Length);
            if (len == 0 || len >= buffer.Length) return null;

            string fullPath = new string(buffer, 0, (int)len);
            return Path.GetDirectoryName(Path.GetFullPath(fullPath));
        }
        catch
        {
            return null;
        }
    }

    private static string? TryResolveLinuxDirectory()
    {
        IntPtr probe = NativeEntry.GetNativeSymbolProbeAddress();
        if (probe == IntPtr.Zero) return null;

        try
        {
            if (DlAddrLibc(probe, out DlInfo info) != 0 && info.dli_fname != IntPtr.Zero)
            {
                string? path = Marshal.PtrToStringUTF8(info.dli_fname);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    return Path.GetDirectoryName(Path.GetFullPath(path));
                }
            }
        }
        catch
        {
        }

        try
        {
            if (DlAddrLibdl(probe, out DlInfo info) != 0 && info.dli_fname != IntPtr.Zero)
            {
                string? path = Marshal.PtrToStringUTF8(info.dli_fname);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    return Path.GetDirectoryName(Path.GetFullPath(path));
                }
            }
        }
        catch
        {
        }

        return null;
    }
}
