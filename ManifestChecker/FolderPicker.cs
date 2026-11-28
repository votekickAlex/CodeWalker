using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ManifestChecker
{
    /// <summary>
    /// Shows the standard Windows folder picker on this computer.
    /// Returns the selected path, or null if the user cancelled.
    /// </summary>
    internal static class FolderPicker
    {
        public static string Pick(string initialFolder, string title)
        {
            string result = null;
            var t = new Thread(() =>
            {
                Form owner = null;
                System.Windows.Forms.Timer timer = null;
                try
                {
                    // Invisible always-on-top owner window, so the dialog is not hidden behind the browser
                    owner = new Form();
                    owner.TopMost = true;
                    owner.ShowInTaskbar = false;
                    owner.FormBorderStyle = FormBorderStyle.None;
                    owner.StartPosition = FormStartPosition.CenterScreen;
                    owner.Width = 1;
                    owner.Height = 1;
                    owner.Opacity = 0;
                    owner.Show();
                    ForceForeground(owner.Handle);

                    // Once the dialog exists, bring it to the front as well
                    var ownerRef = owner;
                    timer = new System.Windows.Forms.Timer();
                    timer.Interval = 200;
                    timer.Tick += (s, e) =>
                    {
                        timer.Stop();
                        var popup = GetLastActivePopup(ownerRef.Handle);
                        if (popup != IntPtr.Zero && popup != ownerRef.Handle) ForceForeground(popup);
                    };
                    timer.Start();

                    result = ShowDialog(owner, initialFolder, title);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Folder picker: " + ex.Message);
                }
                finally
                {
                    try { if (timer != null) { timer.Stop(); timer.Dispose(); } } catch { }
                    try { if (owner != null) { owner.Close(); owner.Dispose(); } } catch { }
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return result;
        }

        // Standard "open file" dialog for .rpf archives (several files can be selected)
        public static List<string> PickFiles(string initialFolder, string title, bool multiselect = true)
        {
            var result = new List<string>();
            var t = new Thread(() =>
            {
                Form owner = null;
                System.Windows.Forms.Timer timer = null;
                try
                {
                    owner = new Form();
                    owner.TopMost = true;
                    owner.ShowInTaskbar = false;
                    owner.FormBorderStyle = FormBorderStyle.None;
                    owner.StartPosition = FormStartPosition.CenterScreen;
                    owner.Width = 1;
                    owner.Height = 1;
                    owner.Opacity = 0;
                    owner.Show();
                    ForceForeground(owner.Handle);

                    var ownerRef = owner;
                    timer = new System.Windows.Forms.Timer();
                    timer.Interval = 200;
                    timer.Tick += (s, e) =>
                    {
                        timer.Stop();
                        var popup = GetLastActivePopup(ownerRef.Handle);
                        if (popup != IntPtr.Zero && popup != ownerRef.Handle) ForceForeground(popup);
                    };
                    timer.Start();

                    using (var dlg = new OpenFileDialog())
                    {
                        dlg.Title = title;
                        dlg.Filter = "RPF archives (*.rpf)|*.rpf|All files (*.*)|*.*";
                        dlg.Multiselect = multiselect;
                        dlg.CheckFileExists = true;
                        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder)) dlg.InitialDirectory = initialFolder;
                        if (dlg.ShowDialog(owner) == DialogResult.OK) result.AddRange(dlg.FileNames);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("File picker: " + ex.Message);
                }
                finally
                {
                    try { if (timer != null) { timer.Stop(); timer.Dispose(); } } catch { }
                    try { if (owner != null) { owner.Close(); owner.Dispose(); } } catch { }
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return result;
        }

        private static string ShowDialog(Form owner, string initial, string title)
        {
            try
            {
                return ShowComDialog(owner.Handle, initial, title);
            }
            catch (Exception)
            {
                // fallback: the old tree-style folder dialog
            }

            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = title;
                if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) fbd.SelectedPath = initial;
                return fbd.ShowDialog(owner) == DialogResult.OK ? fbd.SelectedPath : null;
            }
        }

        // ---------- Bring window to the foreground ----------

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private static void ForceForeground(IntPtr hwnd)
        {
            try
            {
                uint pid;
                var fg = GetForegroundWindow();
                uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out pid) : 0;
                uint me = GetCurrentThreadId();

                // Share input state with the current foreground window so Windows allows the switch
                bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
                BringWindowToTop(hwnd);
                bool ok = SetForegroundWindow(hwnd);
                if (attached) AttachThreadInput(me, fgThread, false);

                if (!ok)
                {
                    // last resort: a synthetic Alt key press lifts the foreground lock
                    keybd_event(0x12, 0, 0, UIntPtr.Zero);
                    keybd_event(0x12, 0, 2, UIntPtr.Zero);
                    SetForegroundWindow(hwnd);
                }
            }
            catch { }
        }

        // ---------- IFileDialog (modern folder picker) ----------

        private const uint FOS_NOCHANGEDIR = 0x00000008;
        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const uint SIGDN_FILESYSPATH = 0x80058000;
        private const int HRESULT_CANCELLED = unchecked((int)0x800704C7);

        private static string ShowComDialog(IntPtr hwnd, string initial, string title)
        {
            var dlg = (IFileDialog)new FileOpenDialogRCW();
            try
            {
                uint opts;
                dlg.GetOptions(out opts);
                dlg.SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_NOCHANGEDIR);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);

                if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial))
                {
                    var iid = typeof(IShellItem).GUID;
                    IShellItem item;
                    SHCreateItemFromParsingName(initial, IntPtr.Zero, ref iid, out item);
                    dlg.SetFolder(item);
                }

                int hr = dlg.Show(hwnd);
                if (hr == HRESULT_CANCELLED) return null;
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);

                IShellItem result;
                dlg.GetResult(out result);
                string path;
                result.GetDisplayName(SIGDN_FILESYSPATH, out path);
                return path;
            }
            finally
            {
                Marshal.ReleaseComObject(dlg);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRCW { }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr hwndOwner);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }
    }
}
