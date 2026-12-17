using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// PhoneToggle — 投屏窗口小助手
//   鼠标侧键（默认 XBUTTON2） : 最小化 / 恢复
//   Ctrl+Alt+F9               : 同上（键盘备用）
//   Ctrl+Alt+F10              : 关闭投屏
//   Alt + 左键拖动            : 移动无边框窗口
// 参数：/button:1|2  /title:Phone  /mode:min|hide

class PhoneToggle
{
    delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData; public uint flags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")]
    static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT p);

    const int WH_MOUSE_LL = 14;
    const int WM_MOUSEMOVE = 0x0200;
    const int WM_LBUTTONDOWN = 0x0201;
    const int WM_LBUTTONUP = 0x0202;
    const int WM_XBUTTONDOWN = 0x020B;
    const int WM_XBUTTONUP = 0x020C;
    const int WM_CLOSE = 0x0010;
    const int WM_HOTKEY = 0x0312;
    const int WM_QUIT = 0x0012;
    const int VK_MENU = 0x12;
    const int SW_HIDE = 0;
    const int SW_MINIMIZE = 6;
    const int SW_RESTORE = 9;
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOACTIVATE = 0x0010;

    static LowLevelMouseProc hookProc = HookProc;   // 必须静态持有，防 GC
    static IntPtr hook = IntPtr.Zero;
    static int button = 2;
    static string title = "Phone";
    static bool hideMode = false;
    static uint mainThread;

    // 拖动状态
    static volatile bool dragging = false;
    static volatile bool dragReleased = false;
    static POINT dragStart;
    static RECT dragWin;

    static NotifyIcon tray = null;   // 托盘图标：真的最小化时也能直接点回来
    static int trayCount = 0;

    static readonly string logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "_toggle.log");
    static readonly Queue<string> logQueue = new Queue<string>();
    static readonly object logLock = new object();

    static void Log(string s)
    {
        lock (logLock) { logQueue.Enqueue(DateTime.Now.ToString("MM-dd HH:mm:ss") + " " + s); }
    }

    static void LogWriter()
    {
        while (true)
        {
            string[] lines = null;
            lock (logLock) { if (logQueue.Count > 0) { lines = logQueue.ToArray(); logQueue.Clear(); } }
            if (lines != null) { try { System.IO.File.AppendAllLines(logPath, lines); } catch { } }
            Thread.Sleep(400);
        }
    }

    static bool AltDown()
    {
        return (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                MSLLHOOKSTRUCT d = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                POINT lp;
                GetCursorPos(out lp);   // 与本进程的坐标空间一致（逻辑像素）

                if (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP)
                {
                    int btn = (int)(d.mouseData >> 16);
                    if (btn == button)
                    {
                        if (msg == WM_XBUTTONDOWN) { Log("side button " + btn); Toggle("mouse"); }
                        return (IntPtr)1;
                    }
                }
                else if (msg == WM_LBUTTONDOWN && AltDown())
                {
                    IntPtr phone = FindWindow(null, title);
                    if (phone != IntPtr.Zero)
                    {
                        RECT r;
                        if (GetWindowRect(phone, out r)
                            && lp.X >= r.Left && lp.X <= r.Right
                            && lp.Y >= r.Top && lp.Y <= r.Bottom)
                        {
                            dragging = true;
                            dragReleased = false;
                            dragStart = lp;
                            dragWin = r;
                            Log("drag start at " + lp.X + "," + lp.Y);
                            return (IntPtr)1;
                        }
                    }
                }
                // 注意：拖动期间千万不要吞掉 WM_MOUSEMOVE ——
                // 低层钩子返回 1 会把光标本身也卡住，表现为鼠标完全不动。
                else if (msg == WM_LBUTTONUP && dragging)
                {
                    dragReleased = true;   // 用钩子消息判断松开，GetAsyncKeyState 在吞掉按键后不可靠
                    return (IntPtr)1;
                }
            }
        }
        catch (Exception e)
        {
            Log("hook EX " + e.GetType().Name + ": " + e.Message);
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    static void DragLoop()
    {
        while (true)
        {
            Thread.Sleep(15);
            if (!dragging) continue;
            if (dragReleased) { dragging = false; Log("drag end"); continue; }
            try
            {
                IntPtr phone = FindWindow(null, title);
                if (phone == IntPtr.Zero) { dragging = false; continue; }

                POINT cur;
                GetCursorPos(out cur);
                int nx = dragWin.Left + (cur.X - dragStart.X);
                int ny = dragWin.Top + (cur.Y - dragStart.Y);
                SetWindowPos(phone, HWND_TOPMOST, nx, ny, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);


            }
            catch (Exception e) { Log("drag EX " + e.Message); dragging = false; }
        }
    }

    static void EnsureTray()
    {
        if (tray != null) return;
        try
        {
            tray = new NotifyIcon();
            tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
            tray.Text = "Phone mirror";
            tray.Visible = true;
            tray.DoubleClick += (s, e) => { try { Toggle("tray"); } catch { } };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Show / hide", null, (s, e) => { try { Toggle("tray"); } catch { } });
            menu.Items.Add("Close mirror", null, (s, e) => { try { CloseMirror(); } catch { } });
            tray.ContextMenuStrip = menu;
            Log("tray created");
        }
        catch (Exception e) { Log("tray EX " + e.Message); tray = null; }
    }

    static void CleanupTray()
    {
        try
        {
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
        }
        catch { }
    }

    static void Toggle(string src)
    {
        try
        {
            IntPtr h = FindWindow(null, title);
            if (h == IntPtr.Zero) { Log("toggle(" + src + "): window not found"); return; }
            if (IsIconic(h)) { ShowWindow(h, SW_RESTORE); SetForegroundWindow(h); trayCount = 0; CleanupTray(); Log("toggle(" + src + "): restored"); }
            else { ShowWindow(h, hideMode ? SW_HIDE : SW_MINIMIZE); Log("toggle(" + src + "): minimized"); if (++trayCount >= 2) EnsureTray(); }
        }
        catch (Exception e) { Log("toggle EX " + e.Message); }
    }

    static void CloseMirror()
    {
        IntPtr h = FindWindow(null, title);
        Log("close requested, hwnd=" + h);
        if (h != IntPtr.Zero) PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    static void Watchdog()
    {
        bool seen = false;
        int silent = 0;
        while (true)
        {
            Thread.Sleep(1000);
            try
            {
                bool running = Process.GetProcessesByName("scrcpy").Length > 0;
                if (running) { seen = true; silent = 0; continue; }
                if (seen) break;
                if (++silent > 180) break;
            }
            catch { }
        }
        Log("watchdog exit");
        PostThreadMessage(mainThread, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    static int Main(string[] args)
    {

        AppDomain.CurrentDomain.UnhandledException += (s, e) => Log("UNHANDLED " + e.ExceptionObject);

        foreach (string raw in args)
        {
            string a = raw.Trim();
            if (a.StartsWith("/button:", StringComparison.OrdinalIgnoreCase)) int.TryParse(a.Substring(8), out button);
            else if (a.StartsWith("/title:", StringComparison.OrdinalIgnoreCase)) title = a.Substring(7);
            else if (a.Equals("/mode:hide", StringComparison.OrdinalIgnoreCase)) hideMode = true;
        }
        if (button != 1 && button != 2) button = 2;

        bool created;
        using (Mutex mtx = new Mutex(true, "PhoneToggle_SingleInstance", out created))
        {
            if (!created) return 0;

            Thread lw = new Thread(LogWriter); lw.IsBackground = true; lw.Start();

            mainThread = GetCurrentThreadId();
            hook = SetWindowsHookEx(WH_MOUSE_LL, hookProc, GetModuleHandle(null), 0);
            Log("start button=" + button + " hook=" + hook + " err=" + Marshal.GetLastWin32Error());

            bool hk1 = RegisterHotKey(IntPtr.Zero, 1, 0x0001 | 0x0002, 0x78);  // Ctrl+Alt+F9
            bool hk2 = RegisterHotKey(IntPtr.Zero, 2, 0x0001 | 0x0002, 0x79);  // Ctrl+Alt+F10
            Log("hotkeys F9=" + hk1 + " F10=" + hk2);

            Thread t = new Thread(Watchdog); t.IsBackground = true; t.Start();
            Thread dt = new Thread(DragLoop); dt.IsBackground = true; dt.Start();

            MSG msg;
            int r;
            while ((r = GetMessage(out msg, IntPtr.Zero, 0, 0)) > 0)
            {
                if (msg.message == 0x0202)   // 托盘菜单点击后再跑一遍消息循环
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                    continue;
                }
                if (msg.message == WM_HOTKEY)
                {
                    int id = msg.wParam.ToInt32();
                    if (id == 1) { Log("hotkey F9"); Toggle("hotkey"); }
                    else if (id == 2) { Log("hotkey F10"); CloseMirror(); }
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            Log("exit r=" + r);
            CleanupTray();
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }
        return 0;
    }
}










