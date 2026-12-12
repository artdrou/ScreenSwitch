using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ScreenSwitch
{
    /// <summary>Lists sound outputs and changes the default one (Windows Core Audio).</summary>
    static class Audio
    {
        public class Device
        {
            public string Id;
            public string Name;
            public override string ToString() => Name;
        }

        const int eRender = 0;
        const int DEVICE_STATE_ACTIVE = 1;

        public static List<Device> ListOutputs()
        {
            var list = new List<Device>();
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            en.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out var coll);
            coll.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                coll.Item(i, out var dev);
                list.Add(ToDevice(dev));
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public static Device GetDefault()
        {
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                en.GetDefaultAudioEndpoint(eRender, (int)Role.Multimedia, out var dev);
                return ToDevice(dev);
            }
            catch { return null; } // no sound output at all
        }

        public static bool IsAvailable(string id)
        {
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                en.GetDevice(id, out var dev);
                dev.GetState(out int state);
                return state == DEVICE_STATE_ACTIVE;
            }
            catch { return false; }
        }

        /// <summary>Makes the device the default for everything: games, video and calls.</summary>
        public static void SetDefault(string id)
        {
            var pc = (IPolicyConfig)new PolicyConfigClient();
            foreach (Role r in new[] { Role.Console, Role.Multimedia, Role.Communications })
                Marshal.ThrowExceptionForHR(pc.SetDefaultEndpoint(id, r));
        }

        static Device ToDevice(IMMDevice dev)
        {
            dev.GetId(out string id);
            string name = id;
            try
            {
                dev.OpenPropertyStore(0 /* STGM_READ */, out var store);
                var key = new PropertyKey { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                store.GetValue(ref key, out var pv);
                if (pv.vt == 31 /* VT_LPWSTR */ && pv.p != IntPtr.Zero) name = Marshal.PtrToStringUni(pv.p);
                PropVariantClear(ref pv);
            }
            catch { }
            return new Device { Id = id, Name = name };
        }

        // ---------- COM declarations ----------

        enum Role { Console = 0, Multimedia = 1, Communications = 2 }

        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid fmtid; public int pid; }

        [StructLayout(LayoutKind.Sequential)]
        struct PropVariant { public ushort vt, r1, r2, r3; public IntPtr p, p2; }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            void RegisterEndpointNotificationCallback(IntPtr client);
            void UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            void GetCount(out uint count);
            void Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            void OpenPropertyStore(int access, out IPropertyStore store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out int state);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropVariant value);
            void SetValue(ref PropertyKey key, ref PropVariant value);
            void Commit();
        }

        // Undocumented but stable since Windows 7; every sound-switching tool uses it.
        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient { }

        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr format);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr defaultPeriod, IntPtr minPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Role role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }
    }
}
