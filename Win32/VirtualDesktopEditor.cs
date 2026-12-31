using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Bemo
{
    public sealed partial class VirtualDesktopSession
    {
        [ComImport, Guid("4CE81583-1E4C-4632-A621-07A53543148F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPinnedViews
        {
            // The first three methods operate on the entire application. Never use them.
            void Reserved3();
            void Reserved4();
            void Reserved5();
            [PreserveSig] int IsViewPinned(IntPtr view, out int pinned);
            [PreserveSig] int PinView(IntPtr view);
            [PreserveSig] int UnpinView(IntPtr view);
        }

        /// Keep only the editor's view on every desktop. Its original COM reference
        /// is released on the same worker, even if the window handle has been reused.
        public static EditorPin KeepEditorVisible(IntPtr hwnd, Action<Guid> currentChanged)
        {
            if (!KnownBuild(Environment.OSVersion.Version.Build)) return null;
            int thread = WinUserApi.GetWindowThreadProcessId(hwnd, out int pid);
            if (thread == 0 || pid != WinBaseApi.GetCurrentProcessId()) return null;
            return new EditorPin(hwnd, thread, currentChanged);
        }

        public sealed class EditorPin : IDisposable
        {
            private readonly ManualResetEvent stop = new ManualResetEvent(false);
            private readonly AutoResetEvent refresh = new AutoResetEvent(false);
            private readonly IntPtr hwnd;
            private readonly int thread;
            private readonly Action<Guid> currentChanged;
            private bool finished;

            internal EditorPin(IntPtr hwnd, int thread, Action<Guid> currentChanged)
            {
                this.hwnd = hwnd;
                this.thread = thread;
                this.currentChanged = currentChanged;
                // One sleeping MTA for the lifetime of a multi-desktop editor.
                // Neither a stuck shell nor a long edit occupies a pool thread.
                var worker = new Thread(Run) { IsBackground = true, Name = "WindowTabs editor desktop" };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
            }

            private bool Live() =>
                !stop.WaitOne(0) && WinUserApi.GetWindowThreadProcessId(hwnd, out int pid) == thread &&
                pid == WinBaseApi.GetCurrentProcessId() && WinUserApi.IsWindowVisible(hwnd) &&
                WinUserApi.GetWindow(hwnd, GetWindowConstants.GW_OWNER) == IntPtr.Zero;

            private void Run()
            {
                IntPtr view = IntPtr.Zero;
                IPinnedViews pins = null;
                bool ours = false;
                try
                {
                    if (!Live()) return;
                    var session = TryOpen();
                    if (session == null) return;
                    // Registration can lag a newly shown top-level window.
                    for (int attempt = 0; Live(); ++attempt)
                    {
                        bool local = WindowCloaking.TryGetDesktopId(hwnd, out var id);
                        if (WindowCloaking.IsPinnedDesktopId(id)) break;
                        if (local && id == session.Current)
                        {
                            if (session.views.GetViewForHwnd(hwnd, out view) == 0 && view != IntPtr.Zero) break;
                            if (view != IntPtr.Zero) { Marshal.Release(view); view = IntPtr.Zero; }
                        }
                        if (attempt >= 5 || stop.WaitOne(50)) return;
                    }
                    if (!Live()) return;
                    if (view != IntPtr.Zero)
                    {
                        pins = Bind<IPinnedViews>((IServiceProvider)new Shell(), new Guid("B5A399E7-1C87-46B8-88E9-FC5747B171BD"));
                        if (pins.IsViewPinned(view, out int pinned) != 0) return;
                        if (pinned == 0)
                        {
                            if (!Live() || session.ReadCurrent() != session.Current || !Live()) return;
                            int result = pins.PinView(view);
                            ours = result == 0;
                            if (pins.IsViewPinned(view, out pinned) == 0)
                            {
                                if (pinned == 0) return;
                            }
                            else if (!ours) return;
                        }
                    }
                    try { Watch(session); }
                    catch (Exception) { stop.WaitOne(); }
                }
                catch (Exception) { /* A click can still move the editor with the public manager. */ }
                finally
                {
                    if (ours) try { pins.UnpinView(view); } catch (Exception) { }
                    if (view != IntPtr.Zero) Marshal.Release(view);
                    lock (stop) { finished = true; refresh.Dispose(); stop.Dispose(); }
                }
            }

            [DllImport("advapi32.dll")]
            private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool subtree, int filter,
                                                              SafeWaitHandle signal, bool asynchronous);

            private static RegistryKey OpenDesktopKey()
            {
                const string explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\";
                if (Environment.OSVersion.Version.Build < 22000)
                {
                    using (var process = System.Diagnostics.Process.GetCurrentProcess())
                    {
                        var key = Registry.CurrentUser.OpenSubKey(explorer + @"SessionInfo\" + process.SessionId + @"\VirtualDesktops");
                        if (key != null) return key;
                    }
                }
                return Registry.CurrentUser.OpenSubKey(explorer + "VirtualDesktops");
            }

            // Explorer's key is only a wake-up signal. Confirm the actual desktop
            // with the shell, including changes made with Win+Ctrl+Left/Right.
            private void Watch(VirtualDesktopSession session)
            {
                const int lastSet = 4;
                using (var key = OpenDesktopKey())
                using (var signal = new AutoResetEvent(false))
                {
                    var handles = new WaitHandle[] { stop, signal, refresh };
                    Guid last = Guid.Empty;
                    bool listening = false;
                    while (Live())
                    {
                        // An explicit recheck keeps the outstanding registry watch armed.
                        if (!listening && key != null)
                            listening = RegNotifyChangeKeyValue(key.Handle, false, lastSet, signal.SafeWaitHandle, true) == 0;
                        // A desktop created after opening has no draft page. Clear
                        // the old local actions until a known desktop is selected.
                        var id = session.ReadCurrentId();
                        if (id != Guid.Empty && last != id && Live()) { last = id; currentChanged(id); }
                        switch (WaitHandle.WaitAny(handles))
                        {
                            case 0: return;
                            case 1: listening = false; break;
                            case 2: last = Guid.Empty; break;
                        }
                    }
                }
            }

            /// A switch reply can cross a notification already delivered to the editor.
            public void Recheck()
            {
                lock (stop) { if (!finished) refresh.Set(); }
            }

            public void Dispose()
            {
                lock (stop) { if (!finished) stop.Set(); }
            }
        }
    }
}
