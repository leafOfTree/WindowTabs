using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Bemo.Win32.Forms
{
    // Both text and SVG need a transparent off-screen target with premultiplied alpha.
    internal static unsafe class WicTarget
    {
        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int context, ref Guid iid, out IntPtr factory);
        [DllImport("d2d1.dll")]
        private static extern int D2D1CreateFactory(int kind, ref Guid iid, IntPtr options, out IntPtr factory);
        private struct TargetProperties
        {
            public int Type, Format, Alpha;
            public float DpiX, DpiY;
            public int Usage, Level;
        }

        // Slots are from the original Windows SDK interfaces (including IUnknown).
        internal static IntPtr Method(IntPtr instance, int slot) =>
            Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);

        internal static void Release(IntPtr instance)
        {
            if (instance != IntPtr.Zero) Marshal.Release(instance);
        }

        internal static Bitmap Render(int width, int height, Action<IntPtr> paint)
        {
            Guid clsid = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a");
            Guid wicId = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
            Guid pixelFormat = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc910");
            Guid factoryId = new Guid("06152247-6f50-465a-9245-118bfd3b6007");
            IntPtr wic = default, source = default, d2d = default, target = default;
            try
            {
                Marshal.ThrowExceptionForHR(CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref wicId, out wic));
                var createBitmap = (delegate* unmanaged[Stdcall]<IntPtr,int,int,Guid*,int,IntPtr*,int>)Method(wic, 17);
                Marshal.ThrowExceptionForHR(createBitmap(wic, width, height, &pixelFormat, 2, &source));
                Marshal.ThrowExceptionForHR(D2D1CreateFactory(0, ref factoryId, IntPtr.Zero, out d2d));
                var createTarget = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,TargetProperties*,IntPtr*,int>)Method(d2d, 13);
                var props = new TargetProperties { Format = 87, Alpha = 1, DpiX = 96, DpiY = 96 };
                Marshal.ThrowExceptionForHR(createTarget(d2d, source, &props, &target));
                var begin = (delegate* unmanaged[Stdcall]<IntPtr,void>)Method(target, 48);
                var clear = (delegate* unmanaged[Stdcall]<IntPtr,float*,void>)Method(target, 47);
                var end = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,IntPtr,int>)Method(target, 49);
                begin(target);
                clear(target, null);
                try { paint(target); }
                finally { Marshal.ThrowExceptionForHR(end(target, IntPtr.Zero, IntPtr.Zero)); }
                var image = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                try
                {
                    var data = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, image.PixelFormat);
                    try
                    {
                        var copyPixels = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,int,int,IntPtr,int>)Method(source, 7);
                        Marshal.ThrowExceptionForHR(copyPixels(source, IntPtr.Zero, data.Stride, height * data.Stride, data.Scan0));
                    }
                    finally { image.UnlockBits(data); }
                    return image;
                }
                catch { image.Dispose(); throw; }
            }
            finally
            {
                Release(target); Release(d2d); Release(source); Release(wic);
            }
        }
    }
}
