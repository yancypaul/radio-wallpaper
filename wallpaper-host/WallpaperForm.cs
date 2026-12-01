using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CassetteWallpaper;

public sealed class WallpaperForm : Form
{
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly string _webRoot;
    private IntPtr _workerW = IntPtr.Zero;
    private IntPtr _mouseHook = IntPtr.Zero;
    private LowLevelMouseProc? _mouseProc;
    private bool _paused = false;
    private bool _wasOnDesktop = false;
    private long _lastMoveTick = 0;
    private IntPtr _cachedRenderHwnd = IntPtr.Zero;

    public WallpaperForm()
    {
        _webRoot = ResolveWebRoot();

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        BackColor = Color.FromArgb(238, 237, 231);

        _webView = new WebView2
        {
            Dock = DockStyle.Fill
        };
        Controls.Add(_webView);

        _pauseItem = new ToolStripMenuItem("暂停渲染", null, (_, _) => TogglePause());

        var menu = new ContextMenuStrip();
        var titleItem = new ToolStripMenuItem("Cassette World 可交互壁纸") { Enabled = false };
        menu.Items.Add(titleItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripMenuItem("重新加载", null, (_, _) => _webView.Reload()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("退出壁纸", null, (_, _) => ExitWallpaper()));

        _trayIcon = new NotifyIcon
        {
            Text = "Cassette World 可交互壁纸（右键可暂停或退出）",
            Icon = LoadTrayIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => TogglePause();

        Load += async (_, _) => await InitializeWallpaperAsync();
        FormClosing += (_, _) => Cleanup();
    }

    private Icon LoadTrayIcon()
    {
        try
        {
            var pngPath = Path.Combine(_webRoot, "icons", "icon-192.png");
            if (File.Exists(pngPath))
            {
                using var bmp = new Bitmap(pngPath);
                IntPtr hIcon = bmp.GetHicon();
                return (Icon)Icon.FromHandle(hIcon).Clone();
            }
        }
        catch
        {
        }
        return SystemIcons.Application;
    }

    private static string ResolveWebRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            var radio2d = Path.Combine(dir.FullName, "radio-2d");
            if (File.Exists(Path.Combine(radio2d, "index.html")))
                return radio2d;
            var candidate = Path.Combine(dir.FullName, "Cassette-player-style-music-player");
            if (File.Exists(Path.Combine(candidate, "index.html")))
                return candidate;
            if (File.Exists(Path.Combine(dir.FullName, "index.html")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return @"h:\Radio wallpaper\radio-2d";
    }

    private async Task InitializeWallpaperAsync()
    {
        try
        {
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CassetteWorldWallpaper",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            var options = new CoreWebView2EnvironmentOptions(
                "--autoplay-policy=no-user-gesture-required " +
                "--disable-background-timer-throttling " +
                "--disable-renderer-backgrounding " +
                "--ignore-gpu-blocklist " +
                "--enable-gpu-rasterization " +
                "--enable-zero-copy");
            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder, options);
            await _webView.EnsureCoreWebView2Async(env);

            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _webView.CoreWebView2.Settings.UserAgent += " CassetteWallpaper";

            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "cassette.local",
                _webRoot,
                CoreWebView2HostResourceAccessKind.Allow);

            AttachToDesktopWorkerW();
            InstallMouseHook();

            _webView.CoreWebView2.Navigate("https://cassette.local/index.html");
            _trayIcon.ShowBalloonTip(
                2500,
                "Cassette Radio 2D 壁纸已启动",
                "鼠标悬停按键可点亮放大，点击即可交互；右键托盘可暂停或退出。",
                ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"初始化壁纸失败：\n{ex.Message}", "Cassette World 壁纸", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitWallpaper();
        }
    }

    private void AttachToDesktopWorkerW()
    {
        _workerW = FindDesktopWorkerW();
        if (_workerW == IntPtr.Zero)
            return;

        var screenBounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        SetParent(Handle, _workerW);

        var pt = new POINT { X = screenBounds.Left, Y = screenBounds.Top };
        ScreenToClient(_workerW, ref pt);
        SetWindowPos(
            Handle,
            IntPtr.Zero,
            pt.X,
            pt.Y,
            screenBounds.Width,
            screenBounds.Height,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private static IntPtr FindDesktopWorkerW()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
            return IntPtr.Zero;

        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), 0x0000, 1000, out _);
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0x0000, 1000, out _);

