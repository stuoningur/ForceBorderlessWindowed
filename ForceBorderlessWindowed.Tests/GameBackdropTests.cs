using ForceBorderlessWindowed.Services;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The real black backdrop window against plain windows standing in for a game.</summary>
public sealed class GameBackdropTests : IDisposable
{
    private readonly List<HWND> _windows = [];

    public void Dispose()
    {
        foreach (var window in _windows)
        {
            PInvoke.DestroyWindow(window);
        }
    }

    private unsafe HWND CreateWindow(int left, int top)
    {
        // The system's own "STATIC" class: a window that needs no class of ours and no message loop
        var window = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE, "STATIC", "test window",
            WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_VISIBLE, left, top, 200, 100, HWND.Null, null, null, null);
        Assert.False(window.IsNull);
        _windows.Add(window);
        return window;
    }

    private static bool WaitFor(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 3000;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return condition();
    }

    [Fact]
    public void Show_PutsTheBackdropDirectlyBelowTheGame_AndHideRemovesIt()
    {
        var game = CreateWindow(50, 50);
        using var backdrop = new GameBackdrop();

        backdrop.Show(game, new RECT { left = 0, top = 0, right = 640, bottom = 480 });

        Assert.True(WaitFor(() => PInvoke.IsWindowVisible(backdrop.Window)));
        Assert.Equal(backdrop.Window, PInvoke.GetWindow(game, GET_WINDOW_CMD.GW_HWNDNEXT));
        PInvoke.GetWindowRect(backdrop.Window, out var rect);
        Assert.Equal((0, 0, 640, 480), (rect.left, rect.top, rect.right, rect.bottom));

        backdrop.Hide();

        Assert.True(WaitFor(() => !PInvoke.IsWindowVisible(backdrop.Window)));
    }

    [Fact]
    public void Reassert_MovesTheBackdropBackBelowTheGame_WhenItWasMovedAboveIt()
    {
        var game = CreateWindow(50, 50);
        using var backdrop = new GameBackdrop();
        backdrop.Show(game, new RECT { left = 0, top = 0, right = 640, bottom = 480 });
        Assert.True(WaitFor(() => PInvoke.IsWindowVisible(backdrop.Window)));

        // Something puts the backdrop above the game (another window was activated, a launcher was shown)
        PInvoke.SetWindowPos(backdrop.Window, HWND.Null, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        Assert.NotEqual(backdrop.Window, PInvoke.GetWindow(game, GET_WINDOW_CMD.GW_HWNDNEXT));

        backdrop.Reassert(game);

        Assert.True(WaitFor(() => PInvoke.GetWindow(game, GET_WINDOW_CMD.GW_HWNDNEXT) == backdrop.Window));
    }

    [Fact]
    public void Dispose_ClosesTheBackdropWindow()
    {
        var game = CreateWindow(50, 50);
        var backdrop = new GameBackdrop();
        backdrop.Show(game, new RECT { left = 0, top = 0, right = 640, bottom = 480 });
        Assert.True(WaitFor(() => PInvoke.IsWindowVisible(backdrop.Window)));

        backdrop.Dispose();

        Assert.True(WaitFor(() => !PInvoke.IsWindow(backdrop.Window)));
    }
}
