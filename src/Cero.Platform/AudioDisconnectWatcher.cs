using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;

namespace Cero.Platform;

/// <summary>
/// Watches Windows Core Audio for default render endpoint disconnects (unplug, Bluetooth off, disable)
/// using a Native AOT-safe IMMNotificationClient COM vtable. Ignores plugging devices in.
/// </summary>
public sealed unsafe class AudioDisconnectWatcher : IDisposable
{
    private const long DebounceTicks = 200 * TimeSpan.TicksPerMillisecond;

    private static readonly IntPtr* NotificationVtable = AllocateVtable();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeClient
    {
        public IntPtr* Vtable;
        public IntPtr WatcherHandle;
        public int RefCount;
    }

    private readonly Lock _gate = new();
    private readonly Action _onDisconnected;
    private IntPtr _enumeratorPtr;
    private NativeClient* _clientPtr;
    private string? _activeDefaultRenderId;
    private long _lastNotifyUtcTicks;
    private bool _enabled;
    private bool _disposed;

    public AudioDisconnectWatcher(Action onDisconnected)
    {
        _onDisconnected = onDisconnected ?? throw new ArgumentNullException(nameof(onDisconnected));
    }

    public void SetEnabled(bool enabled)
    {
        IntPtr enumToRelease = IntPtr.Zero;
        NativeClient* clientToRelease = null;

        lock (_gate)
        {
            if (_disposed || _enabled == enabled)
                return;

            _enabled = enabled;
            if (enabled)
            {
                StartLocked();
                return;
            }

            DetachLocked(out enumToRelease, out clientToRelease);
        }

        // Unregister outside _gate so an in-flight Core Audio callback cannot deadlock on _gate.
        CleanupDetached(enumToRelease, clientToRelease);
    }

    private void StartLocked()
    {
        IntPtr enumPtr = IntPtr.Zero;
        NativeClient* client = null;
        try
        {
            Guid clsid = AudioDeviceNative.ClsidMMDeviceEnumerator;
            Guid iid = AudioDeviceNative.IidIMMDeviceEnumerator;
            int hr = AudioDeviceNative.CoCreateInstance(in clsid, IntPtr.Zero, AudioDeviceNative.ClsCtxAll, in iid, out enumPtr);
            if (hr < 0 || enumPtr == IntPtr.Zero)
            {
                AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), $"CoCreateInstance(MMDeviceEnumerator) failed (HRESULT 0x{hr:X8}).");
                _enabled = false;
                return;
            }

            _activeDefaultRenderId = TryGetDefaultRenderDeviceId(enumPtr);

            GCHandle gcHandle = GCHandle.Alloc(this, GCHandleType.Normal);
            client = (NativeClient*)NativeMemory.Alloc((nuint)sizeof(NativeClient));
            client->Vtable = NotificationVtable;
            client->WatcherHandle = GCHandle.ToIntPtr(gcHandle);
            client->RefCount = 1;

