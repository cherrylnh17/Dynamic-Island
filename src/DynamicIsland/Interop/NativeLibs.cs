using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Interop;

// ======================================================================= Config Manager (device names)

internal static class CfgMgr
{
    [StructLayout(LayoutKind.Sequential)]
    public struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
        public DEVPROPKEY(string g, uint p) { fmtid = new Guid(g); pid = p; }
    }

    public static readonly DEVPROPKEY BusReportedDeviceDesc = new("540B947E-8B40-45BC-A8A2-6A0B894CBDA2", 4);
    public static readonly DEVPROPKEY FriendlyName = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
    public static readonly DEVPROPKEY DeviceDesc = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 2);

    private const int CR_SUCCESS = 0;
    private const int CR_BUFFER_SMALL = 0x1A;
    private const uint CM_LOCATE_DEVNODE_PHANTOM = 1;
    private const uint DEVPROP_TYPE_STRING = 0x12;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint propertyType,
        byte[]? buffer, ref uint bufferSize, uint flags);

    public static string? GetString(string instanceId, DEVPROPKEY key)
    {
        try
        {
            if (CM_Locate_DevNodeW(out uint dev, instanceId, CM_LOCATE_DEVNODE_PHANTOM) != CR_SUCCESS) return null;
            uint size = 0;
            int cr = CM_Get_DevNode_PropertyW(dev, ref key, out _, null, ref size, 0);
            if (cr != CR_BUFFER_SMALL || size == 0 || size > 4096) return null;
            var buf = new byte[size];
            cr = CM_Get_DevNode_PropertyW(dev, ref key, out uint type, buf, ref size, 0);
            if (cr != CR_SUCCESS || type != DEVPROP_TYPE_STRING) return null;
            var s = Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0');
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        catch
        {
            return null;
        }
    }
}

// ======================================================================= Bluetooth (classic)

internal static class Bluetooth
{
    [StructLayout(LayoutKind.Sequential)]
    public struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint dwSize;
        public int fReturnAuthenticated;
        public int fReturnRemembered;
        public int fReturnUnknown;
        public int fReturnConnected;
        public int fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEMTIME
    {
        public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct BLUETOOTH_DEVICE_INFO
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        public int fConnected;
        public int fRemembered;
        public int fAuthenticated;
        public SYSTEMTIME stLastSeen;
        public SYSTEMTIME stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    public static extern IntPtr BluetoothFindFirstDevice(ref BLUETOOTH_DEVICE_SEARCH_PARAMS searchParams, ref BLUETOOTH_DEVICE_INFO deviceInfo);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BluetoothFindNextDevice(IntPtr find, ref BLUETOOTH_DEVICE_INFO deviceInfo);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BluetoothFindDeviceClose(IntPtr find);
}

// ======================================================================= PDH (performance counters, language independent)

internal static class Pdh
{
    public const uint PDH_FMT_DOUBLE = 0x00000200;
    public const uint PDH_FMT_NOCAP100 = 0x00008000;
    public const uint PDH_MORE_DATA = 0x800007D2;

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct PDH_FMT_COUNTERVALUE
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double doubleValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern uint PdhAddEnglishCounterW(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", ExactSpelling = true)]
    public static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", ExactSpelling = true)]
    public static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

    [DllImport("pdh.dll", ExactSpelling = true)]
    public static extern uint PdhCloseQuery(IntPtr query);
}

// ======================================================================= NVIDIA NVML (GPU temperature, optional)

internal static class Nvml
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Utilization
    {
        public uint gpu;
        public uint memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Memory
    {
        public ulong total;
        public ulong free;
        public ulong used;
    }

    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
    public static extern int Init();

    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")]
    public static extern int Shutdown();

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")]
    public static extern int DeviceGetCount(out uint count);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    public static extern int DeviceGetHandleByIndex(uint index, out IntPtr device);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
    public static extern int DeviceGetTemperature(IntPtr device, int sensorType, out uint temp);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")]
    public static extern int DeviceGetUtilizationRates(IntPtr device, out Utilization utilization);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")]
    public static extern int DeviceGetMemoryInfo(IntPtr device, out Memory memory);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")]
    public static extern int DeviceGetName(IntPtr device, byte[] name, uint length);
}

// ======================================================================= SQLite (winsqlite3.dll ships with Windows 10+)

internal static class Sqlite
{
    private const string Lib = "winsqlite3.dll";

    public const int SQLITE_OK = 0;
    public const int SQLITE_ROW = 100;
    public const int SQLITE_DONE = 101;
    public const int SQLITE_OPEN_READONLY = 0x00000001;
    public const int SQLITE_OPEN_READWRITE = 0x00000002;
    public const int SQLITE_OPEN_URI = 0x00000040;

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_close_v2(IntPtr db);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_busy_timeout(IntPtr db, int ms);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_step(IntPtr stmt);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern long sqlite3_column_int64(IntPtr stmt, int col);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern int sqlite3_column_bytes(IntPtr stmt, int col);

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)]
    public static extern IntPtr sqlite3_errmsg(IntPtr db);

    public static byte[] Utf8z(string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        Array.Resize(ref b, b.Length + 1);
        return b;
    }

    public static string? ColumnText(IntPtr stmt, int col)
    {
        var p = sqlite3_column_text(stmt, col);
        if (p == IntPtr.Zero) return null;
        int n = sqlite3_column_bytes(stmt, col);
        return Marshal.PtrToStringUTF8(p, n);
    }

    public static byte[] ColumnBlob(IntPtr stmt, int col)
    {
        var p = sqlite3_column_blob(stmt, col);
        int n = sqlite3_column_bytes(stmt, col);
        if (p == IntPtr.Zero || n <= 0) return Array.Empty<byte>();
        var b = new byte[n];
        Marshal.Copy(p, b, 0, n);
        return b;
    }

    public static string ErrorMessage(IntPtr db)
    {
        var p = sqlite3_errmsg(db);
        return p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";
    }
}
