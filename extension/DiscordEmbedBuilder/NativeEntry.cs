using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using DiscordEmbedBuilder.Core;

namespace DiscordEmbedBuilder;

public static unsafe class NativeEntry
{
    public const string ExtensionVersion = "2.0.0";

    internal static IntPtr GetNativeSymbolProbeAddress()
    {
        delegate* unmanaged[Cdecl]<byte*, int, void> fn = &RVExtensionVersion;
        return (IntPtr)fn;
    }

    [UnmanagedCallersOnly(EntryPoint = "RVExtensionVersion", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void RVExtensionVersion(byte* output, int outputSize)
    {
        WriteUtf8Output(output, outputSize, ExtensionVersion);
    }

    [UnmanagedCallersOnly(EntryPoint = "RVExtensionRegisterCallback", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void RVExtensionRegisterCallback(delegate* unmanaged[Cdecl]<byte*, byte*, byte*, int> callbackProc)
    {
        try
        {
            if (callbackProc == null)
            {
                ExtensionRuntime.Instance.RegisterCallback(null);
                return;
            }

            IntPtr fnPtr = (IntPtr)callbackProc;
            ExtensionRuntime.Instance.RegisterCallback((name, func, data) =>
            {
                IntPtr pName = IntPtr.Zero;
                IntPtr pFunc = IntPtr.Zero;
                IntPtr pData = IntPtr.Zero;
                try
                {
                    pName = Marshal.StringToCoTaskMemUTF8(name ?? string.Empty);
                    pFunc = Marshal.StringToCoTaskMemUTF8(func ?? string.Empty);
                    pData = Marshal.StringToCoTaskMemUTF8(data ?? string.Empty);
                    var cb = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, int>)fnPtr;
                    return cb((byte*)pName, (byte*)pFunc, (byte*)pData);
                }
                finally
                {
                    if (pData != IntPtr.Zero) Marshal.FreeCoTaskMem(pData);
                    if (pFunc != IntPtr.Zero) Marshal.FreeCoTaskMem(pFunc);
                    if (pName != IntPtr.Zero) Marshal.FreeCoTaskMem(pName);
                }
            });
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error("Failed to register Arma extension callback.", ex);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "RVExtension", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void RVExtension(byte* output, int outputSize, byte* function)
    {
        try
        {
            string input = function != null ? (Marshal.PtrToStringUTF8((IntPtr)function) ?? string.Empty) : string.Empty;
            string reply = ExtensionRuntime.Instance.HandleCommand(input);
            WriteUtf8Output(output, outputSize, reply);
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error("Unhandled exception in RVExtension.", ex);
            WriteUtf8Output(output, outputSize, "ERROR");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "RVExtensionArgs", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int RVExtensionArgs(byte* output, int outputSize, byte* function, byte** argv, int argc)
    {
        try
        {
            string fnName = function != null ? (Marshal.PtrToStringUTF8((IntPtr)function) ?? string.Empty) : string.Empty;
            string[] rawArgs = ReadNativeStringArray(argv, argc);
            string reply = ExtensionRuntime.Instance.HandleCommandArgs(fnName, rawArgs, out int code);
            WriteUtf8Output(output, outputSize, reply);
            return code;
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error("Unhandled exception in RVExtensionArgs.", ex);
            WriteUtf8Output(output, outputSize, "ERROR");
            return 500;
        }
    }

    private static string[] ReadNativeStringArray(byte** argv, int argc)
    {
        if (argv == null || argc <= 0)
        {
            return Array.Empty<string>();
        }

        int safeCount = Math.Min(argc, 64);
        var result = new string[safeCount];
        for (int i = 0; i < safeCount; i++)
        {
            byte* ptr = argv[i];
            result[i] = ptr != null ? (Marshal.PtrToStringUTF8((IntPtr)ptr) ?? string.Empty) : string.Empty;
        }
        return result;
    }

    internal static void WriteUtf8Output(byte* output, int outputSize, string text)
    {
        if (output == null || outputSize <= 0)
        {
            return;
        }

        if (outputSize == 1 || string.IsNullOrEmpty(text))
        {
            output[0] = 0;
            return;
        }

        int maxBytes = outputSize - 1;
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int copyLen = Math.Min(utf8.Length, maxBytes);

        if (copyLen < utf8.Length)
        {
            while (copyLen > 0 && (utf8[copyLen] & 0xC0) == 0x80)
            {
                copyLen--;
            }
        }

        if (copyLen > 0)
        {
            Marshal.Copy(utf8, 0, (IntPtr)output, copyLen);
        }
        output[copyLen] = 0;
    }
}
