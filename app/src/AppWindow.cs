// CV Belmont's Curse Tracker — ventana de escritorio (Win32 + WebView2).
// La interfaz vive dentro de la ventana; nada se abre en el navegador.
// El servidor TCP local sigue corriendo solo para recibir al mod CV Live Tracker.
#pragma warning disable CA1416
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace CVDatabook;

static class AppWindow
{
    public const string AppName = "Castlevania Tracker";
    const string WndClass = "CVBelmontsCurseTrackerWindow";
    const string Origin = "https://app.cvtracker.example";
    const string Home = "/castlevania-belmonts-curse/app/index.html";

    const int WM_DESTROY = 0x0002, WM_SIZE = 0x0005, WM_MOVE = 0x0003, WM_CLOSE = 0x0010, WM_GETMINMAXINFO = 0x0024;
    const int WM_SYSCOMMAND = 0x0112, WM_SETFOCUS = 0x0007, WM_APP_RUN = 0x8002, WM_DPICHANGED = 0x02E0;
    const int SC_TOPMOST = 0x1F10, SC_SAVES = 0x1F20, SC_OPENSAVES = 0x1F30, SC_RELOAD = 0x1F40, SC_HOME = 0x1F50, SC_ABOUT = 0x1F60;

    static IntPtr hwnd;
    static WndProc procKeep;
    static DatabookServer server;
    static Settings settings;
    static CoreWebView2Environment env;
    static CoreWebView2Controller controller;
    static CoreWebView2 web;
    static WinSyncContext sync;
    static bool topmost;

