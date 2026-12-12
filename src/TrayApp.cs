using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSwitch
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            string apply = null;
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i].Equals("--apply", StringComparison.OrdinalIgnoreCase)) apply = args[i + 1];

            using (var mutex = new Mutex(true, "ScreenSwitch.SingleInstance", out bool first))
            {
                if (!first)
                {
                    // Already running in the tray: pass the request on. No argument = open settings.
                    HostWindow.SendToRunningInstance(apply ?? "");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp(apply));
            }
        }
    }

    class TrayApp : ApplicationContext
    {
        readonly Store store;
        readonly HostWindow host;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly Icon icon;
        SettingsForm settings;
        int registeredHotkeys;
        string lastHotkeyError = "";
        bool busy;

        public TrayApp(string applyOnStart)
        {
            store = Store.Load();
            icon = LoadIcon();

            host = new HostWindow();
            host.HotkeyPressed += id => { if (id >= 1 && id <= store.Profiles.Count) Apply(store.Profiles[id - 1]); };
            host.CommandReceived += cmd =>
            {
                if (string.IsNullOrEmpty(cmd)) ShowSettings();
                else ApplyByIdOrName(cmd);
            };

            menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, ShowItemToolTips = true };
            menu.Opening += (s, e) => { BuildMenu(); e.Cancel = false; };

            tray = new NotifyIcon { Icon = icon, Text = "ScreenSwitch", ContextMenuStrip = menu, Visible = true };
            tray.MouseUp += (s, e) =>
            {
                // Left click opens the same menu as right click.
                if (e.Button == MouseButtons.Left)
                    typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(tray, null);
            };

            RegisterHotkeys(showErrors: true);

            if (applyOnStart != null) host.Post(() => ApplyByIdOrName(applyOnStart));
            else if (store.Profiles.Count == 0)
                Notify("ScreenSwitch is ready",
                    "Set your screens and sound the way you like them, then click this icon → Save current setup.");
        }

        // ---------- menu ----------

        void BuildMenu()
        {
            menu.Items.Clear();
            if (store.Profiles.Count == 0)
                menu.Items.Add(new ToolStripMenuItem("No profiles yet") { Enabled = false });

            foreach (var p in store.Profiles)
            {
                var profile = p;
                var item = new ToolStripMenuItem(p.Name)
                {
                    Checked = p.Id == store.LastAppliedId,
                    ShortcutKeyDisplayString = p.HotkeyText,
                    ToolTipText = p.Display?.Description + (p.AudioName != null ? "\nSound: " + p.AudioName : ""),
                };
                item.Font = new Font(item.Font, FontStyle.Bold);
                item.Click += (s, e) => Apply(profile);
                menu.Items.Add(item);
            }

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Save current setup…", null, (s, e) => SaveCurrentAsNew());
            menu.Items.Add("Settings…", null, (s, e) => ShowSettings());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitThread());
        }

        // ---------- actions ----------

        void ApplyByIdOrName(string idOrName)
        {
            var p = store.Find(idOrName);
            if (p == null) Notify("Profile not found", "There's no profile called \"" + idOrName + "\" any more.", ToolTipIcon.Warning);
            else Apply(p);
        }

        public void Apply(Profile p)
        {
            if (busy) return;
            busy = true;
            try
            {
                if (p.Display != null) DisplayConfig.Apply(p.Display);
            }
            catch (Exception ex)
            {
                Notify("Couldn't switch to " + p.Name, ex.Message, ToolTipIcon.Error);
                busy = false;
                return;
            }

            store.LastAppliedId = p.Id;
            SaveStore();
            settings?.RefreshList();

            if (string.IsNullOrEmpty(p.AudioId)) { busy = false; return; }

            // A TV/amp sound output only appears a moment after its screen comes on: wait for it.
            string audioId = p.AudioId, audioName = p.AudioName, name = p.Name;
            new Thread(() =>
            {
                string error = null;
                var until = DateTime.UtcNow.AddSeconds(10);
                while (true)
                {
                    if (Audio.IsAvailable(audioId))
                    {
                        try { Audio.SetDefault(audioId); }
                        catch (Exception ex) { error = ex.Message; }
                        break;
                    }
                    if (DateTime.UtcNow > until) { error = "\"" + audioName + "\" isn't available. Is it turned on?"; break; }
                    Thread.Sleep(400);
                }
                host.Post(() =>
                {
                    busy = false;
                    if (error != null) Notify("Screens switched to " + name + ", but not the sound", error, ToolTipIcon.Warning);
                });
            }) { IsBackground = true }.Start();
        }

        void SaveCurrentAsNew()
        {
            string suggestion = store.Profiles.Count == 0 ? "Office" : store.Profiles.Count == 1 ? "Living room" : "Profile " + (store.Profiles.Count + 1);
            string name = Prompt.Ask("Save current setup", "Name for this setup (the screens and sound as they are right now):", suggestion);
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();

            var existing = store.Find(name);
            if (existing != null &&
                MessageBox.Show("\"" + existing.Name + "\" already exists. Replace its screens and sound with the current ones?",
                    "ScreenSwitch", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var p = existing ?? new Profile { Name = name };
            try { CaptureInto(p); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "ScreenSwitch", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

            if (existing == null) store.Profiles.Add(p);
            store.LastAppliedId = p.Id;
            ProfilesChanged();
            Notify("Saved \"" + p.Name + "\"", p.Display.Description + (p.AudioName != null ? "\nSound: " + p.AudioName : "") +
                (p.HotkeyKey == 0 ? "\nAdd a hotkey or a desktop shortcut in Settings." : ""));
        }

        public static void CaptureInto(Profile p)
        {
            p.Display = DisplayConfig.Capture();
            var a = Audio.GetDefault();
            p.AudioId = a?.Id;
            p.AudioName = a?.Name;
        }

        void ShowSettings()
        {
            if (settings == null || settings.IsDisposed)
            {
                settings = new SettingsForm(store, icon, ProfilesChanged, Apply);
                settings.FormClosed += (s, e) => settings = null;
                settings.Show();
            }
            settings.WindowState = FormWindowState.Normal;
            settings.Activate();
        }

        // ---------- plumbing ----------

        /// <summary>Called whenever profiles are added, edited or removed.</summary>
        void ProfilesChanged()
        {
            SaveStore();
            RegisterHotkeys(showErrors: false);
        }

        void SaveStore()
        {
            try { store.Save(); }
            catch (Exception ex) { Notify("Couldn't save profiles", ex.Message, ToolTipIcon.Error); }
        }

        void RegisterHotkeys(bool showErrors)
        {
            for (int id = 1; id <= registeredHotkeys; id++) host.UnregisterHotkey(id);
            registeredHotkeys = store.Profiles.Count;

            var failed = new List<string>();
            for (int i = 0; i < store.Profiles.Count; i++)
            {
                var p = store.Profiles[i];
                if (p.HotkeyKey == 0) continue;
                if (!host.RegisterHotkey(i + 1, p.HotkeyMods, p.HotkeyKey)) failed.Add(p.HotkeyText + " (" + p.Name + ")");
            }
            string error = failed.Count == 0 ? "" :
                "Already used by another app: " + string.Join(", ", failed) + ". Pick another one in Settings.";
            if (error != "" && (showErrors || error != lastHotkeyError))
            {
                if (showErrors) Notify("Hotkey not available", error, ToolTipIcon.Warning);
                else MessageBox.Show(error, "ScreenSwitch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            lastHotkeyError = error;
        }

        void Notify(string title, string text, ToolTipIcon kind = ToolTipIcon.Info) =>
            tray.ShowBalloonTip(5000, title, string.IsNullOrEmpty(text) ? " " : text, kind);

        static Icon LoadIcon()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ScreenSwitch.app.ico"))
                return s != null ? new Icon(s, SystemInformation.SmallIconSize) : SystemIcons.Application;
        }

        protected override void ExitThreadCore()
        {
            tray.Visible = false;
            tray.Dispose();
            for (int id = 1; id <= registeredHotkeys; id++) host.UnregisterHotkey(id);
            host.Dispose();
            settings?.Close();
            base.ExitThreadCore();
        }
    }
}
