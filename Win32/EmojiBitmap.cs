using System;
using System.Drawing;
using static Bemo.Win32.Forms.WicTarget;
using System.Runtime.InteropServices;

namespace Bemo.Win32.Forms
{
    // Direct2D's WIC target keeps both the colour font layers and a transparent background.
    public static unsafe class EmojiBitmap
    {
        [DllImport("dwrite.dll")]
        private static extern int DWriteCreateFactory(int kind, ref Guid iid, out IntPtr factory);

        // IDWriteTextLayout.Draw reports the actual glyphs after Windows shapes a
        // sequence. Missing glyphs and decomposed flags/families are not picker entries.
        [ComVisible(true), Guid("EF8A8135-5CC6-45FE-8825-C5A0724EB819"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IProbeRenderer
        {
            void IsPixelSnappingDisabled(IntPtr context, out int disabled);
            void GetCurrentTransform(IntPtr context, IntPtr transform);
            void GetPixelsPerDip(IntPtr context, out float scale);
            void DrawGlyphRun(IntPtr context, float x, float y, int mode, IntPtr run, IntPtr description, IntPtr effect);
            void DrawUnderline(IntPtr context, float x, float y, IntPtr line, IntPtr effect);
            void DrawStrikethrough(IntPtr context, float x, float y, IntPtr line, IntPtr effect);
            void DrawInlineObject(IntPtr context, float x, float y, IntPtr obj, int sideways, int rtl, IntPtr effect);
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public sealed class Probe : IProbeRenderer
        {
            internal int Visible;
            private struct GlyphRun
            {
                public IntPtr Face;
                public float Size;
                public int Count;
                public ushort* Indices;
                public float* Advances;
            }
            public void IsPixelSnappingDisabled(IntPtr context, out int disabled) => disabled = 1;
            public void GetCurrentTransform(IntPtr context, IntPtr transform)
            {
                float* matrix = (float*)transform;
                for (int i = 0; i < 6; i++) matrix[i] = i == 0 || i == 3 ? 1 : 0;
            }
            public void GetPixelsPerDip(IntPtr context, out float scale) => scale = 1;
            public void DrawGlyphRun(IntPtr context, float x, float y, int mode, IntPtr run, IntPtr description, IntPtr effect)
            {
                var glyphs = (GlyphRun*)run;
                for (int i = 0; i < glyphs->Count; i++)
                {
                    if (glyphs->Indices[i] == 0) Visible += 2;
                    else if (glyphs->Advances == null || glyphs->Advances[i] > 0) Visible++;
                }
            }
            public void DrawUnderline(IntPtr context, float x, float y, IntPtr line, IntPtr effect) { }
            public void DrawStrikethrough(IntPtr context, float x, float y, IntPtr line, IntPtr effect) { }
            public void DrawInlineObject(IntPtr context, float x, float y, IntPtr obj, int sideways, int rtl, IntPtr effect) { }
        }

        public static bool[] Supported(string[] labels)
        {
            Guid iid = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
            IntPtr factory = default, format = default, renderer = default;
            var result = new bool[labels.Length];
            try
            {
                var probe = new Probe();
                renderer = Marshal.GetComInterfaceForObject(probe, typeof(IProbeRenderer));
                Marshal.ThrowExceptionForHR(DWriteCreateFactory(0, ref iid, out factory));
                var createFormat = (delegate* unmanaged[Stdcall]<IntPtr,char*,IntPtr,int,int,int,float,char*,IntPtr*,int>)Method(factory, 15);
                fixed (char* family = "Segoe UI Emoji", locale = "en-us")
                    Marshal.ThrowExceptionForHR(createFormat(factory, family, IntPtr.Zero, 400, 0, 5, 24, locale, &format));
                var createLayout = (delegate* unmanaged[Stdcall]<IntPtr,char*,int,IntPtr,float,float,IntPtr*,int>)Method(factory, 18);
                for (int i = 0; i < labels.Length; i++)
                {
                    IntPtr layout = default;
                    try
                    {
                        fixed (char* text = labels[i])
                            Marshal.ThrowExceptionForHR(createLayout(factory, text, labels[i].Length, format, 1024, 128, &layout));
                        var draw = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,IntPtr,float,float,int>)Method(layout, 58);
                        probe.Visible = 0;
                        Marshal.ThrowExceptionForHR(draw(layout, IntPtr.Zero, renderer, 0, 0));
                        result[i] = probe.Visible == 1;
                    }
                    finally { Release(layout); }
                }
                return result;
            }
            finally { Release(renderer); Release(format); Release(factory); }
        }

        public static Bitmap Render(string text, int side)
        {
            // A digit with a keycap is an emoji, even without a variation selector.
            bool bold = !string.IsNullOrEmpty(text) && char.IsLetterOrDigit(text, 0)
                && !text.Contains("\u20E3") && !text.Contains("\uFE0F");
            return RenderGrid(new[] { text }, 1, side, bold);
        }

        // Draw every cell on one WIC surface so a picker needs one Direct2D target
        // and one DirectWrite format, regardless of the number of icons.
        public static Bitmap RenderGrid(string[] labels, int columns, int side) =>
            RenderGrid(labels, columns, side, false);

        public static Bitmap RenderGrid(string[] labels, int columns, int side, Color inkColor) =>
            RenderGrid(labels, columns, side, false, inkColor);

        private static Bitmap RenderGrid(string[] labels, int columns, int side, bool bold, Color? inkColor = null)
        {
            int width = checked(columns * side);
            int height = checked(((labels.Length + columns - 1) / columns) * side);
            return WicTarget.Render(width, height, target => DrawGrid(target, labels, columns, side, bold, inkColor));
        }

        private static void DrawGrid(IntPtr target, string[] labels, int columns, int side, bool bold, Color? inkColor)
        {
            Guid writeId = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
            IntPtr write = default, format = default, brush = default;
            try
            {
                Marshal.ThrowExceptionForHR(DWriteCreateFactory(0, ref writeId, out write));
                var createFormat = (delegate* unmanaged[Stdcall]<IntPtr,char*,IntPtr,int,int,int,float,char*,IntPtr*,int>)Method(write, 15);
                fixed (char* family = bold ? "Segoe UI" : "Segoe UI Emoji", locale = "en-us")
                    Marshal.ThrowExceptionForHR(createFormat(write, family, IntPtr.Zero, bold ? 700 : 400, 0, 5, side * 0.70f, locale, &format));
                var align = (delegate* unmanaged[Stdcall]<IntPtr,int,int>)Method(format, 3);
                var paragraph = (delegate* unmanaged[Stdcall]<IntPtr,int,int>)Method(format, 4);
                Marshal.ThrowExceptionForHR(align(format, 2));
                Marshal.ThrowExceptionForHR(paragraph(format, 2));
                float* ink = stackalloc float[4]
                {
                    inkColor.HasValue ? inkColor.Value.R / 255f : 0.25f,
                    inkColor.HasValue ? inkColor.Value.G / 255f : 0.25f,
                    inkColor.HasValue ? inkColor.Value.B / 255f : 0.25f,
                    inkColor.HasValue ? inkColor.Value.A / 255f : 1f
                };
                var createBrush = (delegate* unmanaged[Stdcall]<IntPtr,float*,IntPtr,IntPtr*,int>)Method(target, 8);
                Marshal.ThrowExceptionForHR(createBrush(target, ink, IntPtr.Zero, &brush));
                var draw = (delegate* unmanaged[Stdcall]<IntPtr,char*,int,IntPtr,float*,IntPtr,int,int,void>)Method(target, 27);
                float* bounds = stackalloc float[4];
                for (int i = 0; i < labels.Length; i++)
                {
                    bounds[0] = (i % columns) * side;
                    bounds[1] = (i / columns) * side;
                    bounds[2] = bounds[0] + side;
                    bounds[3] = bounds[1] + side;
                    string text = labels[i];
                    fixed (char* chars = text)
                        draw(target, chars, text.Length, format, bounds, brush, 4 /* ENABLE_COLOR_FONT */, 0);
                }
            }
            finally { Release(brush); Release(format); Release(write); }
        }
    }
}
