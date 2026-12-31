using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Windows.Forms;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Reflection;

namespace Bemo
{
    public class Win32Helper
    {
        public static int GetCurrentVersion()
        {
            return FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileBuildPart;
        }
        public static String FormatTitle(String title)
        {
            return String.Format("WindowTabs v{0} | {1}", GetCurrentVersion(), title);
        }
        public static void DisableVisualStyles(IntPtr handle)
        {
            UxThemeApi.SetWindowTheme(handle, " ", " ");
        }
        public static bool GetMinMaxAnimation()
        {   ANIMATIONINFO info = new ANIMATIONINFO();
            info.cbSize = (uint) Marshal.SizeOf(typeof(ANIMATIONINFO));
            WinUserApi.SystemParametersInfo(SystemParametersInfoParameters.SPI_GETANIMATION, 0, ref info, 0);
            return info.iMinAnimate != 0;
        }
        public static void SetMinMaxAnimation(bool enabled)
        {
            ANIMATIONINFO info = new ANIMATIONINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(ANIMATIONINFO));
            info.iMinAnimate = enabled ? 1 : 0;
            WinUserApi.SystemParametersInfo(SystemParametersInfoParameters.SPI_SETANIMATION, 0, ref info, SPIF.SPIF_UPDATEINIFILE);
        }
        public static IntPtr IntPtrAnd(IntPtr i1, IntPtr i2)
        {
            IntPtr result = new IntPtr();
            if (IntPtr.Size == 4)
            {
                result = new IntPtr(i1.ToInt32() & i2.ToInt32());
            }
            else
            {
                result = new IntPtr(i1.ToInt64() & i2.ToInt64());
            }
            return result;
        }
        public static IntPtr IntPtrOr(IntPtr i1, IntPtr i2)
        {
            IntPtr result = new IntPtr();
            if (IntPtr.Size == 4)
            {
                result = new IntPtr(i1.ToInt32() | i2.ToInt32());
            }
            else
            {
                result = new IntPtr(i1.ToInt64() | i2.ToInt64());
            }
            return result;
        }
        public static IntPtr IntPtrNot(IntPtr i)
        {
            IntPtr result = new IntPtr();
            if (IntPtr.Size == 4)
            {
                result = new IntPtr(~i.ToInt32());
            }
            else
            {
                result = new IntPtr(~i.ToInt64());
            }
            return result;
        }
        public static IntPtr IntPtrFromBool(bool b)
        {
            return b ? new IntPtr(1) : IntPtr.Zero;
        }
        public static bool IntPtrToBool(IntPtr p)
        {
            return p == IntPtr.Zero ? false : true;
        }
        public static Bitmap PrintWindow(IntPtr hwnd)
        {
            bool captured;
            return PrintWindow(hwnd, out captured);
        }
        public static Bitmap PrintWindow(IntPtr hwnd, out bool captured)
        {
            RECT windowRect;
            WinUserApi.GetWindowRect(hwnd, out windowRect);
            Bitmap bmp = new Bitmap(windowRect.Width, windowRect.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(bmp))
                {
                    graphics.Clear(Color.Gray);
                    IntPtr dc = graphics.GetHdc();
                    try
                    {
                        // Full-content capture includes composition-backed application content.
                        const int PW_RENDERFULLCONTENT = 0x00000002;
                        captured = WinUserApi.PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT);
                        if (!captured) captured = WinUserApi.PrintWindow(hwnd, dc, 0);
                    }
                    finally { graphics.ReleaseHdc(dc); }
                }
                return bmp;
            }
            catch
            {
                bmp.Dispose();
                throw;
            }
        }
 
        public static void UpdateLayeredWindow(IntPtr hwnd, Point location, Bitmap bitmap, byte alpha)
        {
            TryUpdateLayeredWindow(hwnd, location, bitmap, alpha);
        }

        internal static bool TryUpdateLayeredWindow(IntPtr hwnd, Point location, Bitmap bitmap, byte alpha)
        {
            IntPtr hdc = default, bmpDc = default, hBitmap = default, originalBitmap = default;
            try
            {
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = AlphaChannelFlags.AC_SRC_OVER;
                blend.AlphaFormat = AlphaChannelFlags.AC_SRC_ALPHA;
                blend.SourceConstantAlpha = alpha;
                POINT srcLocation = new POINT();
                POINT dstLocation = POINT.FromPoint(location);
                SIZE dstSize = SIZE.FromSize(bitmap.Size);
                hdc = WinUserApi.GetWindowDC(hwnd);
                bmpDc = WinGdiApi.CreateCompatibleDC(hdc);
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                originalBitmap = WinGdiApi.SelectObject(bmpDc, hBitmap);
                return WinUserApi.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref dstLocation, ref dstSize, bmpDc, ref srcLocation, 0, ref blend, UpdateLayeredWindowFlags.ULW_ALPHA);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (originalBitmap != IntPtr.Zero) WinGdiApi.SelectObject(bmpDc, originalBitmap);
                if (hBitmap != IntPtr.Zero) WinGdiApi.DeleteObject(hBitmap);
                if (bmpDc != IntPtr.Zero) WinGdiApi.DeleteDC(bmpDc);
                if (hdc != IntPtr.Zero) WinUserApi.ReleaseDC(hwnd, hdc);
            }
        }
        public static void UpdateLayeredWindow(IntPtr hwnd, Point location)
        {
            POINT dstLocation = POINT.FromPoint(location);
            WinUserApi.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref dstLocation, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero, 0);
        }
        private static IntPtr QueryWindowIcon(IntPtr handle, int iconType)
        {
            IntPtr icon;
            // Foreign windows can be busy or hung. Never block the tab UI indefinitely.
            if (WinUserApi.SendMessageTimeout(handle, WindowMessages.WM_GETICON,
                (IntPtr)iconType, IntPtr.Zero, SendMessageTimeoutFlags.SMTO_ABORTIFHUNG,
                100, out icon) == IntPtr.Zero)
                return IntPtr.Zero;
            return icon;
        }

        /// <summary>
        /// The smallest size the window lets itself be sized to, its invisible borders included;
        /// an empty size when it does not answer in time.
        /// </summary>
        public static Size GetMinTrackSize(IntPtr handle)
        {
            var info = new MINMAXINFO();
            info.ptMaxTrackSize = new SIZE(int.MaxValue, int.MaxValue);
            IntPtr result;
            // Foreign windows can be busy or hung. Never block the group on one.
            if (WinUserApi.SendMessageTimeout(handle, WindowMessages.WM_GETMINMAXINFO, IntPtr.Zero, ref info,
                SendMessageTimeoutFlags.SMTO_ABORTIFHUNG, 100, out result) == IntPtr.Zero)
                return Size.Empty;
            return new Size(Math.Max(0, info.ptMinTrackSize.cx), Math.Max(0, info.ptMinTrackSize.cy));
        }

        public static IntPtr GetWindowIcon(IntPtr handle, int iconType)
        {
            bool small = iconType != IconTypeCodes.ICON_BIG;
            IntPtr icon = QueryWindowIcon(handle, iconType);
            if (icon == IntPtr.Zero && small && iconType != IconTypeCodes.ICON_SMALL2)
                icon = QueryWindowIcon(handle, IconTypeCodes.ICON_SMALL2);
            // Preserve a successful ICON_SMALL2 result.
            if (icon == IntPtr.Zero)
                icon = WinUserApi.GetClassLong(handle,
                    small ? ClassLongFieldOffset.GCL_HICONSM : ClassLongFieldOffset.GCL_HICON);
            // Some applications only publish one size. Drawing scales it for the tab.
            if (icon == IntPtr.Zero)
                icon = QueryWindowIcon(handle, small ? IconTypeCodes.ICON_BIG : IconTypeCodes.ICON_SMALL);
            if (icon == IntPtr.Zero && !small)
                icon = QueryWindowIcon(handle, IconTypeCodes.ICON_SMALL2);
            if (icon == IntPtr.Zero)
                icon = WinUserApi.GetClassLong(handle,
                    small ? ClassLongFieldOffset.GCL_HICON : ClassLongFieldOffset.GCL_HICONSM);
            return icon;
        }
        public static String GetWindowText(IntPtr handle)
        {
            StringBuilder windowText = new StringBuilder(256);
            WinUserApi.GetWindowText(handle, windowText, windowText.Capacity);
            return windowText.ToString();
        }
        public static String GetClassName(IntPtr handle)
        {
            StringBuilder className = new StringBuilder(256);
            WinUserApi.GetClassName(handle, className, className.Capacity);
            return className.ToString();
        }
        public static bool IsUiThread(IntPtr handle)
        {
            return WinBaseApi.GetCurrentThreadId() == GetWindowThreadId(handle);
        }
        public static IntPtr GetTopLevelWindowFromPoint(Point pt)
        {
            IntPtr hwnd = WinUserApi.WindowFromPoint(POINT.FromPoint(pt));
            return WinUserApi.GetAncestor(hwnd, GetAncestorConstants.GA_ROOT);
        }
        public static int GetWindowThreadId(IntPtr hwnd)
        {
            int pid;
            return WinUserApi.GetWindowThreadProcessId(hwnd, out pid);
        }
        public static int GetWindowProcessId(IntPtr hwnd)
        {
            int pid;
            WinUserApi.GetWindowThreadProcessId(hwnd, out pid);
            return pid;
        }
        public static WINDOWPLACEMENT GetWindowPlacement(IntPtr hwnd)
        {
            WINDOWPLACEMENT wp = new WINDOWPLACEMENT();
            WinUserApi.GetWindowPlacement(hwnd, ref wp);
            return wp;
        }
        public static Rectangle GetWindowRectangle(IntPtr hwnd)
        {
            RECT rect;
            WinUserApi.GetWindowRect(hwnd, out rect);
            return rect.ToRectangle();
        }
        /// <summary>The window as drawn, without the invisible resize borders that
        /// GetWindowRect includes on Windows 10 and later.</summary>
        public static Rectangle GetVisibleWindowRectangle(IntPtr hwnd)
        {
            RECT rect;
            try
            {
                if (DwmApi.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS,
                        out rect, Marshal.SizeOf(typeof(RECT))) == 0 && rect.Right > rect.Left && rect.Bottom > rect.Top)
                    return rect.ToRectangle();
            }
            catch (DllNotFoundException) { }
            return GetWindowRectangle(hwnd);
        }
        public static Rectangle GetRgnBox(IntPtr hRegion)
        {
            RECT rect;
            WinGdiApi.GetRgnBox(hRegion, out rect);
            return rect.ToRectangle();
        }
        public static unsafe RECT[] RectsFromRegion(IntPtr hRgn)
        {
            RECT[] rects = new RECT[0];

            // First we call GetRegionData() with a null buffer.
            // The return from this call should be the size of buffer
            // we need to allocate in order to receive the data. 
            int dataSize = WinGdiApi.GetRegionData(hRgn, 0, IntPtr.Zero);

            if(dataSize != 0)
            {
                IntPtr bytes = IntPtr.Zero;

                // Allocate as much space as the GetRegionData call 
                // said was needed
                bytes = Marshal.AllocCoTaskMem(dataSize);

                // Now, make the call again to actually get the data
                int retValue = WinGdiApi.GetRegionData(hRgn, dataSize, bytes);

                // From here on out, we have the data in a buffer, and we 
                // just need to convert it into a form that is more useful
                // Since pointers are used, this whole routine is 'unsafe'
                // It's a small sacrifice to make in order to get this to work.
                // [RBS] Added missing second pointer identifier
                RGNDATAHEADER* header = (RGNDATAHEADER*)bytes;

                if (header->iType == 1)
                {
                    rects = new RECT[header->nCount];

                    // The rectangle data follows the header, so we offset the specified
                    // header size and start reading rectangles.
                    int rectOffset = header->dwSize;
                    for (int i = 0; i < header->nCount; i++)
                    {
                        // simple assignment from the buffer to our array of rectangles
                        // will give us what we want.
                        rects[i] = *((RECT*)((byte*)bytes + rectOffset + (Marshal.SizeOf(typeof(RECT)) * i)));
                    }
                }

            }

            // Return the rectangles
            return rects;
        }
        public static void SetWindowRectangle(IntPtr hwnd, Rectangle rect)
        {
            WinUserApi.MoveWindow(hwnd, rect.X, rect.Y, rect.Width, rect.Height, true);
        }
        public static void SetOwner(IntPtr hwnd, IntPtr hwndOwner)
        {
            WinUserApi.SetWindowLong(hwnd, WindowLongFieldOffset.GWL_HWNDPARENT, hwndOwner);
        }
        public static bool IsKeyPressed(int vkCode)
        {
            if (WinUserApi.GetSystemMetrics(SystemMetrics.SM_SWAPBUTTON) != 0)
            {
                if (vkCode == VirtualKeyCodes.VK_LBUTTON)
                {
                    vkCode = VirtualKeyCodes.VK_RBUTTON;
                }
                else if (vkCode == VirtualKeyCodes.VK_RBUTTON)
                {
                    vkCode = VirtualKeyCodes.VK_LBUTTON;
                }
            }
            return (WinUserApi.GetAsyncKeyState(vkCode) & 0x8000) != 0;
        }
        public static POINT ClientToScreen(IntPtr hwnd, POINT pt)
        {
            WinUserApi.ClientToScreen(hwnd, ref pt);
            return pt;
        }
        public static POINT ScreenToClient(IntPtr hwnd, POINT pt)
        {
            WinUserApi.ScreenToClient(hwnd, ref pt);
            return pt;
        }
        public static Point WorkspaceToScreen(Point pt)
        {
            Screen screen = Screen.FromPoint(pt);
            Point workspaceOffset = new Point();
            workspaceOffset.X = screen.WorkingArea.X - screen.Bounds.X;
            workspaceOffset.Y = screen.WorkingArea.Y - screen.Bounds.Y;
            pt.X += workspaceOffset.X;
            pt.Y += workspaceOffset.Y;
            return pt;
        }
        public static Point ScreenToWorkspace(Point pt)
        {
            Screen screen = Screen.FromPoint(pt);
            Point workspaceOffset = new Point();
            workspaceOffset.X = screen.WorkingArea.X - screen.Bounds.X;
            workspaceOffset.Y = screen.WorkingArea.Y - screen.Bounds.Y;
            pt.X -= workspaceOffset.X;
            pt.Y -= workspaceOffset.Y;
            return pt;
        }
        public static bool IsClass(IntPtr hwnd, String className)
        {
            StringBuilder sb = new StringBuilder(256);
            WinUserApi.GetClassName(hwnd, sb, sb.Capacity);
            return sb.ToString() == className;
        }
        public static Bitmap ScaleImage(Bitmap bmp, Size original, double xScale, double yScale)
        {
            Bitmap bmpScaled = new Bitmap((int)((double)original.Width / xScale), (int)((double)original.Height / yScale), PixelFormat.Format32bppArgb);
            Graphics graphics = Graphics.FromImage(bmpScaled);
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(bmp, new Rectangle(Point.Empty, bmpScaled.Size));
            graphics.Dispose();
            return bmpScaled;
        }
        public static POINT GetCursorLocation()
        {
            POINT pt;
            WinUserApi.GetCursorPos(out pt);
            return pt;
        }
        public static POINT GetCursorLocation2()
        {
            POINT pt;
            WinUserApi.GetCursorPos(out pt);
            return pt;
        }

        delegate bool IsWow64ProcessDelegate(IntPtr hProcess, out bool isWow64Process);
        public static bool IsWow64()
        {
            bool isWow64 = false;
            IntPtr functionPtr = WinBaseApi.GetProcAddress(WinBaseApi.GetModuleHandle("kernel32"), "IsWow64Process");
            if (functionPtr != IntPtr.Zero)
            {
                IsWow64ProcessDelegate del = (IsWow64ProcessDelegate)Marshal.GetDelegateForFunctionPointer(functionPtr, typeof(IsWow64ProcessDelegate));
                del(WinBaseApi.GetCurrentProcess(), out isWow64);
            }
            return isWow64;
        }
        public static GUITHREADINFO GetGUIThreadInfo(int tid)
        {
            GUITHREADINFO info = new GUITHREADINFO();
            info.cbSize = Marshal.SizeOf(info);
            WinUserApi.GetGUIThreadInfo(tid, out info);
            return info;
        }
        public static IntPtr[] GetWindowsInZOrder()
        {
            GetWindowsInZOrderCommand cmd = new GetWindowsInZOrderCommand();
            return cmd.Execute();
        }
        private class GetWindowsInZOrderCommand
        {
            public IntPtr[] Execute()
            {
                WinUserApi.EnumWindows(new WNDENUMPROC(GetWindowsInZOrderProc), IntPtr.Zero);
                return Hwnds.ToArray();
            }
            bool GetWindowsInZOrderProc(IntPtr hwnd, IntPtr lParam)
            {
                Hwnds.Add(hwnd);
                return true;
            }
            List<IntPtr> Hwnds = new List<IntPtr>();
        }
        public static MONITORINFO GetMonitorInfo(IntPtr hMonitor)
        {
            MONITORINFO info = new MONITORINFO();
            info.cbSize = Marshal.SizeOf(info);
            WinUserApi.GetMonitorInfo(hMonitor, ref info);
            return info;
        }
        private class GetMonitorHandlesHelper
        {
            public IntPtr[] Execute()
            {
                WinUserApi.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, new MONITORENUMPROC(MonitorEnumProc), IntPtr.Zero);
                return Monitors.ToArray();
            }
            bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData)
            {
                Monitors.Add(hMonitor);
                return true;
            }
            List<IntPtr> Monitors = new List<IntPtr>();
        }
        public static IntPtr[] GetMonitorHandles()
        {
            GetMonitorHandlesHelper cmd = new GetMonitorHandlesHelper();
            return cmd.Execute();
        }
        public static string GetWindowAppId(IntPtr hwnd)
        {
            var store = InternalGetWindowPropertyStore(hwnd);
            var value = new PropVariant();
            try
            {
                store.GetValue(ref PropertyKey.PKEY_AppUserModel_ID, out value);
                if (value.VarType == VarEnum.VT_EMPTY) return null;
                if (value.VarType != VarEnum.VT_LPWSTR) throw new InvalidOperationException();
                return value.GetValue();
            }
            finally { value.Clear(); Marshal.ReleaseComObject(store); }
        }
        public static void SetWindowAppId(IntPtr hwnd, string appId)
        {
            var store = InternalGetWindowPropertyStore(hwnd);
            var value = new PropVariant();
            try
            {
                if (appId != null) value.SetValue(appId);
                store.SetValue(ref PropertyKey.PKEY_AppUserModel_ID, ref value);
            }
            finally { value.Clear(); Marshal.ReleaseComObject(store); }
        }
        public static void ClearWindowAppId(IntPtr hwnd) { SetWindowAppId(hwnd, null); }
        private static IPropertyStore InternalGetWindowPropertyStore(IntPtr hwnd)
        {
            Guid guid = new Guid(ShellApi.IID_IPropertyStore);
            IPropertyStore propStore;
            int rc = ShellApi.SHGetPropertyStoreForWindow(
                hwnd,
                ref guid,
                out propStore);
            if (rc != 0)
                throw Marshal.GetExceptionForHR(rc);
            return propStore;
        }
        public static IntPtr GetFileIcon(string fName)
        {
            IntPtr hImgSmall; //the handle to the system image list
            SHFILEINFO shinfo = new SHFILEINFO();
            hImgSmall = ShellApi.SHGetFileInfo(fName, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), ShellApi.SHGFI_ICON | ShellApi.SHGFI_SMALLICON);
            return shinfo.hIcon;
        }
        public static void FlashWindow(IntPtr hwnd, uint flags, int count)
        {
            FLASHWINFO fInfo = new FLASHWINFO();

            fInfo.cbSize = Convert.ToUInt32(Marshal.SizeOf(fInfo));
            fInfo.hwnd = hwnd;
            fInfo.dwFlags = flags;
            fInfo.uCount = (uint) count;
            fInfo.dwTimeout = 0;
            WinUserApi.FlashWindowEx(ref fInfo);
        }
    }
    /// <summary>
    /// A per-pixel layered window's picture kept between frames: drawn once per size into a
    /// memory DC, so each frame only moves the window and sets its opacity. Drawn again at every
    /// frame of a fade, a window the size of a pane cost a few milliseconds each time.
    /// </summary>
    public sealed class LayeredSurface : IDisposable
    {
        const uint SRCCOPY = 0x00CC0020;
        IntPtr dc;
        IntPtr bitmap;
        IntPtr original;
        Size size;

        public Size Size { get { return size; } }

        public void Render(Bitmap picture)
        {
            Release();
            dc = WinGdiApi.CreateCompatibleDC(IntPtr.Zero);
            bitmap = picture.GetHbitmap(Color.FromArgb(0));
            original = WinGdiApi.SelectObject(dc, bitmap);
            size = picture.Size;
        }

        // Include the window's children in the copy without asking them all to repaint.
        public bool CaptureClient(IntPtr hwnd, Size client)
        {
            Release();
            const int DCX_CACHE = 2;
            IntPtr src = WinUserApi.GetDCEx(hwnd, IntPtr.Zero, DCX_CACHE);
            if (src == IntPtr.Zero) return false;
            try
            {
                dc = WinGdiApi.CreateCompatibleDC(src);
                if (dc == IntPtr.Zero) return false;
                bitmap = WinGdiApi.CreateCompatibleBitmap(src, client.Width, client.Height);
                if (bitmap == IntPtr.Zero) return false;
                original = WinGdiApi.SelectObject(dc, bitmap);
                if (original == IntPtr.Zero) return false;
                size = client;
                return WinGdiApi.BitBlt(dc, 0, 0, client.Width, client.Height, src, 0, 0, SRCCOPY);
            }
            finally { WinUserApi.ReleaseDC(hwnd, src); }
        }

        // A slide only copies the part of the wallpaper inside this monitor's work area.
        public bool PaintSection(IntPtr destination, Point at, Rectangle source)
        {
            return dc != IntPtr.Zero && original != IntPtr.Zero && new Rectangle(Point.Empty, size).Contains(source)
                && WinGdiApi.BitBlt(destination, at.X, at.Y, source.Width, source.Height, dc, source.X, source.Y, SRCCOPY);
        }

        public bool PaintOpaque(IntPtr destination, Size client)
        {
            if (client == size)
                return WinGdiApi.BitBlt(destination, 0, 0, size.Width, size.Height, dc, 0, 0, SRCCOPY);
            var blend = new BLENDFUNCTION { SourceConstantAlpha = 255 };
            return WinGdiApi.GdiAlphaBlend(destination, 0, 0, client.Width, client.Height,
                                         dc, 0, 0, size.Width, size.Height, blend);
        }

        public void Update(IntPtr hwnd, Point location, byte alpha)
        {
            TryUpdate(hwnd, location, alpha);
        }

        public bool TryUpdate(IntPtr hwnd, Point location, byte alpha)
        {
            if (dc == IntPtr.Zero) return false;
            BLENDFUNCTION blend = new BLENDFUNCTION();
            blend.BlendOp = AlphaChannelFlags.AC_SRC_OVER;
            blend.BlendFlags = 0;
            blend.AlphaFormat = AlphaChannelFlags.AC_SRC_ALPHA;
            blend.SourceConstantAlpha = alpha;
            POINT srcLocation = new POINT();
            POINT dstLocation = POINT.FromPoint(location);
            SIZE dstSize = SIZE.FromSize(size);
            return WinUserApi.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref dstLocation, ref dstSize, dc, ref srcLocation, 0, ref blend, UpdateLayeredWindowFlags.ULW_ALPHA);
        }

        void Release()
        {
            if (dc != IntPtr.Zero)
            {
                if (original != IntPtr.Zero) WinGdiApi.SelectObject(dc, original);
                if (bitmap != IntPtr.Zero) WinGdiApi.DeleteObject(bitmap);
                WinGdiApi.DeleteDC(dc);
                dc = IntPtr.Zero;
                bitmap = IntPtr.Zero;
                original = IntPtr.Zero;
                size = Size.Empty;
            }
        }

        public void Dispose()
        {
            Release();
        }
    }
}
