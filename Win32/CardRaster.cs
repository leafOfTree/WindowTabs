using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Bemo.Win32.Forms
{
    /// <summary>
    /// The moving card and the resting fan use bilinear sampling. GDI+ resamples
    /// the entire transformed face on each step. Work directly on the premultiplied
    /// pixels in the exposed rectangle. The raised preview has its own sharp path.
    /// </summary>
    public static class CardRaster
    {
        const PixelFormat Format = PixelFormat.Format32bppPArgb;
        const int Shift = 22;
        const long Unit = 1L << Shift;

        // A vacant byte above each channel lets one multiply interpolate all four.
        const ulong Mask = 0x00ff00ff00ff00ffUL;
        const ulong Half = 0x0080008000800080UL;
        static ulong Spread(uint pixel) => (pixel | (ulong)pixel << 24) & Mask;
        static uint Pack(ulong value) => (uint)((value & 0x00ff00ffUL) | ((value >> 24) & 0xff00ff00UL));
        static ulong Mix(ulong a, ulong b, uint f) => ((a * (256 - f) + b * f + Half) >> 8) & Mask;

        // The clip is in device pixels, before applying the card's transform.
        public static void Draw(Bitmap layer, Graphics graphics, Bitmap picture, Size size, Rectangle clip)
        {
            using var matrix = graphics.Transform;
            var axis = matrix.Elements;
            if (layer.PixelFormat != Format || picture.PixelFormat != Format ||
                (axis[1] == 0 && axis[2] == 0) || !matrix.IsInvertible || size.Width <= 0 || size.Height <= 0)
            {
                graphics.DrawImage(picture, new Rectangle(Point.Empty, size));
                return;
            }

            float dx = axis[0] * size.Width, dy = axis[1] * size.Width;
            float ex = axis[2] * size.Height, ey = axis[3] * size.Height;
            int left = (int)Math.Floor(axis[4] + Math.Min(0, dx) + Math.Min(0, ex));
            int top = (int)Math.Floor(axis[5] + Math.Min(0, dy) + Math.Min(0, ey));
            int right = (int)Math.Ceiling(axis[4] + Math.Max(0, dx) + Math.Max(0, ex));
            int bottom = (int)Math.Ceiling(axis[5] + Math.Max(0, dy) + Math.Max(0, ey));
            var bounds = Rectangle.FromLTRB(left, top, right, bottom);
            bounds.Intersect(clip);
            bounds.Intersect(new Rectangle(Point.Empty, layer.Size));
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            matrix.Invert();
            var source = picture.LockBits(new Rectangle(Point.Empty, picture.Size), ImageLockMode.ReadOnly, Format);
            try
            {
                var target = layer.LockBits(bounds, ImageLockMode.ReadWrite, Format);
                try { Composite(target, source, bounds, size, matrix.Elements); }
                finally { layer.UnlockBits(target); }
            }
            finally { picture.UnlockBits(source); }
        }

        static unsafe void Composite(BitmapData dst, BitmapData src, Rectangle bounds, Size size, float[] inverse)
        {
            // Start in global coordinates so a strip repaint samples exactly the
            // same pixels as a full repaint. Angles and shear are already inverted.
            double sx = (double)src.Width * Unit / size.Width, sy = (double)src.Height * Unit / size.Height;
            long du = (long)Math.Round(inverse[0] * sx), dv = (long)Math.Round(inverse[1] * sy);
            long u0 = (long)Math.Round(inverse[4] * sx) + du * bounds.Left;
            long v0 = (long)Math.Round(inverse[5] * sy) + dv * bounds.Left;
            int limitX = src.Width - 1, limitY = src.Height - 1;
            for (int y = 0; y < dst.Height; y++)
            {
                uint* row = (uint*)((byte*)dst.Scan0 + (long)y * dst.Stride);
                long u = u0 + (long)Math.Round((bounds.Top + y) * (double)inverse[2] * sx);
                long v = v0 + (long)Math.Round((bounds.Top + y) * (double)inverse[3] * sy);
                for (int x = 0; x < dst.Width; x++, u += du, v += dv)
                {
                    int i = (int)(u >> Shift), j = (int)(v >> Shift);
                    // Only read a complete 2x2 neighbourhood. The last row and
                    // column of the rounded face are its transparent fringe.
                    if ((uint)i >= (uint)limitX || (uint)j >= (uint)limitY) continue;
                    uint* a = (uint*)((byte*)src.Scan0 + (long)j * src.Stride) + i;
                    uint* b = (uint*)((byte*)a + src.Stride);
                    uint fx = (uint)(u >> (Shift - 8)) & 255, fy = (uint)(v >> (Shift - 8)) & 255;
                    ulong upper = Mix(Spread(a[0]), Spread(a[1]), fx);
                    ulong lower = Mix(Spread(b[0]), Spread(b[1]), fx);
                    uint pixel = Pack(Mix(upper, lower, fy));
                    uint remaining = 255 - (pixel >> 24);
                    if (remaining != 0)
                    {
                        // Convert 0..255 to 0..256 before applying source-over.
                        remaining += remaining >> 7;
                        pixel += Pack(((Spread(row[x]) * remaining + Half) >> 8) & Mask);
                    }
                    row[x] = pixel;
                }
            }
        }
    }
}
