using System;
using System.Collections.Generic;

namespace DjiRc
{
    /// <summary>Everything the driver feeds to Windows on one tick.</summary>
    public sealed class OutputState
    {
        public PadState Pad;
        public readonly HashSet<int> Keys = new HashSet<int>();
        public int MouseButtons;                // 1 left, 2 right, 4 middle
        public double MouseDx, MouseDy;
        public string Mode;                     // active mode layer, or null
        public readonly List<string> Active = new List<string>();   // names of pressed controls, for display
    }

    /// <summary>Turns controller payloads into output state according to the config.</summary>
    public sealed class Mapper
    {
        const int TapMs = 80;
        const double DigitalThreshold = 0.5;    // how far an axis must travel to press a key or button

        /// <summary>The targets in force for one mode, in the same order as the config's axes and buttons.</summary>
        sealed class Layer
        {
            public string[] AxisTargets;
            public string[] ButtonTargets;
            public bool[] ButtonTaps;
        }

        readonly Config cfg;
        readonly Layer baseLayer;
        readonly Dictionary<string, Layer> modeLayers = new Dictionary<string, Layer>();
        readonly Dictionary<string, bool> tapWas = new Dictionary<string, bool>();
        readonly Dictionary<string, int> tapUntil = new Dictionary<string, int>();

        public Mapper(Config cfg)
        {
            this.cfg = cfg;
            baseLayer = Resolve(null);
            foreach (ModeDef mode in cfg.Modes) modeLayers[mode.Name] = Resolve(mode.Name);
        }

        Layer Resolve(string mode)
        {
            var layer = new Layer();
            layer.AxisTargets = new string[cfg.Axes.Count];
            layer.ButtonTargets = new string[cfg.Buttons.Count];
            layer.ButtonTaps = new bool[cfg.Buttons.Count];
            for (int i = 0; i < cfg.Axes.Count; i++)
                layer.AxisTargets[i] = cfg.EffectiveTarget(mode, cfg.Axes[i].Name);
            for (int i = 0; i < cfg.Buttons.Count; i++)
                layer.ButtonTargets[i] = Targets.ParseButtonTarget(cfg.EffectiveTarget(mode, cfg.Buttons[i].Name), out layer.ButtonTaps[i]);
            return layer;
        }

        /// <summary>Raw 16-bit channel value, or -1 when the frame has not arrived.</summary>
        public static int RawAxis(Dictionary<string, byte[]> snapshot, AxisBinding axis)
        {
            byte[] payload;
            if (!snapshot.TryGetValue(axis.Frame, out payload) || payload.Length < axis.Offset + 2) return -1;
            return payload[axis.Offset] | (payload[axis.Offset + 1] << 8);
        }

        /// <summary>Axis position from -1 to +1, with the dead zone removed.</summary>
        public double AxisValue(Dictionary<string, byte[]> snapshot, AxisBinding axis)
        {
            int raw = RawAxis(snapshot, axis);
            if (raw < 0) return 0;
            double v = raw >= cfg.StickCenter
                ? (raw - cfg.StickCenter) / (double)Math.Max(1, cfg.StickMax - cfg.StickCenter)
                : (raw - cfg.StickCenter) / (double)Math.Max(1, cfg.StickCenter - cfg.StickMin);
            v = Math.Max(-1, Math.Min(1, v));
            double magnitude = Math.Abs(v);
            if (magnitude <= cfg.Deadzone) return 0;
            return Math.Sign(v) * (magnitude - cfg.Deadzone) / (1 - cfg.Deadzone);
        }

        public static bool IsPressed(Dictionary<string, byte[]> snapshot, ButtonBinding button)
        {
            return Matches(snapshot, button.Frame, button.Conds);
        }

        static bool Matches(Dictionary<string, byte[]> snapshot, string frame, List<Cond> conds)
        {
            byte[] payload;
            if (!snapshot.TryGetValue(frame, out payload)) return false;
            foreach (Cond c in conds)
            {
                if (c.Offset >= payload.Length) return false;
                if ((payload[c.Offset] & c.Mask) != c.Value) return false;
            }
            return true;
        }

