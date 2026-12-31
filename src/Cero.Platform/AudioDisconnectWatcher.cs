using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;

namespace Cero.Platform;

/// <summary>
/// Watches Windows Core Audio for disconnects of Cero's actual output endpoint — matching an explicit
/// <c>wasapi/{guid}</c> selection, Cero's live Core Audio session (covers Windows Volume Mixer per-app routing),
/// or the default render endpoint as fallback — using a Native AOT-safe COM vtable.
/// </summary>
public sealed unsafe class AudioDisconnectWatcher : IDisposable
{
    private const long DebounceMs = 200;
    private const string WasapiPrefix = "wasapi/";
    private const string CaptureEndpointPrefix = "{0.0.1.";

    private static readonly IntPtr* NotificationVtable = AllocateVtable();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeClient
    {
        public IntPtr* Vtable;
        public IntPtr WatcherHandle;
        public int RefCount;
    }

    // _lifecycleGate serializes SetEnabled/Dispose (never taken by IMMNotificationClient callbacks).
    // _gate protects in-memory state only and is never held across COM calls.
    private readonly Lock _lifecycleGate = new();
    private readonly Lock _gate = new();
    private readonly Action _onDisconnected;
    private readonly uint _selfPid = (uint)Environment.ProcessId;
    private IntPtr _enumeratorPtr;
    private NativeClient* _clientPtr;
    private string? _pinnedEndpointKey;
    private string? _activeDefaultRenderId;
    private string? _lastActiveSessionEndpointId;
    private long _lastNotifyTickMs = -DebounceMs;
    private int _generation;
    private bool _enabled;
    private bool _disposed;

    public AudioDisconnectWatcher(Action onDisconnected)
    {
        _onDisconnected = onDisconnected ?? throw new ArgumentNullException(nameof(onDisconnected));
    }

    /// <summary>Sets Cero's configured mpv <c>audio-device</c> (e.g. <c>auto</c> or <c>wasapi/{guid}</c>).</summary>
    public void SetTargetDevice(string? mpvAudioDevice)
    {
        string? nextKey = ExtractEndpointKey(mpvAudioDevice);
        int generation;
        bool shouldRefresh;
        lock (_gate)
        {
            if (_disposed)
                return;

            if (string.Equals(_pinnedEndpointKey, nextKey, StringComparison.OrdinalIgnoreCase))
                return;

            _pinnedEndpointKey = nextKey;
            _lastActiveSessionEndpointId = null;
            generation = ++_generation;
            shouldRefresh = _enabled && nextKey is null;
        }

        if (shouldRefresh)
            QueueRefreshActiveEndpoint(generation);
    }

    public void SetEnabled(bool enabled)
    {
        IntPtr enumToRelease = IntPtr.Zero;
        NativeClient* clientToRelease = null;
        int refreshGeneration = 0;
        bool shouldRefresh = false;

        lock (_lifecycleGate)
        {
            lock (_gate)
            {
                if (_disposed || _enabled == enabled)
                    return;

                if (!enabled)
                {
                    _enabled = false;
                    _generation++;
                    _activeDefaultRenderId = null;
                    _lastActiveSessionEndpointId = null;
                    enumToRelease = _enumeratorPtr;
                    clientToRelease = _clientPtr;
                    _enumeratorPtr = IntPtr.Zero;
                    _clientPtr = null;
                }
            }

            if (enabled)
            {
                if (TryStart(out IntPtr enumPtr, out NativeClient* client, out string? defaultRenderId))
                {
                    lock (_gate)
                    {
                        if (_disposed)
                        {
                            enumToRelease = enumPtr;
                            clientToRelease = client;
                        }
                        else
                        {
                            _enumeratorPtr = enumPtr;
                            _clientPtr = client;
                            _activeDefaultRenderId = defaultRenderId;
                            _enabled = true;
                            refreshGeneration = ++_generation;
                            shouldRefresh = _pinnedEndpointKey is null;
                        }
                    }
                }
            }
        }

        if (shouldRefresh)
        {
            QueueRefreshActiveEndpoint(refreshGeneration);
            return;
        }

        // Unregister outside both locks so an in-flight Core Audio callback cannot deadlock.
        CleanupDetached(enumToRelease, clientToRelease);
    }

