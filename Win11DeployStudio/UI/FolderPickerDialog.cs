using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Win11DeployStudio.UI
{
    /// <summary>
    /// Opens the modern Windows Explorer folder picker (IFileOpenDialog with FOS_PICKFOLDERS)
    /// so folder locators match the modern OpenFileDialog / SaveFileDialog experience.
    /// </summary>
    public static class NativeFolderPicker
    {
        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const uint SIGDN_FILESYSPATH = 0x80058000;
        private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

        public static string ShowDialog(Window owner, string title, string initialDirectory)
        {
            IFileDialog dialog = null;
            IShellItem initFolder = null;
            IShellItem resultItem = null;
            try
            {
                dialog = (IFileDialog)new FileOpenDialogComObject();

                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);

                if (!string.IsNullOrEmpty(title))
                {
                    dialog.SetTitle(title);
                }

                string startDir = ResolveInitialDirectory(initialDirectory);
                if (!string.IsNullOrEmpty(startDir))
                {
                    Guid shellItemGuid = typeof(IShellItem).GUID;
                    if (SHCreateItemFromParsingName(startDir, IntPtr.Zero, ref shellItemGuid, out initFolder) == 0 && initFolder != null)
                    {
                        dialog.SetFolder(initFolder);
                    }
                }

                IntPtr hwnd = IntPtr.Zero;
                if (owner != null)
                {
                    hwnd = new WindowInteropHelper(owner).Handle;
                }

                int hr = dialog.Show(hwnd);
                if (hr == ERROR_CANCELLED)
                {
                    return null;
                }
                if (hr < 0)
                {
                    Marshal.ThrowExceptionForHR(hr);
                }

                dialog.GetResult(out resultItem);
                if (resultItem != null)
                {
                    string path;
                    resultItem.GetDisplayName(SIGDN_FILESYSPATH, out path);
                    return path;
                }
                return null;
            }
            catch
            {
                using (var fallback = new System.Windows.Forms.FolderBrowserDialog())
                {
                    fallback.Description = title ?? "Select folder";
                    if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
                    {
                        fallback.SelectedPath = initialDirectory;
                    }
                    if (fallback.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        return fallback.SelectedPath;
                    }
                    return null;
                }
            }
            finally
            {
                ReleaseCom(resultItem);
                ReleaseCom(initFolder);
                ReleaseCom(dialog);
            }
        }

        private static string ResolveInitialDirectory(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate)) { return null; }
            try
            {
                if (Directory.Exists(candidate)) { return Path.GetFullPath(candidate); }
                if (File.Exists(candidate)) { return Path.GetDirectoryName(Path.GetFullPath(candidate)); }
                string parent = Path.GetDirectoryName(candidate);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) { return parent; }
            }
            catch { }
            return null;
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.FinalReleaseComObject(obj); } catch { }
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        [ComImport]
        [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        [ClassInterface(ClassInterfaceType.None)]
        private class FileOpenDialogComObject
        {
        }

        [ComImport]
        [Guid("42F85136-DB7E-439C-85F1-E4075D135FC8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig]
            int Show(IntPtr hwndOwner);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder([MarshalAs(UnmanagedType.Interface)] IShellItem psi);
            void SetFolder([MarshalAs(UnmanagedType.Interface)] IShellItem psi);
            void GetFolder([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void GetCurrentSelection([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void AddPlace([MarshalAs(UnmanagedType.Interface)] IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport]
        [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare([MarshalAs(UnmanagedType.Interface)] IShellItem psi, uint hint, out int piOrder);
        }
    }
}
