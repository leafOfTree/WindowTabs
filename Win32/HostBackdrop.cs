using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using static Bemo.Win32.Forms.WicTarget;

namespace Bemo.Win32.Forms
{
    // Windows.UI.Composition, on the strip's STA. Use the SDK ABI like WicTarget
    // so that loading Win32.dll needs neither WinMD files nor the Windows App SDK.
    internal sealed unsafe class HostBackdrop : IDisposable
    {
        private const int UseHostBackdropBrush = 17;
        private struct QueueOptions { public int Size, ThreadType, Apartment; }
        private struct Offset { public float X, Y, Z; }
        [DllImport("CoreMessaging.dll")]
        private static extern int CreateDispatcherQueueController(QueueOptions options, out IntPtr controller);
        [DllImport("combase.dll")]
        private static extern int RoInitialize(int apartment);
        [DllImport("combase.dll")]
        private static extern void RoUninitialize();
        [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int WindowsCreateString(string value, int length, out IntPtr result);
        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll")]
        private static extern int RoActivateInstance(IntPtr name, out IntPtr instance);

        [ThreadStatic] private static IntPtr queue;
        [ThreadStatic] private static int users;
        private bool initialized;
        private IntPtr window, compositor, target, brush, children;
        private readonly List<IntPtr> visuals = new List<IntPtr>();
        private static readonly Guid Visual = new Guid("117e202d-a859-4c89-873b-c2aa566788e3");

        private static IntPtr Query(IntPtr obj, Guid id)
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(obj, ref id, out var result));
            return result;
        }

        // Slots include IInspectable. The names at the call sites follow
        // windows.ui.composition.h and windows.ui.composition.interop.h.
        private static IntPtr Get(IntPtr obj, int slot)
        {
            IntPtr result = default;
            var get = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Method(obj, slot);
            Marshal.ThrowExceptionForHR(get(obj, &result));
            return result;
        }

        private static void Set(IntPtr obj, int slot, IntPtr value)
        {
            var set = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Method(obj, slot);
            Marshal.ThrowExceptionForHR(set(obj, value));
        }

        internal bool Attach(IntPtr hwnd)
        {
            int enabled = 1;
            if (DwmApi.DwmSetWindowAttribute(hwnd, UseHostBackdropBrush, ref enabled, sizeof(int)) < 0) return false;
            window = hwnd;
            Marshal.ThrowExceptionForHR(RoInitialize(0)); // RO_INIT_SINGLETHREADED
            initialized = true;
            if (users++ == 0)
            {
                // DQTYPE_THREAD_CURRENT, DQTAT_COM_STA. A host with its own queue
                // rejects creation. In that case activate against the existing one.
                CreateDispatcherQueueController(new QueueOptions { Size = sizeof(QueueOptions), ThreadType = 2, Apartment = 2 }, out queue);
            }

            const string name = "Windows.UI.Composition.Compositor";
            IntPtr text = default, instance = default, desktop = default, desktopTarget = default;
            IntPtr version3 = default, host = default, container = default, root = default;
            try
            {
                Marshal.ThrowExceptionForHR(WindowsCreateString(name, name.Length, out text));
                Marshal.ThrowExceptionForHR(RoActivateInstance(text, out instance));
                compositor = Query(instance, new Guid("b403ca50-7f8c-4e83-985f-cc45060036d8"));
                version3 = Query(instance, new Guid("c9dd8ef0-6eb1-4e3c-a658-675d9c64d4ab"));
                host = Get(version3, 6); // ICompositor3.CreateHostBackdropBrush
                brush = Query(host, new Guid("ab0d7608-30c0-40e9-b568-b60a6bd1fb46"));
                desktop = Query(instance, new Guid("29e691fa-4567-4dca-b319-d0f207eb6807"));
                var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr*, int>)Method(desktop, 3);
                // A non-topmost tree sits beneath the click-through child with the actual text.
                Marshal.ThrowExceptionForHR(create(desktop, hwnd, 0, &desktopTarget));
                target = Query(desktopTarget, new Guid("a1bea8ba-d726-4663-8129-6b5e7927ffa6"));
                container = Get(compositor, 9); // CreateContainerVisual
                children = Get(container, 6); // IContainerVisual.Children
                root = Query(container, Visual);
                Set(target, 7, root); // ICompositionTarget.Root
                return true;
            }
            finally
            {
                Release(root); Release(container); Release(desktopTarget); Release(desktop);
                Release(host); Release(version3); Release(instance);
                if (text != IntPtr.Zero) WindowsDeleteString(text);
            }
        }

        private IntPtr AddVisual()
        {
            var sprite = Get(compositor, 22); // CreateSpriteVisual
            try
            {
                Set(sprite, 7, brush); // ISpriteVisual.Brush
                var visual = Query(sprite, Visual);
                visuals.Add(visual);
                Set(children, 9, visual); // IVisualCollection.InsertAtTop
                return visual;
            }
            finally { Release(sprite); }
        }

        // Keep one shared brush and reuse the visuals across position/size changes.
        internal void Clip(List<Rectangle> areas)
        {
            for (int i = 0; i < areas.Count; ++i)
            {
                Rectangle r = areas[i];
                var visual = i < visuals.Count ? visuals[i] : AddVisual();
                var offset = (delegate* unmanaged[Stdcall]<IntPtr, Offset, int>)Method(visual, 21);
                var size = (delegate* unmanaged[Stdcall]<IntPtr, SizeF, int>)Method(visual, 36);
                Marshal.ThrowExceptionForHR(offset(visual, new Offset { X = r.X, Y = r.Y }));
                Marshal.ThrowExceptionForHR(size(visual, new SizeF(r.Width, r.Height)));
            }
            while (visuals.Count > areas.Count)
            {
                var last = visuals.Count - 1;
                Set(children, 11, visuals[last]); // Remove
                Release(visuals[last]);
                visuals.RemoveAt(last);
            }
        }

        private static void Close(IntPtr value)
        {
            var closable = new Guid("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
            if (value == IntPtr.Zero || Marshal.QueryInterface(value, ref closable, out var handle) < 0) return;
            var close = (delegate* unmanaged[Stdcall]<IntPtr, int>)Method(handle, 6);
            close(handle);
            Release(handle);
        }

        public void Dispose()
        {
            if (window == IntPtr.Zero) return;
            Close(target);
            foreach (var visual in visuals) Release(visual);
            visuals.Clear();
            Release(children); Release(target); Release(brush);
            Close(compositor);
            Release(compositor);
            int disabled = 0;
            DwmApi.DwmSetWindowAttribute(window, UseHostBackdropBrush, ref disabled, sizeof(int));
            window = IntPtr.Zero;
            if (!initialized) return;
            if (--users == 0 && queue != IntPtr.Zero)
            {
                // ShutdownQueueAsync posts to the owning message loop. A queue
                // supplied by another component is never shut down here.
                IntPtr action = default;
                var shutdown = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Method(queue, 7);
                shutdown(queue, &action);
                Release(action); Release(queue);
                queue = IntPtr.Zero;
            }
            RoUninitialize();
        }
    }
}
