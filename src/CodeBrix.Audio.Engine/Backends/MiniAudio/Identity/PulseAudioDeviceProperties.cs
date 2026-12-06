using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CodeBrix.Audio.Engine.Backends.MiniAudio.Identity;

/// <summary>
/// Asks the PulseAudio server (PulseAudio itself, or PipeWire's PulseAudio server) for the properties of its
/// sinks and sources - the hardware identity it keeps for each one (<c>device.bus</c>, <c>device.vendor.id</c>,
/// <c>device.product.id</c>, <c>sysfs.path</c>, <c>alsa.card</c>, and for a Bluetooth device its address) - keyed by
/// the sink or source name, which is
/// what the miniaudio <c>pulseaudio</c> backend reports as a device's operating-system id.
/// </summary>
/// <remarks>
/// <para>
/// miniaudio enumerates through the same client library but keeps only a device's name and description, so the
/// properties are read here with a short-lived client connection of our own: <c>libpulse.so.0</c> is loaded
/// with <see cref="NativeLibrary"/> (the library miniaudio itself loads for this backend, so nothing new is
/// needed on the system) and called through function pointers. No native code of this repository is involved.
/// </para>
/// <para>
/// Best effort throughout: when the library or the server is missing, does not answer within the timeout, or
/// anything else fails, the result is simply empty and the devices' identity stays unknown. Never throws.
/// </para>
/// <para>
/// The structure prefix read here (<see cref="DeviceInfoHead"/>) follows <c>pa_sink_info</c> and
/// <c>pa_source_info</c> (pulse/introspect.h; mirrored as <c>ma_pa_sink_info</c> and <c>ma_pa_source_info</c> in
/// the vendored miniaudio.h), which share their layout up to and including <c>proplist</c>. That part of the
/// client ABI has been unchanged since PulseAudio 0.9.
/// </para>
/// </remarks>
internal static unsafe class PulseAudioDeviceProperties
{
    /// <summary>The properties read for each sink and source.</summary>
    internal static readonly string[] Keys =
    [
        "device.bus",
        "device.vendor.id",
        "device.product.id",
        "sysfs.path",
        "alsa.card",
        "api.alsa.card",
        // Bluetooth: "bluez" (PulseAudio) or "bluez5" (PipeWire), and the device address - PipeWire's own
        // property, or PulseAudio's device.string, which its Bluetooth modules set to the address.
        "device.api",
        "api.bluez5.address",
        "device.string"
    ];

    private static readonly string[] LibraryNames = ["libpulse.so.0", "libpulse.so"];

    private const int ContextNoAutospawn = 1;
    private const int ContextReady = 4;
    private const int ContextFailed = 5;
    private const int ContextTerminated = 6;
    private const int OperationRunning = 0;
    private const uint InvalidIndex = uint.MaxValue;
    private const int ChannelsMax = 32;

    private static readonly Lazy<Api> Library = new(Api.Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The properties of every sink and every source that is not a sink's monitor, keyed by name. Both are empty
    /// when the server cannot be asked.
    /// </summary>
    /// <param name="timeout">How long the whole exchange may take before it is abandoned.</param>
    public static (Dictionary<string, Dictionary<string, string>> Sinks, Dictionary<string, Dictionary<string, string>> Sources)
        Query(TimeSpan timeout)
    {
        var collector = new Collector();
        try
        {
            var api = Library.Value;
            if (api.IsLoaded) QueryWith(api, collector, timeout);
        }
        catch (Exception)
        {
            // Identity is best effort: an unexpected failure leaves it unknown, never breaks enumeration.
        }
        return (collector.Sinks, collector.Sources);
    }

    private static void QueryWith(Api api, Collector collector, TimeSpan timeout)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        var loop = api.MainloopNew();
        if (loop == nint.Zero) return;

        var handle = GCHandle.Alloc(collector);
        try
        {
            nint context;
            fixed (byte* name = "CodeBrix.Audio device identity\0"u8)
            {
                context = api.ContextNew(api.MainloopGetApi(loop), name);
            }
            if (context == nint.Zero) return;

            try
            {
                if (api.ContextConnect(context, null, ContextNoAutospawn, nint.Zero) < 0) return;

                while (true)
                {
                    var state = api.ContextGetState(context);
                    if (state == ContextReady) break;
                    if (state is ContextFailed or ContextTerminated) return;
                    if (!Iterate(api, loop, deadline)) return;
                }

                var userData = GCHandle.ToIntPtr(handle);
                if (!Complete(api, loop, api.ContextGetSinkInfoList(context, &OnSinkInfo, userData), deadline)) return;
                Complete(api, loop, api.ContextGetSourceInfoList(context, &OnSourceInfo, userData), deadline);
            }
            finally
            {
                api.ContextDisconnect(context);
                api.ContextUnref(context);
            }
        }
        finally
        {
            api.MainloopFree(loop);
            handle.Free();
        }
    }

