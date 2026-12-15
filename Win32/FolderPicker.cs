using System;
using System.Runtime.InteropServices;

namespace Bemo
{
    public static class FolderPicker
    {
        // IFileDialog through GetResult, in native vtable order. Unused slots are placeholders.
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes();
            void SetFileTypeIndex();
            void GetFileTypeIndex();
            void Advise();
            void Unadvise();
            void SetOptions(uint options);
            uint GetOptions();
            void SetDefaultFolder();
            void SetFolder(IShellItem folder);
            void GetFolder();
            void GetCurrentSelection();
            void SetFileName();
            void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel();
            void SetFileNameLabel();
            IShellItem GetResult();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

        public static string Choose(IntPtr owner, string title, string initial)
        {
            const uint pickFolders = 0x20, forceFileSystem = 0x40, noChangeDir = 0x8, pathMustExist = 0x800;
            const int cancelled = unchecked((int)0x800704C7);
            var clsid = new Guid("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7");
            var dialog = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
            IShellItem folder = null, result = null;
            try
            {
                dialog.SetOptions(dialog.GetOptions() | pickFolders | forceFileSystem | noChangeDir | pathMustExist);
                dialog.SetTitle(title);
                var iid = typeof(IShellItem).GUID;
                if (!string.IsNullOrEmpty(initial) && System.IO.Directory.Exists(initial) &&
                    SHCreateItemFromParsingName(initial, IntPtr.Zero, ref iid, out folder) == 0)
                    dialog.SetFolder(folder);
                int hr = dialog.Show(owner);
                if (hr == cancelled) return null;
                Marshal.ThrowExceptionForHR(hr);
                result = dialog.GetResult();
                return result.GetDisplayName(0x80058000); // SIGDN_FILESYSPATH
            }
            finally
            {
                if (result != null) Marshal.ReleaseComObject(result);
                if (folder != null) Marshal.ReleaseComObject(folder);
                Marshal.ReleaseComObject(dialog);
            }
        }
    }
}
