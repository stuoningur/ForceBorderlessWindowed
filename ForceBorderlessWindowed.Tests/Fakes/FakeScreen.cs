using System.IO;
using ForceBorderlessWindowed.Services;

using Windows.Win32.Foundation;

namespace ForceBorderlessWindowed.Tests.Fakes;

/// <summary>A pretend screen for <see cref="ForegroundEffects"/>: the mouse clip, the taskbars and the displays.</summary>
internal sealed class FakeScreen : IShellApi
{
    public static readonly RECT Screen = new(0, 0, 3440, 1440);

    /// <summary>The mouse clip right now; the whole screen = unconfined.</summary>
    public RECT Clip { get; set; } = Screen;

    /// <summary>Windows refuses to change the clip (e.g. another desktop is active).</summary>
    public bool ClipRefused { get; set; }

    /// <summary>Windows won't say what the clip is.</summary>
    public bool ClipUnreadable { get; set; }

    public Dictionary<HWND, RECT> WindowRects { get; } = [];

    /// <summary>Which display (an ID) each window is on; display 1 for the ones not listed.</summary>
    public Dictionary<HWND, nint> Monitors { get; } = [];

    public RECT MonitorRect { get; set; } = new(0, 0, 3440, 1440);

    public List<HWND> Taskbars { get; } = [];

    public HashSet<HWND> Visible { get; } = [];

    /// <summary>"hide" / "show" and the window, in the order Windows was asked.</summary>
    public List<(string Request, HWND Window)> Requests { get; } = [];

    public bool Awake { get; private set; }

    public void KeepAwake(bool on) => Awake = on;

    public bool TryGetWindowRect(HWND window, out RECT rect) => WindowRects.TryGetValue(window, out rect);

    public bool TryGetClipCursor(out RECT clip)
    {
        clip = Clip;
        return !ClipUnreadable;
    }

    /// <summary>How often the mouse was confined or freed, to tell a steady state from one that is set again on every tick.</summary>
    public int ClipCalls { get; private set; }

    public bool ClipCursor(RECT? rect)
    {
        ClipCalls++;
        if (ClipRefused)
        {
            return false;
        }

        // Like Windows: a rectangle reaching past the virtual screen is clamped to it
        Clip = rect is { } r
            ? new RECT(Math.Max(r.left, Screen.left), Math.Max(r.top, Screen.top), Math.Min(r.right, Screen.right), Math.Min(r.bottom, Screen.bottom))
            : Screen;
        return true;
    }

    public RECT VirtualScreen() => Screen;

    public nint MonitorOf(HWND window) => Monitors.GetValueOrDefault(window, 1);

    public bool TryGetMonitorRect(HWND window, out RECT monitor)
    {
        monitor = MonitorRect;
        return true;
    }

    public IReadOnlyList<HWND> GetTaskbars() => [.. Taskbars];

    public bool IsVisible(HWND window) => Visible.Contains(window);

    // Like Explorer: the taskbar is gone from the screen after a request, and back after the other one
    public void HideAsync(HWND window)
    {
        Requests.Add(("hide", window));
        Visible.Remove(window);
    }

    /// <summary>Windows refuses to post the show request.</summary>
    public bool ShowRefused { get; set; }

    public bool ShowAsync(HWND window)
    {
        Requests.Add(("show", window));
        if (ShowRefused)
        {
            return false;
        }

        Visible.Add(window);
        return true;
    }

    public bool Exists(HWND window) => Taskbars.Contains(window);
}

internal sealed class FakeStateStore : IEffectsStateStore
{
    public int Writes { get; private set; }

    public int Clears { get; private set; }

    public string? Clip { get; private set; }

    public IReadOnlyList<string> Taskbars { get; private set; } = [];

    /// <summary>Writing and clearing fail like a registry that can't be written.</summary>
    public bool Fails { get; set; }

    public IReadOnlyList<string> Muted { get; private set; } = [];

    public void Write(string? clip, IReadOnlyList<string> taskbars, IReadOnlyList<string>? mutedProcesses = null)
    {
        if (Fails)
        {
            throw new IOException("denied");
        }

        Writes++;
        Clip = clip;
        Taskbars = taskbars;
        Muted = mutedProcesses ?? [];
    }

    public void Clear()
    {
        if (Fails)
        {
            throw new IOException("denied");
        }

        Clears++;
        Clip = null;
        Taskbars = [];
    }
}

internal sealed class FakeBackdrop : IBackdrop
{
    public List<(nint Game, RECT Monitor)> Shown { get; } = [];

    public List<int> Opacities { get; } = [];

    public int Hidden { get; private set; }

    public bool Disposed { get; private set; }

    public void Show(nint gameWindow, RECT monitor, int opacityPercent = 100)
    {
        Shown.Add((gameWindow, monitor));
        Opacities.Add(opacityPercent);
    }

    public List<nint> Reasserted { get; } = [];

    public void Reassert(nint gameWindow) => Reasserted.Add(gameWindow);

    public void Hide() => Hidden++;

    public void Dispose() => Disposed = true;
}
