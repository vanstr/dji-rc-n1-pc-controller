using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DjiRc
{
    /// <summary>
    /// A schematic drawing of the controller with a labelled callout beside each control. Parts and callouts
    /// light up as the control is used, show what it is mapped to, and can be clicked to pick it for editing.
    /// </summary>
    sealed class ControllerView : Control
    {
        // Parts that can be clicked. Sticks cover two axes each.
        public const string LeftStick = "left_stick";
        public const string RightStick = "right_stick";
        public const string ModeInfo = "mode_info";

        const float DesignWidth = 720, DesignHeight = 400;
        const float StickTravel = 20;

        static readonly Color Card = Color.White;
        static readonly Color CardEdge = Color.FromArgb(0xD5, 0xD9, 0xDF);
        static readonly Color Body = Color.FromArgb(0xE6, 0xE8, 0xEB);
        static readonly Color Part = Color.FromArgb(0xFA, 0xFA, 0xFB);
        static readonly Color Outline = Color.FromArgb(0x7F, 0x86, 0x90);
        static readonly Color Leader = Color.FromArgb(0xB4, 0xBA, 0xC2);
        static readonly Color Accent = Color.FromArgb(0x2F, 0x6F, 0xED);
        static readonly Color AccentFill = Color.FromArgb(0xE8, 0xF0, 0xFE);
        static readonly Color Active = Color.FromArgb(0xF2, 0x8C, 0x28);
        static readonly Color ActiveFill = Color.FromArgb(0xFF, 0xF0, 0xDE);
        static readonly Color Ink = Color.FromArgb(0x20, 0x24, 0x2A);
        static readonly Color Faint = Color.FromArgb(0x66, 0x6D, 0x77);

        // Laid out like the front of a real RC-N1: sticks in the upper corners with Fn and photo/video
        // outside them, then pause - mode switch - power in a row, battery LEDs, and USB-C on the bottom edge.
        static readonly Dictionary<string, RectangleF> Parts = new Dictionary<string, RectangleF>
        {
            { "wheel", new RectangleF(188, 60, 78, 20) },
            { "shutter", new RectangleF(454, 60, 78, 20) },
            { "fn", new RectangleF(179, 93, 26, 26) },
            { "photo_video", new RectangleF(515, 93, 26, 26) },
            { LeftStick, new RectangleF(214, 96, 92, 92) },
            { RightStick, new RectangleF(414, 96, 92, 92) },
            { "pause", new RectangleF(289, 223, 26, 26) },
            { "mode_cine", new RectangleF(322, 224, 26, 24) },
            { "mode_normal", new RectangleF(348, 224, 26, 24) },
            { "mode_sport", new RectangleF(374, 224, 26, 24) }
        };

        static readonly RectangleF PowerButton = new RectangleF(405, 223, 26, 26);

        /// <summary>A label beside the drawing, joined to its part by a line.</summary>
        sealed class Callout
        {
            public string Region;
            public string Title;
            public RectangleF Box;
            public PointF[] Line;
            public string[] Controls;       // one value line per control
            public string[] Prefixes;
        }

        static readonly Callout[] Callouts =
        {
            NewCallout("wheel", "Gimbal wheel", 8, 46, 34, new float[] { 152, 63, 188, 70 }, "wheel", ""),
            NewCallout("fn", "Fn", 8, 90, 34, new float[] { 152, 107, 179, 106 }, "fn", ""),
            NewCallout(LeftStick, "Left stick", 8, 134, 50, new float[] { 152, 159, 190, 159, 214, 146 }, "left_x", "\u2194  ", "left_y", "\u2195  "),
            NewCallout("pause", "Pause / RTH", 8, 219, 34, new float[] { 152, 236, 289, 236 }, "pause", ""),
            NewCallout("shutter", "Shutter / record", 568, 46, 34, new float[] { 568, 63, 532, 70 }, "shutter", ""),
            NewCallout("photo_video", "Photo / video", 568, 90, 34, new float[] { 568, 107, 541, 106 }, "photo_video", ""),
            NewCallout(RightStick, "Right stick", 568, 134, 50, new float[] { 568, 159, 530, 159, 506, 146 }, "right_x", "\u2194  ", "right_y", "\u2195  "),
            NewCallout(ModeInfo, "Mode switch", 568, 259, 34, new float[] { 568, 276, 387, 276, 387, 248 })
        };

        static Callout NewCallout(string region, string title, float x, float y, float height, float[] line, params string[] controlThenPrefix)
        {
            var c = new Callout();
            c.Region = region;
            c.Title = title;
            c.Box = new RectangleF(x, y, 144, height);
            c.Line = new PointF[line.Length / 2];
            for (int i = 0; i < c.Line.Length; i++) c.Line[i] = new PointF(line[i * 2], line[i * 2 + 1]);
            c.Controls = new string[controlThenPrefix.Length / 2];
            c.Prefixes = new string[controlThenPrefix.Length / 2];
            for (int i = 0; i < c.Controls.Length; i++)
            {
                c.Controls[i] = controlThenPrefix[i * 2];
                c.Prefixes[i] = controlThenPrefix[i * 2 + 1];
            }
            return c;
        }

        // Sizes are in design pixels: the drawing is scaled as a whole, fonts included.
        readonly Font titleFont = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        readonly Font valueFont = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font partFont = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font noteFont = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Pixel);

        /// <summary>Returns the target text to show for a control (axis or button name).</summary>
        public Func<string, string> Caption;

        /// <summary>Tells whether the layer being shown replaces the target of a control.</summary>
        public Func<string, bool> IsOverridden;

        /// <summary>The clicked part: a button name, "wheel", a stick constant, or <see cref="ModeInfo"/>.</summary>
        public event Action<string> Picked;

        public string Selected;
        public bool Live;
        public string Mode;
        public double LeftX, LeftY, RightX, RightY, Wheel;
        public HashSet<string> Down = new HashSet<string>();

        public ControllerView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                titleFont.Dispose();
                valueFont.Dispose();
                partFont.Dispose();
                noteFont.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>The part of the drawing that shows a control.</summary>
        public static string RegionOf(string control)
        {
            if (control == "left_x" || control == "left_y") return LeftStick;
            if (control == "right_x" || control == "right_y") return RightStick;
            return control;
        }

        float Fit(out float offsetX, out float offsetY)
        {
            float scale = Math.Min(Width / DesignWidth, Height / DesignHeight);
            offsetX = (Width - DesignWidth * scale) / 2;
            offsetY = (Height - DesignHeight * scale) / 2;
            return scale;
        }

        bool IsActive(string region)
        {
            if (!Live) return false;
            if (region == LeftStick) return Math.Abs(LeftX) > 0.05 || Math.Abs(LeftY) > 0.05;
            if (region == RightStick) return Math.Abs(RightX) > 0.05 || Math.Abs(RightY) > 0.05;
            if (region == "wheel") return Math.Abs(Wheel) > 0.05;
            return Down.Contains(region);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            float ox, oy;
            float scale = Fit(out ox, out oy);
            var point = new PointF((e.X - ox) / scale, (e.Y - oy) / scale);

            string hit = null;
            foreach (KeyValuePair<string, RectangleF> part in Parts)
                if (part.Value.Contains(point)) hit = part.Key;
            if (hit == null)
                foreach (Callout callout in Callouts)
                    if (callout.Box.Contains(point)) hit = callout.Region;
            if (hit == null) return;

            if (hit != ModeInfo) Selected = hit;
            Invalidate();
            Action<string> handler = Picked;
            if (handler != null) handler(hit);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float ox, oy;
            float scale = Fit(out ox, out oy);
            g.TranslateTransform(ox, oy);
            g.ScaleTransform(scale, scale);

            FillRound(g, new RectangleF(1, 1, DesignWidth - 2, DesignHeight - 2), 10, Card, CardEdge, 1f);

            // Phone holder, body, and the parts that cannot be mapped.
            FillRound(g, new RectangleF(292, 40, 136, 44), 8, Part, Leader, 1.2f);
            DrawText(g, "phone holder", noteFont, Faint, new RectangleF(292, 42, 136, 22), StringAlignment.Center);
            FillRound(g, new RectangleF(166, 74, 388, 246), 36, Body, Outline, 1.5f);
            DrawPowerButton(g);
            using (var led = new SolidBrush(Outline))
                for (int i = 0; i < 4; i++) g.FillEllipse(led, 341 + i * 11, 266, 5, 5);
            FillRound(g, new RectangleF(334, 311, 52, 8), 4, Part, Outline, 1.2f);
            DrawText(g, "USB-C to the PC", noteFont, Faint, new RectangleF(260, 322, 200, 16), StringAlignment.Center);
            DrawText(g, "C / N / S", noteFont, Faint, new RectangleF(300, 206, 120, 14), StringAlignment.Center);

            foreach (Callout callout in Callouts) DrawLeader(g, callout);

            DrawWheel(g);
            DrawBar(g, "shutter");
            DrawRound(g, "fn", "Fn");
            DrawRound(g, "photo_video", "P/V");
            DrawRound(g, "pause", "II");
            DrawModeSwitch(g);
            DrawStick(g, LeftStick, LeftX, LeftY);
            DrawStick(g, RightStick, RightX, RightY);

            foreach (Callout callout in Callouts) DrawCallout(g, callout);

            string note = Live ? "Click a part or its label to change what it does." : "Controller not connected - the mapping can still be edited.";
            DrawText(g, note, noteFont, Live ? Faint : Active, new RectangleF(20, 366, DesignWidth - 40, 18), StringAlignment.Center);
        }

        string CaptionFor(string control)
        {
            return Caption != null ? Caption(control) ?? "" : "";
        }

        Color FillFor(string region)
        {
            return IsActive(region) ? Active : region == Selected ? AccentFill : Part;
        }

        Color EdgeFor(string region)
        {
            return region == Selected ? Accent : Outline;
        }

        float EdgeWidth(string region)
        {
            return region == Selected ? 2.4f : 1.2f;
        }

        void DrawLeader(Graphics g, Callout callout)
        {
            if (callout.Line.Length < 2) return;
            bool selected = callout.Region == Selected;
            using (var pen = new Pen(selected ? Accent : Leader, selected ? 1.8f : 1.2f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, callout.Line);
            }
        }

        void DrawCallout(Graphics g, Callout callout)
        {
            bool selected = callout.Region == Selected;
            bool active = IsActive(callout.Region);
            FillRound(g, callout.Box, 6, active ? ActiveFill : selected ? AccentFill : Card,
                selected ? Accent : active ? Active : CardEdge, selected ? 2f : 1.2f);
            DrawText(g, callout.Title, titleFont, Faint, new RectangleF(callout.Box.X + 8, callout.Box.Y + 2, callout.Box.Width - 16, 14), StringAlignment.Near);

            if (callout.Region == ModeInfo)
            {
                string now = !Live ? "not connected" : "now: " + (Mode == null ? "?" : char.ToUpperInvariant(Mode[0]) + Mode.Substring(1));
                DrawText(g, now, valueFont, Live ? Ink : Faint, new RectangleF(callout.Box.X + 8, callout.Box.Y + 16, callout.Box.Width - 16, 16), StringAlignment.Near);
                return;
            }
            for (int i = 0; i < callout.Controls.Length; i++)
            {
                string control = callout.Controls[i];
                bool overridden = IsOverridden != null && IsOverridden(control);
                DrawText(g, callout.Prefixes[i] + CaptionFor(control), valueFont, overridden ? Accent : Ink,
                    new RectangleF(callout.Box.X + 8, callout.Box.Y + 16 + i * 16, callout.Box.Width - 16, 16), StringAlignment.Near);
            }
        }

        void DrawRound(Graphics g, string name, string label)
        {
            RectangleF r = Parts[name];
            using (var fill = new SolidBrush(FillFor(name)))
            using (var pen = new Pen(EdgeFor(name), EdgeWidth(name)))
            {
                g.FillEllipse(fill, r);
                g.DrawEllipse(pen, r);
            }
            DrawText(g, label, partFont, Ink, r, StringAlignment.Center);
        }

        void DrawBar(Graphics g, string name)
        {
            FillRound(g, Parts[name], 8, FillFor(name), EdgeFor(name), EdgeWidth(name));
        }

        void DrawWheel(Graphics g)
        {
            RectangleF r = Parts["wheel"];
            FillRound(g, r, 8, "wheel" == Selected ? AccentFill : Part, EdgeFor("wheel"), EdgeWidth("wheel"));
            // A marker that slides with the wheel.
            float centre = r.X + r.Width / 2 + (float)Wheel * (r.Width / 2 - 10);
            using (var brush = new SolidBrush(IsActive("wheel") ? Active : Outline))
                g.FillRectangle(brush, centre - 3, r.Y + 4, 6, r.Height - 8);
        }

        void DrawModeSwitch(Graphics g)
        {
            string[] names = { "mode_cine", "mode_normal", "mode_sport" };
            string[] letters = { "C", "N", "S" };
            string[] modes = { "cine", "normal", "sport" };
            for (int i = 0; i < names.Length; i++)
            {
                RectangleF r = Parts[names[i]];
                bool now = Live && Mode == modes[i];
                using (var fill = new SolidBrush(now ? Active : names[i] == Selected ? AccentFill : Part))
                using (var pen = new Pen(EdgeFor(names[i]), EdgeWidth(names[i])))
                {
                    g.FillRectangle(fill, r);
                    g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                }
                DrawText(g, letters[i], partFont, now ? Color.White : Ink, r, StringAlignment.Center);
            }
        }

        /// <summary>The power button: drawn for orientation, it is not reported over USB.</summary>
        void DrawPowerButton(Graphics g)
        {
            RectangleF r = PowerButton;
            using (var fill = new SolidBrush(Body))
            using (var pen = new Pen(Leader, 1.2f))
            {
                g.FillEllipse(fill, r);
                g.DrawEllipse(pen, r);
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                g.DrawArc(pen, cx - 5.5f, cy - 4.5f, 11, 11, -60, 300);
                g.DrawLine(pen, cx, cy - 7.5f, cx, cy);
            }
        }

        void DrawStick(Graphics g, string region, double x, double y)
        {
            RectangleF r = Parts[region];
            using (var fill = new SolidBrush(region == Selected ? AccentFill : Part))
            using (var pen = new Pen(EdgeFor(region), EdgeWidth(region)))
            {
                g.FillEllipse(fill, r);
                g.DrawEllipse(pen, r);
            }
            float cx = r.X + r.Width / 2 + (float)x * StickTravel;
            float cy = r.Y + r.Height / 2 - (float)y * StickTravel;      // up on the stick is up on screen
            using (var knob = new SolidBrush(IsActive(region) ? Active : Outline))
                g.FillEllipse(knob, cx - 19, cy - 19, 38, 38);
        }

        static void DrawText(Graphics g, string text, Font font, Color color, RectangleF box, StringAlignment horizontal)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat())
            {
                format.Alignment = horizontal;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, brush, box, format);
            }
        }

        static void FillRound(Graphics g, RectangleF r, float radius, Color fill, Color edge, float edgeWidth)
        {
            float d = radius * 2;
            using (var path = new GraphicsPath())
            {
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (var pen = new Pen(edge, edgeWidth)) g.DrawPath(pen, path);
            }
        }
    }
}
