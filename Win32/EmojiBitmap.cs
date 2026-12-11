using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Bemo.Win32.Forms
{
    // Direct2D's WIC target keeps both the colour font layers and a transparent background.
    public static unsafe class EmojiBitmap
    {
        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int context, ref Guid iid, out IntPtr factory);
        [DllImport("d2d1.dll")]
        private static extern int D2D1CreateFactory(int kind, ref Guid iid, IntPtr options, out IntPtr factory);
        [DllImport("dwrite.dll")]
        private static extern int DWriteCreateFactory(int kind, ref Guid iid, out IntPtr factory);

        private struct TargetProperties
        {
            public int Type, Format, Alpha;
            public float DpiX, DpiY;
            public int Usage, Level;
        }

        // Slots are from the original Windows SDK interfaces (including IUnknown).
        private static IntPtr Method(IntPtr instance, int slot) =>
            Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);

        private static void Release(IntPtr instance)
        {
            if (instance != IntPtr.Zero) Marshal.Release(instance);
        }

        public static Bitmap Render(string text, int side)
        {
            Guid clsid = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a");
            Guid wicId = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
            Guid pixelFormat = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc910");
            Guid factoryId = new Guid("06152247-6f50-465a-9245-118bfd3b6007");
            Guid writeId = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
            IntPtr wic = default, source = default, d2d = default, target = default;
            IntPtr write = default, format = default, brush = default;
            try
            {
                Marshal.ThrowExceptionForHR(CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref wicId, out wic));
                var createBitmap = (delegate* unmanaged[Stdcall]<IntPtr,int,int,Guid*,int,IntPtr*,int>)Method(wic, 17);
                Marshal.ThrowExceptionForHR(createBitmap(wic, side, side, &pixelFormat, 2, &source));
                Marshal.ThrowExceptionForHR(D2D1CreateFactory(0, ref factoryId, IntPtr.Zero, out d2d));
                var createTarget = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,TargetProperties*,IntPtr*,int>)Method(d2d, 13);
                var props = new TargetProperties { Format = 87, Alpha = 1, DpiX = 96, DpiY = 96 };
                Marshal.ThrowExceptionForHR(createTarget(d2d, source, &props, &target));
                Marshal.ThrowExceptionForHR(DWriteCreateFactory(0, ref writeId, out write));
                var createFormat = (delegate* unmanaged[Stdcall]<IntPtr,char*,IntPtr,int,int,int,float,char*,IntPtr*,int>)Method(write, 15);
                fixed (char* family = "Segoe UI Emoji", locale = "en-us")
                    Marshal.ThrowExceptionForHR(createFormat(write, family, IntPtr.Zero, 400, 0, 5, side * 0.70f, locale, &format));
                var align = (delegate* unmanaged[Stdcall]<IntPtr,int,int>)Method(format, 3);
                var paragraph = (delegate* unmanaged[Stdcall]<IntPtr,int,int>)Method(format, 4);
                Marshal.ThrowExceptionForHR(align(format, 2));
                Marshal.ThrowExceptionForHR(paragraph(format, 2));
                float* ink = stackalloc float[4] { 0.25f, 0.25f, 0.25f, 1 };
                var createBrush = (delegate* unmanaged[Stdcall]<IntPtr,float*,IntPtr,IntPtr*,int>)Method(target, 8);
                Marshal.ThrowExceptionForHR(createBrush(target, ink, IntPtr.Zero, &brush));
                var begin = (delegate* unmanaged[Stdcall]<IntPtr,void>)Method(target, 48);
                var clear = (delegate* unmanaged[Stdcall]<IntPtr,float*,void>)Method(target, 47);
                var draw = (delegate* unmanaged[Stdcall]<IntPtr,char*,int,IntPtr,float*,IntPtr,int,int,void>)Method(target, 27);
                var end = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,IntPtr,int>)Method(target, 49);
                float* bounds = stackalloc float[4] { 0, 0, side, side };
                begin(target);
                clear(target, null);
                fixed (char* chars = text)
                    draw(target, chars, text.Length, format, bounds, brush, 4 /* ENABLE_COLOR_FONT */, 0);
                Marshal.ThrowExceptionForHR(end(target, IntPtr.Zero, IntPtr.Zero));
                var image = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
                try
                {
                    var data = image.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.WriteOnly, image.PixelFormat);
                    try
                    {
                        var copyPixels = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,int,int,IntPtr,int>)Method(source, 7);
                        Marshal.ThrowExceptionForHR(copyPixels(source, IntPtr.Zero, data.Stride, side * data.Stride, data.Scan0));
                    }
                    finally { image.UnlockBits(data); }
                    return image;
                }
                catch { image.Dispose(); throw; }
            }
            finally
            {
                Release(brush); Release(format); Release(write);
                Release(target); Release(d2d); Release(source); Release(wic);
            }
        }
    }
}
