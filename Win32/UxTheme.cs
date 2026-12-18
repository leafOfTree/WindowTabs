// Copyright 2008 Bemo Software, Inc. All Rights Reserved.

using System;
using System.Runtime.InteropServices;

namespace Bemo
{
	#region Structures
	#endregion

	#region Constants
    public enum THEMESIZE
    {
        TS_MIN,             // minimum size
        TS_TRUE,            // size without stretching
        TS_DRAW,            // size that theme mgr will use to draw part
    }
	#endregion

	#region Delegates
	#endregion

	public class UxThemeApi
	{
        #region Construction
        private UxThemeApi()
        {

        }
        #endregion

        [DllImport("uxtheme.dll", CharSet = CharSet.Auto)]
        public static extern bool IsAppThemed();
        [DllImport("uxtheme", CharSet = CharSet.Auto)]
        public static extern bool IsThemeActive();
        [DllImport("uxtheme.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr OpenThemeData(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] String pszClassList);
        [DllImport("uxtheme.dll", CharSet = CharSet.Auto)]
        public static extern int CloseThemeData(IntPtr hTheme);
        [DllImport("uxtheme.dll", CharSet = CharSet.Auto)]
        public static extern bool IsThemePartDefined(HandleRef hTheme, int iPartId, int iStateId);
        [DllImport("uxtheme.dll", CharSet = CharSet.Auto)]
        public static extern int DrawThemeBackground(HandleRef hTheme, HandleRef hdc, int partId, int stateId, ref RECT pRect, IntPtr pClipRect);
        [DllImport("uxtheme.dll", CharSet = CharSet.Auto)]
        public static extern int GetThemePartSize(HandleRef hTheme, HandleRef hdc, int iPartId, int iStateId, IntPtr prc, THEMESIZE eSize, ref SIZE psz);
        [DllImport("UxTheme.dll", CharSet = CharSet.Auto)]
		public static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string pszSubIdList);
        [DllImport("UxTheme.dll", CharSet = CharSet.Auto)]
		public extern static Int32 GetThemeBackgroundRegion(IntPtr hTheme, IntPtr hdc, int iPartId, int iStateId, ref RECT pRect, out IntPtr pRegion);
		[DllImport("uxtheme.dll", CharSet=CharSet.Auto)]
		public static extern int GetThemeAppProperties();
	}
}
