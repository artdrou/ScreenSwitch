using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ScreenSwitch
{
    class SettingsForm : Form
    {
        readonly Store store;
        readonly Action changed;
        readonly Action<Profile> apply;

        readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, FormattingEnabled = true };
        readonly TextBox nameBox = new TextBox { Dock = DockStyle.Fill };
        readonly TextBox screensBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None, TabStop = false };
        readonly ComboBox soundBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly HotkeyBox hotkeyBox = new HotkeyBox { Dock = DockStyle.Fill };
        readonly TableLayoutPanel details;
        bool loading;

        Profile Current => list.SelectedItem as Profile;

        public SettingsForm(Store store, Icon icon, Action changed, Action<Profile> apply)
        {
            this.store = store;
            this.changed = changed;
            this.apply = apply;

            Text = "ScreenSwitch";
            Icon = icon;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = MaximizeBox = false;
            Padding = new Padding(10);
            ShowInTaskbar = true;
            int em = Font.Height;
            ClientSize = new Size(em * 40, em * 21);
            MinimumSize = new Size(em * 34, em * 18);

            // ----- left: profile list -----
            list.Format += (s, e) =>
            {
                var p = (Profile)e.ListItem;
                e.Value = (p.Id == store.LastAppliedId ? "✓  " : "     ") + p.Name;
            };
            list.SelectedIndexChanged += (s, e) => LoadProfile();
            list.DoubleClick += (s, e) => { if (Current != null) apply(Current); };

            var newBtn = Btn("Save current setup…", NewFromCurrent);
            newBtn.Dock = DockStyle.Fill;
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0, 0, 10, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(new Label { Text = "Profiles", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4) });
            left.Controls.Add(list);
            left.Controls.Add(newBtn);

            // ----- right: details of the selected profile -----
            details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            details.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            screensBox.Height = em * 3;
            screensBox.BackColor = SystemColors.Control;

            AddRow("Name", nameBox);
            AddRow("Screens", screensBox);
            AddRow("", Btn("Use current screens", UseCurrentScreens));
            AddRow("Sound", soundBox);
            AddRow("Hotkey", hotkeyBox);
            AddRow("", new Label
            {
                Text = "Click the box, then press e.g. Ctrl+Alt+L. Backspace clears it.",
                AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8)
            });

            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
            actions.Controls.Add(Btn("Switch now", () => { if (Current != null) apply(Current); }));
            actions.Controls.Add(Btn("Create desktop shortcut", CreateShortcut));
            actions.Controls.Add(Btn("Delete", DeleteProfile));
            details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            details.Controls.Add(actions, 0, details.RowCount++);
            details.SetColumnSpan(actions, 2);

            nameBox.TextChanged += (s, e) =>
            {
                if (loading || Current == null || string.IsNullOrWhiteSpace(nameBox.Text)) return;
                Current.Name = nameBox.Text.Trim();
                list.Items[list.SelectedIndex] = Current; // redraw the name in the list
                changed();
            };
            soundBox.SelectedIndexChanged += (s, e) =>
            {
                if (loading || Current == null) return;
                var d = soundBox.SelectedItem as Audio.Device;
                Current.AudioId = d?.Id;
                Current.AudioName = d?.Name;
                changed();
            };
            hotkeyBox.HotkeyChanged += (s, e) =>
            {
                if (loading || Current == null) return;
                var clash = store.Profiles.FirstOrDefault(o => o != Current && o.HotkeyKey == hotkeyBox.Key && o.HotkeyMods == hotkeyBox.Mods && hotkeyBox.Key != 0);
                if (clash != null)
                {
                    MessageBox.Show(Hotkey.Describe(hotkeyBox.Mods, hotkeyBox.Key) + " is already used by \"" + clash.Name + "\".", "ScreenSwitch");
                    loading = true; hotkeyBox.SetHotkey(Current.HotkeyMods, Current.HotkeyKey); loading = false;
                    return;
                }
                Current.HotkeyMods = hotkeyBox.Mods;
                Current.HotkeyKey = hotkeyBox.Key;
                changed();
            };

            // ----- bottom bar -----
            var startup = new CheckBox { Text = "Start with Windows", AutoSize = true, Anchor = AnchorStyles.Left };
            try { startup.Checked = WindowsIntegration.StartsWithWindows; } catch { }
            startup.CheckedChanged += (s, e) =>
            {
                try { WindowsIntegration.StartsWithWindows = startup.Checked; }
                catch (Exception ex) { MessageBox.Show(ex.Message, "ScreenSwitch"); }
            };
            var close = Btn("Close", Close);
            close.Anchor = AnchorStyles.Right;
            CancelButton = close;

            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.Controls.Add(startup, 0, 0);
            bottom.Controls.Add(close, 1, 0);

            // ----- assemble -----
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(left, 0, 0);
            root.Controls.Add(details, 1, 0);
            root.Controls.Add(bottom, 0, 1);
            root.SetColumnSpan(bottom, 2);
            Controls.Add(root);

            RefreshList();
            if (list.Items.Count > 0)
            {
                var last = store.Profiles.FirstOrDefault(p => p.Id == store.LastAppliedId);
                list.SelectedItem = last ?? store.Profiles[0];
            }
            LoadProfile();
        }

        public void RefreshList()
        {
            var sel = Current;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var p in store.Profiles) list.Items.Add(p);
            if (sel != null && store.Profiles.Contains(sel)) list.SelectedItem = sel;
            list.EndUpdate();
        }

        void LoadProfile()
        {
            loading = true;
            var p = Current;
            details.Enabled = p != null;
            nameBox.Text = p?.Name ?? "";
            screensBox.Text = p == null ? "Pick a profile, or save the current setup as a new one."
                                        : (p.Display?.Description ?? "(not saved)").Replace("  +  ", Environment.NewLine);
            hotkeyBox.SetHotkey(p?.HotkeyMods ?? 0, p?.HotkeyKey ?? 0);

            soundBox.Items.Clear();
            soundBox.Items.Add(new Audio.Device { Id = null, Name = "(leave the sound as it is)" });
            try { foreach (var d in Audio.ListOutputs()) soundBox.Items.Add(d); } catch { }
            if (p?.AudioId != null && !soundBox.Items.Cast<Audio.Device>().Any(d => d.Id == p.AudioId))
                soundBox.Items.Add(new Audio.Device { Id = p.AudioId, Name = p.AudioName + " (not connected now)" });
            soundBox.SelectedItem = soundBox.Items.Cast<Audio.Device>().FirstOrDefault(d => d.Id == p?.AudioId) ?? soundBox.Items[0];
            loading = false;
        }

        void NewFromCurrent()
        {
            string name = Prompt.Ask("Save current setup", "Name for this setup (the screens and sound as they are right now):",
                "Profile " + (store.Profiles.Count + 1), this);
            if (string.IsNullOrWhiteSpace(name)) return;
            var p = new Profile { Name = name.Trim() };
            try { TrayApp.CaptureInto(p); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "ScreenSwitch"); return; }
            store.Profiles.Add(p);
            store.LastAppliedId = p.Id;
            changed();
            RefreshList();
            list.SelectedItem = p;
        }

        void UseCurrentScreens()
        {
            if (Current == null) return;
            try { Current.Display = DisplayConfig.Capture(); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "ScreenSwitch"); return; }
            changed();
            LoadProfile();
        }

        void CreateShortcut()
        {
            if (Current == null) return;
            try
            {
                WindowsIntegration.CreateDesktopShortcut(Current);
                MessageBox.Show("A shortcut called \"" + Current.Name + "\" is now on your desktop.", "ScreenSwitch");
            }
            catch (Exception ex) { MessageBox.Show("Couldn't create the shortcut: " + ex.Message, "ScreenSwitch"); }
        }

        void DeleteProfile()
        {
            if (Current == null) return;
            if (MessageBox.Show("Delete \"" + Current.Name + "\"?", "ScreenSwitch", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            store.Profiles.Remove(Current);
            changed();
            RefreshList();
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            LoadProfile();
        }

        void AddRow(string label, Control c)
        {
            int row = details.RowCount++;
            details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            details.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) }, 0, row);
            details.Controls.Add(c, 1, row);
        }

        static Button Btn(string text, Action onClick)
        {
            var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6, 1, 6, 1) };
            b.Click += (s, e) => onClick();
            return b;
        }
    }

    /// <summary>Text box that records a key combination instead of text.</summary>
    class HotkeyBox : TextBox
    {
        public int Mods { get; private set; }
        public int Key { get; private set; }
        public event EventHandler HotkeyChanged;

        public HotkeyBox() { ShortcutsEnabled = false; ReadOnly = true; BackColor = SystemColors.Window; Cursor = Cursors.Hand; }

        public void SetHotkey(int mods, int key)
        {
            Mods = mods; Key = key;
            Text = key == 0 ? "None" : Hotkey.Describe(mods, key);
        }

        protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) != Keys.Tab;

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Let Alt+letter reach OnKeyDown instead of triggering menus or the beep.
            if ((keyData & Keys.KeyCode) != Keys.Tab) { OnKeyDown(new KeyEventArgs(keyData)); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.Handled = e.SuppressKeyPress = true;
            Keys k = e.KeyCode;
            if ((k == Keys.Back || k == Keys.Delete || k == Keys.Escape) && e.Modifiers == Keys.None)
            {
                SetHotkey(0, 0);
                HotkeyChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin) return;

            int mods = (e.Control ? Hotkey.Ctrl : 0) | (e.Alt ? Hotkey.Alt : 0) | (e.Shift ? Hotkey.Shift : 0);
            bool fKey = k >= Keys.F1 && k <= Keys.F24;
            if (mods == 0 && !fKey) { Text = "Hold Ctrl and/or Alt too"; return; }
            SetHotkey(mods, (int)k);
            HotkeyChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnKeyPress(KeyPressEventArgs e) => e.Handled = true;
    }

    static class Prompt
    {
        public static string Ask(string title, string text, string value, IWin32Window owner = null)
        {
            using (var f = new Form
            {
                Text = title, Font = SystemFonts.MessageBoxFont, AutoScaleMode = AutoScaleMode.Font,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = owner == null, TopMost = owner == null,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10),
            })
            {
                int em = f.Font.Height;
                var box = new TextBox { Text = value, Width = em * 22, Margin = new Padding(0, 6, 0, 10) };
                var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
                var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
                t.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(em * 22, 0) });
                t.Controls.Add(box);
                t.Controls.Add(buttons);
                f.Controls.Add(t);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                f.Shown += (s, e) => { f.Activate(); box.Focus(); box.SelectAll(); };
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