    /// <summary>Caches which render endpoint currently owns Cero's active audio session (for Volume Mixer routing).</summary>
    public void RefreshActiveEndpoint()
    {
        int generation;
        lock (_gate)
        {
            if (!_enabled || _disposed || _pinnedEndpointKey is not null)
                return;

            generation = _generation;
        }

        QueueRefreshActiveEndpoint(generation);
    }

    private void QueueRefreshActiveEndpoint(int generation)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string? activeId = QuerySessionsWithFreshEnumerator(probeDeviceId: null, checkStateDeviceId: null, out bool _, out bool _);
            if (string.IsNullOrEmpty(activeId))
                return;

            lock (_gate)
            {
                if (_enabled && !_disposed && _generation == generation && _pinnedEndpointKey is null)
                    _lastActiveSessionEndpointId = activeId;
            }
        });
    }

    /// <summary>Normalizes <c>wasapi/{guid}</c> and <c>{0.0.0.00000000}.{guid}</c> render IDs to <c>{guid}</c>. Returns null for <c>auto</c> or capture endpoints.</summary>
    public static string? ExtractEndpointKey(string? deviceIdOrMpvName)
    {
        if (string.IsNullOrWhiteSpace(deviceIdOrMpvName))
            return null;

        string trimmed = deviceIdOrMpvName.Trim();
        if (string.Equals(trimmed, "auto", StringComparison.OrdinalIgnoreCase))
            return null;

        if (trimmed.StartsWith(CaptureEndpointPrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        if (trimmed.StartsWith(WasapiPrefix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[WasapiPrefix.Length..];

        int openBrace = trimmed.LastIndexOf('{');
        int closeBrace = trimmed.LastIndexOf('}');
        if (openBrace >= 0 && closeBrace > openBrace + 1)
            return trimmed[openBrace..(closeBrace + 1)];

        return null;
    }

    public static bool EndpointKeysMatch(string? left, string? right)
    {
        string? leftKey = ExtractEndpointKey(left);
        string? rightKey = ExtractEndpointKey(right);
        return leftKey is not null &&
               rightKey is not null &&
               string.Equals(leftKey, rightKey, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Pure decision logic determining whether disconnecting <paramref name="disconnectedDeviceId"/> should pause playback.</summary>
    public static bool ShouldPauseOnDisconnect(
        string? disconnectedDeviceId,
        string? pinnedEndpointKey,
        string? defaultRenderId,
        string? activeSessionEndpointId,
        string? lastActiveSessionEndpointId,
        bool disconnectedHasSession)
    {
        if (ExtractEndpointKey(disconnectedDeviceId) is null)
            return false;

        if (!string.IsNullOrEmpty(pinnedEndpointKey))
            return EndpointKeysMatch(disconnectedDeviceId, pinnedEndpointKey);

        if (!string.IsNullOrEmpty(activeSessionEndpointId))
        {
            return EndpointKeysMatch(disconnectedDeviceId, activeSessionEndpointId) ||
                   EndpointKeysMatch(disconnectedDeviceId, lastActiveSessionEndpointId);
        }

        if (disconnectedHasSession)
            return true;

        if (!string.IsNullOrEmpty(lastActiveSessionEndpointId))
            return EndpointKeysMatch(disconnectedDeviceId, lastActiveSessionEndpointId);

        return EndpointKeysMatch(disconnectedDeviceId, defaultRenderId);
    }

    private string? QuerySessionsWithFreshEnumerator(
        string? probeDeviceId,
        string? checkStateDeviceId,
        out bool probeHasSession,
        out bool checkedDeviceGone)
    {
        probeHasSession = false;
        checkedDeviceGone = false;

        int comHr = AudioDeviceNative.CoInitializeEx(IntPtr.Zero, AudioDeviceNative.CoInitMultithreaded);
        bool shouldUninitialize = comHr is AudioDeviceNative.SOk or AudioDeviceNative.SFalse;
        if (!shouldUninitialize && comHr != AudioDeviceNative.RpcEChangedMode)
        {
            AppLog.Debug(LogLayer.Platform, nameof(AudioDisconnectWatcher), $"CoInitializeEx(MTA) failed (HRESULT 0x{comHr:X8}).");
            return null;
        }

        IntPtr enumPtr = IntPtr.Zero;
        try
        {
            Guid clsid = AudioDeviceNative.ClsidMMDeviceEnumerator;
            Guid iid = AudioDeviceNative.IidIMMDeviceEnumerator;
            int hr = AudioDeviceNative.CoCreateInstance(in clsid, IntPtr.Zero, AudioDeviceNative.ClsCtxAll, in iid, out enumPtr);
            if (hr < 0 || enumPtr == IntPtr.Zero)
                return null;

            if (!string.IsNullOrEmpty(checkStateDeviceId))
            {
                if (TryGetDeviceState(enumPtr, checkStateDeviceId, out uint state))
                    checkedDeviceGone = state != AudioDeviceNative.DeviceStateActive;

                if (!checkedDeviceGone)
                    return null;
            }

            return FindProcessSessionEndpoints(enumPtr, _selfPid, probeDeviceId, out probeHasSession);
        }
        catch (Exception ex)
        {
            AppLog.Debug(LogLayer.Platform, nameof(AudioDisconnectWatcher), "Core Audio query failed", ex);
            return null;
        }
        finally
        {
            if (enumPtr != IntPtr.Zero)
                Marshal.Release(enumPtr);
            if (shouldUninitialize)
                AudioDeviceNative.CoUninitialize();
        }
    }

    private bool TryStart(out IntPtr registeredEnumPtr, out NativeClient* registeredClient, out string? defaultRenderId)
    {
        registeredEnumPtr = IntPtr.Zero;
        registeredClient = null;
        defaultRenderId = null;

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
                return false;
            }

            defaultRenderId = TryGetDefaultRenderDeviceId(enumPtr);

            client = (NativeClient*)NativeMemory.AllocZeroed((nuint)sizeof(NativeClient));
            client->RefCount = 1;
            GCHandle gcHandle = GCHandle.Alloc(this, GCHandleType.Normal);
            client->Vtable = NotificationVtable;
            client->WatcherHandle = GCHandle.ToIntPtr(gcHandle);

            IntPtr* vtable = *(IntPtr**)enumPtr;
            var register = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtable[AudioDeviceNative.EnumRegisterCallbackSlot];
            int regHr = register(enumPtr, (IntPtr)client);
            if (regHr < 0)
            {
                AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), $"RegisterEndpointNotificationCallback failed (HRESULT 0x{regHr:X8}).");
                ReleaseClient(client);
                Marshal.Release(enumPtr);
                return false;
            }

            registeredEnumPtr = enumPtr;
            registeredClient = client;
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(AudioDisconnectWatcher), "Failed to start audio disconnect watcher", ex);
            if (client is not null)
                ReleaseClient(client);
            if (enumPtr != IntPtr.Zero)
                Marshal.Release(enumPtr);
            return false;
        }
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
        bool disconnected = (newState & (AudioDeviceNative.DeviceStateUnplugged |
                                        AudioDeviceNative.DeviceStateNotPresent |
                                        AudioDeviceNative.DeviceStateDisabled)) != 0;
        if (!disconnected || ExtractEndpointKey(deviceId) is null)
            return;

        string? pinnedKey;
        string? defaultId;
        int generation;
        bool isPinnedMatch = false;
        lock (_gate)
        {
            if (!_enabled || _disposed)
                return;

            pinnedKey = _pinnedEndpointKey;
            defaultId = _activeDefaultRenderId;
            generation = _generation;

            if (pinnedKey is not null)
            {
                if (EndpointKeysMatch(deviceId, pinnedKey))
                    isPinnedMatch = true;
                else
                    return;
            }
        }

        // Never call back into MMDevice / IAudioSessionManager2 or invoke subscriber code inside IMMNotificationClient.
        if (pinnedKey is not null)
        {
            if (isPinnedMatch)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    bool shouldNotify = false;
                    lock (_gate)
                    {
                        if (_enabled && !_disposed && _generation == generation)
                            shouldNotify = TryConsumeDebounceLocked();
                    }

                    if (shouldNotify)
                        _onDisconnected();
                });
            }
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            string? activeSessionId = QuerySessionsWithFreshEnumerator(
                probeDeviceId: deviceId,
                checkStateDeviceId: null,
                out bool disconnectedHasSession,
                out bool _);

            bool shouldNotify = false;
            lock (_gate)
            {
                if (!_enabled || _disposed || _generation != generation || _pinnedEndpointKey is not null)
                    return;

                string? currentLastActive = _lastActiveSessionEndpointId;
                if (!string.IsNullOrEmpty(activeSessionId) && !EndpointKeysMatch(activeSessionId, deviceId))
                    _lastActiveSessionEndpointId = activeSessionId;

                if (ShouldPauseOnDisconnect(deviceId, _pinnedEndpointKey, defaultId, activeSessionId, currentLastActive, disconnectedHasSession))
                    shouldNotify = TryConsumeDebounceLocked();
            }

            if (shouldNotify)
                _onDisconnected();
        });
    }

    private void HandleDefaultDeviceChanged(int flow, int role, string? newDefaultId)
    {
        if (flow != AudioDeviceNative.EDataFlowRender || role != AudioDeviceNative.ERoleConsole)
            return;

        string? previousId;
        int generation;
        lock (_gate)
        {
            if (!_enabled || _disposed)
                return;

            previousId = _activeDefaultRenderId;
            _activeDefaultRenderId = newDefaultId;
            generation = _generation;

            if (_pinnedEndpointKey is not null ||
                string.IsNullOrEmpty(previousId) ||
                string.Equals(previousId, newDefaultId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        bool assumeGone = string.IsNullOrEmpty(newDefaultId);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string? activeSessionId = QuerySessionsWithFreshEnumerator(
                probeDeviceId: previousId,
                checkStateDeviceId: assumeGone ? null : previousId,
                out bool prevHasSession,
                out bool checkedDeviceGone);

            if (!assumeGone && !checkedDeviceGone)
                return;

            bool shouldNotify = false;
            lock (_gate)
            {
                if (!_enabled || _disposed || _generation != generation || _pinnedEndpointKey is not null)
                    return;

                string? currentLastActive = _lastActiveSessionEndpointId;
                if (!string.IsNullOrEmpty(activeSessionId) && !EndpointKeysMatch(activeSessionId, previousId))
                    _lastActiveSessionEndpointId = activeSessionId;

                if (ShouldPauseOnDisconnect(previousId, _pinnedEndpointKey, previousId, activeSessionId, currentLastActive, prevHasSession))
                    shouldNotify = TryConsumeDebounceLocked();
            }

            if (shouldNotify)
                _onDisconnected();
        });
    }

    private bool TryConsumeDebounceLocked()
    {
        long now = Environment.TickCount64;
        if (now - _lastNotifyTickMs < DebounceMs)
            return false;

        _lastNotifyTickMs = now;
        return true;
    }

    private static string? FindProcessSessionEndpoints(
        IntPtr enumPtr,
        uint selfPid,
        string? probeDeviceId,
        out bool probeHasSession)
    {
        probeHasSession = false;
        string? activeEndpointId = null;
        bool checkedProbe = false;

        IntPtr collectionPtr = IntPtr.Zero;
        try
        {
            IntPtr* enumVtable = *(IntPtr**)enumPtr;
            var enumEndpoints = (delegate* unmanaged[Stdcall]<IntPtr, int, uint, out IntPtr, int>)enumVtable[AudioDeviceNative.EnumAudioEndpointsSlot];
            if (enumEndpoints(enumPtr, AudioDeviceNative.EDataFlowRender, AudioDeviceNative.DeviceStateActive, out collectionPtr) >= 0 &&
                collectionPtr != IntPtr.Zero)
            {
                IntPtr* colVtable = *(IntPtr**)collectionPtr;
                var getCount = (delegate* unmanaged[Stdcall]<IntPtr, out uint, int>)colVtable[AudioDeviceNative.CollectionGetCountSlot];
                var getItem = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)colVtable[AudioDeviceNative.CollectionItemSlot];
                if (getCount(collectionPtr, out uint count) >= 0)
                {
                    for (uint i = 0; i < count; i++)
                    {
                        IntPtr devPtr = IntPtr.Zero;
                        try
                        {
                            if (getItem(collectionPtr, i, out devPtr) < 0 || devPtr == IntPtr.Zero)
                                continue;

                            string? devId = TryGetDeviceId(devPtr);
                            if (string.IsNullOrEmpty(devId))
                                continue;

                            InspectDeviceSessions(devPtr, selfPid, out bool hasActive, out bool hasAny);
                            if (hasActive && activeEndpointId is null)
                                activeEndpointId = devId;

                            if (probeDeviceId is not null && EndpointKeysMatch(devId, probeDeviceId))
                            {
                                checkedProbe = true;
                                if (hasAny)
                                    probeHasSession = true;
                            }
                        }
                        finally
                        {
                            if (devPtr != IntPtr.Zero) Marshal.Release(devPtr);
                        }
                    }
                }
            }

            if (!checkedProbe && !string.IsNullOrEmpty(probeDeviceId))
            {
                IntPtr probeDevPtr = IntPtr.Zero;
                try
                {
                    fixed (char* idChars = probeDeviceId)
                    {
                        var getDevice = (delegate* unmanaged[Stdcall]<IntPtr, char*, out IntPtr, int>)enumVtable[AudioDeviceNative.EnumGetDeviceSlot];
                        if (getDevice(enumPtr, idChars, out probeDevPtr) >= 0 && probeDevPtr != IntPtr.Zero)
                        {
                            InspectDeviceSessions(probeDevPtr, selfPid, out bool hasActive, out bool hasAny);
                            if (hasAny)
                                probeHasSession = true;
                            if (hasActive && activeEndpointId is null)
                                activeEndpointId = probeDeviceId;
                        }
                    }
                }
                finally
                {
                    if (probeDevPtr != IntPtr.Zero) Marshal.Release(probeDevPtr);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug(LogLayer.Platform, nameof(AudioDisconnectWatcher), "Core Audio session lookup failed", ex);
        }
        finally
        {
            if (collectionPtr != IntPtr.Zero) Marshal.Release(collectionPtr);
        }

        return activeEndpointId;
    }

    private static void InspectDeviceSessions(IntPtr devicePtr, uint selfPid, out bool hasActive, out bool hasAny)
    {
        hasActive = false;
        hasAny = false;

        IntPtr managerPtr = IntPtr.Zero;
        IntPtr enumeratorPtr = IntPtr.Zero;
        try
        {
            Guid mgrIid = AudioDeviceNative.IidIAudioSessionManager2;
            IntPtr* devVtable = *(IntPtr**)devicePtr;
            var activate = (delegate* unmanaged[Stdcall]<IntPtr, in Guid, uint, IntPtr, out IntPtr, int>)devVtable[AudioDeviceNative.DeviceActivateSlot];
            if (activate(devicePtr, in mgrIid, AudioDeviceNative.ClsCtxAll, IntPtr.Zero, out managerPtr) < 0 ||
                managerPtr == IntPtr.Zero)
            {
                return;
            }

            IntPtr* mgrVtable = *(IntPtr**)managerPtr;
            var getSessionEnum = (delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)mgrVtable[AudioDeviceNative.SessionManager2GetSessionEnumeratorSlot];
            if (getSessionEnum(managerPtr, out enumeratorPtr) < 0 || enumeratorPtr == IntPtr.Zero)
                return;

            IntPtr* seVtable = *(IntPtr**)enumeratorPtr;
            var getCount = (delegate* unmanaged[Stdcall]<IntPtr, out int, int>)seVtable[AudioDeviceNative.SessionEnumeratorGetCountSlot];
            var getSession = (delegate* unmanaged[Stdcall]<IntPtr, int, out IntPtr, int>)seVtable[AudioDeviceNative.SessionEnumeratorGetSessionSlot];
            if (getCount(enumeratorPtr, out int sessionCount) < 0)
                return;

            Guid ctrl2Iid = AudioDeviceNative.IidIAudioSessionControl2;
            for (int i = 0; i < sessionCount; i++)
            {
                IntPtr ctrlPtr = IntPtr.Zero;
                IntPtr ctrl2Ptr = IntPtr.Zero;
                try
                {
                    if (getSession(enumeratorPtr, i, out ctrlPtr) < 0 || ctrlPtr == IntPtr.Zero)
                        continue;

                    if (Marshal.QueryInterface(ctrlPtr, in ctrl2Iid, out ctrl2Ptr) < 0 || ctrl2Ptr == IntPtr.Zero)
                        continue;

                    IntPtr* c2Vtable = *(IntPtr**)ctrl2Ptr;
                    var getPid = (delegate* unmanaged[Stdcall]<IntPtr, out uint, int>)c2Vtable[AudioDeviceNative.SessionControl2GetProcessIdSlot];
                    if (getPid(ctrl2Ptr, out uint pid) < 0 || pid != selfPid)
                        continue;

                    var getState = (delegate* unmanaged[Stdcall]<IntPtr, out int, int>)c2Vtable[AudioDeviceNative.SessionControl2GetStateSlot];
                    if (getState(ctrl2Ptr, out int state) >= 0)
                    {
                        if (state == AudioDeviceNative.AudioSessionStateActive)
                        {
                            hasActive = true;
                            hasAny = true;
                            return;
                        }

                        if (state == AudioDeviceNative.AudioSessionStateInactive)
                            hasAny = true;
                    }
                }
                finally
                {
                    if (ctrl2Ptr != IntPtr.Zero) Marshal.Release(ctrl2Ptr);
                    if (ctrlPtr != IntPtr.Zero) Marshal.Release(ctrlPtr);
                }
            }
        }
        finally
        {
            if (enumeratorPtr != IntPtr.Zero) Marshal.Release(enumeratorPtr);
            if (managerPtr != IntPtr.Zero) Marshal.Release(managerPtr);
        }
    }

    private static string? TryGetDeviceId(IntPtr devicePtr)
    {
        IntPtr idPtr = IntPtr.Zero;
        try
        {
            IntPtr* devVtable = *(IntPtr**)devicePtr;
            var getId = (delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)devVtable[AudioDeviceNative.DeviceGetIdSlot];
            if (getId(devicePtr, out idPtr) < 0 || idPtr == IntPtr.Zero)
                return null;

            return Marshal.PtrToStringUni(idPtr);
        }
        finally
        {
            if (idPtr != IntPtr.Zero) AudioDeviceNative.CoTaskMemFree(idPtr);
        }
    }

    private static string? TryGetDefaultRenderDeviceId(IntPtr enumPtr)
    {
        IntPtr devicePtr = IntPtr.Zero;
        try
        {
            IntPtr* vtable = *(IntPtr**)enumPtr;
            var getDefault = (delegate* unmanaged[Stdcall]<IntPtr, int, int, out IntPtr, int>)vtable[AudioDeviceNative.EnumGetDefaultAudioEndpointSlot];
            if (getDefault(enumPtr, AudioDeviceNative.EDataFlowRender, AudioDeviceNative.ERoleConsole, out devicePtr) < 0 ||
                devicePtr == IntPtr.Zero)
            {
                return null;
            }

            return TryGetDeviceId(devicePtr);
        }
        finally
        {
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
        lock (_lifecycleGate)
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                _disposed = true;
                _enabled = false;
                _generation++;
                _activeDefaultRenderId = null;
                _lastActiveSessionEndpointId = null;
                enumToRelease = _enumeratorPtr;
                clientToRelease = _clientPtr;
                _enumeratorPtr = IntPtr.Zero;
                _clientPtr = null;
            }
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
