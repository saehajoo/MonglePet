using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using MonglePet.Core.Movement;
using MonglePet.Settings;
using MonglePet.Shell;

namespace MonglePet.Windows.Overlay;

internal static class MovementBoundaryPreview
{
    private static readonly List<nint> Windows = [];
    private static DispatcherQueueTimer? _timer;
    private static long _expires;
    private static string _screenSignature = "";
    private static readonly WindowsMonitorPlacementService Monitors = new();
    internal static IReadOnlyList<nint> Handles => Windows.ToArray();

    public static void Show(MovementBoundarySettings boundary)
    {
        Cancel();
        var screens = Monitors.AvailableWorkAreas();
        _screenSignature = string.Join("|", screens);
        var resolved = MovementBoundaryResolver.Resolve(boundary, screens.Select(s => new MovementScreen(s.Identifier,
            new MovementRect(s.Left, s.Top, s.Width, s.Height))).ToArray());
        try
        {
            foreach (var screen in resolved)
            {
                var r = screen.WorkArea;
                int x = (int)Math.Round(r.X), y = (int)Math.Round(r.Y);
                int w = Math.Max(1, (int)Math.Round(r.Width)), h = Math.Max(1, (int)Math.Round(r.Height));
                Add(x,y,w,Math.Min(3,h)); Add(x,y+h-Math.Min(3,h),w,Math.Min(3,h));
                Add(x,y,Math.Min(3,w),h); Add(x+w-Math.Min(3,w),y,Math.Min(3,w),h);
            }
            _expires = Environment.TickCount64 + 4000;
            _timer ??= DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(100);
            _timer.Tick -= Tick; _timer.Tick += Tick; _timer.Start();
        }
        catch { Cancel(); throw; }
    }
    private static void Add(int x, int y, int width, int height)
    {
        // STATIC white rectangle, layered + transparent + toolwindow + noactivate + topmost.
        nint hwnd = CreateWindowExW(0x080800A8, "STATIC", "MonglePet movement range", 0x80000006,
            x,y,width,height,0,0,0,0);
        if (hwnd == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        Windows.Add(hwnd);
        if (!SetLayeredWindowAttributes(hwnd,0,210,2)) throw new Win32Exception(Marshal.GetLastWin32Error());
        ShowWindow(hwnd,4); // SW_SHOWNOACTIVATE; layered WS_EX_TRANSPARENT passes all pointer input.
    }
    private static void Tick(DispatcherQueueTimer sender, object args)
    {
        try { if (Environment.TickCount64 >= _expires || string.Join("|", Monitors.AvailableWorkAreas()) != _screenSignature) Cancel(); }
        catch { Cancel(); }
    }
    public static void Cancel()
    {
        _timer?.Stop();
        foreach (nint window in Windows) DestroyWindow(window);
        Windows.Clear();
    }
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll", SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(nint hwnd,uint color,byte alpha,uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd,int cmd);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
}
