using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace BangHe
{
    internal static class ChatTab
    {
        static readonly int[] Icon = {
            0, 0, 0, 0, 0x1FC00, 0xFFF00, 0x1C03C0, 0x3000E0, 0x600070, 0xC00030,
            0xC00018, 0x1800018, 0x1800008, 0x1800008, 0x1800008, 0x1800008,
            0x1800018, 0xC00018, 0x600030, 0x700060, 0x3800C0, 0xF0EC0, 0x3FFC0,
            0x1E0, 0, 0, 0, 0
        };

        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder title, int size);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr param, IntPtr position);

        static bool Matches(Bitmap sample, double scale, bool selected)
        {
            int errors = 0;
            for (int row = 0; row < Icon.Length; row++)
            {
                for (int column = 0; column < 28; column++)
                {
                    var pixel = sample.GetPixel((int)Math.Round(column * 2 * scale), (int)Math.Round(row * 2 * scale));
                    bool stroke = (Icon[row] & (1 << column)) != 0;
                    bool gray = Math.Abs(pixel.R - pixel.G) <= 16 && Math.Abs(pixel.B - pixel.G) <= 16;
                    bool green = pixel.G > 130 && pixel.G > pixel.R + 80 && pixel.G > pixel.B + 35;
                    bool inside = (Icon[row] >> column) != 0 && (Icon[row] & ((2 << column) - 1)) != 0;
                    bool background = gray && pixel.R >= 163;
                    bool fits = selected ? (inside ? green : background)
                        : (stroke ? gray && pixel.R >= 65 && pixel.R < 163 : background);
                    if (!fits && ++errors > 36) return false;
                }
            }
            return true;
        }

        static bool Locate(IntPtr window, bool selected, out Point center)
        {
            center = Point.Empty;
            if (window != Watch.GetForegroundWindow() || !Watch.Restored(window)) return false;
            var title = new StringBuilder(32);
            GetWindowText(window, title, title.Capacity);
            if (title.ToString() != "微信") return false;
            double scale = GetDpiForWindow(window) / 216.0;
            if (scale < 0.4 || scale > 2) return false;
            var origin = new Point((int)Math.Round(41 * scale), (int)Math.Round(229 * scale));
            int side = (int)Math.Ceiling(56 * scale);
            center = new Point(origin.X + side / 2, origin.Y + side / 2);
            if (!ClientToScreen(window, ref origin) || WindowFromPoint(origin) != window ||
                WindowFromPoint(new Point(origin.X + side - 1, origin.Y + side - 1)) != window ||
                WindowFromPoint(new Point(origin.X + side / 2, origin.Y + side / 2)) != window) return false;
            using (var sample = new Bitmap(side, side))
            {
                using (var graphics = Graphics.FromImage(sample))
                    graphics.CopyFromScreen(origin, Point.Empty, sample.Size);
                return Matches(sample, scale, selected);
            }
        }

        public static bool Selected(IntPtr window)
        {
            Point center;
            try { return Locate(window, true, out center); }
            catch (Exception) { return false; }
        }

        static bool GreenIcon(IntPtr window, double scale, int centerX, int centerY, bool compass)
        {
            int radius = (int)Math.Round((compass ? 18 : 26) * scale);
            var origin = new Point((int)Math.Round(centerX * scale) - radius, (int)Math.Round(centerY * scale) - radius);
            if (!ClientToScreen(window, ref origin) || WindowFromPoint(new Point(origin.X + radius, origin.Y + radius)) != window)
                return false;
            using (var sample = new Bitmap(2 * radius, 2 * radius))
            {
                using (var graphics = Graphics.FromImage(sample))
                    graphics.CopyFromScreen(origin, Point.Empty, sample.Size);
                int green = 0, white = 0, total = 0;
                for (int row = -radius; row < radius; row++)
                {
                    for (int column = -radius; column < radius; column++)
                    {
                        if (compass && row * row + column * column > radius * radius) continue;
                        var pixel = sample.GetPixel(column + radius, row + radius);
                        if (pixel.G > 130 && pixel.G > pixel.R + 80 && pixel.G > pixel.B + 35) green++;
                        else if (pixel.R > 190 && pixel.G > 215 && pixel.B > 190) white++;
                        total++;
                    }
                }
                if (compass) return green > total * 0.68 && green < total * 0.97;
                return green > total * 0.62 && white > total * 0.045 && white < total * 0.36;
            }
        }

        public static bool DiscoverySelected(IntPtr window)
        {
            if (window != Watch.GetForegroundWindow() || !Watch.Restored(window)) return false;
            var title = new StringBuilder(32);
            GetWindowText(window, title, title.Capacity);
            double scale = GetDpiForWindow(window) / 216.0;
            if (title.ToString() != "微信" || scale < 0.4 || scale > 2) return false;
            try
            {
                return GreenIcon(window, scale, 68, 581, true) && GreenIcon(window, scale, 216, 342, false)
                    && window == Watch.GetForegroundWindow();
            }
            catch (Exception) { return false; }
        }

        public static bool Select(Watch.Match target, Func<bool> current)
        {
            Point center;
            if (!current() || !target.Valid() || !Locate(target.Handle, false, out center) || !current()) return false;
            var position = new IntPtr((center.Y << 16) | center.X);
            const uint leftDown = 0x201, leftUp = 0x202;
            return PostMessage(target.Handle, leftDown, new IntPtr(1), position)
                && PostMessage(target.Handle, leftUp, IntPtr.Zero, position);
        }
    }
}
