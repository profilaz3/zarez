using System;
using System.IO;
using System.Runtime.InteropServices;

namespace VoiceDesktop
{
    internal static class Folders
    {
        private const uint PickFolders=0x20, Filesystem=0x40, PathExists=0x800, NoHistory=0x02000000;
        private const uint FilesystemPath=0x80058000;
        [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialog {}
        [ComImport,Guid("42f85136-db7e-439c-85f1-e4075d135fc8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count,IntPtr types);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events,out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string file);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string text);
            void GetResult(out IShellItem result);
        }
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out IntPtr result);
            void GetParent(out IShellItem item);
            void GetDisplayName(uint type,[MarshalAs(UnmanagedType.LPWStr)]out string name);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern int SHCreateItemFromParsingName(string path,IntPtr ctx,ref Guid iid,out IShellItem item);

        internal static string Pick(IntPtr owner,string start,string title="Install location")
        {
            var picker=(IFileDialog)new FileOpenDialog();
            IShellItem begin=null,selected=null;
            try
            {
                picker.GetOptions(out var options);
                picker.SetOptions(options|PickFolders|Filesystem|PathExists|NoHistory);
                picker.SetTitle(title);
                var iid=typeof(IShellItem).GUID;
                if(Directory.Exists(start)&&SHCreateItemFromParsingName(start,IntPtr.Zero,ref iid,out begin)==0)
                    picker.SetFolder(begin);
                if(picker.Show(owner)!=0)return null;
                picker.GetResult(out selected);
                selected.GetDisplayName(FilesystemPath,out var path);
                return path;
            }
            finally
            {
                if(selected!=null)Marshal.ReleaseComObject(selected);
                if(begin!=null)Marshal.ReleaseComObject(begin);
                Marshal.ReleaseComObject(picker);
            }
        }
    }
}
