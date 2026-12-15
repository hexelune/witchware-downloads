// Personal Windows launcher for Liftoff, based on SwitchRecomp by MZ Labs.
// AGPL-3.0 with the additional terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal static class GameOptions {
    internal sealed class Values {
        internal bool Fullscreen = true, Shadows = true, FpsCounter = true;
        internal int Resolution = 1440, Volume = 100, KeyboardPlayer = 1, Language = 10, FpsCorner;
        internal string ButtonLayout = "auto";
        internal int LeftZone = 10, RightZone = 10, RumblePercent = 100;
        internal bool Vibration = true, XboxOnly;
        // -1 leaves the Vulkan present mode to the selected launch profile.
        internal int VSyncMode = -1;
        internal bool VSync {
            get { return VSyncMode != 0; }
            set { VSyncMode = value ? 1 : 0; }
        }
        internal int FpsOverride = -1;
        internal bool ResetFpsOverride;
        internal Values Original;

        internal void Remember() {
            Original = null;
            ResetFpsOverride = false;
            Original = (Values)MemberwiseClone();
        }
    }

    static readonly string[] Layouts = { "auto", "xbox", "playstation", "nintendo" };
    static readonly int[] Resolutions = { 0, 1440, 1620, 1800, 2160 };

    // runtime/main.c reads the last exact key from anywhere in Orbitals.ini.
    // settings_win32.inc reads the first case-insensitive key in [Settings].
    // Preserve all unowned lines, including their original line terminators.
    sealed class Ini {
        internal readonly string FileName;
        readonly bool profile;
        readonly byte[] before;
        readonly Encoding encoding;
        readonly int preamble;
        readonly string newline;
        readonly List<string> lines;
        byte[] after;

        internal Ini(string game, bool pc) {
            profile = pc;
            FileName = Path.Combine(game, pc ? "orbitals-pc-settings.ini" : "Orbitals.ini");
            try { before = File.ReadAllBytes(FileName); }
            catch (FileNotFoundException) { before = null; }
            catch (DirectoryNotFoundException) { before = null; }
            byte[] data = before ?? new byte[0];
            // All edited keys and values are ASCII. A one-byte mapping preserves
            // arbitrary UTF-8/ANSI comments without relying on the system locale.
            encoding = Encoding.GetEncoding(28591);
            if (data.Take(2).SequenceEqual(new byte[] { 255, 254 })) {
                encoding = new UnicodeEncoding(false, false, true);
                preamble = 2;
            } else if (data.Take(2).SequenceEqual(new byte[] { 254, 255 })) {
                encoding = new UnicodeEncoding(true, false, true);
                preamble = 2;
            } else if (data.Take(3).SequenceEqual(new byte[] { 239, 187, 191 })) {
                preamble = 3;
            }
            string text = encoding.GetString(data, preamble, data.Length - preamble);
            newline = Regex.Match(text, @"\r\n|\r|\n").Value;
            if (newline.Length == 0) newline = "\r\n";
            lines = Regex.Split(text, @"(?<=\n)|(?<=\r)(?!\n)").Where(x => x.Length != 0).ToList();
        }

        static string Section(string text) {
            int end = text.IndexOf(']');
            return text.StartsWith("[") && end > 0 ? text.Substring(1, end - 1).Trim() : null;
        }

        int Find(string key) {
            int found = -1;
            bool active = !profile;
            for (int i = 0; i < lines.Count; i++) {
                string text = lines[i].Trim();
                if (text.Length == 0 || text[0] == ';' || text[0] == '#') continue;
                string section = Section(text);
                if (section != null) {
                    if (profile) {
                        if (active) break;
                        active = section.Equals("Settings", StringComparison.OrdinalIgnoreCase);
                    }
                    continue;
                }
                int equal = text.IndexOf('=');
                if (!active || equal <= 0) continue;
                string k = text.Substring(0, equal).Trim();
                if (profile) {
                    if (k.Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
                } else {
                    if (k == "modo_tv") k = "docked";
                    if (k == "idioma") k = "language";
                    if (k == "sombras") k = "shadows";
                    if (k == key) found = i;
                }
            }
            return found;
        }

        static int ValueEnd(string line, int start) {
            int index = line.IndexOfAny(new[] { ';', '#', '\r', '\n' }, start);
            return index < 0 ? line.Length : index;
        }

        internal string Get(string key) {
            int index = Find(key);
            if (index < 0) return null;
            string line = lines[index];
            int start = line.IndexOf('=') + 1;
            return line.Substring(start, ValueEnd(line, start) - start).Trim().Trim('"');
        }

        internal int Number(string key, int fallback, int low, int high) {
            int value;
            return int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                   && value >= low && value <= high ? value : fallback;
        }

        void Append(string key, string value, string section) {
            bool hasSection = false, inSection = false;
            int end = lines.Count;
            for (int i = 0; i < lines.Count; i++) {
                string name = Section(lines[i].Trim());
                if (name == null) continue;
                if (inSection) { end = i; break; }
                hasSection = true;
                inSection = name.Equals(section, StringComparison.OrdinalIgnoreCase);
            }
            while (end > 0 && lines[end - 1].Trim().Length == 0) end--;
            string entry = key + "=" + value;
            if (!inSection && (profile || hasSection))
                entry = "[" + section + "]" + newline + entry;
            bool terminated = end == 0 || lines[end - 1].EndsWith("\n") || lines[end - 1].EndsWith("\r");
            if (!terminated) entry = newline + entry;
            if (terminated || end < lines.Count) entry += newline;
            lines.InsertRange(end, Regex.Split(entry, @"(?<=\n)|(?<=\r)(?!\n)").Where(s => s.Length > 0));
        }

        internal void Set(string key, object data, string section = "Settings") {
            string value = data is bool ? ((bool)data ? "1" : "0") : Convert.ToString(data, CultureInfo.InvariantCulture);
            if (Get(key) == value) return;
            int index = Find(key);
            if (index < 0) { Append(key, value, section); return; }
            string line = lines[index];
            int start = line.IndexOf('=') + 1;
            int end = ValueEnd(line, start);
            while (start < end && (line[start] == ' ' || line[start] == '\t')) start++;
            int stop = end;
            while (stop > start && (line[stop - 1] == ' ' || line[stop - 1] == '\t')) stop--;
            // The runtime uses strict string comparisons for these two values.
            // Keep a trailing comment on its own line so it cannot change the value.
            if (!profile && (key == "display_resolution" || key == "button_layout")
                && end < line.Length && (line[end] == ';' || line[end] == '#')) {
                string comment = line.Substring(end).TrimEnd('\r', '\n');
                lines[index] = line.Substring(0, start) + value + line.Substring(stop, end - stop)
                             + line.Substring(end + comment.Length);
                lines.Insert(index, comment + newline);
            } else {
                lines[index] = line.Substring(0, start) + value + line.Substring(stop);
            }
        }

        internal bool Changed() {
            // If a user deleted Orbitals.ini, a partial file would prevent
            // bridge.defaults() from restoring the launcher's TV and language
            // defaults. Seed only a newly created file, never an existing one.
            if (!profile && before == null && lines.Count != 0) {
                if (Get("docked") == null) Set("docked", 1, "Display");
                if (Get("display_resolution") == null) Set("display_resolution", 1440, "Display");
                if (Get("language") == null) Set("language", 10, "Display");
                if (Get("button_layout") == null) Set("button_layout", "auto", "Controls");
            }
            after = (before ?? new byte[0]).Take(preamble)
                .Concat(encoding.GetBytes(string.Concat(lines))).ToArray();
            return !after.SequenceEqual(before ?? new byte[0]);
        }

        internal void Commit(bool revert) {
            byte[] expected = revert ? after : before;
            byte[] replacement = revert ? before : after;
            string temp = Path.Combine(Path.GetDirectoryName(FileName), Path.GetRandomFileName());
            bool created = false;
            try {
                if (replacement != null) {
                    using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        created = true;
                        stream.Write(replacement, 0, replacement.Length);
                        stream.Flush(true);
                    }
                }
                if (expected == null) { File.Move(temp, FileName); return; }
                if (!File.ReadAllBytes(FileName).SequenceEqual(expected))
                    throw new IOException("Файл настроек изменился во время записи. Откройте настройки заново.");
                if (replacement == null) File.Delete(FileName);
                else File.Replace(temp, FileName, revert ? null : FileName + ".bak");
            } finally {
                if (created && File.Exists(temp)) File.Delete(temp);
            }
        }
    }

    static Values Read(Ini main, Ini pc) {
        var values = new Values();
        values.Fullscreen = pc.Number("borderless", main.Number("fullscreen", 1, 0, 1), 0, 1) != 0;
        values.KeyboardPlayer = pc.Number("keyboard", main.Number("keyboard_player", 1, 1, 2), 1, 2);
        values.LeftZone = main.Number("pad_deadzone_left", 10, 0, 30);
        values.RightZone = main.Number("pad_deadzone_right", 10, 0, 30);
        values.RumblePercent = main.Number("pad_rumble_percent", 100, 0, 100);
        values.XboxOnly = main.Number("pad_xinput", 0, 0, 1) != 0;
        values.Vibration = pc.Number("vibration", main.Number("vibration", 1, 0, 1), 0, 1) != 0;
        values.Volume = pc.Number("volume", 100, 0, 100);
        values.FpsCounter = pc.Number("fps_counter", 1, 0, 1) != 0;
        values.FpsCorner = pc.Number("fps_counter_corner", 0, 0, 3);
        values.VSyncMode = pc.Number("vsync", -1, 0, 1);
        int fps = pc.Number("fps", -1, 0, 60);
        if (fps == 0 || fps == 30 || fps == 60) values.FpsOverride = fps;
        values.Language = main.Number("language", 10, 0, 14);
        values.Shadows = main.Number("shadows", 1, 0, 1) != 0;
        int height = main.Number("display_resolution", 1440, 0, 2160);
        values.Resolution = Resolutions.Contains(height) ? height : 0;
        string layout = main.Get("button_layout");
        if (Layouts.Contains(layout)) values.ButtonLayout = layout;
        values.Remember();
        return values;
    }

    internal static Values Load(string game) {
        return Read(new Ini(game, false), new Ini(game, true));
    }

    internal static bool Save(string game, Values values) {
        if (values == null) throw new ArgumentNullException("values");
        if (!Layouts.Contains(values.ButtonLayout) || !Resolutions.Contains(values.Resolution)
            || values.LeftZone < 0 || values.LeftZone > 30 || values.RightZone < 0 || values.RightZone > 30
            || values.RumblePercent < 0 || values.RumblePercent > 100
            || values.Volume < 0 || values.Volume > 100 || values.Language < 0 || values.Language > 14
            || values.KeyboardPlayer < 1 || values.KeyboardPlayer > 2 || values.FpsCorner < 0 || values.FpsCorner > 3
            || values.VSyncMode < -1 || values.VSyncMode > 1)
            throw new ArgumentException("Выберите допустимые значения параметров игры.");

        // Read fresh copies so an unrelated change since opening the dialog survives.
        var main = new Ini(game, false);
        var pc = new Ini(game, true);
        var current = Read(main, pc);
        var old = values.Original ?? current;
        if (old.Resolution != values.Resolution) {
            main.Set("docked", 1, "Display");
            main.Set("display_resolution", values.Resolution, "Display");
            // A fixed internal height in F10 takes precedence over Orbitals.ini.
            if (main.Number("scene_resolution", 0, 0, 1080) != 0) main.Set("scene_resolution", 0, "Graphics");
            if (pc.Number("scene_height", 0, 0, 1080) != 0) pc.Set("scene_height", 0);
        }
        if (old.Fullscreen != values.Fullscreen) {
            main.Set("fullscreen", values.Fullscreen, "Display");
            if (pc.Get("borderless") != null) pc.Set("borderless", values.Fullscreen);
        }
        if (old.KeyboardPlayer != values.KeyboardPlayer) {
            main.Set("keyboard_player", values.KeyboardPlayer, "Controls");
            if (pc.Get("keyboard") != null) pc.Set("keyboard", values.KeyboardPlayer);
        }
        if (old.Language != values.Language) main.Set("language", values.Language, "Display");
        if (old.ButtonLayout != values.ButtonLayout) main.Set("button_layout", values.ButtonLayout, "Controls");
        if (old.LeftZone != values.LeftZone) main.Set("pad_deadzone_left", values.LeftZone, "Controls");
        if (old.RightZone != values.RightZone) main.Set("pad_deadzone_right", values.RightZone, "Controls");
        if (old.RumblePercent != values.RumblePercent) main.Set("pad_rumble_percent", values.RumblePercent, "Controls");
        if (old.XboxOnly != values.XboxOnly) main.Set("pad_xinput", values.XboxOnly, "Controls");
        if (old.Vibration != values.Vibration) {
            main.Set("vibration", values.Vibration, "Controls");
            if (pc.Get("vibration") != null) pc.Set("vibration", values.Vibration);
        }
        if (old.Shadows != values.Shadows) main.Set("shadows", values.Shadows, "Graphics");
        if (old.FpsCounter != values.FpsCounter) pc.Set("fps_counter", values.FpsCounter);
        if (old.FpsCorner != values.FpsCorner) pc.Set("fps_counter_corner", values.FpsCorner);
        if (old.Volume != values.Volume) pc.Set("volume", values.Volume);
        if (old.VSyncMode != values.VSyncMode) pc.Set("vsync", values.VSyncMode);
        // -1 is the runtime's "not specified" sentinel. Never silently force a
        // different frame rate when the player only edited an unrelated option.
        if (values.ResetFpsOverride && current.FpsOverride != -1) pc.Set("fps", -1);

        bool writeMain = main.Changed(), writePc = pc.Changed();
        if (writeMain) main.Commit(false);
        try {
            if (writePc) pc.Commit(false);
        } catch {
            if (writeMain) main.Commit(true);
            throw;
        }
        values.FpsOverride = values.ResetFpsOverride ? -1 : current.FpsOverride;
        values.Remember();
        return writeMain || writePc;
    }
}
