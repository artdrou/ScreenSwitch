using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows.Forms;

namespace ScreenSwitch
{
    [DataContract]
    class AdapterRef
    {
        [DataMember] public long Luid;
        [DataMember] public string DevicePath;
    }

    [DataContract]
    class HdrRef
    {
        [DataMember] public string MonitorPath;
        [DataMember] public bool Enabled;
    }

    [DataContract]
    class DisplaySnapshot
    {
        [DataMember] public string Paths;
        [DataMember] public string Modes;
        [DataMember] public string Description;
        [DataMember] public List<AdapterRef> Adapters = new List<AdapterRef>();
        [DataMember] public List<HdrRef> Hdr = new List<HdrRef>();

        [OnDeserialized]
        void Fix(StreamingContext c)
        {
            if (Adapters == null) Adapters = new List<AdapterRef>();
            if (Hdr == null) Hdr = new List<HdrRef>();
        }
    }

    [DataContract]
    class Profile
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        [DataMember] public string Name;
        [DataMember] public DisplaySnapshot Display;
        [DataMember] public string AudioId;      // null = leave sound as it is
        [DataMember] public string AudioName;
        [DataMember] public int HotkeyMods;      // 1 Alt, 2 Ctrl, 4 Shift
        [DataMember] public int HotkeyKey;       // virtual key, 0 = none

        public string HotkeyText => Hotkey.Describe(HotkeyMods, HotkeyKey);
    }

    [DataContract]
    class Store
    {
        [DataMember] public List<Profile> Profiles = new List<Profile>();
        [DataMember] public string LastAppliedId;

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenSwitch");
        static string FilePath => Path.Combine(Folder, "profiles.json");

        public Profile Find(string idOrName) =>
            Profiles.FirstOrDefault(p => p.Id == idOrName) ??
            Profiles.FirstOrDefault(p => string.Equals(p.Name, idOrName, StringComparison.CurrentCultureIgnoreCase));

        public static Store Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    using (var f = File.OpenRead(FilePath))
                    {
                        var s = (Store)new DataContractJsonSerializer(typeof(Store)).ReadObject(f);
                        if (s.Profiles == null) s.Profiles = new List<Profile>();
                        return s;
                    }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Couldn't read your profiles, starting fresh.\n\n" + ex.Message, "ScreenSwitch",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
            }
            return new Store();
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            string tmp = FilePath + ".tmp";
            using (var f = File.Create(tmp))
                new DataContractJsonSerializer(typeof(Store)).WriteObject(f, this);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }
}
