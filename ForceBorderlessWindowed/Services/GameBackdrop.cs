using System.Runtime.InteropServices;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// The black window behind a game that doesn't fill its monitor ("black background", see ForegroundEffects).
/// Sits directly below the game in the z-order and covers the game's monitor. Clicks on it do nothing (it never
/// becomes active), and it isn't in Alt+Tab or the taskbar.
///
/// A plain Win32 window with the black stock brush as its background: nothing to draw or render, so no WPF and no
/// composition surface for a solid rectangle. It has its own thread with a message loop. Not the watcher thread: that
/// one waits for a hung game now and then, and a window whose thread doesn't answer for 5 s is replaced by Windows
/// with a "not responding" ghost window. The methods only post to that thread, so they never block the caller.
/// </summary>
internal sealed unsafe class GameBackdrop : IBackdrop
{
    private const string ClassName = "ForceBorderlessWindowed.Backdrop";

    // POPUP: no frame. TOOLWINDOW: not in Alt+Tab / taskbar. NOACTIVATE: a click doesn't take the focus from the game.
    private const WINDOW_STYLE Style = WINDOW_STYLE.WS_POPUP;
    // LAYERED: the opacity ("black background" can be lighter than solid black)
    private const WINDOW_EX_STYLE ExStyle = WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_LAYERED;

    // Messages to the backdrop's own thread (WM_APP range)
    private const uint WmShow = 0x8001;
    private const uint WmHide = 0x8002;
    private const uint WmReassert = 0x8003;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const uint WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();

    // The last request, read by the backdrop's thread when the message arrives: the newest one wins, a burst of
    // requests only ever draws the last one
    private (nint Game, RECT Monitor, int Opacity)? _showRequest;
    private nint _reassertGame;

    // The window class belongs to the first backdrop that registers it and keeps that backdrop's window procedure for
    // good, so it is one static procedure that finds the right backdrop by its window. Static and kept in a field on
    // purpose: Windows only holds a native pointer to the delegate.
    private static readonly WNDPROC s_windowProc = StaticWindowProc;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, GameBackdrop> s_backdrops = [];

    private HWND _window;

    /// <summary>The backdrop's window; null if it couldn't be created. For tests.</summary>
    internal HWND Window => _window;

    public GameBackdrop()
    {
        // Not disposed: after the timeout below, the thread may still signal, and that must stay harmless
        var ready = new TaskCompletionSource();

        var thread = new Thread(() =>
        {
            try
            {
                _window = CreateBackdropWindow();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // A cosmetic black rectangle must never end the app: without a window the methods do nothing
                _window = HWND.Null;
            }
            finally
            {
                ready.TrySetResult();   // the constructor must never wait for good
            }

            if (_window.IsNull)
            {
                return;
            }

            MSG message;
            while (PInvoke.GetMessage(&message, HWND.Null, 0, 0) > 0)
            {
                PInvoke.TranslateMessage(&message);
                PInvoke.DispatchMessage(&message);
            }
        })
        {
            Name = "Game backdrop",
            IsBackground = true,
        };
        thread.Start();
        ready.Task.Wait(StartTimeout);
    }

    private HWND CreateBackdropWindow()
    {
        var instance = PInvoke.GetModuleHandle((PCWSTR)null);

        fixed (char* className = ClassName)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = s_windowProc,
                hInstance = new HINSTANCE(instance.Value),
                hbrBackground = new HBRUSH(PInvoke.GetStockObject(GET_STOCK_OBJECT_FLAGS.BLACK_BRUSH).Value),
                lpszClassName = className,
            };

            // 0 with "class already exists" is fine: another instance of this class in the process (a second backdrop)
            if (PInvoke.RegisterClassEx(windowClass) == 0 && Marshal.GetLastPInvokeError() != (int)WIN32_ERROR.ERROR_CLASS_ALREADY_EXISTS)
            {
                throw new System.ComponentModel.Win32Exception();
            }

