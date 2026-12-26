// Copyright 2009 Bemo Software, Inc. All Rights Reserved.

using System;
using System.Runtime.InteropServices;

namespace Bemo
{
	#region Structures
    [StructLayout(LayoutKind.Sequential)]
    public struct RGNDATAHEADER
    {
        public int dwSize;
        public int iType;
        public int nCount;
        public int nRgnSize;
        public RECT rcBound;
    }
    #endregion

	#region Constants
    public sealed class CombineRgnStyles
	{
		public const int RGN_AND            = 1;
		public const int RGN_OR             = 2;
		public const int RGN_XOR            = 3;
		public const int RGN_DIFF           = 4;
		public const int RGN_COPY           = 5;
		public const int RGN_MIN            = RGN_AND;
		public const int RGN_MAX            = RGN_COPY;
	}
	#endregion

	public sealed class WinGdiApi
	{
		[DllImport("gdi32.dll")]
		public static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);
		[DllImport("gdi32.dll")]
		public static extern bool DeleteObject(IntPtr hObject);
		[DllImport("gdi32.dll")]
		public static extern Int32 CombineRgn(IntPtr hrgnDest, IntPtr hrgnSrc1, IntPtr hrgnSrc2, int fnCombineMode);
        [DllImport("gdi32.dll")]
        public static extern int GetRegionData(IntPtr hRgn, int dwCount, IntPtr lpRgnData);
        [DllImport("gdi32.dll")]
		public static extern Int32 GetRgnBox(IntPtr hRgn, out RECT rect);
		[DllImport("gdi32.dll")]
		public static extern bool RectInRegion(IntPtr hRgn, ref RECT rect);
		[DllImport("gdi32.dll")]
		public static extern int OffsetRgn(IntPtr hRgn, int xOffset, int yOffset);
		[DllImport("gdi32.dll")]
		public static extern IntPtr GetCurrentObject(IntPtr hDc, int uObjectType);
		[DllImport("gdi32.dll")]
		public static extern IntPtr CreateCompatibleDC(IntPtr hDc);
		[DllImport("gdi32.dll")]
		public static extern IntPtr CreateCompatibleBitmap(IntPtr hDc, int nWidth, int nHeight);
 		[DllImport("gdi32.dll")]
		public static extern IntPtr CreateBitmap(int nWidth, int nHeight, int cPlanes, int cBitsPerPel, IntPtr lpvBits);
		[DllImport("gdi32.dll")]
		public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
		[DllImport("gdi32.dll")]
		public static extern bool BitBlt(IntPtr hdstDc, int xdst, int ydst, int width, int height, IntPtr hsrcDc, int xsrc, int ysrc, uint flags);
        [DllImport("gdi32.dll")]
        public static extern bool GdiAlphaBlend(IntPtr hdstDc, int xdst, int ydst, int width, int height, IntPtr hsrcDc, int xsrc, int ysrc, int srcWidth, int srcHeight, BLENDFUNCTION blendFunction);
        [DllImport("gdi32.dll")]
		public static extern bool Rectangle(IntPtr hdc, int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);
		[DllImport("gdi32.dll")]
		public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll", CharSet = CharSet.Auto)]
        public static extern int GetRandomRgn(IntPtr hdc, IntPtr hrgn, int iNum);
		[DllImport("gdi32.dll")]
		public static extern uint SetLayout(IntPtr hdc, uint dwLayout);
		[DllImport("gdi32.dll")]
		public static extern uint GetLayout(IntPtr hdc);
        [DllImport("gdi32.dll")]
        public static extern IntPtr GetStockObject(int fnObject);
        [DllImport("gdi32.dll", CharSet = CharSet.Auto)]
        public static extern bool TextOut(IntPtr hdc, int nXStart, int nYStart, String s, int cbString);
	}
}
