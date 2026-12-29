using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

// Ask the registered Explorer extensions. No attempt to parse document contents.
internal sealed class GreenShield
{
    [ComImport, Guid("0C6C4200-C589-11D0-999A-00C04FD655E1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOverlay {
        [PreserveSig] int IsMemberOf([MarshalAs(UnmanagedType.LPWStr)]string path, uint attributes);
    }
    [ComImport, Guid("000214E8-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInit {
        [PreserveSig] int Initialize(IntPtr folder, [MarshalAs(UnmanagedType.Interface)]System.Runtime.InteropServices.ComTypes.IDataObject data, IntPtr key);
    }
    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContext {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref Command info);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Command {
        public int Size, Mask;
        public IntPtr Owner, Verb, Parameters, Directory;
        public int Show, HotKey;
        public IntPtr Icon;
    }
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] static extern int GetMenuItemID(IntPtr menu, int index);
    [DllImport("user32.dll")] static extern int GetMenuState(IntPtr menu,int index,int flags);
    [DllImport("user32.dll")] static extern IntPtr GetSubMenu(IntPtr menu, int index);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern int GetMenuString(IntPtr menu, int index, StringBuilder text,int max,int flags);

    readonly List<Guid> overlays = new List<Guid>();
    Guid menuClass;
    internal int Count { get { return overlays.Count; } }
    internal int ClientId { get; private set; }
    internal bool Menu { get { return menuClass != Guid.Empty; } }
    internal bool Ready { get { return Count > 0 && ClientId > 0 && Menu; } }

    static string Machine(string subkey)
    {
        return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\" + subkey, "", null) as string;
    }

    // Do not activate a per-user substitution or a handler from a different installation.
    static bool Handler(string id, string dll, out Guid cls)
    {
        if (!Guid.TryParse(id,out cls)) return false;
        string key = @"CLSID\" + id + @"\InprocServer32";
        string path = Machine(key);
        string mapped = Registry.GetValue(@"HKEY_CLASSES_ROOT\" + key, "", null) as string;
        return String.Equals(path,dll,StringComparison.OrdinalIgnoreCase) &&
            String.Equals(path,mapped,StringComparison.OrdinalIgnoreCase) && File.Exists(path);
    }

    internal GreenShield()
    {
        string id = Machine(@"*\shellex\ContextMenuHandlers\LdMenuExt");
        if (String.IsNullOrEmpty(id)) return;
        string path = Machine(@"CLSID\" + id + @"\InprocServer32");
        if (String.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return;
        string dir = Path.GetDirectoryName(path);
        Guid cls;
        if (!Handler(id, Path.Combine(dir,"LdMenuExt.dll"),out cls)) return;
        menuClass = cls;
        using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers")) {
            if (key != null) foreach (var name in key.GetSubKeyNames()) {
                if (!Regex.IsMatch(name.Trim(), @"^\.?\d*LdIconEx$",RegexOptions.IgnoreCase)) continue;
                using (var k = key.OpenSubKey(name)) {
                    if (k != null && Handler(k.GetValue("") as string,Path.Combine(dir,"LdExplorerIcon.dll"),out cls))
                        overlays.Add(cls);
                }
            }
        }
        var ids = new List<int>();
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcessesByName("LdApproval")) {
            using (p) {
                try {
                    if (p.SessionId == session && String.Equals(p.MainModule.FileName,
                        Path.Combine(dir,"LdApproval.exe"),StringComparison.OrdinalIgnoreCase)) ids.Add(p.Id);
                } catch (System.ComponentModel.Win32Exception) { }
            }
        }
        if (ids.Count == 1) ClientId = ids[0];
    }

    internal bool HasLock(string file)
    {
        uint attr = (uint)File.GetAttributes(file);
        foreach (Guid id in overlays) {
            object obj = Activator.CreateInstance(Type.GetTypeFromCLSID(id));
            try {
                int hr = ((IOverlay)obj).IsMemberOf(file,attr);
                if (hr == 0) return true;
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            } finally { Marshal.FinalReleaseComObject(obj); }
        }
        return false;
    }

    internal static bool IsApplyLabel(string label)
    {
        string value = Regex.Replace(label,@"\(&[A-Za-z]\)|&|\s+|(\.\.\.|…)$","");
        return value == "申请解密" || value == "申请解密文件" || value == "解密申请" || value == "文件解密申请";
    }

    static void FindApply(IntPtr m,List<int> matches)
    {
        for (int i=0; i<GetMenuItemCount(m); i++) {
            if ((GetMenuState(m,i,1024) & 3) != 0) continue;
            IntPtr child = GetSubMenu(m,i);
            if (child != IntPtr.Zero) { FindApply(child,matches); continue; }
            var caption = new StringBuilder(256);
            GetMenuString(m,i,caption,256,1024);
            int id = GetMenuItemID(m,i);
            if (id >= 1 && id <= 32767 && IsApplyLabel(caption.ToString())) matches.Add(id);
        }
    }

    internal bool OpenApplication(string file)
    {
        var data = new DataObject();
        data.SetFileDropList(new StringCollection { file });
        object obj = Activator.CreateInstance(Type.GetTypeFromCLSID(menuClass));
        var menu = CreatePopupMenu();
        try {
            if (menu == IntPtr.Zero || ((IInit)obj).Initialize(IntPtr.Zero,data,IntPtr.Zero) != 0) return false;
            var ctx = (IContext)obj;
            if (ctx.QueryContextMenu(menu,0,1,32767,0) < 0) return false;
            var matches = new List<int>();
            FindApply(menu,matches);
            if (matches.Count != 1) return false;
            var cmd = new Command { Size=Marshal.SizeOf(typeof(Command)), Verb=new IntPtr(matches[0]-1), Show=1 };
            return ctx.InvokeCommand(ref cmd) == 0;
        } finally {
            if (menu != IntPtr.Zero) DestroyMenu(menu);
            Marshal.FinalReleaseComObject(obj);
            GC.KeepAlive(data);
        }
    }
}
