using System;
using System.Collections.Generic;

namespace DjiRc
{
    /// <summary>Names of everything a control can be mapped to.</summary>
    public static class Targets
    {
        /// <summary>Target that does nothing.</summary>
        public const string None = "none";

        /// <summary>Prefix of a button target that is pressed briefly instead of held.</summary>
        public const string TapPrefix = "tap:";

        public static readonly Dictionary<string, ushort> PadButtons = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            { "UP", 0x0001 }, { "DOWN", 0x0002 }, { "LEFT", 0x0004 }, { "RIGHT", 0x0008 },
            { "START", 0x0010 }, { "BACK", 0x0020 }, { "LS", 0x0040 }, { "RS", 0x0080 },
            { "LB", 0x0100 }, { "RB", 0x0200 }, { "GUIDE", 0x0400 },
            { "A", 0x1000 }, { "B", 0x2000 }, { "X", 0x4000 }, { "Y", 0x8000 }
        };

        public static readonly Dictionary<string, int> Keys = BuildKeys();

        static Dictionary<string, int> BuildKeys()
        {
            var k = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (char c = 'A'; c <= 'Z'; c++) k[c.ToString()] = c;
            for (char c = '0'; c <= '9'; c++) k[c.ToString()] = c;
            for (int i = 1; i <= 12; i++) k["F" + i] = 0x6F + i;
            k["SPACE"] = 0x20; k["ENTER"] = 0x0D; k["ESC"] = 0x1B; k["TAB"] = 0x09; k["BACKSPACE"] = 0x08;
            k["SHIFT"] = 0xA0; k["CTRL"] = 0xA2; k["ALT"] = 0xA4;
            k["UP"] = 0x26; k["DOWN"] = 0x28; k["LEFT"] = 0x25; k["RIGHT"] = 0x27;
            k["INSERT"] = 0x2D; k["DELETE"] = 0x2E; k["HOME"] = 0x24; k["END"] = 0x23; k["PGUP"] = 0x21; k["PGDN"] = 0x22;
            return k;
        }

        /// <summary>Config name of a virtual-key code, for display.</summary>
        public static string KeyName(int vk)
        {
            foreach (KeyValuePair<string, int> kv in Keys) if (kv.Value == vk) return kv.Key;
            return "vk" + vk;
        }

        public static bool IsExtendedKey(int vk)
        {
            return vk >= 0x21 && vk <= 0x28 || vk == 0x2D || vk == 0x2E;
        }

        static bool IsPadAxis(string name)
        {
            string n = name.ToUpperInvariant();
            return n == "LX" || n == "LY" || n == "RX" || n == "RY";
        }

        static bool IsTrigger(string name)
        {
            string n = name.ToUpperInvariant();
            return n == "LT" || n == "RT";
        }

        /// <summary>Accepts "A", "pad.a", "key.space", "mouse.left", "none" and returns the canonical spelling.</summary>
        public static string NormalizeDigital(string t)
        {
            t = t.Trim();
            if (t.Length == 0 || t.Equals(None, StringComparison.OrdinalIgnoreCase)) return None;
            int dot = t.IndexOf('.');
            string kind = dot < 0 ? "pad" : t.Substring(0, dot).ToLowerInvariant();
            string name = dot < 0 ? t : t.Substring(dot + 1);
            if (kind == "pad" && (PadButtons.ContainsKey(name) || IsTrigger(name))) return "pad." + name.ToUpperInvariant();
            if (kind == "key" && Keys.ContainsKey(name)) return "key." + name.ToUpperInvariant();
            if (kind == "mouse")
            {
                string n = name.ToLowerInvariant();
                if (n == "left" || n == "right" || n == "middle") return "mouse." + n;
            }
            throw new FormatException("unknown target '" + t + "'");
        }

        /// <summary>Parses a button target that may start with "tap:" and returns the canonical target.</summary>
        public static string ParseButtonTarget(string text, out bool tap)
        {
            text = text.Trim();
            tap = text.StartsWith(TapPrefix, StringComparison.OrdinalIgnoreCase);
            return NormalizeDigital(tap ? text.Substring(TapPrefix.Length) : text);
        }

        public static string NormalizeAxis(string t)
        {
            t = t.Trim();
            if (t.IndexOf('|') >= 0)
            {
                string[] parts = t.Split('|');
                if (parts.Length != 2) throw new FormatException("axis pair must be 'negative|positive'");
                return NormalizeDigital(parts[0]) + "|" + NormalizeDigital(parts[1]);
            }
            bool invert = t.StartsWith("-");
            string body = invert ? t.Substring(1).Trim() : t;
            string lower = body.ToLowerInvariant();
            if (lower == "mouse.x" || lower == "mouse.y") return (invert ? "-" : "") + lower;
            if (lower.StartsWith("pad.") && IsPadAxis(body.Substring(4))) return (invert ? "-" : "") + "pad." + body.Substring(4).ToUpperInvariant();
            if (invert) throw new FormatException("only pad axes and mouse axes can be inverted");
            return NormalizeDigital(body);
        }
    }
}
