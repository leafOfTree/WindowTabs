using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Bemo
{
    /// WM_INPUT keeps arriving after a low-level hook has timed out. Only the
    /// notification matters here. Never open the raw input packet.
    public sealed class KeyboardActivityWindow : NativeWindow, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Device
        {
            public ushort Page, Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterRawInputDevices(ref Device device, uint count, uint size);

        [DllImport("user32.dll")]
        private static extern uint GetRegisteredRawInputDevices([Out] Device[] devices, ref uint count, uint size);

        [DllImport("user32.dll")]
        private static extern int GetMessageTime();

        private const uint InputSink = 0x100, Remove = 1;
        private static readonly uint Size = (uint)Marshal.SizeOf(typeof(Device));
        private readonly Action<int> activity;
        public bool Registered { get; private set; }

        // Windows allows one target for the keyboard per process. Respect any other owner.
        public static bool TryGetTarget(out IntPtr? target)
        {
            target = null;
            uint count = 8;
            var devices = new Device[count];
            if (GetRegisteredRawInputDevices(devices, ref count, Size) == uint.MaxValue)
            {
                if (count <= devices.Length) return false;
                devices = new Device[count];
                if (GetRegisteredRawInputDevices(devices, ref count, Size) == uint.MaxValue) return false;
            }
            foreach (var device in devices)
                if (device.Page == 1 && device.Usage == 6)
                {
                    target = device.Target;
                    break;
                }
            return true;
        }

        public KeyboardActivityWindow(Action<int> activity)
        {
            this.activity = activity;
            if (!TryGetTarget(out var existing) || existing.HasValue) return;
            try
            {
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Let the hook owner use its message-pump fallback.
                return;
            }
            var keyboard = new Device { Page = 1, Usage = 6, Flags = InputSink, Target = Handle };
            Registered = RegisterRawInputDevices(ref keyboard, 1, Size);
            if (!Registered) DestroyHandle();
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WindowMessages.WM_INPUT && Registered) activity(GetMessageTime());
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (Registered && TryGetTarget(out var current) && current == Handle)
            {
                var keyboard = new Device { Page = 1, Usage = 6, Flags = Remove };
                RegisterRawInputDevices(ref keyboard, 1, Size);
            }
            Registered = false;
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