            IntPtr* vtable = *(IntPtr**)enumPtr;
            var register = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtable[AudioDeviceNative.EnumRegisterCallbackSlot];
            int regHr = register(enumPtr, (IntPtr)client);
            if (regHr < 0)
            {
                AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), $"RegisterEndpointNotificationCallback failed (HRESULT 0x{regHr:X8}).");
                ReleaseClient(client);
                client = null;
                Marshal.Release(enumPtr);
                enumPtr = IntPtr.Zero;
                _enabled = false;
                return;
            }

            _enumeratorPtr = enumPtr;
            _clientPtr = client;
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), "Failed to start audio disconnect watcher", ex);
            if (client is not null)
                ReleaseClient(client);
            if (enumPtr != IntPtr.Zero)
                Marshal.Release(enumPtr);
            _enabled = false;
        }
    }

    private void DetachLocked(out IntPtr enumPtr, out NativeClient* client)
    {
        enumPtr = _enumeratorPtr;
        client = _clientPtr;
        _enumeratorPtr = IntPtr.Zero;
        _clientPtr = null;
        _activeDefaultRenderId = null;
    }

    private static void CleanupDetached(IntPtr enumPtr, NativeClient* client)
    {
        if (enumPtr != IntPtr.Zero && client is not null)
        {
            try
            {
                IntPtr* vtable = *(IntPtr**)enumPtr;
                var unregister = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtable[AudioDeviceNative.EnumUnregisterCallbackSlot];
                _ = unregister(enumPtr, (IntPtr)client);
            }
            catch (Exception ex)
            {
                AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), "UnregisterEndpointNotificationCallback failed", ex);
            }
        }

        if (client is not null)
            ReleaseClient(client);

        if (enumPtr != IntPtr.Zero)
            Marshal.Release(enumPtr);
    }

    private void HandleDeviceStateChanged(string? deviceId, uint newState)
    {
        bool shouldNotify = false;
        lock (_gate)
        {
            if (!_enabled || _disposed || string.IsNullOrEmpty(deviceId))
                return;

            bool disconnected = (newState & (AudioDeviceNative.DeviceStateUnplugged |
                                            AudioDeviceNative.DeviceStateNotPresent |
                                            AudioDeviceNative.DeviceStateDisabled)) != 0;
            if (disconnected && string.Equals(deviceId, _activeDefaultRenderId, StringComparison.OrdinalIgnoreCase))
                shouldNotify = TryConsumeDebounceLocked();
        }

        if (shouldNotify)
            _onDisconnected();
    }

    private void HandleDefaultDeviceChanged(int flow, int role, string? newDefaultId)
    {
        if (flow != AudioDeviceNative.EDataFlowRender || role != AudioDeviceNative.ERoleConsole)
            return;

        bool shouldNotify = false;
        lock (_gate)
        {
            if (!_enabled || _disposed)
                return;

            string? previousId = _activeDefaultRenderId;
            _activeDefaultRenderId = newDefaultId;

            if (string.IsNullOrEmpty(previousId) || string.Equals(previousId, newDefaultId, StringComparison.OrdinalIgnoreCase))
                return;

            // Only pause if the previous active endpoint went away (not when plugging new headphones in).
            if (string.IsNullOrEmpty(newDefaultId))
            {
                shouldNotify = TryConsumeDebounceLocked();
            }
            else if (_enumeratorPtr != IntPtr.Zero &&
                     TryGetDeviceState(_enumeratorPtr, previousId, out uint prevState) &&
                     prevState != AudioDeviceNative.DeviceStateActive)
            {
                shouldNotify = TryConsumeDebounceLocked();
            }
        }

        if (shouldNotify)
            _onDisconnected();
    }

    private bool TryConsumeDebounceLocked()
    {
        long now = DateTime.UtcNow.Ticks;
        if (now - _lastNotifyUtcTicks < DebounceTicks)
            return false;

        _lastNotifyUtcTicks = now;
        return true;
    }

    private static string? TryGetDefaultRenderDeviceId(IntPtr enumPtr)
    {
        IntPtr devicePtr = IntPtr.Zero;
        IntPtr idPtr = IntPtr.Zero;
        try
        {
            IntPtr* vtable = *(IntPtr**)enumPtr;
            var getDefault = (delegate* unmanaged[Stdcall]<IntPtr, int, int, out IntPtr, int>)vtable[AudioDeviceNative.EnumGetDefaultAudioEndpointSlot];
            if (getDefault(enumPtr, AudioDeviceNative.EDataFlowRender, AudioDeviceNative.ERoleConsole, out devicePtr) < 0 ||
                devicePtr == IntPtr.Zero)
            {
                return null;
            }

            IntPtr* devVtable = *(IntPtr**)devicePtr;
            var getId = (delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)devVtable[AudioDeviceNative.DeviceGetIdSlot];
            if (getId(devicePtr, out idPtr) < 0 || idPtr == IntPtr.Zero)
                return null;

            return Marshal.PtrToStringUni(idPtr);
        }
        finally
        {
            if (idPtr != IntPtr.Zero) AudioDeviceNative.CoTaskMemFree(idPtr);
            if (devicePtr != IntPtr.Zero) Marshal.Release(devicePtr);
        }
    }

    private static bool TryGetDeviceState(IntPtr enumPtr, string deviceId, out uint state)
    {
        state = 0;
        IntPtr devicePtr = IntPtr.Zero;
        try
        {
            fixed (char* idChars = deviceId)
            {
                IntPtr* vtable = *(IntPtr**)enumPtr;
                var getDevice = (delegate* unmanaged[Stdcall]<IntPtr, char*, out IntPtr, int>)vtable[AudioDeviceNative.EnumGetDeviceSlot];
                if (getDevice(enumPtr, idChars, out devicePtr) < 0 || devicePtr == IntPtr.Zero)
                    return false;
            }

            IntPtr* devVtable = *(IntPtr**)devicePtr;
            var getState = (delegate* unmanaged[Stdcall]<IntPtr, out uint, int>)devVtable[AudioDeviceNative.DeviceGetStateSlot];
            return getState(devicePtr, out state) >= 0;
        }
        finally
        {
            if (devicePtr != IntPtr.Zero) Marshal.Release(devicePtr);
        }
    }

    public void Dispose()
    {
        IntPtr enumToRelease;
        NativeClient* clientToRelease;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _enabled = false;
            DetachLocked(out enumToRelease, out clientToRelease);
        }

        CleanupDetached(enumToRelease, clientToRelease);
    }

    private static IntPtr* AllocateVtable()
    {
        IntPtr* table = (IntPtr*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(AudioDisconnectWatcher), 8 * sizeof(IntPtr));
        table[0] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, Guid*, IntPtr*, int>)&QueryInterface;
        table[1] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, uint>)&AddRef;
        table[2] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, uint>)&Release;
        table[3] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, char*, uint, int>)&OnDeviceStateChanged;
        table[4] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, char*, int>)&OnDeviceAdded;
        table[5] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, char*, int>)&OnDeviceRemoved;
        table[6] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, int, int, char*, int>)&OnDefaultDeviceChanged;
        table[7] = (IntPtr)(delegate* unmanaged[Stdcall]<NativeClient*, char*, IntPtr, int>)&OnPropertyValueChanged;
        return table;
    }

    private static void ReleaseClient(NativeClient* client) => _ = ReleaseCore(client);

    private static uint AddRefCore(NativeClient* self) =>
        (uint)Interlocked.Increment(ref self->RefCount);

    private static uint ReleaseCore(NativeClient* self)
    {
        int remaining = Interlocked.Decrement(ref self->RefCount);
        if (remaining == 0)
        {
            IntPtr handlePtr = Interlocked.Exchange(ref self->WatcherHandle, IntPtr.Zero);
            if (handlePtr != IntPtr.Zero)
                GCHandle.FromIntPtr(handlePtr).Free();

            NativeMemory.Free(self);
        }

        return (uint)Math.Max(0, remaining);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(NativeClient* self, Guid* riid, IntPtr* ppv)
    {
        if (ppv is null)
            return AudioDeviceNative.ENoInterface;

        if (riid is not null && (*riid == AudioDeviceNative.IidIUnknown || *riid == AudioDeviceNative.IidIMMNotificationClient))
        {
            _ = AddRefCore(self);
            *ppv = (IntPtr)self;
            return AudioDeviceNative.SOk;
        }

        *ppv = IntPtr.Zero;
        return AudioDeviceNative.ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(NativeClient* self) => AddRefCore(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(NativeClient* self) => ReleaseCore(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnDeviceStateChanged(NativeClient* self, char* pwstrDeviceId, uint dwNewState)
    {
        try
        {
            if (self->WatcherHandle != IntPtr.Zero &&
                GCHandle.FromIntPtr(self->WatcherHandle).Target is AudioDisconnectWatcher watcher)
            {
                watcher.HandleDeviceStateChanged(pwstrDeviceId is null ? null : new string(pwstrDeviceId), dwNewState);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), "OnDeviceStateChanged callback failed", ex);
        }

        return AudioDeviceNative.SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnDeviceAdded(NativeClient* self, char* pwstrDeviceId) => AudioDeviceNative.SOk;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnDeviceRemoved(NativeClient* self, char* pwstrDeviceId) => AudioDeviceNative.SOk;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnDefaultDeviceChanged(NativeClient* self, int flow, int role, char* pwstrDefaultDeviceId)
    {
        try
        {
            if (self->WatcherHandle != IntPtr.Zero &&
                GCHandle.FromIntPtr(self->WatcherHandle).Target is AudioDisconnectWatcher watcher)
            {
                watcher.HandleDefaultDeviceChanged(flow, role, pwstrDefaultDeviceId is null ? null : new string(pwstrDefaultDeviceId));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), "OnDefaultDeviceChanged callback failed", ex);
        }

        return AudioDeviceNative.SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnPropertyValueChanged(NativeClient* self, char* pwstrDeviceId, IntPtr keyPtr) => AudioDeviceNative.SOk;
}
