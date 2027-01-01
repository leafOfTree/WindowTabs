using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace Bemo
{
    /// A package's registered launch entry and its actual window executable can differ.
    public sealed class PackagedApp
    {
        public string Id { get; private set; }
        public string Executable { get; private set; }
        public string Alias { get; private set; }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern int GetCurrentPackageFamilyName(ref int length, IntPtr family);

        public static bool IsCurrentProcessPackaged()
        {
            try
            {
                int length = 0;
                const int insufficientBuffer = 122;
                return GetCurrentPackageFamilyName(ref length, IntPtr.Zero) == insufficientBuffer;
            }
            catch (EntryPointNotFoundException) { return false; } // Windows 7
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int PackageFamilyNameFromFullName(string fullName, ref int length, StringBuilder family);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern unsafe int GetPackagesByPackageFamily(string family, ref int count, IntPtr* names, ref int length, char* buffer);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetPackagePathByFullName(string fullName, ref int length, StringBuilder path);

        static unsafe string[] RegisteredPackages(string family)
        {
            int count = 0, length = 0;
            if (GetPackagesByPackageFamily(family, ref count, null, ref length, null) != 122)
                return Array.Empty<string>();
            var result = new string[count];
            fixed (IntPtr* names = new IntPtr[count])
            fixed (char* buffer = new char[length])
            {
                if (GetPackagesByPackageFamily(family, ref count, names, ref length, buffer) != 0)
                    return Array.Empty<string>();
                for (int i = 0; i < count; i++) result[i] = Marshal.PtrToStringUni(names[i]);
            }
            return result;
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // Older recipes have only the image path. Match its full package-relative
        // path against the currently registered manifest, even after an update.
        public static PackagedApp Resolve(string target, string id)
        {
            try
            {
                const string appsFolder = @"shell:AppsFolder\";
                if ((string.IsNullOrEmpty(id) || id.IndexOf('!') <= 0) &&
                    !string.IsNullOrEmpty(target) &&
                    target.StartsWith(appsFolder, StringComparison.OrdinalIgnoreCase))
                {
                    string suffix = target.Substring(appsFolder.Length);
                    if (suffix.IndexOf('!') > 0) id = suffix;
                }
                string family, relative = null;
                if (!string.IsNullOrEmpty(id) && id.IndexOf('!') > 0)
                    family = id.Substring(0, id.IndexOf('!'));
                else
                {
                    if (string.IsNullOrEmpty(target)) return null;
                    const string marker = @"\WindowsApps\";
                    int start = target.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                    if (start < 0 || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
                    start += marker.Length;
                    int end = target.IndexOf('\\', start);
                    if (end < 0) return null;
                    int size = 256;
                    var name = new StringBuilder(size);
                    if (PackageFamilyNameFromFullName(target.Substring(start, end - start), ref size, name) != 0) return null;
                    family = name.ToString();
                    relative = target.Substring(end + 1);
                }
                foreach (var fullName in RegisteredPackages(family))
                {
                    int size = 32768;
                    var path = new StringBuilder(size);
                    if (GetPackagePathByFullName(fullName, ref size, path) != 0) continue;
                    string root = path.ToString();
                    string manifest = Path.Combine(root, "AppxManifest.xml");
                    if (!File.Exists(manifest)) continue;
                    var xml = XElement.Load(manifest);
                    XNamespace ns = xml.Name.Namespace;
                    var apps = xml.Elements(ns + "Applications").Elements(ns + "Application")
                        .Where(a => relative != null ? Same((string)a.Attribute("Executable"), relative)
                            : Same(family + "!" + (string)a.Attribute("Id"), id)).ToArray();
                    if (apps.Length != 1) continue;
                    var app = apps[0];
                    string exe = (string)app.Attribute("Executable");
                    if (relative != null && string.IsNullOrEmpty(exe)) continue;
                    string executable = string.IsNullOrEmpty(exe) ? "" : Path.Combine(root, exe);
                    string appRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Microsoft", "WindowsApps", family);
                    var existingAliases = app.Descendants().Where(e => e.Name.LocalName == "ExecutionAlias")
                        .Select(e => (string)e.Attribute("Alias"))
                        .Where(a => !string.IsNullOrEmpty(a) && Path.GetFileName(a) == a && Same(Path.GetExtension(a), ".exe"))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Select(a => Path.Combine(appRoot, a))
                        .Where(File.Exists)
                        .ToArray();
                    string preferred = string.IsNullOrEmpty(exe) ? null : Path.GetFileName(exe);
                    string alias = (preferred != null
                        ? existingAliases.FirstOrDefault(p => Same(Path.GetFileName(p), preferred))
                        : null) ?? existingAliases.FirstOrDefault();
                    return new PackagedApp { Id = family + "!" + (string)app.Attribute("Id"),
                        Executable = executable, Alias = alias };
                }
            }
            catch (Exception e) when (e is EntryPointNotFoundException || e is IOException ||
                e is UnauthorizedAccessException || e is ArgumentException || e is System.Xml.XmlException) { }
            return null;
        }

        [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IApplicationActivationManager
        {
            void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out int pid);
        }

        public static Process Activate(string id, string arguments)
        {
            var type = Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"));
            var manager = (IApplicationActivationManager)Activator.CreateInstance(type);
            try
            {
                manager.ActivateApplication(id, arguments, 0, out int pid);
                if (pid == 0) return null;
                try { return Process.GetProcessById(pid); }
                catch (ArgumentException) { return null; } // A launcher may already have handed off.
            }
            finally { Marshal.ReleaseComObject(manager); }
        }
    }
}
