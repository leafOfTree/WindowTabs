using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Bemo
{
    public enum WallpaperPosition { Center, Tile, Stretch, Fit, Fill, Span }

    /// Read the shell's per-monitor wallpaper without capturing windows or desktop icons.
    public sealed class DesktopWallpaper
    {
        public Rectangle Bounds { get; }
        public string Path { get; }
        public WallpaperPosition Position { get; }
        public Color Background { get; }

        private DesktopWallpaper(Rectangle bounds, string path, WallpaperPosition position, Color background)
        {
            Bounds = bounds;
            Path = path;
            Position = position;
            Background = background;
        }

        // IDesktopWallpaper through GetPosition, in native vtable order.
        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktopWallpaper
        {
            void SetWallpaper();
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
            uint GetMonitorDevicePathCount();
            void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out RECT bounds);
            void SetBackgroundColor();
            int GetBackgroundColor();
            void SetPosition();
            WallpaperPosition GetPosition();
        }

        public static DesktopWallpaper[] Read()
        {
            var clsid = new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD");
            var desktop = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
            try
            {
                var position = desktop.GetPosition();
                var background = ColorTranslator.FromWin32(desktop.GetBackgroundColor());
                var count = desktop.GetMonitorDevicePathCount();
                var result = new List<DesktopWallpaper>();
                for (uint index = 0; index < count; index++)
                {
                    try
                    {
                        var monitor = desktop.GetMonitorDevicePathAt(index);
                        desktop.GetMonitorRECT(monitor, out var rect);
                        var bounds = rect.ToRectangle();
                        if (bounds.Width > 0 && bounds.Height > 0)
                            result.Add(new DesktopWallpaper(bounds, desktop.GetWallpaper(monitor), position, background));
                    }
                    catch (COMException) { } // Disconnected since enumeration.
                }
                return result.ToArray();
            }
            finally { Marshal.ReleaseComObject(desktop); }
        }
    }
}
