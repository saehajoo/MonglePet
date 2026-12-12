using System.Runtime.InteropServices;

namespace MonglePet.Shell;

internal static class UpdateBadge
{
    // Draw into a top-down, 32-bit DIB so transparent pixels keep the app icon's alpha.
    public static nint Create(nint icon, bool required)
    {
        int[] header = [40, 32, -32, (32 << 16) | 1, 0, 0, 0, 0, 0, 0, 0];
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return 0;
        nint color = CreateDIBSection(dc, header, 0, out var bits, 0, 0);
        nint mask = CreateBitmap(32, 32, 1, 1, new byte[128]);
        try
        {
            if (color == 0 || mask == 0) return 0;
            nint old = SelectObject(dc, color);
            bool drawn = DrawIconEx(dc, 0, 0, icon, 32, 32, 0, 0, 3);
            SelectObject(dc, old);
            if (!drawn) return 0;
            int radius = required ? 9 : 6;
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                int dx = x - (31 - radius), dy = y - radius;
                int d = dx * dx + dy * dy;
                if (d > radius * radius) continue;
                bool white = d > (radius - 1) * (radius - 1) ||
                    (required && Math.Abs(dx) <= 1 && (dy is >= -6 and <= 1 or >= 4 and <= 6));
                Marshal.WriteInt32(bits, 4 * (32 * y + x), unchecked((int)(white ? 0xffffffff : required ? 0xffc42932 : 0xff0069ce)));
            }
            var info = new IconInfo { Icon = 1, Color = color, Mask = mask };
            return CreateIconIndirect(ref info);
        }
        finally
        {
            DeleteObject(color);
            DeleteObject(mask);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int Icon, X, Y; public nint Mask, Color; }
    [DllImport("user32")] private static extern nint CreateIconIndirect(ref IconInfo info);
    [DllImport("user32")] private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, int step, nint brush, int flags);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, int[] header, int usage, out nint bits, nint section, int offset);
    [DllImport("gdi32")] private static extern nint CreateBitmap(int w, int h, int planes, int bpp, byte[] bits);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint bitmap);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
}
