using System.ComponentModel;

namespace CORE.Plugins.Installations;

internal interface IInstallerTraceApi
{
    void EnsureSupported() { }
    uint StartTrace(out ulong handle, string name, IntPtr properties);
    void Enable(ulong handle, Guid provider, ulong keywords);
    ulong OpenTrace(IntPtr logfile);
    uint ProcessTrace(ulong handle);
    uint ControlTrace(ulong handle, string name, IntPtr properties, uint control);
    uint CloseTrace(ulong handle);
    ulong Number(IntPtr record, string name);
    string String(IntPtr record, string name);
}

internal sealed class WindowsInstallerTraceApi : IInstallerTraceApi
{
    public void EnsureSupported()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            throw new NotSupportedException("ETW tracking requires 64-bit Windows.");
    }

    public uint StartTrace(out ulong handle, string name, IntPtr properties) =>
        Native.StartTrace(out handle, name, properties);
    public void Enable(ulong handle, Guid provider, ulong keywords) => Native.Enable(handle, provider, keywords);
    public ulong OpenTrace(IntPtr logfile)
    {
        ulong handle = Native.OpenTrace(logfile);
        if (handle == ulong.MaxValue) throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        return handle;
    }
    public uint ProcessTrace(ulong handle) => Native.ProcessTrace(new[] { handle }, 1, IntPtr.Zero, IntPtr.Zero);
    public uint ControlTrace(ulong handle, string name, IntPtr properties, uint control) =>
        Native.ControlTrace(handle, name, properties, control);
    public uint CloseTrace(ulong handle) => Native.CloseTrace(handle);
    public ulong Number(IntPtr record, string name) => Native.Number(record, name);
    public string String(IntPtr record, string name) => Native.String(record, name);
}
