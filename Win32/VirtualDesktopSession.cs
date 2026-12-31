using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;

namespace Bemo
{
    /// <summary>
    /// A short-lived snapshot for Edit groups. Keep every shell object on the worker that
    /// requested it. Windows publishes no contract for moving another process's windows.
    /// Bind only known build families and exact interface IDs, and check the public ID
    /// independently before using an application view.
    /// </summary>
    public sealed partial class VirtualDesktopSession
    {
        [ComImport, Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239")]
        private class Shell { }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            [return: MarshalAs(UnmanagedType.IUnknown)]
            object QueryService(ref Guid service, ref Guid contract);
        }

        [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IObjectArray
        {
            int GetCount();
            [return: MarshalAs(UnmanagedType.IUnknown)]
            object GetAt(int index, ref Guid contract);
        }

        [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IViews
        {
            void GetViews();
            void GetViewsByZOrder();
            void GetViewsByAppId();
            [PreserveSig] int GetViewForHwnd(IntPtr hwnd, out IntPtr view);
        }

        // Some Windows builds have different parameters even for the first
        // method (a monitor handle). Check the build as well as the IID.
        [ComImport, Guid("FF72FFDD-BE7E-43FC-9C03-AD81681E88E4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktop10
        {
            void IsViewVisible();
            Guid GetId();
        }

        [ComImport, Guid("3F07F4BE-B107-441A-AF0F-39D82529072C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktop11
        {
            void IsViewVisible();
            Guid GetId();
            // The static linker does not preserve MarshalAs(HString) in the release exe.
            [PreserveSig] int GetName(out IntPtr name);
        }

        [ComImport, Guid("F31574D6-B682-4CDC-BD56-1827860ABEC6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IManager10
        {
            int GetCount();
            [PreserveSig] int MoveViewToDesktop(IntPtr view, IDesktop10 target);
            [PreserveSig] int CanViewMoveDesktops(IntPtr view, out int canMove);
            IDesktop10 GetCurrentDesktop();
            IObjectArray GetDesktops();
            [PreserveSig] int GetAdjacentDesktop(IDesktop10 from, int direction, out IDesktop10 desktop);
            [PreserveSig] int SwitchDesktop(IDesktop10 desktop);
            [PreserveSig] int CreateDesktop(out IDesktop10 created);
            [PreserveSig] int RemoveDesktop(IDesktop10 desktop, IDesktop10 fallback);
        }

        [ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IManager11
        {
            int GetCount();
            [PreserveSig] int MoveViewToDesktop(IntPtr view, IDesktop11 target);
            [PreserveSig] int CanViewMoveDesktops(IntPtr view, out int canMove);
            IDesktop11 GetCurrentDesktop();
            IObjectArray GetDesktops();
            [PreserveSig] int GetAdjacentDesktop(IDesktop11 from, int direction, out IDesktop11 desktop);
            [PreserveSig] int SwitchDesktop(IDesktop11 desktop);
            // The IID stayed the same when 24H2 inserted a method after SwitchDesktop.
            // Use only the signatures for this build. Never try another slot after an error.
            [PreserveSig] int CreateDesktop23H2(out IDesktop11 created);
            [PreserveSig] int CreateDesktop24H2(out IDesktop11 created);
            [PreserveSig] int RemoveDesktop23H2(IDesktop11 desktop, IDesktop11 fallback);
            [PreserveSig] int RemoveDesktop24H2(IDesktop11 desktop, IDesktop11 fallback);
            void Reserved14();
            [PreserveSig] int SetDesktopName23H2(IDesktop11 desktop, IntPtr name);
            [PreserveSig] int SetDesktopName24H2(IDesktop11 desktop, IntPtr name);
        }

        private readonly int build;
        private readonly IManager10 legacy;
        private readonly IManager11 modern;
        private readonly IViews views;
        private readonly Dictionary<Guid, object> targets = new Dictionary<Guid, object>();
        public Guid[] Desktops { get; }
        public Guid Current { get; }

        public static bool KnownBuild(int build) =>
            (build >= 19041 && build <= 19045) || SupportsRename(build);

        public static bool SupportsRename(int build) =>
            build == 22621 || build == 22631 || build == 26100 || build == 26200 || build == 26300;

        private bool Uses23H2Layout => build == 22621 || build == 22631;

        private static T Bind<T>(IServiceProvider shell, Guid service)
        {
            var contract = typeof(T).GUID;
            return (T)shell.QueryService(ref service, ref contract);
        }

        private VirtualDesktopSession(int build)
        {
            this.build = build;
            var shell = (IServiceProvider)new Shell();
            var service = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
            if (build < 22000) legacy = Bind<IManager10>(shell, service);
            else modern = Bind<IManager11>(shell, service);
            var count = legacy != null ? legacy.GetCount() : modern.GetCount();
            if (count < 1 || count > 256) return;
            var list = legacy != null ? legacy.GetDesktops() : modern.GetDesktops();
            if (list.GetCount() != count) return;
            var contract = legacy != null ? typeof(IDesktop10).GUID : typeof(IDesktop11).GUID;
            var order = new Guid[count];
            for (int i = 0; i < count; ++i)
            {
                var desktop = list.GetAt(i, ref contract);
                var id = legacy != null ? ((IDesktop10)desktop).GetId() : ((IDesktop11)desktop).GetId();
                if (!WindowCloaking.IsConcreteDesktopId(id) || targets.ContainsKey(id)) return;
                targets.Add(id, desktop);
                order[i] = id;
            }
            Current = ReadCurrent();
            if (!targets.ContainsKey(Current)) return;
            views = Bind<IViews>(shell, typeof(IViews).GUID);
            if (views != null) Desktops = order;
        }

        /// <summary>Null means the ordinary current-desktop editor remains available.</summary>
        public static VirtualDesktopSession TryOpen()
        {
            var build = Environment.OSVersion.Version.Build;
            if (!KnownBuild(build)) return null;
            try
            {
                var session = new VirtualDesktopSession(build);
                return session.Desktops == null ? null : session;
            }
            catch (Exception) { return null; }
        }

        private Guid ReadCurrentId()
        {
            try
            {
                var id = legacy != null ? legacy.GetCurrentDesktop().GetId() : modern.GetCurrentDesktop().GetId();
                return WindowCloaking.IsConcreteDesktopId(id) ? id : Guid.Empty;
            }
            catch (Exception) { return Guid.Empty; }
        }

        /// <summary>Only a desktop in the verified switch snapshot can be a target.</summary>
        public Guid ReadCurrent()
        {
            var id = ReadCurrentId();
            return targets.ContainsKey(id) ? id : Guid.Empty;
        }

        /// <summary>Empty means the default name. Null means the shell could not confirm it.</summary>
        public string ReadName(Guid id)
        {
            if (!SupportsRename(build) || !targets.TryGetValue(id, out var target)) return null;
            IntPtr text = IntPtr.Zero;
            try
            {
                var desktop = (IDesktop11)target;
                if (desktop.GetId() != id || desktop.GetName(out text) != 0) return null;
                return text == IntPtr.Zero ? "" : WindowsRuntimeMarshal.PtrToStringHString(text);
            }
            catch (Exception) { return null; }
            finally { if (text != IntPtr.Zero) WindowsRuntimeMarshal.FreeHString(text); }
        }

        /// <summary>Compare the original shell name before writing and return only what the shell reports.</summary>
        public string TryRename(Guid id, string original, string name, CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested || original == null || string.IsNullOrWhiteSpace(name) ||
                name.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0) return null;
            var current = ReadName(id);
            if (current != original || current == name || cancellation.IsCancellationRequested) return current;
            IntPtr text = IntPtr.Zero;
            try
            {
                var desktop = (IDesktop11)targets[id];
                text = WindowsRuntimeMarshal.StringToHString(name);
                if (cancellation.IsCancellationRequested) return null;
                if (Uses23H2Layout) modern.SetDesktopName23H2(desktop, text);
                else modern.SetDesktopName24H2(desktop, text);
            }
            catch (Exception) { return null; }
            finally { if (text != IntPtr.Zero) WindowsRuntimeMarshal.FreeHString(text); }
            return ReadName(id);
        }

        /// <summary>Create without switching. The caller verifies the new order in a fresh session.</summary>
        public Guid TryCreate(CancellationToken cancellation)
        {
            if (Desktops == null || Desktops.Length >= 256 || cancellation.IsCancellationRequested)
                return Guid.Empty;
            try
            {
                Guid id;
                if (legacy != null)
                {
                    if (legacy.CreateDesktop(out var desktop) != 0) return Guid.Empty;
                    id = desktop.GetId();
                }
                else
                {
                    IDesktop11 desktop;
                    var hr = Uses23H2Layout ? modern.CreateDesktop23H2(out desktop)
                                            : modern.CreateDesktop24H2(out desktop);
                    if (hr != 0) return Guid.Empty;
                    id = desktop.GetId();
                }
                return WindowCloaking.IsConcreteDesktopId(id) && !targets.ContainsKey(id) ? id : Guid.Empty;
            }
            catch (Exception) { return Guid.Empty; }
        }

        /// <summary>Only the exact pair confirmed by the user may reach the shell.</summary>
        public bool TryRemove(Guid id, Guid fallback, CancellationToken cancellation)
        {
            if (Desktops == null || Desktops.Length < 2 || id == fallback || cancellation.IsCancellationRequested ||
                !targets.TryGetValue(id, out var target) || !targets.TryGetValue(fallback, out var next)) return false;
            try
            {
                if (legacy != null)
                {
                    var desktop = (IDesktop10)target;
                    var destination = (IDesktop10)next;
                    return desktop.GetId() == id && destination.GetId() == fallback && !cancellation.IsCancellationRequested &&
                           legacy.RemoveDesktop(desktop, destination) == 0;
                }
                var source = (IDesktop11)target;
                var remaining = (IDesktop11)next;
                if (source.GetId() != id || remaining.GetId() != fallback || cancellation.IsCancellationRequested)
                    return false;
                return (Uses23H2Layout ? modern.RemoveDesktop23H2(source, remaining)
                                       : modern.RemoveDesktop24H2(source, remaining)) == 0;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Switch by ID. Never move whatever window happens to have foreground.</summary>
        public bool TrySwitch(Guid from, Guid destination, CancellationToken cancellation)
        {
            // A full-screen animation can carry even a pinned editor with it.
            if (from == destination || !targets.ContainsKey(from) || !targets.TryGetValue(destination, out var target) ||
                cancellation.IsCancellationRequested || ReadCurrent() != from || cancellation.IsCancellationRequested)
                return false;
            try
            {
                return (legacy != null ? legacy.SwitchDesktop((IDesktop10)target)
                                       : modern.SwitchDesktop((IDesktop11)target)) == 0;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Reacquire the view after releasing a taskbar proxy, and again for rollback.</summary>
        private bool WithView(IntPtr hwnd, Guid from, object target, int pid, int tid, CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested || pid == 0 || tid == 0 || !targets.ContainsKey(from)) return false;
            bool Matches() => WinUserApi.GetWindowThreadProcessId(hwnd, out var actual) == tid && actual == pid &&
                              WinUserApi.GetWindow(hwnd, GetWindowConstants.GW_OWNER) == IntPtr.Zero;
            IntPtr view = IntPtr.Zero;
            try
            {
                if (!Matches() || !WindowCloaking.TryGetDesktopId(hwnd, out var id) || id != from ||
                    views.GetViewForHwnd(hwnd, out view) != 0 || view == IntPtr.Zero) return false;
                int allowed;
                int hr = legacy != null ? legacy.CanViewMoveDesktops(view, out allowed)
                                        : modern.CanViewMoveDesktops(view, out allowed);
                if (hr != 0 || allowed == 0 || !Matches() || cancellation.IsCancellationRequested) return false;
                if (target == null) return true;
                // Explorer may have stopped responding between the eligibility check and the write.
                if (!WindowCloaking.TryGetDesktopId(hwnd, out id) || id != from ||
                    !Matches() || cancellation.IsCancellationRequested) return false;
                return (legacy != null ? legacy.MoveViewToDesktop(view, (IDesktop10)target)
                                       : modern.MoveViewToDesktop(view, (IDesktop11)target)) == 0;
            }
            catch (Exception) { return false; }
            finally { if (view != IntPtr.Zero) Marshal.Release(view); }
        }

        // The editor can create the second desktop without reopening. Eligibility
        // belongs to the source view and does not require an existing destination.
        public bool CanMoveFrom(IntPtr hwnd, Guid from, int pid, int tid) =>
            WithView(hwnd, from, null, pid, tid, CancellationToken.None);

        public bool CanMove(IntPtr hwnd, Guid from, Guid to, int pid, int tid) =>
            from != to && targets.ContainsKey(to) && CanMoveFrom(hwnd, from, pid, tid);

        public bool TryMove(IntPtr hwnd, Guid from, Guid to, int pid, int tid, CancellationToken cancellation = default) =>
            from != to && targets.TryGetValue(to, out var target) &&
            WithView(hwnd, from, target, pid, tid, cancellation);
    }
}
