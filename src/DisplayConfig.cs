using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ScreenSwitch
{
    /// <summary>
    /// Saves and restores the whole screen layout (which screens are on, resolution,
    /// refresh rate, position, main screen, HDR) with the Windows display configuration API.
    /// The native structures are handled as raw bytes at their documented offsets.
    /// </summary>
    static class DisplayConfig
    {
        // DISPLAYCONFIG_PATH_INFO is 72 bytes, DISPLAYCONFIG_MODE_INFO is 64 bytes.
        const int PathSize = 72;
        const int ModeSize = 64;

        // Offsets inside DISPLAYCONFIG_PATH_INFO
        const int PathSourceAdapter = 0, PathSourceModeIdx = 12;
        const int PathTargetAdapter = 20, PathTargetId = 28, PathTargetRefreshNum = 48, PathTargetRefreshDen = 52, PathFlags = 68;
        // Offsets inside DISPLAYCONFIG_MODE_INFO
        const int ModeInfoType = 0, ModeAdapter = 8, ModeSrcWidth = 16, ModeSrcHeight = 20, ModeSrcX = 28, ModeSrcY = 32;

        const uint QDC_ALL_PATHS = 0x1, QDC_ONLY_ACTIVE_PATHS = 0x2;
        const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20, SDC_APPLY = 0x80, SDC_SAVE_TO_DATABASE = 0x200, SDC_ALLOW_CHANGES = 0x400;
        const uint DISPLAYCONFIG_PATH_ACTIVE = 0x1;
        const uint MODE_SOURCE = 1;
        const int ERROR_INSUFFICIENT_BUFFER = 122;

        const uint GET_TARGET_NAME = 2, GET_ADAPTER_NAME = 4, GET_ADVANCED_COLOR_INFO = 9, SET_ADVANCED_COLOR_STATE = 10;

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, byte[] paths, ref uint numModes, byte[] modes, IntPtr currentTopologyId);
        [DllImport("user32.dll")] static extern int SetDisplayConfig(uint numPaths, byte[] paths, uint numModes, byte[] modes, uint flags);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] packet);
        [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(byte[] packet);

        // ---------- public API ----------

        public static DisplaySnapshot Capture()
        {
            Query(QDC_ONLY_ACTIVE_PATHS, out var paths, out var modes);
            var snap = new DisplaySnapshot
            {
                Paths = Convert.ToBase64String(paths),
                Modes = Convert.ToBase64String(modes),
            };

            var luids = new HashSet<long>();
            for (int p = 0; p < paths.Length / PathSize; p++)
            {
                luids.Add(ReadLuid(paths, p * PathSize + PathSourceAdapter));
                luids.Add(ReadLuid(paths, p * PathSize + PathTargetAdapter));
            }
            foreach (var l in luids)
                snap.Adapters.Add(new AdapterRef { Luid = l, DevicePath = AdapterPath(l) });

            var parts = new List<string>();
            int active = 0;
            for (int p = 0; p < paths.Length / PathSize; p++)
                if ((U32(paths, p * PathSize + PathFlags) & DISPLAYCONFIG_PATH_ACTIVE) != 0) active++;

            for (int p = 0; p < paths.Length / PathSize; p++)
            {
                int o = p * PathSize;
                if ((U32(paths, o + PathFlags) & DISPLAYCONFIG_PATH_ACTIVE) == 0) continue;
                long tLuid = ReadLuid(paths, o + PathTargetAdapter);
                uint tId = U32(paths, o + PathTargetId);
                TargetName(tLuid, tId, out string friendly, out string monitorPath);

                string text = string.IsNullOrWhiteSpace(friendly) ? "Screen " + (p + 1) : friendly;
                uint idx = U32(paths, o + PathSourceModeIdx);
                if (idx != uint.MaxValue && (idx + 1) * ModeSize <= modes.Length && U32(modes, (int)idx * ModeSize + ModeInfoType) == MODE_SOURCE)
                {
                    int m = (int)idx * ModeSize;
                    text += $" {U32(modes, m + ModeSrcWidth)}×{U32(modes, m + ModeSrcHeight)}";
                    if (active > 1 && I32(modes, m + ModeSrcX) == 0 && I32(modes, m + ModeSrcY) == 0) text += " (main)";
                }
                uint num = U32(paths, o + PathTargetRefreshNum), den = U32(paths, o + PathTargetRefreshDen);
                if (num > 0 && den > 0) text += $" @ {Math.Round((double)num / den)} Hz";

                if (GetHdr(tLuid, tId, out bool supported, out bool enabled) && supported)
                {
                    snap.Hdr.Add(new HdrRef { MonitorPath = monitorPath, Enabled = enabled });
                    if (enabled) text += " HDR";
                }
                parts.Add(text);
            }
            snap.Description = parts.Count == 0 ? "(no screen)" : string.Join("  +  ", parts);
            return snap;
        }

        public static void Apply(DisplaySnapshot snap)
        {
            byte[] paths = Convert.FromBase64String(snap.Paths);
            byte[] modes = Convert.FromBase64String(snap.Modes);

            // Graphics card IDs (LUIDs) change at every reboot: map the saved ones to today's.
            var map = BuildAdapterMap(snap.Adapters);
            for (int p = 0; p < paths.Length / PathSize; p++)
            {
                Remap(paths, p * PathSize + PathSourceAdapter, map);
                Remap(paths, p * PathSize + PathTargetAdapter, map);
            }
            for (int m = 0; m < modes.Length / ModeSize; m++)
                Remap(modes, m * ModeSize + ModeAdapter, map);

            const uint flags = SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES;
            int rc = SetDisplayConfig((uint)(paths.Length / PathSize), paths, (uint)(modes.Length / ModeSize), modes, flags);
            if (rc != 0)
            {
                // Screens that just woke up are sometimes not ready yet: try once more.
                Thread.Sleep(1500);
                rc = SetDisplayConfig((uint)(paths.Length / PathSize), paths, (uint)(modes.Length / ModeSize), modes, flags);
            }
            if (rc != 0) throw new InvalidOperationException(Explain(rc));

            if (snap.Hdr.Count > 0)
            {
                Thread.Sleep(300);
                try { ApplyHdr(snap.Hdr); } catch { /* HDR is a bonus: never fail the switch for it */ }
            }
        }

        // ---------- helpers ----------

        static void ApplyHdr(List<HdrRef> wanted)
        {
            Query(QDC_ONLY_ACTIVE_PATHS, out var paths, out _);
            for (int p = 0; p < paths.Length / PathSize; p++)
            {
                int o = p * PathSize;
                long luid = ReadLuid(paths, o + PathTargetAdapter);
                uint id = U32(paths, o + PathTargetId);
                TargetName(luid, id, out _, out string monitorPath);
                var want = wanted.FirstOrDefault(h => string.Equals(h.MonitorPath, monitorPath, StringComparison.OrdinalIgnoreCase));
                if (want == null) continue;
                if (GetHdr(luid, id, out bool supported, out bool enabled) && supported && enabled != want.Enabled)
                {
                    var pkt = Header(SET_ADVANCED_COLOR_STATE, 24, luid, id);
                    W32(pkt, 20, want.Enabled ? 1u : 0u);
                    DisplayConfigSetDeviceInfo(pkt);
                }
            }
        }

        static Dictionary<long, long> BuildAdapterMap(List<AdapterRef> saved)
        {
            Query(QDC_ALL_PATHS, out var paths, out _);
            var current = new Dictionary<long, string>();
            for (int p = 0; p < paths.Length / PathSize; p++)
            {
                foreach (int off in new[] { PathSourceAdapter, PathTargetAdapter })
                {
                    long l = ReadLuid(paths, p * PathSize + off);
                    if (!current.ContainsKey(l)) current[l] = AdapterPath(l);
                }
            }

            var map = new Dictionary<long, long>();
            foreach (var a in saved)
            {
                var match = current.FirstOrDefault(c => !string.IsNullOrEmpty(c.Value) &&
                    string.Equals(c.Value, a.DevicePath, StringComparison.OrdinalIgnoreCase));
                if (match.Value != null) map[a.Luid] = match.Key;
                else if (current.Count == 1) map[a.Luid] = current.Keys.First();
            }
            return map;
        }

        static void Remap(byte[] buf, int off, Dictionary<long, long> map)
        {
            if (map.TryGetValue(ReadLuid(buf, off), out long now))
                Buffer.BlockCopy(BitConverter.GetBytes(now), 0, buf, off, 8);
        }

        static void Query(uint flags, out byte[] paths, out byte[] modes)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                int rc = GetDisplayConfigBufferSizes(flags, out uint np, out uint nm);
                if (rc != 0) throw new InvalidOperationException("Can't read the screen setup (error " + rc + ").");
                paths = new byte[np * PathSize];
                modes = new byte[nm * ModeSize];
                rc = QueryDisplayConfig(flags, ref np, paths, ref nm, modes, IntPtr.Zero);
                if (rc == ERROR_INSUFFICIENT_BUFFER) continue;
                if (rc != 0) throw new InvalidOperationException("Can't read the screen setup (error " + rc + ").");
                Array.Resize(ref paths, (int)np * PathSize);
                Array.Resize(ref modes, (int)nm * ModeSize);
                return;
            }
            throw new InvalidOperationException("Can't read the screen setup: it keeps changing.");
        }

        static string AdapterPath(long luid)
        {
            var pkt = Header(GET_ADAPTER_NAME, 276, luid, 0);
            return DisplayConfigGetDeviceInfo(pkt) == 0 ? Str(pkt, 20, 128) : "";
        }

        static void TargetName(long luid, uint id, out string friendly, out string monitorPath)
        {
            var pkt = Header(GET_TARGET_NAME, 420, luid, id);
            if (DisplayConfigGetDeviceInfo(pkt) == 0)
            {
                friendly = Str(pkt, 36, 64);
                monitorPath = Str(pkt, 164, 128);
            }
            else { friendly = ""; monitorPath = ""; }
        }

        static bool GetHdr(long luid, uint id, out bool supported, out bool enabled)
        {
            var pkt = Header(GET_ADVANCED_COLOR_INFO, 32, luid, id);
            supported = enabled = false;
            if (DisplayConfigGetDeviceInfo(pkt) != 0) return false;
            uint v = U32(pkt, 20);
            supported = (v & 1) != 0;
            enabled = (v & 2) != 0;
            return true;
        }

        static byte[] Header(uint type, int size, long luid, uint id)
        {
            var b = new byte[size];
            W32(b, 0, type);
            W32(b, 4, (uint)size);
            Buffer.BlockCopy(BitConverter.GetBytes(luid), 0, b, 8, 8);
            W32(b, 16, id);
            return b;
        }

        static string Explain(int rc)
        {
            switch (rc)
            {
                case 31:
                case 87:
                    return "A screen in this profile isn't available. Check that it's plugged in and turned on.";
                case 5:
                    return "Windows refused the change (this can happen on the lock screen or over Remote Desktop).";
                default:
                    return "Windows couldn't apply this screen setup (error " + rc + ").";
            }
        }

        static long ReadLuid(byte[] b, int off) => BitConverter.ToInt64(b, off);
        static uint U32(byte[] b, int off) => BitConverter.ToUInt32(b, off);
        static int I32(byte[] b, int off) => BitConverter.ToInt32(b, off);
        static void W32(byte[] b, int off, uint v) => Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, off, 4);
        static string Str(byte[] b, int off, int chars)
        {
            string s = Encoding.Unicode.GetString(b, off, chars * 2);
            int z = s.IndexOf('\0');
            return z >= 0 ? s.Substring(0, z) : s;
        }
    }
}