        /// <summary>Name of the mode the switch is in, or null when no mode matches.</summary>
        public string ActiveMode(Dictionary<string, byte[]> snapshot)
        {
            foreach (ModeDef mode in cfg.Modes)
                if (Matches(snapshot, mode.Frame, mode.Conds)) return mode.Name;
            return null;
        }

        public OutputState Compute(Dictionary<string, byte[]> snapshot)
        {
            var output = new OutputState();
            output.Mode = ActiveMode(snapshot);
            Layer layer = output.Mode != null ? modeLayers[output.Mode] : baseLayer;

            for (int i = 0; i < cfg.Axes.Count; i++)
                ApplyAxis(output, layer.AxisTargets[i], AxisValue(snapshot, cfg.Axes[i]));

            int now = Environment.TickCount;
            for (int i = 0; i < cfg.Buttons.Count; i++)
            {
                ButtonBinding button = cfg.Buttons[i];
                bool pressed = IsPressed(snapshot, button);
                if (pressed) output.Active.Add(button.Name);

                // Edge tracking runs for every button, so a layer change never fires a stale tap.
                bool was;
                bool known = tapWas.TryGetValue(button.Name, out was);
                if (snapshot.ContainsKey(button.Frame)) tapWas[button.Name] = pressed;

                if (!layer.ButtonTaps[i])
                {
                    if (pressed) ApplyDigital(output, layer.ButtonTargets[i], 1.0);
                    continue;
                }
                if (known && pressed && !was) tapUntil[button.Name] = now + TapMs;      // the state at start-up taps nothing
                int until;
                if (tapUntil.TryGetValue(button.Name, out until) && unchecked(until - now) > 0)
                    ApplyDigital(output, layer.ButtonTargets[i], 1.0);
            }
            return output;
        }

        void ApplyAxis(OutputState output, string target, double value)
        {
            int bar = target.IndexOf('|');
            if (bar >= 0)
            {
                ApplyDigital(output, target.Substring(0, bar), Math.Max(0, -value));
                ApplyDigital(output, target.Substring(bar + 1), Math.Max(0, value));
                return;
            }
            if (target.StartsWith("-"))
            {
                value = -value;
                target = target.Substring(1);
            }
            short stick = (short)Math.Round(value * 32767);
            switch (target)
            {
                case "pad.LX": output.Pad.LX = stick; return;
                case "pad.LY": output.Pad.LY = stick; return;
                case "pad.RX": output.Pad.RX = stick; return;
                case "pad.RY": output.Pad.RY = stick; return;
                case "mouse.x": output.MouseDx += Curve(value) * cfg.MouseSpeed; return;
                case "mouse.y": output.MouseDy -= Curve(value) * cfg.MouseSpeed; return;     // screen y grows downwards
            }
            ApplyDigital(output, target, Math.Max(0, value));
        }

        double Curve(double value)
        {
            return Math.Sign(value) * Math.Pow(Math.Abs(value), cfg.MouseCurve);
        }

        static void ApplyDigital(OutputState output, string target, double amount)
        {
            if (target == Targets.None || amount <= 0) return;
            if (target == "pad.LT") { output.Pad.LT = Math.Max(output.Pad.LT, (byte)Math.Round(amount * 255)); return; }
            if (target == "pad.RT") { output.Pad.RT = Math.Max(output.Pad.RT, (byte)Math.Round(amount * 255)); return; }
            if (amount < DigitalThreshold) return;
            if (target.StartsWith("pad.")) { output.Pad.Buttons |= Targets.PadButtons[target.Substring(4)]; return; }
            if (target.StartsWith("key.")) { output.Keys.Add(Targets.Keys[target.Substring(4)]); return; }
            if (target == "mouse.left") output.MouseButtons |= 1;
            else if (target == "mouse.right") output.MouseButtons |= 2;
            else if (target == "mouse.middle") output.MouseButtons |= 4;
        }
    }
}
