using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

/// <summary>Minimal WinRT HSTRING marshalling via combase.dll.</summary>
internal static partial class HString
{
    /// <summary>Creates an HSTRING. An empty value yields the null HSTRING, which WinRT treats as "".</summary>
    public static IntPtr Create(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return IntPtr.Zero;

        Marshal.ThrowExceptionForHR(WindowsCreateString(value, (uint)value.Length, out var handle));
        return handle;
    }

    public static void Free(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
            WindowsDeleteString(handle);
    }

    /// <summary>Reads and releases an HSTRING returned by a COM call.</summary>
    public static unsafe string? ReadAndFree(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var buffer = WindowsGetStringRawBuffer(handle, out var length);
            return buffer == null ? null : new string(buffer, 0, (int)length);
        }
        finally
        {
            WindowsDeleteString(handle);
        }
    }

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string sourceString, uint length, out IntPtr handle);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(IntPtr handle);

    [LibraryImport("combase.dll")]
    private static unsafe partial char* WindowsGetStringRawBuffer(IntPtr handle, out uint length);
}
