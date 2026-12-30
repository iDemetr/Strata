using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace CORE.Plugins.Installations;

// Windows ETW controller and TDH property decoding. The consumer is restricted to x64.
internal static class Native
{
    internal static readonly Guid ProcessProvider = new("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716");
    internal static readonly Guid FileProvider = new("edd08927-9cc4-4e65-b970-c2560fb5c289");

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate void RecordCallback(IntPtr record);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate uint BufferCallback(IntPtr logfile);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Wnode
    {
        internal uint Size, Provider;
        internal ulong Context;
        internal long Timestamp;
        internal Guid Guid;
        internal uint Clock, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Properties
    {
        internal Wnode Wnode;
        internal uint BufferSize, MinBuffers, MaxBuffers, MaxFileSize, Mode, Flush, EnableFlags;
        internal int AgeLimit;
        internal uint Buffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealtimeBuffersLost;
        internal IntPtr LoggerThread;
        internal uint FileOffset, NameOffset;
    }

    internal sealed class PropertiesBuffer : IDisposable
    {
        internal IntPtr Pointer { get; private set; }
        internal PropertiesBuffer(string name)
        {
            int offset = Marshal.SizeOf<Properties>();
            int size = offset + (name.Length + 1) * 2 + 2048;
            Pointer = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, Pointer, size);
            var p = new Properties
            {
                Wnode = new Wnode { Size = (uint)size, Clock = 2, Flags = 0x20000 },
                Mode = 0x100,
                NameOffset = (uint)offset
            };
            Marshal.StructureToPtr(p, Pointer, false);
            var chars = (name + "\0").ToCharArray();
            Marshal.Copy(chars, 0, IntPtr.Add(Pointer, offset), chars.Length);
        }
        public void Dispose()
        {
            if (Pointer != IntPtr.Zero) Marshal.FreeHGlobal(Pointer);
            Pointer = IntPtr.Zero;
        }
    }

    // EVENT_TRACE and TRACE_LOGFILE_HEADER are opaque here. Their x64 sizes are
    // 88 and 280 bytes respectively. Neither is used to decode events.
    [StructLayout(LayoutKind.Sequential, Size = 88)]
    internal struct EventTrace { }
    [StructLayout(LayoutKind.Sequential, Size = 280)]
    internal struct TraceHeader { }
    [StructLayout(LayoutKind.Sequential)]
    internal struct LogFile
    {
        internal IntPtr FileName, LoggerName;
        internal long CurrentTime;
        internal uint BuffersRead, ProcessMode;
        internal EventTrace Current;
        internal TraceHeader Header;
        internal IntPtr Buffer;
        internal uint BufferSize, Filled, EventsLost;
        internal IntPtr Record;
        internal uint IsKernel;
        internal IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Descriptor
    {
        internal ushort Id;
        internal byte Version, Channel, Level, Opcode;
        internal ushort Task;
        internal ulong Keyword;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Header
    {
        internal ushort Size, Type, Flags, Property;
        internal uint ThreadId, ProcessId;
        internal long Timestamp;
        internal Guid Provider;
        internal Descriptor Event;
        internal ulong ProcessorTime;
        internal Guid Activity;
        internal ushort Id => Event.Id;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct EventRecord
    {
        internal Header Header;
        internal uint BufferContext;
        internal ushort ExtendedCount, DataLength;
        internal IntPtr Extended, Data, Context;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyDescriptor
    {
        internal ulong Name;
        internal uint Index, Reserved;
    }

    internal static void Check(uint code)
    {
        if (code != 0) throw new Win32Exception(unchecked((int)code));
    }

    internal static void Enable(ulong session, Guid provider, ulong keywords)
    {
        Check(EnableTraceEx2(session, ref provider, 1, 4, keywords, 0, 1000, IntPtr.Zero));
    }

    private static byte[] Property(IntPtr record, string name)
    {
        IntPtr text = Marshal.StringToHGlobalUni(name);
        try
        {
            var desc = new PropertyDescriptor { Name = unchecked((ulong)text.ToInt64()), Index = uint.MaxValue };
            Check(TdhGetPropertySize(record, 0, IntPtr.Zero, 1, ref desc, out uint size));
            if (size == 0 || size > 65536) throw new InvalidOperationException("Invalid ETW property size.");
            IntPtr data = Marshal.AllocHGlobal(checked((int)size));
            try
            {
                Check(TdhGetProperty(record, 0, IntPtr.Zero, 1, ref desc, size, data));
                var bytes = new byte[size];
                Marshal.Copy(data, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    internal static ulong Number(IntPtr record, string name)
    {
        var bytes = Property(record, name);
        return bytes.Length switch
        {
            4 => BitConverter.ToUInt32(bytes, 0),
            8 => BitConverter.ToUInt64(bytes, 0),
            _ => throw new InvalidOperationException("Invalid ETW numeric property.")
        };
    }
    internal static string String(IntPtr record, string name) =>
        Encoding.Unicode.GetString(Property(record, name)).TrimEnd('\0');

    [DllImport("advapi32.dll", EntryPoint = "StartTraceW", CharSet = CharSet.Unicode)]
    internal static extern uint StartTrace(out ulong handle, string name, IntPtr properties);
    [DllImport("advapi32.dll", EntryPoint = "ControlTraceW", CharSet = CharSet.Unicode)]
    internal static extern uint ControlTrace(ulong handle, string name, IntPtr properties, uint control);
    [DllImport("advapi32.dll")]
    private static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint control, byte level,
        ulong any, ulong all, uint timeout, IntPtr parameters);
    [DllImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)]
    internal static extern ulong OpenTrace(IntPtr logfile);
    [DllImport("advapi32.dll")]
    internal static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")]
    internal static extern uint CloseTrace(ulong handle);
    [DllImport("tdh.dll")]
    private static extern uint TdhGetPropertySize(IntPtr record, uint count, IntPtr context,
        uint descriptors, ref PropertyDescriptor descriptor, out uint size);
    [DllImport("tdh.dll")]
    private static extern uint TdhGetProperty(IntPtr record, uint count, IntPtr context,
        uint descriptors, ref PropertyDescriptor descriptor, uint size, IntPtr buffer);
}
