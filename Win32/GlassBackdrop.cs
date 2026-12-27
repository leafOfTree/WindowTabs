using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Bemo.Win32.Forms
{
    // The original HWND owns input, the live backdrop and the strip's position.
    // The one child moves with it and only displays the foreground ARGB frame.
    public sealed class GlassBackdrop : IDisposable
    {
        private readonly IntPtr window;
        private HostBackdrop host;
        private IntPtr foreground;
        private bool unavailable;
        private Size size;
        private byte[] mask = Array.Empty<byte>();
        private byte[] shadow;
        private readonly List<Rectangle> clip = new List<Rectangle>();
        public bool Active { get; private set; }

        public GlassBackdrop(IntPtr window) { this.window = window; }

        // The shadow cache retains this snapshot. Never modify a published mask.
        public byte[] ShadowMask
        {
            get
            {
                if (!Active) return null;
                if (shadow != null) return shadow;
                shadow = new byte[mask.Length];
                for (int i = 0; i < mask.Length; ++i)
                    shadow[i] = mask[i] <= 1 ? (byte)0 : mask[i];
                return shadow;
            }
        }

        private bool Attach()
        {
            host = new HostBackdrop();
            if (!host.Attach(window)) return false;
            int flags = WindowsExtendedStyles.WS_EX_LAYERED | WindowsExtendedStyles.WS_EX_NOACTIVATE |
                        WindowsExtendedStyles.WS_EX_TRANSPARENT | WindowsExtendedStyles.WS_EX_NOPARENTNOTIFY;
            foreground = WinUserApi.CreateWindowEx(flags, "STATIC", "", WindowsStyles.WS_CHILD,
                0, 0, 0, 0, window, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            return foreground != IntPtr.Zero;
        }

        // Alpha 1 is a deliberate hit target in the empty part of the strip.
        // It must stay interactive without blurring the window underneath it.
        private unsafe bool Changed(Bitmap image, byte threshold)
        {
            bool changed = size != image.Size || !Active;
            size = image.Size;
            if (mask.Length != size.Width * size.Height)
            {
                mask = new byte[size.Width * size.Height];
                shadow = null;
            }
            var data = image.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, image.PixelFormat);
            try
            {
                int index = 0;
                for (int y = 0; y < size.Height; ++y)
                {
                    byte* pixel = (byte*)data.Scan0 + y * data.Stride + 3;
                    for (int x = 0; x < size.Width; ++x, ++index, pixel += 4)
                    {
                        byte next = *pixel >= threshold ? (byte)255 : *pixel;
                        byte previous = mask[index];
                        if (previous == next) continue;
                        // Antialiasing can change the shadow without changing the clip or hit area.
                        changed |= previous == 0 || next == 0 || previous == 255 || next == 255;
                        shadow = null;
                        mask[index] = next;
                    }
                }
                return changed;
            }
            finally { image.UnlockBits(data); }
        }

        // Coalesce equal runs in adjacent scanlines, including disjoint tab rows.
        // Rounded corners need a few short runs, the middle usually needs just one.
        private void BuildClip()
        {
            clip.Clear();
            var previous = new Dictionary<(int, int), int>();
            var current = new Dictionary<(int, int), int>();
            for (int y = 0; y < size.Height; ++y)
            {
                int line = y * size.Width;
                for (int x = 0; x < size.Width;)
                {
                    if (mask[line + x] != 255) { ++x; continue; }
                    int left = x;
                    while (x < size.Width && mask[line + x] == 255) ++x;
                    var key = (left, x);
                    if (previous.TryGetValue(key, out int index))
                    {
                        var r = clip[index];
                        r.Height++;
                        clip[index] = r;
                    }
                    else
                    {
                        index = clip.Count;
                        clip.Add(new Rectangle(left, y, x - left, 1));
                    }
                    current[key] = index;
                }
                var old = previous;
                previous = current;
                current = old;
                current.Clear();
            }
        }

        private unsafe bool UploadMask(Point origin)
        {
            using var hits = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            var data = hits.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly, hits.PixelFormat);
            try
            {
                int index = 0;
                for (int y = 0; y < size.Height; ++y)
                {
                    int* pixels = (int*)((byte*)data.Scan0 + y * data.Stride);
                    for (int x = 0; x < size.Width; ++x)
                        pixels[x] = mask[index++] == 0 ? 0 : 0x01000000;
                }
            }
            finally { hits.UnlockBits(data); }
            return Win32Helper.TryUpdateLayeredWindow(window, origin, hits, 255);
        }

        public bool TryPresent(Point origin, Bitmap frame, byte opacity, byte threshold)
        {
            if (unavailable || Image.GetPixelFormatSize(frame.PixelFormat) != 32) return false;
            try
            {
                if (host == null && !Attach()) return Fail();
                if (Changed(frame, threshold))
                {
                    BuildClip();
                    host.Clip(clip);
                    if (!UploadMask(origin)) return Fail();
                }
                else if (!WinUserApi.GetWindowRect(window, out var r) || r.Left != origin.X || r.Top != origin.Y)
                    Win32Helper.UpdateLayeredWindow(window, origin);
                if (!Win32Helper.TryUpdateLayeredWindow(foreground, Point.Empty, frame, opacity)) return Fail();
                if (!Active) WinUserApi.ShowWindow(foreground, ShowWindowCommands.SW_SHOWNA);
                Active = true;
                return true;
            }
            catch (Exception e) when (e is ExternalException || e is DllNotFoundException ||
                e is EntryPointNotFoundException || e is UnauthorizedAccessException || e is InvalidOperationException ||
                e is ArgumentException || e is NotSupportedException || e is InvalidCastException)
            {
                return Fail();
            }
        }

        private bool Fail()
        {
            unavailable = true;
            Dispose();
            return false;
        }

        // A collapsed or hidden strip has no glass. Keep the STA's compositor
        // available for the next reveal, without a second message loop.
        public void Suspend()
        {
            if (!Active) return;
            WinUserApi.ShowWindow(foreground, ShowWindowCommands.SW_HIDE);
            Active = false;
            clip.Clear();
            try { host.Clip(clip); }
            catch (ExternalException) { Fail(); }
        }

        public void Dispose()
        {
            Active = false;
            if (foreground != IntPtr.Zero) WinUserApi.DestroyWindow(foreground);
            foreground = IntPtr.Zero;
            host?.Dispose();
            host = null;
            mask = Array.Empty<byte>();
            shadow = null;
            clip.Clear();
        }
    }
}
