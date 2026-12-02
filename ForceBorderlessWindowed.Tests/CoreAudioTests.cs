using System.Diagnostics;
using System.IO;

using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.Tests;

/// <summary>
/// The real Windows volume mixer, against a program that plays a sound. Needs an output device and an audio service:
/// without one (a build server) there is no session to find, and the test ends without checking anything.
/// </summary>
public class CoreAudioTests
{
    private const string Wav = @"C:\Windows\Media\Alarm01.wav";

    private static Process? StartPlayer()
    {
        if (!File.Exists(Wav))
        {
            return null;
        }

        return Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -Command \"(New-Object Media.SoundPlayer '{Wav}').PlayLooping(); Start-Sleep -Seconds 40\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        });
    }

    private static bool WaitForSession(CoreAudioProcessAudio audio, uint pid)
    {
        for (var i = 0; i < 40; i++)
        {
            if (CoreAudioProcessAudio.IsMuted(pid) is not null)
            {
                return true;
            }

            Thread.Sleep(250);
        }

        return false;
    }

    [Fact]
    public void SetMuted_MutesTheSessionOfAProgram_AndGivesItBack_ButNotWhatTheUserMuted()
    {
        using var player = StartPlayer();
        if (player is null)
        {
            return;
        }

        try
        {
            var audio = new CoreAudioProcessAudio();
            var pid = (uint)player.Id;
            if (!WaitForSession(audio, pid))
            {
                return;   // no audio device here
            }

            Assert.False(CoreAudioProcessAudio.IsMuted(pid));

            audio.SetMuted(pid, true);
            Assert.True(CoreAudioProcessAudio.IsMuted(pid));

            audio.SetMuted(pid, false);
            Assert.False(CoreAudioProcessAudio.IsMuted(pid));

            // Muted by someone else (the user, in the mixer): not ours to give back
            new CoreAudioProcessAudio().SetMuted(pid, true);
            Assert.True(CoreAudioProcessAudio.IsMuted(pid));
            audio.SetMuted(pid, true);
            audio.SetMuted(pid, false);
            Assert.True(CoreAudioProcessAudio.IsMuted(pid));

            // The clean-up after a crash gives back whatever is muted
            audio.UnmuteAll([pid]);
            Assert.False(CoreAudioProcessAudio.IsMuted(pid));
        }
        finally
        {
            player.Kill(entireProcessTree: true);
        }
    }
}
