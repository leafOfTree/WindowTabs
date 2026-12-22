using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using static Bemo.Win32.Forms.WicTarget;

namespace Bemo.Win32.Forms
{
    public static unsafe class SvgBitmap
    {
        [DllImport("shlwapi.dll", ExactSpelling = true)]
        private static extern IntPtr SHCreateMemStream(byte[] data, uint length);

        private struct Viewport { public float Width, Height; }

        // Hand Direct2D only a small, self-contained static drawing. No resource
        // references, scripts, stylesheets, embedded images or document types.
        private static byte[] Drawing(byte[] data)
        {
            if (data.Length > 256 * 1024) return null;
            var settings = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                IgnoreComments = true, IgnoreProcessingInstructions = true,
                MaxCharactersInDocument = 256 * 1024
            };
            var doc = new XmlDocument { XmlResolver = null };
            using (var stream = new MemoryStream(data))
            using (var reader = XmlReader.Create(stream, settings))
                doc.Load(reader);
            var root = doc.DocumentElement;
            if (root == null || root.Name != "svg" || root.NamespaceURI != "http://www.w3.org/2000/svg") return null;
            int count = 0;
            using (var reader = new XmlNodeReader(root))
            {
                while (reader.Read())
                {
                    if (reader.Depth > 32) return null;
                    if (reader.NodeType != XmlNodeType.Element) continue;
                    if (++count > 2048 || reader.NamespaceURI != root.NamespaceURI) return null;
                    switch (reader.Name)
                    {
                        case "svg": if (reader.Depth != 0) return null; break;
                        case "title": case "desc": case "g": case "path": case "circle":
                        case "ellipse": case "rect": case "line": case "polygon": case "polyline": break;
                        default: return null;
                    }
                    while (reader.MoveToNextAttribute())
                    {
                        if (reader.LocalName == "href" || reader.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase) ||
                            reader.Value.IndexOf("url(", StringComparison.OrdinalIgnoreCase) >= 0) return null;
                    }
                    reader.MoveToElement();
                }
            }
            // Preserve the source coordinate space even when intrinsic dimensions are tiny.
            if (!root.HasAttribute("viewBox"))
            {
                var w = root.GetAttribute("width").Replace("px", "");
                var h = root.GetAttribute("height").Replace("px", "");
                if (!int.TryParse(w, out int width) || !int.TryParse(h, out int height) ||
                    width <= 0 || height <= 0 || width > 65536 || height > 65536) return null;
                root.SetAttribute("viewBox", $"0 0 {width} {height}");
            }
            root.SetAttribute("width", "256");
            root.SetAttribute("height", "256");
            return Encoding.UTF8.GetBytes(root.OuterXml);
        }

        private static void Draw(IntPtr target, byte[] xml)
        {
            var iid = new Guid("7836d248-68cc-4df6-b9e8-de991bf62eb7");
            IntPtr context = default, stream = default, document = default;
            try
            {
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(target, ref iid, out context));
                stream = SHCreateMemStream(xml, (uint)xml.Length);
                if (stream == IntPtr.Zero) throw new OutOfMemoryException();
                // ID2D1DeviceContext5, Windows SDK d2d1_3.h.
                var create = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,Viewport,IntPtr*,int>)Method(context, 115);
                var draw = (delegate* unmanaged[Stdcall]<IntPtr,IntPtr,void>)Method(context, 116);
                Marshal.ThrowExceptionForHR(create(context, stream, new Viewport { Width = 256, Height = 256 }, &document));
                draw(context, document);
            }
            finally { Release(document); Release(stream); Release(context); }
        }

        public static Bitmap Render(byte[] data)
        {
            var xml = Drawing(data);
            if (xml == null) return null;
            var bitmap = WicTarget.Render(256, 256, target => Draw(target, xml));
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                    if (bitmap.GetPixel(x, y).A != 0) return bitmap;
            bitmap.Dispose();
            return null;
        }
    }
}