    [STAThread]
    static int Main(string[] args)
    {
        using var mutex = new Mutex(true, "CVBelmontsCurseTracker", out bool first);
        if (!first)
        {
            var other = FindWindow(WndClass, null);
            if (other != IntPtr.Zero)
            {
                ShowWindow(other, 9); // SW_RESTORE
                SetForegroundWindow(other);
            }
            return 0;
        }
        SetProcessDpiAwarenessContext(new IntPtr(-4)); // per-monitor v2

        var baseDir = AppContext.BaseDirectory;
        settings = Settings.Load();
        server = new DatabookServer(Path.Combine(baseDir, "site"),
            string.IsNullOrWhiteSpace(settings.SavesDir) ? DatabookServer.DefaultSavesDir() : Environment.ExpandEnvironmentVariables(settings.SavesDir));
        try { server.Start(8000); } catch { /* sin puerto libre: la app funciona, solo el mod no podrá conectar */ }

        // ventana
        procKeep = WindowProc;
        var hInst = GetModuleHandle(null);
        var ico = Path.Combine(baseDir, "app.ico");
        IntPtr big = File.Exists(ico) ? LoadImage(IntPtr.Zero, ico, 1, 48, 48, 0x10) : IntPtr.Zero;
        IntPtr small = File.Exists(ico) ? LoadImage(IntPtr.Zero, ico, 1, 16, 16, 0x10) : IntPtr.Zero;
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            style = 0x3, // CS_HREDRAW | CS_VREDRAW
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procKeep),
            hInstance = hInst,
            hIcon = big,
            hIconSm = small,
            hCursor = LoadCursor(IntPtr.Zero, (IntPtr)32512),
            hbrBackground = CreateSolidBrush(0x00211B18), // BGR de oklch(18% .015 255)
            lpszClassName = WndClass,
        };
        RegisterClassEx(ref wc);

        var (x, y, w, h, max) = InitialPlacement();
        hwnd = CreateWindowEx(0, WndClass, AppName, 0x00CF0000 /* WS_OVERLAPPEDWINDOW */, x, y, w, h, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        int dark = 1;
        if (DwmSetWindowAttribute(hwnd, 20, ref dark, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref dark, 4);
        int caption = 0x00211B18;
        DwmSetWindowAttribute(hwnd, 35, ref caption, 4); // DWMWA_CAPTION_COLOR (Win11)
        int captionText = 0x00F0EAE6; // texto claro en la barra de título
        DwmSetWindowAttribute(hwnd, 36, ref captionText, 4); // DWMWA_TEXT_COLOR
        BuildSystemMenu();
        ShowWindow(hwnd, max ? 3 : 1);
        UpdateWindow(hwnd);

        sync = new WinSyncContext(hwnd);
        SynchronizationContext.SetSynchronizationContext(sync);
        _ = InitWebView();

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        server.Stop();
        return 0;
    }

    // ---------- WebView2 ----------
    static async Task InitWebView()
    {
        try
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CVBelmontsCurseTracker", "WebView2");
            env = await CoreWebView2Environment.CreateAsync(null, data);
            controller = await env.CreateCoreWebView2ControllerAsync(hwnd);
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException || e.GetType().Name.Contains("RuntimeNotFound"))
        {
            var r = MessageBoxW(hwnd, "Falta el componente Microsoft Edge WebView2 Runtime (viene con Windows 10/11 actualizado).\n\n¿Abrir la página de descarga de Microsoft?", AppName, 0x4 | 0x30);
            if (r == 6) OpenExternal("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
            DestroyWindow(hwnd);
            return;
        }
        catch (Exception e)
        {
            MessageBoxW(hwnd, "No se pudo iniciar la ventana:\n" + e.Message, AppName, 0x10);
            DestroyWindow(hwnd);
            return;
        }

        controller.DefaultBackgroundColor = Color.FromArgb(255, 0x18, 0x1B, 0x21);
        web = controller.CoreWebView2;
        var s = web.Settings;
        s.AreDevToolsEnabled = Environment.GetCommandLineArgs().Contains("--devtools");
        s.IsStatusBarEnabled = false;
        s.AreDefaultScriptDialogsEnabled = true;
        s.IsZoomControlEnabled = true;
        s.IsGeneralAutofillEnabled = false;
        s.IsPasswordAutosaveEnabled = false;

        web.AddWebResourceRequestedFilter(Origin + "/*", CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += OnResource;
        web.NavigationStarting += (_, e) =>
        {
            if (e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
            if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                OpenExternal(e.Uri);
                return;
            }
            // la ventana siempre muestra el shell; cualquier otra página se abre dentro de él
            var path = new Uri(e.Uri).AbsolutePath;
            if (!path.StartsWith("/castlevania-belmonts-curse/app/", StringComparison.OrdinalIgnoreCase) && web.Source.Contains("/castlevania-belmonts-curse/app/"))
            {
                e.Cancel = true;
                _ = web.ExecuteScriptAsync($"window.cvShell && cvShell.open({JsonSerializer.Serialize(e.Uri)})");
            }
        };
        web.FrameNavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase) && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                OpenExternal(e.Uri);
            }
        };
        web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase))
                _ = web.ExecuteScriptAsync($"window.cvShell && cvShell.open({JsonSerializer.Serialize(e.Uri)})");
            else OpenExternal(e.Uri);
        };
        web.DocumentTitleChanged += (_, _) =>
        {
            var t = (web.DocumentTitle ?? "").Replace(" | Castlevania: Belmont's Curse Databook", "").Trim();
            SetWindowText(hwnd, string.IsNullOrEmpty(t) || t == AppName ? AppName : $"{AppName}  ·  {t}");
        };
        web.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                web.Reload();
        };
        await web.AddScriptToExecuteOnDocumentCreatedAsync(@"
            window.cvApp = { version: '1.0.0' };
            (() => {
              const mark = () => { if (!document.documentElement) return false; document.documentElement.classList.add('cv-app'); return true; };
              if (!mark()) new MutationObserver((m, o) => { if (mark()) o.disconnect(); }).observe(document, { childList: true });
            })();
            document.addEventListener('DOMContentLoaded', () => {
              if (!document.querySelector('link[data-cv-app]')) {
                const l = document.createElement('link');
                l.rel = 'stylesheet'; l.href = '/castlevania-belmonts-curse/assets/cv-app.css'; l.dataset.cvApp = '';
                document.head.append(l);
              }
            });");
        Resize();
        web.Navigate(Origin + Home);
    }

    static async void OnResource(object sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var uri = new Uri(e.Request.Uri);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in e.Request.Headers) headers[kv.Key] = kv.Value;
            byte[] body = Array.Empty<byte>();
            if (e.Request.Content != null)
            {
                using var ms = new MemoryStream();
                await e.Request.Content.CopyToAsync(ms);
                body = ms.ToArray();
            }
            var r = await server.HandleAsync(e.Request.Method, Uri.UnescapeDataString(uri.AbsolutePath), uri.Query.TrimStart('?'), headers, body);
            var sb = new StringBuilder($"Content-Type: {r.Type}");
            if (r.Headers != null) foreach (var kv in r.Headers) sb.Append($"\r\n{kv.Key}: {kv.Value}");
            e.Response = env.CreateWebResourceResponse(new MemoryStream(r.Body), r.Status, Reason(r.Status), sb.ToString());
        }
        catch (Exception ex)
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(ex.Message)), 500, "Error", "Content-Type: text/plain");
        }
        finally
        {
            deferral.Complete();
        }
    }

    static string Reason(int c) => c switch { 200 => "OK", 304 => "Not Modified", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };

    static void Resize()
    {
        if (controller == null) return;
        GetClientRect(hwnd, out RECT rc);
        controller.Bounds = new Rectangle(0, 0, rc.Right - rc.Left, rc.Bottom - rc.Top);
    }

    // ---------- menú de la ventana (clic derecho en la barra de título) ----------
    static void BuildSystemMenu()
    {
        var m = GetSystemMenu(hwnd, false);
        AppendMenu(m, 0x800, 0, null);
        AppendMenu(m, 0, SC_HOME, "Ir a What to do?");
        AppendMenu(m, 0, SC_RELOAD, "Recargar todo");
        AppendMenu(m, 0, SC_TOPMOST, "Siempre encima");
        AppendMenu(m, 0x800, 0, null);
        AppendMenu(m, 0, SC_OPENSAVES, "Abrir carpeta de saves");
        AppendMenu(m, 0, SC_SAVES, "Cambiar carpeta de saves…");
        AppendMenu(m, 0x800, 0, null);
        AppendMenu(m, 0, SC_ABOUT, "Acerca de…");
    }

    static bool OnSysCommand(int id)
    {
        switch (id)
        {
            case SC_HOME: _ = web?.ExecuteScriptAsync("window.cvShell && cvShell.open('/castlevania-belmonts-curse/what-to-do/')"); return true;
            case SC_RELOAD: web?.Reload(); return true;
            case SC_TOPMOST:
                topmost = !topmost;
                SetWindowPos(hwnd, topmost ? new IntPtr(-1) : new IntPtr(-2), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
                CheckMenuItem(GetSystemMenu(hwnd, false), SC_TOPMOST, topmost ? 0x8 : 0x0);
                return true;
            case SC_OPENSAVES:
                if (Directory.Exists(server.SavesDir)) Process.Start("explorer.exe", $"\"{server.SavesDir}\"");
                else MessageBoxW(hwnd, "Todavía no existe:\n" + server.SavesDir, AppName, 0x40);
                return true;
            case SC_SAVES:
                var picked = PickFolder("Carpeta de saves de Castlevania: Belmont's Curse");
                if (picked != null)
                {
                    server.SavesDir = picked;
                    settings.SavesDir = picked;
                    settings.Save();
                    web?.Reload();
                }
                return true;
            case SC_ABOUT:
                MessageBoxW(hwnd, $"{AppName} 1.0.0\n\nGuía: copia offline de atma.gg.\nContenido del juego: sus dueños.\n\nSaves: {server.SavesDir}\nMod CV Live Tracker: puerto {(server.Port == 0 ? "sin puerto" : server.Port.ToString())}", AppName, 0x40);
                return true;
        }
        return false;
    }

    // ---------- ventana ----------
    static (int x, int y, int w, int h, bool max) InitialPlacement()
    {
        int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
        int w = Math.Min(1480, sw - 80), h = Math.Min(940, sh - 100);
        if (settings.W > 400 && settings.H > 300 && settings.X > -10000 && settings.X < sw - 100 && settings.Y > -50 && settings.Y < sh - 100)
            return (settings.X, settings.Y, settings.W, settings.H, settings.Max);
        return ((sw - w) / 2, (sh - h) / 2, w, h, false);
    }

    static void SavePlacement()
    {
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (GetWindowPlacement(hwnd, ref wp))
        {
            var r = wp.rcNormalPosition;
            settings.X = r.Left; settings.Y = r.Top; settings.W = r.Right - r.Left; settings.H = r.Bottom - r.Top;
            settings.Max = wp.showCmd == 3;
        }
        settings.Save();
    }

    static IntPtr WindowProc(IntPtr h, int msg, IntPtr w, IntPtr l)
    {
        switch (msg)
        {
            case WM_APP_RUN: sync?.Drain(); return IntPtr.Zero;
            case WM_SIZE: Resize(); break;
            case WM_MOVE: controller?.NotifyParentWindowPositionChanged(); break;
            case WM_SETFOCUS: try { controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { } break;
            case WM_GETMINMAXINFO:
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(l);
                mmi.ptMinTrackSize = new POINT { X = 900, Y = 600 };
                Marshal.StructureToPtr(mmi, l, false);
                return IntPtr.Zero;
            case WM_DPICHANGED:
                var nr = Marshal.PtrToStructure<RECT>(l);
                SetWindowPos(h, IntPtr.Zero, nr.Left, nr.Top, nr.Right - nr.Left, nr.Bottom - nr.Top, 0x4 | 0x10);
                return IntPtr.Zero;
            case WM_SYSCOMMAND:
                if (OnSysCommand((int)w & 0xFFF0)) return IntPtr.Zero;
                break;
            case WM_CLOSE:
                SavePlacement();
                controller?.Close();
                DestroyWindow(h);
                return IntPtr.Zero;
            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProc(h, msg, w, l);
    }

    static void OpenExternal(string url)
    {
        if (!(url.StartsWith("http://") || url.StartsWith("https://"))) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    static string PickFolder(string title)
    {
        var bi = new BROWSEINFO { hwndOwner = hwnd, lpszTitle = title, ulFlags = 0x1 | 0x40 }; // RETURNONLYFSDIRS | NEWDIALOGSTYLE
        var pidl = SHBrowseForFolder(ref bi);
        if (pidl == IntPtr.Zero) return null;
        var sb = new StringBuilder(1024);
        bool ok = SHGetPathFromIDList(pidl, sb);
        Marshal.FreeCoTaskMem(pidl);
        return ok ? sb.ToString() : null;
    }

    // SynchronizationContext que corre las continuaciones en el hilo de la ventana
    sealed class WinSyncContext : SynchronizationContext
    {
        readonly IntPtr target;
        readonly ConcurrentQueue<(SendOrPostCallback, object)> q = new();
        readonly int threadId = Environment.CurrentManagedThreadId;
        public WinSyncContext(IntPtr h) { target = h; }
        public override void Post(SendOrPostCallback d, object state)
        {
            q.Enqueue((d, state));
            PostMessage(target, WM_APP_RUN, IntPtr.Zero, IntPtr.Zero);
        }
        public override void Send(SendOrPostCallback d, object state)
        {
            if (Environment.CurrentManagedThreadId == threadId) { d(state); return; }
            using var done = new ManualResetEventSlim();
            Post(_ => { try { d(state); } finally { done.Set(); } }, null);
            done.Wait();
        }
        public override SynchronizationContext CreateCopy() => this;
        public void Drain()
        {
            while (q.TryDequeue(out var item)) item.Item1(item.Item2);
        }
    }

    // ---------- Win32 ----------
    delegate IntPtr WndProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public int cbSize; public int style; public IntPtr lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
        public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
        public string lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
    }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public int message; public IntPtr wParam, lParam; public int time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)] struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMinPosition, ptMaxPosition; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct BROWSEINFO { public IntPtr hwndOwner; public IntPtr pidlRoot; public IntPtr pszDisplayName; public string lpszTitle; public uint ulFlags; public IntPtr lpfn; public IntPtr lParam; public int iImage; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool UpdateWindow(IntPtr h);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMessage(out MSG m, IntPtr h, int min, int max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowText(IntPtr h, string text);
    [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr h, bool revert);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenu(IntPtr m, uint flags, int id, string text);
    [DllImport("user32.dll")] static extern int CheckMenuItem(IntPtr m, int id, int check);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string text, string caption, int type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr inst, string name, int type, int cx, int cy, int flags);
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr inst, IntPtr name);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(int color);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHBrowseForFolder(ref BROWSEINFO bi);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool SHGetPathFromIDList(IntPtr pidl, StringBuilder path);
}

sealed class Settings
{
    public string SavesDir { get; set; }
    public string LastPage { get; set; }
    public int X { get; set; } = -99999;
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    public bool Max { get; set; }

    public static string PathFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CVBelmontsCurseTracker", "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathFile)) ?? new Settings(); }
        catch { return new Settings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathFile));
            File.WriteAllText(PathFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