    // Runs the loop until the operation is done; cancels it (so its callback can no longer run) on a timeout.
    private static bool Complete(Api api, nint loop, nint operation, long deadline)
    {
        if (operation == nint.Zero) return false;
        try
        {
            while (api.OperationGetState(operation) == OperationRunning)
            {
                if (!Iterate(api, loop, deadline))
                {
                    api.OperationCancel(operation);
                    return false;
                }
            }
            return true;
        }
        finally
        {
            api.OperationUnref(operation);
        }
    }

    // One pass of the main loop, waiting at most until the deadline; false once the deadline has passed or the
    // loop failed.
    private static bool Iterate(Api api, nint loop, long deadline)
    {
        var remaining = deadline - Stopwatch.GetTimestamp();
        if (remaining <= 0) return false;
        var microseconds = (int)Math.Clamp(remaining * 1_000_000 / Stopwatch.Frequency, 1, 100_000);
        if (api.MainloopPrepare(loop, microseconds) < 0) return false;
        if (api.MainloopPoll(loop) < 0) return false;
        return api.MainloopDispatch(loop) >= 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSinkInfo(nint context, nint info, int eol, nint userData) => Collect(info, eol, userData, false);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSourceInfo(nint context, nint info, int eol, nint userData) => Collect(info, eol, userData, true);

    private static void Collect(nint info, int eol, nint userData, bool isSource)
    {
        // An exception must never cross back into native code.
        try
        {
            if (eol != 0 || info == nint.Zero || userData == nint.Zero) return;
            if (GCHandle.FromIntPtr(userData).Target is not Collector collector) return;

            var head = (DeviceInfoHead*)info;
            // A source that monitors a sink is that sink's output looped back, not the hardware's input.
            if (isSource && head->MonitorIndex != InvalidIndex) return;

            var name = Marshal.PtrToStringUTF8(head->Name);
            if (string.IsNullOrEmpty(name)) return;

            var properties = new Dictionary<string, string>(StringComparer.Ordinal);
            if (head->Proplist != nint.Zero)
            {
                var api = Library.Value;
                foreach (var key in Keys)
                {
                    var value = api.ReadProperty(head->Proplist, key);
                    if (!string.IsNullOrEmpty(value)) properties[key] = value;
                }
            }

            (isSource ? collector.Sources : collector.Sinks)[name] = properties;
        }
        catch (Exception)
        {
            // Best effort: this device's identity stays unknown.
        }
    }

    private sealed class Collector
    {
        public Dictionary<string, Dictionary<string, string>> Sinks { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, string>> Sources { get; } = new(StringComparer.Ordinal);
    }

    /// <summary><c>pa_sample_spec</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SampleSpec
    {
        public int Format;
        public uint Rate;
        public byte Channels;
    }

    /// <summary><c>pa_channel_map</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ChannelMap
    {
        public byte Channels;
        public fixed int Map[ChannelsMax];
    }

    /// <summary><c>pa_cvolume</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ChannelVolume
    {
        public byte Channels;
        public fixed uint Values[ChannelsMax];
    }

    /// <summary>
    /// The leading members of <c>pa_sink_info</c> and <c>pa_source_info</c>, up to <c>proplist</c>. Only a pointer
    /// to the library's own structure is ever read through this, so the members after it do not matter.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceInfoHead
    {
        public nint Name;
        public uint Index;
        public nint Description;
        public SampleSpec SampleSpec;
        public ChannelMap ChannelMap;
        public uint OwnerModule;
        public ChannelVolume Volume;
        public int Mute;
        /// <summary>For a sink its monitor source; for a source the sink it monitors, or PA_INVALID_INDEX.</summary>
        public uint MonitorIndex;
        public nint MonitorName;
        public ulong Latency;
        public nint Driver;
        public int Flags;
        public nint Proplist;
    }

    // The client library's entry points, resolved once per process. IsLoaded is false when the library or any
    // entry point is missing, and then nothing is called.
    private sealed class Api
    {
        public bool IsLoaded { get; private init; }

        public delegate* unmanaged[Cdecl]<nint> MainloopNew;
        public delegate* unmanaged[Cdecl]<nint, nint> MainloopGetApi;
        public delegate* unmanaged[Cdecl]<nint, int, int> MainloopPrepare;
        public delegate* unmanaged[Cdecl]<nint, int> MainloopPoll;
        public delegate* unmanaged[Cdecl]<nint, int> MainloopDispatch;
        public delegate* unmanaged[Cdecl]<nint, void> MainloopFree;
        public delegate* unmanaged[Cdecl]<nint, byte*, nint> ContextNew;
        public delegate* unmanaged[Cdecl]<nint, byte*, int, nint, int> ContextConnect;
        public delegate* unmanaged[Cdecl]<nint, int> ContextGetState;
        public delegate* unmanaged[Cdecl]<nint, void> ContextDisconnect;
        public delegate* unmanaged[Cdecl]<nint, void> ContextUnref;
        public delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, nint, int, nint, void>, nint, nint> ContextGetSinkInfoList;
        public delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, nint, int, nint, void>, nint, nint> ContextGetSourceInfoList;
        public delegate* unmanaged[Cdecl]<nint, int> OperationGetState;
        public delegate* unmanaged[Cdecl]<nint, void> OperationCancel;
        public delegate* unmanaged[Cdecl]<nint, void> OperationUnref;
        public delegate* unmanaged[Cdecl]<nint, byte*, byte*> ProplistGets;

        public string ReadProperty(nint proplist, string key)
        {
            var length = System.Text.Encoding.UTF8.GetByteCount(key);
            Span<byte> utf8 = stackalloc byte[length + 1];
            System.Text.Encoding.UTF8.GetBytes(key, utf8);
            utf8[length] = 0;
            fixed (byte* pKey = utf8)
            {
                var value = ProplistGets(proplist, pKey);
                return value == null ? string.Empty : Marshal.PtrToStringUTF8((nint)value) ?? string.Empty;
            }
        }

        public static Api Load()
        {
            if (!OperatingSystem.IsLinux()) return new Api();

            nint library = nint.Zero;
            foreach (var name in LibraryNames)
            {
                if (NativeLibrary.TryLoad(name, out library)) break;
            }
            if (library == nint.Zero) return new Api();

            // The library stays loaded for the life of the process (miniaudio's pulseaudio backend loads it too).
            nint Get(string name) => NativeLibrary.TryGetExport(library, name, out var address) ? address : nint.Zero;

            var exports = new[]
            {
                Get("pa_mainloop_new"), Get("pa_mainloop_get_api"), Get("pa_mainloop_prepare"), Get("pa_mainloop_poll"),
                Get("pa_mainloop_dispatch"), Get("pa_mainloop_free"), Get("pa_context_new"), Get("pa_context_connect"),
                Get("pa_context_get_state"), Get("pa_context_disconnect"), Get("pa_context_unref"),
                Get("pa_context_get_sink_info_list"), Get("pa_context_get_source_info_list"),
                Get("pa_operation_get_state"), Get("pa_operation_cancel"), Get("pa_operation_unref"),
                Get("pa_proplist_gets")
            };
            if (Array.IndexOf(exports, nint.Zero) >= 0) return new Api();

            return new Api
            {
                IsLoaded = true,
                MainloopNew = (delegate* unmanaged[Cdecl]<nint>)exports[0],
                MainloopGetApi = (delegate* unmanaged[Cdecl]<nint, nint>)exports[1],
                MainloopPrepare = (delegate* unmanaged[Cdecl]<nint, int, int>)exports[2],
                MainloopPoll = (delegate* unmanaged[Cdecl]<nint, int>)exports[3],
                MainloopDispatch = (delegate* unmanaged[Cdecl]<nint, int>)exports[4],
                MainloopFree = (delegate* unmanaged[Cdecl]<nint, void>)exports[5],
                ContextNew = (delegate* unmanaged[Cdecl]<nint, byte*, nint>)exports[6],
                ContextConnect = (delegate* unmanaged[Cdecl]<nint, byte*, int, nint, int>)exports[7],
                ContextGetState = (delegate* unmanaged[Cdecl]<nint, int>)exports[8],
                ContextDisconnect = (delegate* unmanaged[Cdecl]<nint, void>)exports[9],
                ContextUnref = (delegate* unmanaged[Cdecl]<nint, void>)exports[10],
                ContextGetSinkInfoList = (delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, nint, int, nint, void>, nint, nint>)exports[11],
                ContextGetSourceInfoList = (delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, nint, int, nint, void>, nint, nint>)exports[12],
                OperationGetState = (delegate* unmanaged[Cdecl]<nint, int>)exports[13],
                OperationCancel = (delegate* unmanaged[Cdecl]<nint, void>)exports[14],
                OperationUnref = (delegate* unmanaged[Cdecl]<nint, void>)exports[15],
                ProplistGets = (delegate* unmanaged[Cdecl]<nint, byte*, byte*>)exports[16]
            };
        }
    }
}