        IntPtr workerW = IntPtr.Zero;
        EnumWindows((topHandle, _) =>
        {
            IntPtr shellView = FindWindowEx(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (shellView != IntPtr.Zero)
            {
                workerW = FindWindowEx(IntPtr.Zero, topHandle, "WorkerW", null);
                if (workerW == IntPtr.Zero)
                {
                    workerW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
                }
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (workerW == IntPtr.Zero)
            workerW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);

        return workerW != IntPtr.Zero ? workerW : progman;
    }

    private void InstallMouseHook()
    {
        _mouseProc = MouseHookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_paused && _webView.CoreWebView2 != null)
        {
            int msg = wParam.ToInt32();
            var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

            bool isMove = msg == WM_MOUSEMOVE;
            bool isClick = msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP ||
                           msg == WM_RBUTTONDOWN || msg == WM_RBUTTONUP;
            bool isWheel = msg == WM_MOUSEWHEEL;
            bool onDesktop = (isMove || isClick || isWheel) && IsPointOnDesktop(hookStruct.pt);

            if (isMove)
            {
                long nowTick = Environment.TickCount64;
                if (nowTick - _lastMoveTick < 16)
                    return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                _lastMoveTick = nowTick;

                if (onDesktop)
                {
                    _wasOnDesktop = true;
                    var hoverPt = hookStruct.pt;
                    ScreenToClient(_webView.Handle, ref hoverPt);
                    BeginInvoke(() =>
                    {
                        try { _webView.CoreWebView2?.PostWebMessageAsString($"{hoverPt.X},{hoverPt.Y}"); }
                        catch { }
                    });
                }
                else if (_wasOnDesktop)
                {
                    _wasOnDesktop = false;
                    BeginInvoke(() =>
                    {
                        try { _webView.CoreWebView2?.PostWebMessageAsString("-1,-1"); }
                        catch { }
                    });
                }
            }

            if (onDesktop)
            {
                IntPtr targetHwnd = GetRenderWidgetHwnd();
                if (targetHwnd != IntPtr.Zero)
                {
                    if (isWheel)
                    {
                        int delta = unchecked((short)((hookStruct.mouseData >> 16) & 0xFFFF));
                        IntPtr wheelWParam = (IntPtr)((delta << 16) & 0xFFFF0000);
                        IntPtr wheelLParam = MakeLParam(hookStruct.pt.X, hookStruct.pt.Y);
                        PostMessage(targetHwnd, WM_MOUSEWHEEL, wheelWParam, wheelLParam);
                    }
                    else if (isClick)
                    {
                        var clientPt = hookStruct.pt;
                        ScreenToClient(targetHwnd, ref clientPt);
                        IntPtr clientLParam = MakeLParam(clientPt.X, clientPt.Y);
                        IntPtr btnWParam = msg switch
                        {
                            WM_LBUTTONDOWN => (IntPtr)0x0001,
                            WM_RBUTTONDOWN => (IntPtr)0x0002,
                            _ => IntPtr.Zero
                        };
                        PostMessage(targetHwnd, msg, btnWParam, clientLParam);
                    }
                }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr GetRenderWidgetHwnd()
    {
        if (_cachedRenderHwnd != IntPtr.Zero && IsWindow(_cachedRenderHwnd))
            return _cachedRenderHwnd;

        IntPtr found = IntPtr.Zero;
        EnumChildWindows(_webView.Handle, (hwnd, _) =>
        {
            var sb = new StringBuilder(64);
            GetClassName(hwnd, sb, sb.Capacity);
            if (sb.ToString() == "Chrome_RenderWidgetHostHWND")
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        _cachedRenderHwnd = found;
        return found;
    }

    private static bool IsPointOnDesktop(POINT pt)
    {
        IntPtr hwnd = WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero)
            return false;

        var sb = new StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        string cls = sb.ToString();

        if (cls == "SysListView32")
        {
            IntPtr parent = GetParent(hwnd);
            if (parent != IntPtr.Zero)
            {
                var psb = new StringBuilder(64);
                GetClassName(parent, psb, psb.Capacity);
                return psb.ToString() == "SHELLDLL_DefView";
            }
        }

        return cls == "SHELLDLL_DefView" || cls == "WorkerW" || cls == "Progman";
    }

    private static IntPtr MakeLParam(int lo, int hi) =>
        (IntPtr)((hi << 16) | (lo & 0xFFFF));

    private async void TogglePause()
    {
        _paused = !_paused;
        _pauseItem.Text = _paused ? "恢复渲染" : "暂停渲染";
        _trayIcon.Text = _paused
            ? "Cassette World 可交互壁纸（已暂停）"
            : "Cassette World 可交互壁纸（运行中）";

        if (_webView.CoreWebView2 != null)
        {
            try
            {
                await _webView.CoreWebView2.ExecuteScriptAsync(
                    $"window.__wallpaperSleeping={(_paused ? "true" : "false")};");
            }
            catch
            {
            }
        }
        Visible = !_paused;
    }

    private void Cleanup()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
        if (IsHandleCreated && _workerW != IntPtr.Zero)
        {
            SetParent(Handle, IntPtr.Zero);
        }
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }

    private void ExitWallpaper()
    {
        Cleanup();
        Close();
        Application.Exit();
    }

    #region Win32 Interop

    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MOUSEWHEEL = 0x020A;

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT Point);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    #endregion
}
