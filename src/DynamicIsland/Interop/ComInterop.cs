using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

// ======================================================================= WMI (root\WMI brightness events)

[ComImport, Guid("4590F811-1D3A-11D0-891F-00AA004B2E24")]
internal class WbemLocatorComObject
{
}

[ComImport, Guid("DC12A687-737F-11CF-884D-00AA004B2E24"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWbemLocator
{
    [PreserveSig]
    int ConnectServer(
        [MarshalAs(UnmanagedType.BStr)] string networkResource,
        [MarshalAs(UnmanagedType.BStr)] string? user,
        [MarshalAs(UnmanagedType.BStr)] string? password,
        [MarshalAs(UnmanagedType.BStr)] string? locale,
        int securityFlags,
        [MarshalAs(UnmanagedType.BStr)] string? authority,
        IntPtr context,
        out IWbemServices services);
}

/// <summary>IWbemServices. Unused methods are placeholders that keep the vtable order intact.</summary>
[ComImport, Guid("9556DC99-828C-11CF-A37E-00AA003240C7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWbemServices
{
    [PreserveSig] int OpenNamespace();
    [PreserveSig] int CancelAsyncCall();
    [PreserveSig] int QueryObjectSink();
    [PreserveSig] int GetObject();
    [PreserveSig] int GetObjectAsync();
    [PreserveSig] int PutClass();
    [PreserveSig] int PutClassAsync();
    [PreserveSig] int DeleteClass();
    [PreserveSig] int DeleteClassAsync();
    [PreserveSig] int CreateClassEnum();
    [PreserveSig] int CreateClassEnumAsync();
    [PreserveSig] int PutInstance();
    [PreserveSig] int PutInstanceAsync();
    [PreserveSig] int DeleteInstance();
    [PreserveSig] int DeleteInstanceAsync();
    [PreserveSig] int CreateInstanceEnum();
    [PreserveSig] int CreateInstanceEnumAsync();

    [PreserveSig]
    int ExecQuery([MarshalAs(UnmanagedType.BStr)] string queryLanguage, [MarshalAs(UnmanagedType.BStr)] string query,
        int flags, IntPtr context, out IEnumWbemClassObject enumerator);

    [PreserveSig] int ExecQueryAsync();

    [PreserveSig]
    int ExecNotificationQuery([MarshalAs(UnmanagedType.BStr)] string queryLanguage, [MarshalAs(UnmanagedType.BStr)] string query,
        int flags, IntPtr context, out IEnumWbemClassObject enumerator);

    [PreserveSig] int ExecNotificationQueryAsync();
    [PreserveSig] int ExecMethod();
    [PreserveSig] int ExecMethodAsync();
}

[ComImport, Guid("027947E1-D731-11CE-A357-000000000001"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IEnumWbemClassObject
{
    [PreserveSig] int Reset();
    [PreserveSig] int Next(int timeout, uint count, out IWbemClassObject obj, out uint returned);
    [PreserveSig] int NextAsync();
    [PreserveSig] int Clone();
    [PreserveSig] int Skip(int timeout, uint count);
}

[ComImport, Guid("DC12A681-737F-11CF-884D-00AA004B2E24"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWbemClassObject
{
    [PreserveSig] int GetQualifierSet();

    [PreserveSig]
    int Get([MarshalAs(UnmanagedType.LPWStr)] string name, int flags,
        [MarshalAs(UnmanagedType.Struct)] out object? value, out int type, out int flavor);
}

internal static class Wmi
{
    public const int WBEM_FLAG_RETURN_IMMEDIATELY = 0x10;
    public const int WBEM_FLAG_FORWARD_ONLY = 0x20;
    public const int WBEM_INFINITE = -1;
    public const int WBEM_S_TIMEDOUT = 0x40004;

    [DllImport("ole32.dll")]
    private static extern int CoSetProxyBlanket(IntPtr proxy, uint authnSvc, uint authzSvc, IntPtr serverPrincName,
        uint authnLevel, uint impLevel, IntPtr authInfo, uint capabilities);

    /// <summary>Sets impersonation on a WMI proxy (required by most providers).</summary>
    public static void SetBlanket<TInterface>(object rcw)
    {
        IntPtr p = IntPtr.Zero;
        try
        {
            p = Marshal.GetComInterfaceForObject(rcw, typeof(TInterface));
            // RPC_C_AUTHN_WINNT=10, RPC_C_AUTHZ_NONE=0, RPC_C_AUTHN_LEVEL_CALL=3, RPC_C_IMP_LEVEL_IMPERSONATE=3, EOAC_NONE=0
            CoSetProxyBlanket(p, 10, 0, IntPtr.Zero, 3, 3, IntPtr.Zero, 0);
        }
        catch
        {
            // In-process objects reject blankets; that's fine.
        }
        finally
        {
            if (p != IntPtr.Zero) Marshal.Release(p);
        }
    }
}

// ======================================================================= Network List Manager

[ComImport, Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
internal class NetworkListManagerComObject
{
}

[ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface INetworkListManager
{
    [PreserveSig] int GetNetworks(int flags, out IEnumNetworks networks);
    [PreserveSig] int GetNetwork(Guid networkId, out INetwork network);
    [PreserveSig] int GetNetworkConnections(out IEnumNetworkConnections connections);
    [PreserveSig] int GetNetworkConnection(Guid connectionId, out INetworkConnection connection);
    [PreserveSig] int get_IsConnectedToInternet(out short isConnected);
    [PreserveSig] int get_IsConnected(out short isConnected);
    [PreserveSig] int GetConnectivity(out int connectivity);
}

[ComImport, Guid("DCB00003-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IEnumNetworks
{
    [PreserveSig] int get__NewEnum(out IntPtr enumVariant);
    [PreserveSig] int Next(uint celt, out INetwork network, out uint fetched);
    [PreserveSig] int Skip(uint celt);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out IEnumNetworks clone);
}

[ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface INetwork
{
    [PreserveSig] int GetName([MarshalAs(UnmanagedType.BStr)] out string name);
    [PreserveSig] int SetName([MarshalAs(UnmanagedType.BStr)] string name);
    [PreserveSig] int GetDescription([MarshalAs(UnmanagedType.BStr)] out string description);
    [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.BStr)] string description);
    [PreserveSig] int GetNetworkId(out Guid networkId);
    [PreserveSig] int GetDomainType(out int domainType);
    [PreserveSig] int GetNetworkConnections(out IEnumNetworkConnections connections);
    [PreserveSig] int GetTimeCreatedAndConnected(out uint lowCreated, out uint highCreated, out uint lowConnected, out uint highConnected);
    [PreserveSig] int get_IsConnectedToInternet(out short isConnected);
    [PreserveSig] int get_IsConnected(out short isConnected);
    [PreserveSig] int GetConnectivity(out int connectivity);
    [PreserveSig] int GetCategory(out int category);
    [PreserveSig] int SetCategory(int category);
}

[ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IEnumNetworkConnections
{
    [PreserveSig] int get__NewEnum(out IntPtr enumVariant);
    [PreserveSig] int Next(uint celt, out INetworkConnection connection, out uint fetched);
    [PreserveSig] int Skip(uint celt);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out IEnumNetworkConnections clone);
}

[ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface INetworkConnection
{
    [PreserveSig] int GetNetwork(out INetwork network);
    [PreserveSig] int get_IsConnectedToInternet(out short isConnected);
    [PreserveSig] int get_IsConnected(out short isConnected);
    [PreserveSig] int GetConnectivity(out int connectivity);
    [PreserveSig] int GetConnectionId(out Guid connectionId);
    [PreserveSig] int GetAdapterId(out Guid adapterId);
    [PreserveSig] int GetDomainType(out int domainType);
}

internal static class Nlm
{
    public const int NLM_CONNECTIVITY_IPV4_INTERNET = 0x40;
    public const int NLM_CONNECTIVITY_IPV6_INTERNET = 0x400;
    public const int NLM_ENUM_NETWORK_CONNECTED = 0x01;
}
