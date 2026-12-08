using System.Runtime.InteropServices;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.System.Com;

namespace ForceBorderlessWindowed.Services;

/// <summary>Mutes and unmutes the audio of one program, see <see cref="ForegroundEffects"/>.</summary>
internal interface IProcessAudio
{
    /// <summary>
    /// Mutes (or gives back) the audio sessions of a process. Muting leaves a session alone that was muted already (by
    /// the user), and giving back only touches sessions this call muted before. Never throws.
    /// </summary>
    void SetMuted(uint processId, bool muted);

    /// <summary>
    /// Unmutes every session of these processes, whoever muted it: for the clean-up after a crash, where nothing is known
    /// about who muted what. Never throws.
    /// </summary>
    void UnmuteAll(IEnumerable<uint> processIds);
}

/// <summary>
/// The Windows volume mixer's own per-program mute (Core Audio sessions), the one the volume mixer shows. Nothing
/// is injected into the program, and its audio is not read: only the session's mute flag changes.
/// </summary>
internal sealed class CoreAudioProcessAudio : IProcessAudio
{
    private static readonly Guid NoContext = Guid.Empty;

    // Sessions this instance muted, by their instance identifier (stable for one session): only these are given back
    private readonly HashSet<string> _mutedByUs = new(StringComparer.Ordinal);

    public void SetMuted(uint processId, bool muted)
    {
        try
        {
            foreach (var (control, volume, id) in SessionsOf(processId))
            {
                if (muted)
                {
                    volume.GetMute(out var already);
                    if (!already && _mutedByUs.Add(id))
                    {
                        volume.SetMute(true, in NoContext);
                    }
                }
                else if (_mutedByUs.Remove(id))
                {
                    volume.SetMute(false, in NoContext);
                }

                _ = control;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            // No audio device, the audio service restarting, a session that ended while we asked: nothing to mute then
        }
    }

    /// <summary>Whether the first audio session of the process is muted; null if it has none (or Core Audio isn't available). For tests.</summary>
    internal static bool? IsMuted(uint processId)
    {
        try
        {
            foreach (var (_, volume, _) in SessionsOf(processId))
            {
                volume.GetMute(out var muted);
                return muted;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    public void UnmuteAll(IEnumerable<uint> processIds)
    {
        try
        {
            foreach (var processId in processIds)
            {
                foreach (var (_, volume, _) in SessionsOf(processId))
                {
                    volume.SetMute(false, in NoContext);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The audio sessions of this process on every active output device, not only the default one: a game may play on
    /// another device, and one muted before the default device changed would otherwise never be found again to give back.
    /// The COM objects are released as the caller moves on, this runs every few seconds.
    /// </summary>
    private static IEnumerable<(IAudioSessionControl2 Control, ISimpleAudioVolume Volume, string Id)> SessionsOf(uint processId)
    {
        var enumeratorType = Type.GetTypeFromCLSID(typeof(MMDeviceEnumerator).GUID)!;
        var devices = (IMMDeviceEnumerator)Activator.CreateInstance(enumeratorType)!;
        try
        {
            devices.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE.DEVICE_STATE_ACTIVE, out var collection);
            try
            {
                collection.GetCount(out var deviceCount);
                for (var deviceIndex = 0u; deviceIndex < deviceCount; deviceIndex++)
                {
                    // Not inside the loop over the sessions: a device that went away must not stop the others
                    var sessions = TryGetSessions(collection, deviceIndex, out var device, out var manager);
                    if (sessions is null)
                    {
                        continue;
                    }

                    try
                    {
                        sessions.GetCount(out var count);
                        for (var index = 0; index < count; index++)
                        {
                            sessions.GetSession(index, out var session);
                            try
                            {
                                if (session is not IAudioSessionControl2 control || session is not ISimpleAudioVolume volume)
                                {
                                    continue;
                                }

                                control.GetProcessId(out var owner);
                                if (owner != processId)
                                {
                                    continue;
                                }

                                // The string is allocated for us (CoTaskMemAlloc): the caller frees it
                                control.GetSessionInstanceIdentifier(out var id);
                                yield return (control, volume, TakeString(id));
                            }
                            finally
                            {
                                Release(session);
                            }
                        }
                    }
                    finally
                    {
                        Release(sessions);
                        Release(manager);
                        Release(device);
                    }
                }
            }
            finally
            {
                Release(collection);
            }
        }
        finally
        {
            Release(devices);
        }
    }

    /// <summary>The session list of one device; null if that device can't be asked (it was unplugged just now).</summary>
    private static IAudioSessionEnumerator? TryGetSessions(IMMDeviceCollection collection, uint index, out IMMDevice? device, out IAudioSessionManager2? manager)
    {
        device = null;
        manager = null;
        try
        {
            collection.Item(index, out device);
            var managerId = typeof(IAudioSessionManager2).GUID;
            device.Activate(in managerId, CLSCTX.CLSCTX_ALL, default, out var managerObject);
            manager = (IAudioSessionManager2)managerObject;
            return manager.GetSessionEnumerator();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            Release(manager);
            Release(device);
            manager = null;
            device = null;
            return null;
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.ReleaseComObject(comObject);
        }
    }

    /// <summary>The text of a string Windows allocated for us, which is freed here (an iterator can't hold pointers itself).</summary>
    private static unsafe string TakeString(PWSTR native)
    {
        try
        {
            return native.ToString() ?? "";
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)native.Value);
        }
    }
}
