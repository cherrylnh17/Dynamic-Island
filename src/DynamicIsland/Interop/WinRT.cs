using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DynamicIsland.Interop;

/// <summary>
/// Minimal raw WinRT access (no projection assembly needed): activation factories,
/// HSTRING handling, vtable calls and polling of IAsyncOperation&lt;T&gt;.
/// Slot numbers count IUnknown (0-2) and IInspectable (3-5), so the first interface method is slot 6.
/// All methods must be called from a thread where COM/WinRT is initialized (MTA recommended).
/// </summary>
internal static unsafe class WinRT
{
    private static readonly Guid IID_IAsyncInfo = new("00000036-0000-0000-C000-000000000046");

    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern char* WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoInitialize(int initType);

    /// <summary>Initializes the current thread as MTA for WinRT. Safe to call more than once.</summary>
    public static void InitializeThread()
    {
        int hr = RoInitialize(1); // RO_INIT_MULTITHREADED
        // S_OK, S_FALSE (already) and RPC_E_CHANGED_MODE are all fine for our use.
        if (hr < 0 && hr != unchecked((int)0x80010106)) Marshal.ThrowExceptionForHR(hr);
    }

    public static IntPtr GetActivationFactory(string className, Guid iid)
    {
        Check(WindowsCreateString(className, className.Length, out var hs));
        try
        {
            Check(RoGetActivationFactory(hs, ref iid, out var factory));
            return factory;
        }
        finally
        {
            WindowsDeleteString(hs);
        }
    }

    /// <summary>Converts an HSTRING to string and frees it.</summary>
    public static string TakeHString(IntPtr hstring)
    {
        if (hstring == IntPtr.Zero) return "";
        try
        {
            char* p = WindowsGetStringRawBuffer(hstring, out uint len);
            return p == null ? "" : new string(p, 0, (int)len);
        }
        finally
        {
            WindowsDeleteString(hstring);
        }
    }

    public static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    public static void Release(ref IntPtr p)
    {
        if (p != IntPtr.Zero)
        {
            Marshal.Release(p);
            p = IntPtr.Zero;
        }
    }

    private static void** Vtbl(IntPtr obj) => *(void***)obj;

    public static int GetPtr(IntPtr obj, int slot, out IntPtr result)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vtbl(obj)[slot];
        IntPtr r = IntPtr.Zero;
        int hr = fn(obj, &r);
        result = r;
        return hr;
    }

    public static int GetInt32(IntPtr obj, int slot, out int result)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Vtbl(obj)[slot];
        int r = 0;
        int hr = fn(obj, &r);
        result = r;
        return hr;
    }

    public static int GetInt64(IntPtr obj, int slot, out long result)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, long*, int>)Vtbl(obj)[slot];
        long r = 0;
        int hr = fn(obj, &r);
        result = r;
        return hr;
    }

    public static int GetBool(IntPtr obj, int slot, out bool result)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vtbl(obj)[slot];
        byte r = 0;
        int hr = fn(obj, &r);
        result = r != 0;
        return hr;
    }

    public static int CallVoid(IntPtr obj, int slot)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(obj)[slot];
        return fn(obj);
    }

    /// <summary>Reads an HSTRING property getter at <paramref name="slot"/>.</summary>
    public static string GetString(IntPtr obj, int slot)
    {
        int hr = GetPtr(obj, slot, out var hs);
        if (hr < 0) return "";
        return TakeHString(hs);
    }

    /// <summary>
    /// Waits (by polling IAsyncInfo.Status) for an IAsyncOperation&lt;T&gt; whose result is an interface pointer.
    /// Releases <paramref name="operation"/>. Returns the result pointer (caller must Release) or IntPtr.Zero.
    /// </summary>
    public static IntPtr AwaitPtr(IntPtr operation, int timeoutMs, CancellationToken ct = default)
    {
        try
        {
            WaitCompleted(operation, timeoutMs, ct);
            Check(GetPtr(operation, 8, out var result)); // IAsyncOperation<T>.GetResults
            return result;
        }
        finally
        {
            Release(ref operation);
        }
    }

    /// <summary>Same as <see cref="AwaitPtr"/> for IAsyncOperation&lt;bool&gt;.</summary>
    public static bool AwaitBool(IntPtr operation, int timeoutMs, CancellationToken ct = default)
    {
        try
        {
            WaitCompleted(operation, timeoutMs, ct);
            Check(GetBool(operation, 8, out var result));
            return result;
        }
        finally
        {
            Release(ref operation);
        }
    }

    private static void WaitCompleted(IntPtr operation, int timeoutMs, CancellationToken ct)
    {
        if (operation == IntPtr.Zero) throw new InvalidOperationException("Operasi async kosong");
        var iid = IID_IAsyncInfo;
        Check(Marshal.QueryInterface(operation, in iid, out var info));
        try
        {
            var sw = Stopwatch.StartNew();
            int sleep = 1;
            while (true)
            {
                Check(GetInt32(info, 7, out int status)); // IAsyncInfo.Status
                if (status == 1) return;                   // Completed
                if (status == 2) throw new OperationCanceledException();
                if (status == 3)                           // Error
                {
                    GetInt32(info, 8, out int err);        // IAsyncInfo.ErrorCode
                    Marshal.ThrowExceptionForHR(err != 0 ? err : unchecked((int)0x80004005));
                }
                if (ct.IsCancellationRequested || sw.ElapsedMilliseconds > timeoutMs)
                {
                    CallVoid(info, 9);                     // IAsyncInfo.Cancel
                    throw new TimeoutException("Operasi WinRT terlalu lama");
                }
                Thread.Sleep(sleep);
                if (sleep < 20) sleep += 2;
            }
        }
        finally
        {
            Release(ref info);
        }
    }

    /// <summary>WinRT DateTime (100 ns since 1601 UTC) to .NET.</summary>
    public static DateTime FromWinRTDateTime(long universalTime)
    {
        try { return universalTime <= 0 ? DateTime.MinValue : DateTime.FromFileTimeUtc(universalTime); }
        catch { return DateTime.MinValue; }
    }
}
