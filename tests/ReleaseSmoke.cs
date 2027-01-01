using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// No reference to the application or its dependencies: resolve only the packaged EXE.
internal static class ReleaseSmoke
{
    private const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
    private static readonly IntPtr RT_MANIFEST = (IntPtr)24;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LockResource(IntPtr resourceData);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr resource);

    private sealed class LayeredProbeForm : Form
    {
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000; // WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                return cp;
            }
        }
    }

    private sealed class FailingPaintControl : Control
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            throw new InvalidOperationException("RELEASE_SMOKE_EXPECTED_PAINT_FAILURE");
        }
    }

    private static string ReadEmbeddedManifest(string exePath)
    {
        IntPtr module = LoadLibraryEx(exePath, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE);
        if (module == IntPtr.Zero)
            throw new Exception("Failed to open packaged executable as datafile: " + Marshal.GetLastWin32Error());
        try
        {
            IntPtr resource = FindResource(module, (IntPtr)1, RT_MANIFEST);
            if (resource == IntPtr.Zero)
                throw new Exception("Packaged executable has no embedded RT_MANIFEST resource");
            uint size = SizeofResource(module, resource);
            IntPtr loaded = LoadResource(module, resource);
            if (loaded == IntPtr.Zero || size == 0)
                throw new Exception("Failed to load embedded RT_MANIFEST resource");
            IntPtr data = LockResource(loaded);
            if (data == IntPtr.Zero)
                throw new Exception("Failed to lock embedded RT_MANIFEST resource");
            byte[] bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, (int)size);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
                throw new Exception("Release smoke must run 64-bit on 64-bit Windows");
            string arch = RuntimeInformation.ProcessArchitecture.ToString();
            Console.WriteLine("Release smoke: process architecture = " + arch);
            string expectedArch = Environment.GetEnvironmentVariable("WINDOWTABS_EXPECT_ARCH");
            if (!string.IsNullOrEmpty(expectedArch) && !string.Equals(arch, expectedArch, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Expected process architecture " + expectedArch + ", got " + arch);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            string exePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WindowTabs.exe");
            string manifest = ReadEmbeddedManifest(exePath);
            if (manifest.IndexOf("http://schemas.microsoft.com/SMI/2024/WindowsSettings", StringComparison.Ordinal) < 0 ||
                manifest.IndexOf("amd64 arm64", StringComparison.Ordinal) < 0)
                throw new Exception("Packaged manifest does not declare amd64 arm64 supportedArchitectures");
            Console.WriteLine("Release smoke: embedded manifest checked");
            var assembly = Assembly.LoadFrom(exePath);
            Console.WriteLine("Release smoke: assembly loaded");
            var version=(AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(assembly,typeof(AssemblyInformationalVersionAttribute));
            if(version==null || string.IsNullOrWhiteSpace(version.InformationalVersion))
                throw new Exception("Packaged application has no informational version");
            var appVersion=(string)assembly.GetType("Bemo.AssemblyInfo",true).GetProperty("informationalVersion").GetValue(null,null);
            if(appVersion!=version.InformationalVersion)
                throw new Exception("Application version differs from packaged informational version");
            // The exe ships without a .config file; Bootstrap supplies its WinForms DPI option first.
            assembly.GetType("Bemo.Dpi", true).GetMethod("enableWinFormsRescaling").Invoke(null, null);
            // Match Bootstrap before creating controls; SystemEvents must not
            // own its broadcast window on the main STA.
            assembly.GetType("Bemo.ThemeService", true).GetMethod("moveSystemEventsOffMainThread").Invoke(null, null);
            Application.EnableVisualStyles();
            assembly.GetTypes(); // Resolve signatures, including statically linked dependencies.
            Console.WriteLine("Release smoke: types resolved");
            // The static linker can turn MarshalAs(HString) into an invalid COM signature.
            // Check the packaged ABI even on runners without multiple virtual desktops.
            var session = assembly.GetType("Bemo.VirtualDesktopSession", true);
            var desktop = session.GetNestedType("IDesktop11", BindingFlags.NonPublic);
            var manager = session.GetNestedType("IManager11", BindingFlags.NonPublic);
            var legacy = session.GetNestedType("IManager10", BindingFlags.NonPublic);
            if (Marshal.GetComSlotForMethodInfo(legacy.GetMethod("CreateDesktop")) != 10 ||
                Marshal.GetComSlotForMethodInfo(legacy.GetMethod("RemoveDesktop")) != 11 ||
                Marshal.GetComSlotForMethodInfo(manager.GetMethod("CreateDesktop23H2")) != 10 ||
                Marshal.GetComSlotForMethodInfo(manager.GetMethod("RemoveDesktop23H2")) != 12 ||
                Marshal.GetComSlotForMethodInfo(manager.GetMethod("CreateDesktop24H2")) != 11 ||
                Marshal.GetComSlotForMethodInfo(manager.GetMethod("RemoveDesktop24H2")) != 13 ||
                manager.GetMethod("CreateDesktop24H2").GetParameters()[0].ParameterType != desktop.MakeByRefType())
                throw new Exception("Packaged desktop creation or removal has an incompatible COM signature");
            var read = desktop.GetMethod("GetName");
            if (read.ReturnType != typeof(int) || read.GetParameters()[0].ParameterType != typeof(IntPtr).MakeByRefType() ||
                manager.GetMethod("SetDesktopName23H2").GetParameters()[1].ParameterType != typeof(IntPtr) ||
                manager.GetMethod("SetDesktopName24H2").GetParameters()[1].ParameterType != typeof(IntPtr))
                throw new Exception("Desktop names must use explicit HSTRING handles in the packaged app");
            var dpiHelper = typeof(Form).Assembly.GetType("System.Windows.Forms.DpiHelper", true);
            if (!(bool)dpiHelper.GetProperty("EnableDpiChangedMessageHandling", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null, null))
                throw new Exception("Forms would not rescale on a monitor with another scale");
            foreach (var reference in assembly.GetReferencedAssemblies())
                if (reference.Name == "FSharp.Core" || reference.Name == "Newtonsoft.Json" || reference.Name == "Win32")
                    throw new Exception("Unexpected external dependency: " + reference.Name);
            using (var stream = assembly.GetManifestResourceStream("Bemo.ico"))
            using (var icon = new Icon(stream))
                if (icon.Width <= 0) throw new Exception("Invalid packaged icon");
            var theme = assembly.GetType("Bemo.Theme", true);
            var light = theme.GetProperty("light").GetValue(null, null);
            var dark = theme.GetProperty("dark").GetValue(null, null);
            if ((bool)theme.GetMethod("sameColors").Invoke(null, new[] { light, dark }))
                throw new Exception("Light and dark palettes unexpectedly identical");
            Console.WriteLine("Release smoke: icon and palettes checked");
            var svgType = assembly.GetType("Bemo.Win32.Forms.SvgBitmap", true);
            byte[] svgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><rect x=\"2\" y=\"2\" width=\"12\" height=\"12\" fill=\"#858585\"/></svg>");
            using (var svgBitmap = (Bitmap)svgType.GetMethod("Render", new[] { typeof(byte[]) }).Invoke(null, new object[] { svgBytes }))
            {
                if (svgBitmap == null || svgBitmap.Width != 256 || svgBitmap.Height != 256 ||
                    svgBitmap.GetPixel(0, 0).A != 0 || svgBitmap.GetPixel(128, 128).R != 133)
                    throw new Exception("SvgBitmap.Render returned an unexpected bitmap");
            }
            Console.WriteLine("Release smoke: SvgBitmap.Render checked");
            var backdropType = assembly.GetType("Bemo.Win32.Forms.GlassBackdrop", true);
            using (var probeForm = new LayeredProbeForm())
            using (var frame = new Bitmap(16, 16, PixelFormat.Format32bppPArgb))
            {
                probeForm.ShowInTaskbar = false;
                probeForm.FormBorderStyle = FormBorderStyle.None;
                probeForm.StartPosition = FormStartPosition.Manual;
                probeForm.Location = new Point(-20000, -20000);
                probeForm.Size = new Size(16, 16);
                using (var g = Graphics.FromImage(frame))
                    g.Clear(Color.FromArgb(200, 80, 120, 160));
                frame.SetPixel(0, 0, Color.FromArgb(1, 0, 0, 0));
                var handle = probeForm.Handle;
                using (var backdrop = (IDisposable)Activator.CreateInstance(backdropType, new object[] { handle }))
                {
                    bool presented = (bool)backdropType.GetMethod("TryPresent").Invoke(backdrop, new object[] { new Point(-20000, -20000), frame, (byte)255, (byte)64 });
                    if (presented)
                    {
                        bool active = (bool)backdropType.GetProperty("Active").GetValue(backdrop, null);
                        object mask = backdropType.GetProperty("ShadowMask").GetValue(backdrop, null);
                        if (!active || mask == null)
                            throw new Exception("GlassBackdrop.TryPresent succeeded without activating or building ShadowMask");
                        backdropType.GetMethod("Suspend").Invoke(backdrop, null);
                        active = (bool)backdropType.GetProperty("Active").GetValue(backdrop, null);
                        mask = backdropType.GetProperty("ShadowMask").GetValue(backdrop, null);
                        if (active || mask != null)
                            throw new Exception("GlassBackdrop.Suspend did not deactivate or clear ShadowMask");
                        Console.WriteLine("Release smoke: GlassBackdrop checked");
                    }
                    else
                    {
                        Console.WriteLine("Release smoke: GlassBackdrop unavailable on this session");
                    }
                }
            }
            // Painting reads Services.settings. Use a standalone store in this
            // isolated working directory, never the user's AppData settings.
            using (var settings = (IDisposable)Activator.CreateInstance(assembly.GetType("Bemo.Settings", true),
                new object[] { true, null }))
            using (var form = new Form())
            using (var combo = (Control)Activator.CreateInstance(assembly.GetType("Bemo.SettingsCombo", true),
                new object[] { new[] { "System", "Light", "Dark" } }))
            {
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Controls.Add(combo);
                form.Show();
                Application.DoEvents();
                using (var bitmap = new Bitmap(combo.Width, combo.Height))
                    combo.DrawToBitmap(bitmap, combo.ClientRectangle);
                // Negative probe: exercise the same native WM_PRINT paint path.
                // An exception must fail this process, never open a dialog and
                // continue to print PASS after the user dismisses it.
                if (Array.IndexOf(args, "--inject-paint-failure") >= 0)
                    using (var broken = new FailingPaintControl())
                    using (var bitmap = new Bitmap(100, 30))
                    {
                        broken.Size = bitmap.Size;
                        form.Controls.Add(broken);
                        broken.DrawToBitmap(bitmap, broken.ClientRectangle);
                        throw new Exception("Expected paint exception was swallowed");
                    }
                form.Close();
            }
            ((IDisposable)assembly.GetType("Bemo.InvokerService", true).GetProperty("invoker").GetValue(null, null)).Dispose();
            Application.Exit();
            Application.ExitThread();
            Console.WriteLine("PASS: isolated Release assembly, dependencies, icon, palettes and WinForms control rendering.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
