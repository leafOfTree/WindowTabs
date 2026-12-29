using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Bemo
{
    /// <summary>
    /// DWM cloaking: a window can be "visible" to user32 yet not shown. UWP apps closed to the
    /// background (e.g. Realtek Audio Console) keep a cloaked ApplicationFrameWindow; windows on
    /// other virtual desktops are cloaked too, and must stay tabbable.
    /// </summary>
    public static class WindowCloaking
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        private const int DWMWA_CLOAKED = 14;

        [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManager
        {
            [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, out int onCurrentDesktop);
            [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid desktopId);
            [PreserveSig] int MoveWindowToDesktop(IntPtr hwnd, ref Guid desktopId);
        }

        [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
        private class VirtualDesktopManager { }

        [ThreadStatic] private static IVirtualDesktopManager desktops;

        private const int RPC_E_CANTCALLOUT_ININPUTSYNCCALL = unchecked((int)0x8001010D);
        private const int TYPE_E_ELEMENTNOTFOUND = unchecked((int)0x8002802B);
        private static readonly Guid AppOnAllDesktops = new Guid("BB64D5B7-4DE3-4AB2-A87C-DB7601AEA7DC");
        private static readonly Guid WindowOnAllDesktops = new Guid("C2DDEA68-66F2-4CF9-8264-1BFD00FBBBAC");

        // A delayed shell reply belongs to this entry, even if its HWND has since been reused.
        private sealed class DesktopAnswer { public volatile bool OnCurrent; }
        private static readonly ConcurrentDictionary<IntPtr, DesktopAnswer> lastAnswer = new ConcurrentDictionary<IntPtr, DesktopAnswer>();

        public static void Forget(IntPtr hwnd) => lastAnswer.TryRemove(hwnd, out _);

        private static int OnCurrentDesktop(IntPtr hwnd, out int onCurrent)
        {
            if (desktops == null) desktops = (IVirtualDesktopManager)new VirtualDesktopManager();
            return desktops.IsWindowOnCurrentVirtualDesktop(hwnd, out onCurrent);
        }

        /// Pinned windows/apps report sentinel IDs, not desktops a proxy can move to.
        public static bool IsConcreteDesktopId(Guid id)
        {
            return id != Guid.Empty && !IsPinnedDesktopId(id);
        }

        public static bool IsPinnedDesktopId(Guid id) => id == AppOnAllDesktops || id == WindowOnAllDesktops;

        /// <summary>
        /// The virtual desktop the window is on. False when that cannot be told: on systems without
        /// virtual desktops, for windows not yet placed on one, or when the call is not possible here.
        /// </summary>
        public static bool TryGetDesktopId(IntPtr hwnd, out Guid desktopId)
        {
            desktopId = Guid.Empty;
            try
            {
                if (desktops == null) desktops = (IVirtualDesktopManager)new VirtualDesktopManager();
                return desktops.GetWindowDesktopId(hwnd, out desktopId) == 0 && IsConcreteDesktopId(desktopId);
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        /// <summary>Check the live shell before removing an apparently empty desktop.
        /// Include minimized windows, taskbar proxies and apps the editor filters out.</summary>
        public static bool IsDesktopEmpty(Guid desktopId, IntPtr editor, CancellationToken cancellation)
        {
            if (!IsConcreteDesktopId(desktopId) || editor == IntPtr.Zero || cancellation.IsCancellationRequested)
                return false;
            try
            {
                // Snapshot first. Don't make blocking shell calls from the enumeration callback.
                var windows = new List<IntPtr>();
                if (!WinUserApi.EnumWindows((hwnd, _) => { windows.Add(hwnd); return true; }, IntPtr.Zero)
                    || !windows.Remove(editor)) return false;
                if (desktops == null) desktops = (IVirtualDesktopManager)new VirtualDesktopManager();
                foreach (var hwnd in windows)
                {
                    if (cancellation.IsCancellationRequested) return false;
                    int hr = desktops.GetWindowDesktopId(hwnd, out var id);
                    // Unregistered windows have no desktop of their own. An owned
                    // window's taskbar root is checked separately in the same list.
                    if (hr == TYPE_E_ELEMENTNOTFOUND) continue;
                    if (hr != 0 || id == desktopId) return false;
                }
                return !cancellation.IsCancellationRequested;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        // A pinned window, an unreachable shell and a missing shell record are different.
        // Only the last one warrants rebuilding a native button. Call on a worker.
        public static bool MissingTaskbarRegistration(IntPtr hwnd)
        {
            try
            {
                int current;
                Guid id;
                return OnCurrentDesktop(hwnd, out current) == 0 && current != 0 &&
                    desktops.GetWindowDesktopId(hwnd, out id) == TYPE_E_ELEMENTNOTFOUND;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        /// <summary>
        /// Some visible windows have no taskbar registration and hence no desktop ID. Infer
        /// their visible desktop only from a window the shell confirms is on the current one.
        /// Call from a worker: all virtual desktop COM calls can wait on Explorer.
        /// </summary>
        public static bool TryGetVisibleDesktopId(IntPtr hwnd, out Guid desktopId)
        {
            desktopId = Guid.Empty;
            if (!WinUserApi.IsWindowVisible(hwnd) || IsCloaked(hwnd)) return false;
            Guid direct;
            TryGetDesktopId(hwnd, out direct);
            if (direct != Guid.Empty && !IsConcreteDesktopId(direct)) return false;
            try
            {
                int onCurrent;
                if (OnCurrentDesktop(hwnd, out onCurrent) != 0 || onCurrent == 0) return false;
                IntPtr anchor = IntPtr.Zero;
                Guid found = Guid.Empty;
                foreach (IntPtr candidate in Win32Helper.GetWindowsInZOrder())
                {
                    if (!WinUserApi.IsWindowVisible(candidate) || IsCloaked(candidate)) continue;
                    Guid id;
                    if (TryGetDesktopId(candidate, out id) &&
                        OnCurrentDesktop(candidate, out onCurrent) == 0 && onCurrent != 0)
                    {
                        anchor = candidate;
                        found = id;
                        break;
                    }
                }
                // Reject a desktop switch or a window hidden while the shell calls ran.
                Guid confirmed;
                if (anchor == IntPtr.Zero || !WinUserApi.IsWindowVisible(hwnd) || IsCloaked(hwnd) ||
                    !TryGetDesktopId(anchor, out confirmed) || confirmed != found ||
                    OnCurrentDesktop(anchor, out onCurrent) != 0 || onCurrent == 0 ||
                    OnCurrentDesktop(hwnd, out onCurrent) != 0 || onCurrent == 0) return false;
                desktopId = found;
                return true;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        /// <summary>Moves one of this process's windows to the given virtual desktop.</summary>
        public static bool MoveToDesktop(IntPtr hwnd, Guid desktopId)
        {
            if (!IsConcreteDesktopId(desktopId)) return false;
            try
            {
                if (desktops == null) desktops = (IVirtualDesktopManager)new VirtualDesktopManager();
                return desktops.MoveWindowToDesktop(hwnd, ref desktopId) == 0;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        private delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumChildProc callback, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

        private static string ClassName(IntPtr hwnd)
        {
            var name = new StringBuilder(256);
            GetClassName(hwnd, name, name.Capacity);
            return name.ToString();
        }

        /// <summary>
        /// A UWP frame shows its app in a CoreWindow child. A frame left behind by an app closed to
        /// the background no longer holds it, although it is not minimized; a minimized frame lets
        /// go of it too, so minimized frames do not count.
        /// </summary>
        public static bool IsEmptyAppFrame(IntPtr hwnd)
        {
            if (ClassName(hwnd) != "ApplicationFrameWindow" || IsIconic(hwnd)) return false;
            bool holdsApp = false;
            EnumChildWindows(hwnd, (child, _) =>
            {
                if (ClassName(child) == "Windows.UI.Core.CoreWindow") { holdsApp = true; return false; }
                return true;
            }, IntPtr.Zero);
            return !holdsApp;
        }

        /// <summary>
        /// True when the shell hides the window, as it does a window on another virtual desktop
        /// (DWM_CLOAKED_SHELL), rather than its app or WindowTabs.
        /// </summary>
        public static bool IsCloakedByShell(IntPtr hwnd)
        {
            try
            {
                int cloaked;
                return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && (cloaked & 2) != 0;
            }
            catch (DllNotFoundException) { return false; }
        }

        public static bool IsCloaked(IntPtr hwnd)
        {
            try
            {
                int cloaked;
                return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0;
            }
            catch (DllNotFoundException) { return false; }
        }

        /// <summary>
        /// True when the window is cloaked, or an empty UWP frame, although it is on the current
        /// virtual desktop, i.e. the app has hidden it. False when that cannot be determined, so no
        /// window is dropped by mistake.
        /// </summary>
        public static bool IsHiddenOnCurrentDesktop(IntPtr hwnd)
        {
            if (!IsCloaked(hwnd) && !IsEmptyAppFrame(hwnd)) return false;
            var answer = lastAnswer.GetOrAdd(hwnd, _ => new DesktopAnswer());
            try
            {
                int onCurrent;
                int hr = OnCurrentDesktop(hwnd, out onCurrent);
                // The Alt+Tab switcher builds its list inside a low-level keyboard hook, where this
                // thread can neither call out to another process nor wait long. The answer from the
                // last time the window was checked stands, and a pool thread asks again for next time.
                if (hr == RPC_E_CANTCALLOUT_ININPUTSYNCCALL)
                {
                    Task.Run(() =>
                    {
                        try
                        {
                            int on;
                            if (OnCurrentDesktop(hwnd, out on) == 0) answer.OnCurrent = on != 0;
                        }
                        catch (COMException) { }
                        catch (InvalidCastException) { }
                    });
                    return answer.OnCurrent;
                }
                if (hr == 0) answer.OnCurrent = onCurrent != 0;
                return hr == 0 && onCurrent != 0;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }
    }
}