            var window = PInvoke.CreateWindowEx(ExStyle, ClassName, "Force Borderless Windowed backdrop", Style,
                0, 0, 1, 1, HWND.Null, null, new FreeLibrarySafeHandle(instance, ownsHandle: false), null);
            if (window.IsNull)
            {
                throw new System.ComponentModel.Win32Exception();
            }

            s_backdrops[(nint)window.Value] = this;
            return window;
        }
    }

    /// <summary>Covers <paramref name="monitor"/> (screen coordinates, physical pixels), right below the game window.</summary>
    public void Show(nint gameWindow, RECT monitor, int opacityPercent = 100)
    {
        lock (_lock)
        {
            _showRequest = (gameWindow, monitor, opacityPercent);
        }

        Post(WmShow);
    }

    public void Hide() => Post(WmHide);

    /// <summary>
    /// Puts the backdrop right below the game again if something slipped in between (another window that was activated
    /// in the meantime, a launcher). Cheap: nothing moves while the order is right.
    /// </summary>
    public void Reassert(nint gameWindow)
    {
        lock (_lock)
        {
            _reassertGame = gameWindow;
        }

        Post(WmReassert);
    }

    public void Dispose() => Post(WmClose);

    private void Post(uint message)
    {
        if (!_window.IsNull)
        {
            PInvoke.PostMessage(_window, message, 0, 0);
        }
    }

    private static LRESULT StaticWindowProc(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == WmDestroy)
        {
            s_backdrops.TryRemove((nint)window.Value, out _);
            PInvoke.PostQuitMessage(0);
            return (LRESULT)0;
        }

        return s_backdrops.TryGetValue((nint)window.Value, out var backdrop)
            ? backdrop.WindowProc(window, message, wParam, lParam)
            : PInvoke.DefWindowProc(window, message, wParam, lParam);
    }

    private LRESULT WindowProc(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            switch (message)
            {
                case WmShow:
                    ApplyShow(window);
                    return (LRESULT)0;
                case WmHide:
                    PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_HIDE);
                    return (LRESULT)0;
                case WmReassert:
                    ApplyReassert(window);
                    return (LRESULT)0;
                case WmMouseActivate:
                    return (LRESULT)MaNoActivate;   // a click never takes the focus from the game
                default:
                    // WM_CLOSE (from Dispose) is answered by destroying the window
                    return PInvoke.DefWindowProc(window, message, wParam, lParam);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An exception must never travel back into Windows
            return PInvoke.DefWindowProc(window, message, wParam, lParam);
        }
    }

    private void ApplyShow(HWND window)
    {
        (nint Game, RECT Monitor, int Opacity) request;
        lock (_lock)
        {
            if (_showRequest is not { } latest)
            {
                return;
            }

            request = latest;
        }

        var monitor = request.Monitor;
        PInvoke.SetLayeredWindowAttributes(window, new COLORREF(0), (byte)Math.Round(Math.Clamp(request.Opacity, 0, 100) * 255 / 100.0),
            LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        PInvoke.SetWindowPos(window, new HWND(request.Game),
            monitor.left, monitor.top, monitor.right - monitor.left, monitor.bottom - monitor.top,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW);
    }

    private void ApplyReassert(HWND window)
    {
        nint game;
        lock (_lock)
        {
            game = _reassertGame;
        }

        if (game == 0 || !PInvoke.IsWindowVisible(window))
        {
            return;   // hidden: nothing to keep in place
        }

        var gameWindow = new HWND(game);
        if (!PInvoke.IsWindow(gameWindow))
        {
            PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_HIDE);
            return;
        }

        // Directly below the game means: the window after the game in z-order is the backdrop. Placed "after" the game,
        // so also right when the game is topmost (the backdrop then becomes topmost with it, and stays below it).
        if (PInvoke.GetWindow(gameWindow, GET_WINDOW_CMD.GW_HWNDNEXT) != window)
        {
            PInvoke.SetWindowPos(window, gameWindow, 0, 0, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        }
    }
}
