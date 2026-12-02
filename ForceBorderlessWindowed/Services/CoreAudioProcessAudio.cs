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

    /// <summary>The audio sessions of the default output device that belong to this process.</summary>
    private static IEnumerable<(IAudioSessionControl2 Control, ISimpleAudioVolume Volume, string Id)> SessionsOf(uint processId)
    {
        var enumeratorType = Type.GetTypeFromCLSID(typeof(MMDeviceEnumerator).GUID)!;
        var devices = (IMMDeviceEnumerator)Activator.CreateInstance(enumeratorType)!;
        devices.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device);

        var managerId = typeof(IAudioSessionManager2).GUID;
        device.Activate(in managerId, CLSCTX.CLSCTX_ALL, default, out var managerObject);
        var manager = (IAudioSessionManager2)managerObject;

        var sessions = manager.GetSessionEnumerator();
        sessions.GetCount(out var count);
        for (var index = 0; index < count; index++)
        {
            sessions.GetSession(index, out var session);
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
