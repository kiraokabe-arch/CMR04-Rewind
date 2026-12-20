using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Rewind
{
    // The parts of Windows that WPF does not wrap.
    static class Native
    {
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // Dark frame and, on Windows 11, rounded corners. Older versions ignore what they do not know.
        public static void DarkFrame(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            int on = 1, round = 2;
            DwmSetWindowAttribute(h, 20, ref on, 4);
            DwmSetWindowAttribute(h, 33, ref round, 4);
        }

        // ---- the folder picker of the Explorer ----

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")] class FileOpenDialog { }

        // Only the slots in use have their real parameters; the others keep the order of the table.
        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(); void GetCurrentSelection(); void SetFileName(); void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel(); void SetFileNameLabel();
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(); void GetParent();
            void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        [DllImport("shell32", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, [In] ref Guid iid, out IShellItem item);

        // The chosen folder, or null when the user cancels.
        public static string PickFolder(Window owner, string title, string start)
        {
            const uint PickFolders = 0x20, FileSystem = 0x40, FileSystemPath = 0x80058000;
            var dialog = (IFileDialog)new FileOpenDialog();
            uint options;
            dialog.GetOptions(out options);
            dialog.SetOptions(options | PickFolders | FileSystem);
            dialog.SetTitle(title);
            Guid iid = typeof(IShellItem).GUID;
            IShellItem item;
            if (!string.IsNullOrEmpty(start) && SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out item) == 0) dialog.SetFolder(item);
            if (dialog.Show(new WindowInteropHelper(owner).Handle) != 0) return null;
            dialog.GetResult(out item);
            string path;
            item.GetDisplayName(FileSystemPath, out path);
            return path;
        }
    }
}
