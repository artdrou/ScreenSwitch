using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenSwitch
{
    /// <summary>
    /// Invisible window that receives global hotkeys and messages from a second copy of the
    /// app (a desktop shortcut runs "ScreenSwitch.exe --apply id" and hands it over here).
    /// </summary>
    class HostWindow : NativeWindow, IDisposable
    {
        const string Title = "ScreenSwitch.HostWindow";
        const int WM_HOTKEY = 0x0312, WM_COPYDATA = 0x004A, WM_RUN_QUEUED = 0x8001;

        public event Action<int> HotkeyPressed;
        public event Action<string> CommandReceived;

        readonly ConcurrentQueue<Action> queue = new ConcurrentQueue<Action>();

        public HostWindow() { CreateHandle(new CreateParams { Caption = Title }); }

        /// <summary>Runs an action on the UI thread, later.</summary>
        public void Post(Action a)
        {
            queue.Enqueue(a);
            PostMessage(Handle, WM_RUN_QUEUED, IntPtr.Zero, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_HOTKEY:
                    int id = m.WParam.ToInt32();
                    Post(() => HotkeyPressed?.Invoke(id));
                    return;
                case WM_COPYDATA:
                    var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                    string cmd = cds.cbData > 0 ? Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2) : "";
                    Post(() => CommandReceived?.Invoke(cmd)); // don't keep the sender waiting
                    m.Result = (IntPtr)1;
                    return;
                case WM_RUN_QUEUED:
                    while (queue.TryDequeue(out var a)) a();
                    return;
            }
            base.WndProc(ref m);
        }

        public static bool SendToRunningInstance(string cmd)
        {
            IntPtr h = FindWindow(null, Title);
            if (h == IntPtr.Zero) return false;
            IntPtr p = Marshal.StringToHGlobalUni(cmd);
            try
            {
                var cds = new COPYDATASTRUCT { cbData = cmd.Length * 2, lpData = p };
                SendMessage(h, WM_COPYDATA, IntPtr.Zero, ref cds);
                return true;
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        public bool RegisterHotkey(int id, int mods, int key) =>
            RegisterHotKey(Handle, id, (uint)mods | 0x4000 /* MOD_NOREPEAT */, (uint)key);

        public void UnregisterHotkey(int id) => UnregisterHotKey(Handle, id);

        public void Dispose() => DestroyHandle();

        [StructLayout(LayoutKind.Sequential)]
        struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    }

    static class Hotkey
    {
        public const int Alt = 1, Ctrl = 2, Shift = 4;

        public static string Describe(int mods, int key)
        {
            if (key == 0) return "";
            string s = "";
            if ((mods & Ctrl) != 0) s += "Ctrl+";
            if ((mods & Alt) != 0) s += "Alt+";
            if ((mods & Shift) != 0) s += "Shift+";
            return s + KeyName((Keys)key);
        }

        static string KeyName(Keys k)
        {
            if (k >= Keys.D0 && k <= Keys.D9) return ((int)(k - Keys.D0)).ToString();
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "Num" + (int)(k - Keys.NumPad0);
            switch (k)
            {
                case Keys.Next: return "PageDown";
                case Keys.Prior: return "PageUp";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                default: return k.ToString();
            }
        }
    }

    static class WindowsIntegration
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "ScreenSwitch";

        public static bool StartsWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k?.GetValue(RunName) is string;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(RunName, false);
                }
            }
        }

        /// <summary>Puts "Name.lnk" on the desktop; it switches to that profile when opened.</summary>
        public static string CreateDesktopShortcut(Profile p)
        {
            string name = p.Name;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk");

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object lnk = null;
            try
            {
                lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
                Type t = lnk.GetType();
                void Set(string prop, object v) => t.InvokeMember(prop, BindingFlags.SetProperty, null, lnk, new[] { v });
                Set("TargetPath", Application.ExecutablePath);
                Set("Arguments", "--apply " + p.Id);
                Set("WorkingDirectory", Path.GetDirectoryName(Application.ExecutablePath));
                Set("IconLocation", Application.ExecutablePath + ",0");
                Set("Description", "Switch to " + p.Name);
                t.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            }
            finally
            {
                if (lnk != null) Marshal.FinalReleaseComObject(lnk);
                Marshal.FinalReleaseComObject(shell);
            }
            return path;
        }
    }
}
