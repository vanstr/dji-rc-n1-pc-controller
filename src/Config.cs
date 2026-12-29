using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DjiRc
{
    /// <summary>One test on a payload byte: (byte &amp; Mask) == Value.</summary>
    public sealed class Cond
    {
        public int Offset;
        public byte Mask = 0xFF;
        public byte Value;
        public byte Full;        // whole byte seen while learning (not saved)
    }

    /// <summary>A button or switch position: where it is read, and what it does in the base mapping.</summary>
    public sealed class ButtonBinding
    {
        public string Name;
        public string Frame;
        public List<Cond> Conds = new List<Cond>();
        public string Target;
        public bool Tap;         // press briefly when the control becomes active, instead of holding
        public bool IsSwitch;    // learn-time only

        /// <summary>Target as written in the mapping file, e.g. "tap:key.1".</summary>
        public string TargetText { get { return (Tap ? Targets.TapPrefix : "") + Target; } }
    }

    /// <summary>A stick axis or the wheel: where it is read, and what it does in the base mapping.</summary>
    public sealed class AxisBinding
    {
        public string Name;
        public string Frame;
        public int Offset;
        public string Target;
    }

    /// <summary>A position of the flight-mode switch that selects its own mapping layer.</summary>
    public sealed class ModeDef
    {
        public string Name;
        public string Frame;
        public List<Cond> Conds = new List<Cond>();
    }

    /// <summary>
    /// The mapping file: connection settings, where each control is read, what it does, and per-mode
    /// layers that replace individual targets while the mode switch is in that position.
    /// </summary>
    public sealed class Config
    {
        const string ModeSectionPrefix = "mode.";

        public string Port = "auto";
        public int Rate = 100;
        public double Deadzone = 0.03;
        public double MouseSpeed = 12;
        public double MouseCurve = 1.6;
        public int StickMin = 364, StickCenter = 1024, StickMax = 1684;
        public List<string> Poll = new List<string>();
        public List<AxisBinding> Axes = new List<AxisBinding>();
        public List<ButtonBinding> Buttons = new List<ButtonBinding>();
        public List<ModeDef> Modes = new List<ModeDef>();

        /// <summary>Mode name -> control name -> target text. A control that is absent keeps its base target.</summary>
        public Dictionary<string, Dictionary<string, string>> Layers = new Dictionary<string, Dictionary<string, string>>();

        // ---- presets ----------------------------------------------------------------------------

        /// <summary>Virtual Xbox 360 pad mapping. Needs the ViGEmBus driver.</summary>
        public static Config GamepadDefault()
        {
            Config c = Hardware();
            c.SetTargets(
                "right_x", "pad.RX", "right_y", "pad.RY", "left_y", "pad.LY", "left_x", "pad.LX", "wheel", "pad.LT|pad.RT",
                "shutter", "pad.A", "fn", "pad.B", "photo_video", "pad.X", "pause", "pad.START",
                "mode_cine", "pad.LB", "mode_normal", "none", "mode_sport", "pad.RB");
            return c;
        }

        /// <summary>Keys and mouse. Needs no driver. Cine turns the left stick into the number keys.</summary>
        public static Config KeyboardDefault()
        {
            Config c = Hardware();
            c.SetTargets(
                "right_x", "mouse.x", "right_y", "mouse.y", "left_y", "key.S|key.W", "left_x", "key.A|key.D", "wheel", "key.Q|key.E",
                "shutter", "mouse.left", "fn", "mouse.right", "photo_video", "key.SPACE", "pause", "key.ESC",
                "mode_cine", "none", "mode_normal", "none", "mode_sport", "none");
            c.SetOverride("cine", "left_y", "key.2|key.1");
            c.SetOverride("cine", "left_x", "key.3|key.4");
            return c;
        }

        /// <summary>Where an RC-N1 reports each control. Targets are filled in by the presets.</summary>
        static Config Hardware()
        {
            var c = new Config();
            c.Poll.Add(Frames.Channels);
            c.Poll.Add(Frames.Detection);

            // Channel values (06/01): 16-bit numbers every three bytes.
            c.Axes.Add(Axis("right_x", 2));
            c.Axes.Add(Axis("right_y", 5));
            c.Axes.Add(Axis("left_y", 8));
            c.Axes.Add(Axis("left_x", 11));
            c.Axes.Add(Axis("wheel", 14));

            // Detection info (06/27): byte 18 is a bit field of buttons, byte 17 holds the mode switch.
            c.Buttons.Add(Button("shutter", 18, 0x40, 0x40));
            c.Buttons.Add(Button("fn", 18, 0x02, 0x02));
            c.Buttons.Add(Button("photo_video", 18, 0x04, 0x04));
            // Bit 0x80 follows the pause/RTH button. Bit 0x01 is a 0.2 s "short click" pulse the
            // controller adds after a quick tap is released; mapping it too would press twice.
            c.Buttons.Add(Button("pause", 18, 0x80, 0x80));
            c.Buttons.Add(Button("mode_cine", 17, 0x30, 0x20));
            c.Buttons.Add(Button("mode_normal", 17, 0x30, 0x10));
            c.Buttons.Add(Button("mode_sport", 17, 0x30, 0x00));

            c.Modes.Add(Mode("cine", 0x20));
            c.Modes.Add(Mode("normal", 0x10));
            c.Modes.Add(Mode("sport", 0x00));
            return c;
        }

        static AxisBinding Axis(string name, int offset)
        {
            var a = new AxisBinding();
            a.Name = name;
            a.Frame = Frames.Channels;
            a.Offset = offset;
            a.Target = Targets.None;
            return a;
        }

        static ButtonBinding Button(string name, int offset, byte mask, byte value)
        {
            var b = new ButtonBinding();
            b.Name = name;
            b.Frame = Frames.Detection;
            b.Target = Targets.None;
            b.Conds.Add(NewCond(offset, mask, value));
            return b;
        }

        static ModeDef Mode(string name, byte value)
        {
            var m = new ModeDef();
            m.Name = name;
            m.Frame = Frames.Detection;
            m.Conds.Add(NewCond(17, 0x30, value));
            return m;
        }

        static Cond NewCond(int offset, byte mask, byte value)
        {
            var c = new Cond();
            c.Offset = offset;
            c.Mask = mask;
            c.Value = value;
            return c;
        }

        void SetTargets(params string[] controlThenTarget)
        {
            for (int i = 0; i + 1 < controlThenTarget.Length; i += 2) SetBaseTarget(controlThenTarget[i], controlThenTarget[i + 1]);
        }

        // ---- editing ----------------------------------------------------------------------------

        public AxisBinding FindAxis(string control)
        {
            return Axes.Find(delegate(AxisBinding a) { return a.Name == control; });
        }

        public ButtonBinding FindButton(string control)
        {
            return Buttons.Find(delegate(ButtonBinding b) { return b.Name == control; });
        }

        /// <summary>Checks a target for a control and returns its canonical spelling. Throws FormatException.</summary>
        public string NormalizeTarget(string control, string text)
        {
            if (FindAxis(control) != null) return Targets.NormalizeAxis(text);
            if (FindButton(control) != null)
            {
                bool tap;
                string target = Targets.ParseButtonTarget(text, out tap);
                return (tap ? Targets.TapPrefix : "") + target;
            }
            throw new FormatException("unknown control '" + control + "'");
        }

        /// <summary>Target of a control in the base mapping, as text.</summary>
        public string BaseTarget(string control)
        {
            AxisBinding axis = FindAxis(control);
            if (axis != null) return axis.Target;
            ButtonBinding button = FindButton(control);
            return button != null ? button.TargetText : null;
        }

        public void SetBaseTarget(string control, string text)
        {
            AxisBinding axis = FindAxis(control);
            if (axis != null)
            {
                axis.Target = Targets.NormalizeAxis(text);
                return;
            }
            ButtonBinding button = FindButton(control);
            if (button == null) throw new FormatException("unknown control '" + control + "'");
            button.Target = Targets.ParseButtonTarget(text, out button.Tap);
        }

        /// <summary>Target a mode layer gives a control, or null when the layer leaves it alone.</summary>
        public string Override(string mode, string control)
        {
            Dictionary<string, string> layer;
            string target;
            if (Layers.TryGetValue(mode, out layer) && layer.TryGetValue(control, out target)) return target;
            return null;
        }

        /// <summary>Sets what a control does in one mode; null or empty text removes the override.</summary>
        public void SetOverride(string mode, string control, string text)
        {
            if (!Modes.Exists(delegate(ModeDef m) { return m.Name == mode; }))
                throw new FormatException("unknown mode '" + mode + "'");
            Dictionary<string, string> layer;
            if (!Layers.TryGetValue(mode, out layer)) Layers[mode] = layer = new Dictionary<string, string>();
            if (string.IsNullOrWhiteSpace(text)) layer.Remove(control);
            else layer[control] = NormalizeTarget(control, text);
        }

        /// <summary>What a control does while a mode is active (the mode's override, else the base target).</summary>
        public string EffectiveTarget(string mode, string control)
        {
            return (mode != null ? Override(mode, control) : null) ?? BaseTarget(control);
        }

        public bool UsesPad()
        {
            foreach (AxisBinding a in Axes) if (IsPadTarget(a.Target)) return true;
            foreach (ButtonBinding b in Buttons) if (IsPadTarget(b.Target)) return true;
            foreach (Dictionary<string, string> layer in Layers.Values)
                foreach (string target in layer.Values) if (IsPadTarget(target)) return true;
            return false;
        }

        static bool IsPadTarget(string target)
        {
            return target.IndexOf("pad.", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---- loading ----------------------------------------------------------------------------

        public static Config Load(string path)
        {
            var c = new Config();
            var pendingOverrides = new List<string[]>();     // mode, control, target, "file line N"
            string section = "";
            int lineNo = 0;
            foreach (string raw in File.ReadAllLines(path))
            {
                lineNo++;
                string where = path + " line " + lineNo + ": ";
                string line = raw;
                int cut = line.IndexOfAny(new char[] { ';', '#' });
                if (cut >= 0) line = line.Substring(0, cut);
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) throw new FormatException(where + "expected name = value");
                string name = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();
                try
                {
                    if (section == "settings") c.Setting(name.ToLowerInvariant(), value);
                    else if (section == "axes") c.Axes.Add(ParseAxis(name, value));
                    else if (section == "buttons") c.Buttons.Add(ParseButton(name, value));
                    else if (section == "modes") c.Modes.Add(ParseMode(name, value));
                    else if (section.StartsWith(ModeSectionPrefix))
                        pendingOverrides.Add(new string[] { section.Substring(ModeSectionPrefix.Length), name, value, where });
                    else throw new FormatException("unknown section [" + section + "]");
                }
                catch (Exception e)
                {
                    throw new FormatException(where + e.Message);
                }
            }

            // Layers may come before the controls they refer to, so they are checked last.
            foreach (string[] o in pendingOverrides)
            {
                try { c.SetOverride(o[0], o[1], o[2]); }
                catch (FormatException e) { throw new FormatException(o[3] + e.Message); }
            }
            return c;
        }

        void Setting(string name, string value)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            switch (name)
            {
                case "port": Port = value; break;
                case "rate": Rate = Math.Max(10, Math.Min(500, int.Parse(value, inv))); break;
                case "deadzone": Deadzone = Math.Max(0, Math.Min(0.9, double.Parse(value, inv))); break;
                case "mouse_speed": MouseSpeed = double.Parse(value, inv); break;
                case "mouse_curve": MouseCurve = Math.Max(0.2, double.Parse(value, inv)); break;
                case "stick_min": StickMin = int.Parse(value, inv); break;
                case "stick_center": StickCenter = int.Parse(value, inv); break;
                case "stick_max": StickMax = int.Parse(value, inv); break;
                case "poll":
                    Poll.Clear();
                    foreach (string frame in value.Split(new char[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)) Poll.Add(FrameKey(frame));
                    break;
                default: throw new FormatException("unknown setting '" + name + "'");
            }
        }

        static void SplitArrow(string value, out string source, out string target)
        {
            int arrow = value.IndexOf("->", StringComparison.Ordinal);
            if (arrow < 0) throw new FormatException("missing '-> target'");
            source = value.Substring(0, arrow).Trim();
            target = value.Substring(arrow + 2).Trim();
        }

        static string[] Tokens(string text)
        {
            return text.Split(new char[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        static int Num(string s)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return Convert.ToInt32(s.Substring(2), 16);
            return int.Parse(s, CultureInfo.InvariantCulture);
        }

        static string FrameKey(string token)
        {
            byte set, id;
            if (!Duml.TryParseKey(token, out set, out id)) throw new FormatException("bad frame id '" + token + "'");
            return Duml.Key(set, id);
        }

        static AxisBinding ParseAxis(string name, string value)
        {
            string source, target;
            SplitArrow(value, out source, out target);
            string[] tok = Tokens(source);
            if (tok.Length != 2 || !tok[1].StartsWith("@")) throw new FormatException("axis must be 'SET/ID @offset -> target'");
            var a = new AxisBinding();
            a.Name = name;
            a.Frame = FrameKey(tok[0]);
            a.Offset = Num(tok[1].Substring(1));
            a.Target = Targets.NormalizeAxis(target);
            return a;
        }

        static ButtonBinding ParseButton(string name, string value)
        {
            string source, target;
            SplitArrow(value, out source, out target);
            var b = new ButtonBinding();
            b.Name = name;
            b.Frame = ParseConds(source, b.Conds);
            b.Target = Targets.ParseButtonTarget(target, out b.Tap);
            return b;
        }

        static ModeDef ParseMode(string name, string value)
        {
            var m = new ModeDef();
            m.Name = name.ToLowerInvariant();
            m.Frame = ParseConds(value, m.Conds);
            return m;
        }

        /// <summary>Parses "SET/ID @offset &amp;mask =value [@offset ...]" and returns the frame id.</summary>
        static string ParseConds(string source, List<Cond> conds)
        {
            string[] tok = Tokens(source);
            if (tok.Length < 2) throw new FormatException("expected 'SET/ID @offset &mask =value'");
            Cond current = null;
            bool hasValue = false;
            for (int i = 1; i < tok.Length; i++)
            {
                string t = tok[i];
                if (t.StartsWith("@"))
                {
                    if (current != null && !hasValue) current.Value = current.Mask;
                    current = new Cond();
                    current.Offset = Num(t.Substring(1));
                    hasValue = false;
                    conds.Add(current);
                }
                else if (t.StartsWith("&") && current != null) current.Mask = (byte)Num(t.Substring(1));
                else if (t.StartsWith("=") && current != null) { current.Value = (byte)Num(t.Substring(1)); hasValue = true; }
                else throw new FormatException("unexpected '" + t + "'");
            }
            if (current != null && !hasValue) current.Value = current.Mask;     // no value given: all masked bits set
            if (conds.Count == 0) throw new FormatException("needs at least one @offset");
            return FrameKey(tok[0]);
        }

        // ---- saving -----------------------------------------------------------------------------

        public void Save(string path)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("; DJI RC-N1 (Mini 2 controller) -> PC mapping.");
            sb.AppendLine("; Edit by hand or with 'dji-rc ui'. 'dji-rc learn' and 'dji-rc preset' rewrite this file.");
            sb.AppendLine(";");
            sb.AppendLine("; Targets:  pad.A B X Y LB RB LT RT BACK START LS RS UP DOWN LEFT RIGHT GUIDE");
            sb.AppendLine(";           pad.LX LY RX RY (axes, prefix with - to invert)");
            sb.AppendLine(";           key.W key.SPACE key.F5 ...   mouse.left right middle   mouse.x mouse.y   none");
            sb.AppendLine(";           an axis can also drive two targets: 'negative|positive', e.g. key.A|key.D");
            sb.AppendLine(";           a button target can start with tap: to press briefly instead of holding (good for switches)");
            sb.AppendLine();
            sb.AppendLine("[settings]");
            sb.AppendLine("port = " + Port + "            ; auto, or COM5");
            sb.AppendLine("rate = " + Rate.ToString(inv) + "             ; polls per second");
            sb.AppendLine("deadzone = " + Deadzone.ToString(inv) + "        ; part of the stick travel around the centre that counts as zero");
            sb.AppendLine("mouse_speed = " + MouseSpeed.ToString(inv) + "       ; pixels per poll at full deflection");
            sb.AppendLine("mouse_curve = " + MouseCurve.ToString(inv) + "      ; 1 = linear, higher = finer control near the centre");
            sb.AppendLine("stick_min = " + StickMin.ToString(inv));
            sb.AppendLine("stick_center = " + StickCenter.ToString(inv));
            sb.AppendLine("stick_max = " + StickMax.ToString(inv));
            sb.AppendLine("poll = " + string.Join(", ", Poll.ToArray()) + "           ; frames requested from the controller");
            sb.AppendLine();
            sb.AppendLine("[axes]");
            sb.AppendLine("; name = frame @payload-offset -> target      (16-bit little-endian value)");
            foreach (AxisBinding a in Axes)
                sb.AppendLine(a.Name + " = " + a.Frame + " @" + a.Offset.ToString(inv) + " -> " + a.Target);
            sb.AppendLine();
            sb.AppendLine("[buttons]");
            sb.AppendLine("; name = frame @payload-offset &mask =value [@offset &mask =value ...] -> target");
            foreach (ButtonBinding b in Buttons)
                sb.AppendLine(b.Name + " = " + b.Frame + CondText(b.Conds) + " -> " + b.TargetText);

            if (Modes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[modes]");
                sb.AppendLine("; name = frame @payload-offset &mask =value      the switch position that selects [mode.NAME]");
                foreach (ModeDef m in Modes) sb.AppendLine(m.Name + " = " + m.Frame + CondText(m.Conds));
                foreach (ModeDef m in Modes)
                {
                    sb.AppendLine();
                    sb.AppendLine("[" + ModeSectionPrefix + m.Name + "]");
                    sb.AppendLine("; control = target      replaces the target above while the switch is in this position");
                    Dictionary<string, string> layer;
                    if (!Layers.TryGetValue(m.Name, out layer)) continue;
                    foreach (AxisBinding a in Axes) if (layer.ContainsKey(a.Name)) sb.AppendLine(a.Name + " = " + layer[a.Name]);
                    foreach (ButtonBinding b in Buttons) if (layer.ContainsKey(b.Name)) sb.AppendLine(b.Name + " = " + layer[b.Name]);
                }
            }
            File.WriteAllText(path, sb.ToString());
        }

        static string CondText(List<Cond> conds)
        {
            var sb = new StringBuilder();
            foreach (Cond c in conds)
                sb.Append(" @" + c.Offset.ToString(CultureInfo.InvariantCulture) + " &0x" + c.Mask.ToString("X2") + " =0x" + c.Value.ToString("X2"));
            return sb.ToString();
        }
    }
}
