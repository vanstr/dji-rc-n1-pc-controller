using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DjiRc
{
    /// <summary>
    /// The remap window: a picture of the controller with a live preview, one row per control, a tab per
    /// mapping layer (all modes, or one position of the mode switch) and a button to run the driver.
    /// </summary>
    sealed class MapperForm : Form
    {
        const string Title = "dji-rc - controller mapping";
        const string BaseLayerName = "All modes";
        const string ModePrefix = "mode_";
        const int CbSetCueBanner = 0x1703;
        const double ActiveThreshold = 0.05;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

        static readonly Color Canvas = Color.FromArgb(0xF4, 0xF5, 0xF7);
        static readonly Color Edge = Color.FromArgb(0xD5, 0xD9, 0xDF);
        static readonly Color Accent = Color.FromArgb(0x2F, 0x6F, 0xED);
        static readonly Color AccentFill = Color.FromArgb(0xE8, 0xF0, 0xFE);
        static readonly Color Lit = Color.FromArgb(0xF2, 0x8C, 0x28);
        static readonly Color Unlit = Color.FromArgb(0xC9, 0xCE, 0xD6);
        static readonly Color Faint = Color.FromArgb(0x66, 0x6D, 0x77);
        static readonly Color Go = Color.FromArgb(0x2E, 0x9E, 0x5B);
        static readonly Color Halt = Color.FromArgb(0xD1, 0x43, 0x43);
        static readonly Color Waiting = Color.FromArgb(0xD9, 0x9A, 0x1E);

        static readonly Dictionary<string, string> FriendlyNames = new Dictionary<string, string>
        {
            { "right_x", "Right stick  \u2190 | \u2192" },
            { "right_y", "Right stick  \u2193 | \u2191" },
            { "left_x", "Left stick  \u2190 | \u2192" },
            { "left_y", "Left stick  \u2193 | \u2191" },
            { "wheel", "Gimbal wheel" },
            { "shutter", "Shutter / record" },
            { "fn", "Fn" },
            { "photo_video", "Photo / video" },
            { "pause", "Pause / RTH" },
            { "mode_cine", "Cine" },
            { "mode_normal", "Normal" },
            { "mode_sport", "Sport" }
        };

        static readonly string[] AxisChoices =
        {
            "none", "mouse.x", "mouse.y", "-mouse.y", "key.A|key.D", "key.S|key.W", "key.LEFT|key.RIGHT", "key.DOWN|key.UP",
            "key.Q|key.E", "key.2|key.1", "key.3|key.4", "pad.LX", "pad.LY", "pad.RX", "pad.RY", "-pad.LY", "-pad.RY",
            "pad.LT|pad.RT", "pad.LB|pad.RB"
        };

        static readonly string[] ButtonChoices =
        {
            "none", "mouse.left", "mouse.right", "mouse.middle", "key.SPACE", "key.ENTER", "key.ESC", "key.TAB", "key.SHIFT",
            "key.CTRL", "key.ALT", "key.E", "key.F", "key.R", "key.Q", "key.1", "key.2", "key.3", "key.4",
            "tap:key.1", "tap:key.2", "tap:key.3", "tap:key.F5", "pad.A", "pad.B", "pad.X", "pad.Y", "pad.LB", "pad.RB",
            "pad.LT", "pad.RT", "pad.START", "pad.BACK", "pad.LS", "pad.RS", "pad.UP", "pad.DOWN", "pad.LEFT", "pad.RIGHT"
        };

        /// <summary>One line of the mapping list.</summary>
        sealed class Row
        {
            public Panel Panel;
            public Label Dot;           // lights up while the control is in use
            public Label Name;
            public ComboBox Editor;
            public Button Reset;        // removes a mode's override
            public string Cue = "";     // grey text shown while the editor is empty
            public bool IsLit;
        }

        readonly string configPath;
        readonly float dpi;
        readonly DriverSession session;
        readonly ControllerView view = new ControllerView();
        readonly Panel tabPanel = new Panel();
        readonly List<RadioButton> tabs = new List<RadioButton>();
        readonly CheckBox followBox = new CheckBox();
        readonly Label layerHelp = new Label();
        readonly Panel rowsPanel = new Panel();
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        readonly GroupBox settings = new GroupBox();
        readonly NumericUpDown deadzoneBox = new NumericUpDown();
        readonly NumericUpDown mouseSpeedBox = new NumericUpDown();
        readonly NumericUpDown mouseCurveBox = new NumericUpDown();
        readonly Button driverButton = new Button();
        readonly Label driverNote = new Label();
        readonly Button saveButton = new Button();
        readonly Button revertButton = new Button();
        readonly Button keyboardPresetButton = new Button();
        readonly Button gamepadPresetButton = new Button();
        readonly ToolStripStatusLabel statusDot = new ToolStripStatusLabel("\u25CF");
        readonly ToolStripStatusLabel statusText = new ToolStripStatusLabel();
        readonly ErrorProvider errors = new ErrorProvider();
        readonly ToolTip tips = new ToolTip();
        readonly Timer timer = new Timer();
        readonly Font boldFont;
        readonly Font headerFont;
        Config cfg;
        Mapper display;
        volatile string connectionText = "Looking for the controller...";
        string liveMode;
        bool dirty;
        bool binding;       // true while the code, not the user, is changing the editors
        int messageUntil;   // tick count until which a one-off message stays in the status line

        public MapperForm(Config cfg, Options opt)
        {
            this.cfg = cfg;
            configPath = opt.ConfigPath;
            display = new Mapper(cfg);
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;

            Text = Title;
            AutoScaleMode = AutoScaleMode.None;     // sizes are scaled by hand, see S()
            Font = new Font("Segoe UI", 9f);
            boldFont = new Font(Font, FontStyle.Bold);
            headerFont = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            BackColor = Canvas;
            ClientSize = new Size(S(1182), S(612));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            errors.ContainerControl = this;
            errors.BlinkStyle = ErrorBlinkStyle.NeverBlink;

            BuildLayout();
            Rebind();

            session = new DriverSession(cfg, opt.Port);
            session.StateChanged += OnSessionState;
            session.Start();
            ShowDriverState(false);
            if (opt.Argument != null) SelectLayer(opt.Argument);     // "dji-rc ui cine" opens on that mode

            timer.Interval = 40;
            timer.Tick += delegate { UpdateLive(); };
            timer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                tips.Dispose();
                errors.Dispose();
                boldFont.Dispose();
                headerFont.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---- layout -----------------------------------------------------------------------------

        /// <summary>Design pixels (at 100 % scaling) to real pixels.</summary>
        int S(int value)
        {
            return (int)Math.Round(value * dpi);
        }

        Rectangle R(int x, int y, int width, int height)
        {
            return new Rectangle(S(x), S(y), S(width), S(height));
        }

        void BuildLayout()
        {
            view.Bounds = R(12, 12, 720, 400);
            view.BackColor = Canvas;
            view.Caption = delegate(string control) { return cfg.EffectiveTarget(CurrentLayer, control); };
            view.IsOverridden = delegate(string control) { return CurrentLayer != null && cfg.Override(CurrentLayer, control) != null; };
            view.Picked += OnPicked;
            Controls.Add(view);

            settings.Text = "Sensitivity";
            settings.Bounds = R(12, 420, 720, 62);
            AddSetting("Dead zone %", deadzoneBox, 14, 0, 50, 0, 1, "How far a stick must move from the centre before it counts.");
            AddSetting("Mouse speed", mouseSpeedBox, 250, 1, 100, 0, 1, "Pointer speed with the stick fully pushed.");
            AddSetting("Mouse curve", mouseCurveBox, 486, 0.5m, 4, 1, 0.1m, "1 is linear. Higher values give finer control near the centre.");
            Controls.Add(settings);

            driverButton.Bounds = R(12, 496, 176, 44);
            driverButton.FlatStyle = FlatStyle.Flat;
            driverButton.FlatAppearance.BorderSize = 0;
            driverButton.ForeColor = Color.White;
            driverButton.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            driverButton.Click += delegate { SetDriver(!session.Enabled); };
            Controls.Add(driverButton);
            driverNote.Bounds = R(200, 498, 532, 40);
            Controls.Add(driverNote);

            tabPanel.Bounds = R(746, 12, 424, 32);
            Controls.Add(tabPanel);

            followBox.Text = "Show the mode the switch is in";
            followBox.Bounds = R(748, 50, 420, 22);
            followBox.CheckedChanged += delegate { if (followBox.Checked && liveMode != null) SelectLayer(liveMode); };
            tips.SetToolTip(followBox, "Flick the mode switch on the controller and this window shows that mode's mapping.");
            Controls.Add(followBox);

            layerHelp.Bounds = R(748, 74, 420, 34);
            layerHelp.ForeColor = Faint;
            Controls.Add(layerHelp);

            rowsPanel.Bounds = R(746, 108, 424, 404);
            Controls.Add(rowsPanel);

            var examples = new Label();
            examples.Text = "Targets:  key.W    mouse.left    pad.A    none    tap:key.1 (a short press)\nTwo keys on one axis:  key.A|key.D   (low side | high side)";
            examples.Bounds = R(748, 514, 422, 32);
            examples.ForeColor = Faint;
            Controls.Add(examples);

            StyleButton(saveButton, "Save", 746, 548, 96, delegate { Save(); });
            saveButton.BackColor = Accent;
            saveButton.ForeColor = Color.White;
            saveButton.FlatStyle = FlatStyle.Flat;
            saveButton.FlatAppearance.BorderSize = 0;
            tips.SetToolTip(saveButton, "Write the mapping file (Ctrl+S). Changes already apply before saving.");
            StyleButton(revertButton, "Revert", 848, 548, 84, delegate { Revert(); });
            tips.SetToolTip(revertButton, "Go back to the saved mapping file.");
            StyleButton(keyboardPresetButton, "Keyboard preset", 954, 548, 106, delegate { UsePreset(Config.KeyboardDefault()); });
            StyleButton(gamepadPresetButton, "Gamepad preset", 1064, 548, 106, delegate { UsePreset(Config.GamepadDefault()); });

            var strip = new StatusStrip();
            strip.SizingGrip = false;
            strip.BackColor = Color.White;
            strip.Items.Add(statusDot);
            strip.Items.Add(statusText);
            Controls.Add(strip);
        }

        void StyleButton(Button button, string text, int x, int y, int width, EventHandler click)
        {
            button.Text = text;
            button.Bounds = R(x, y, width, 30);
            button.Click += click;
            Controls.Add(button);
        }

        Label NewLabel(string text, int x, int y, int width, int height = 18)
        {
            var label = new Label();
            label.Text = text;
            label.Bounds = R(x, y, width, height);
            return label;
        }

        void AddSetting(string text, NumericUpDown input, int x, decimal min, decimal max, int decimals, decimal step, string tip)
        {
            Label label = NewLabel(text, x, 27, 88);
            settings.Controls.Add(label);
            input.Bounds = R(x + 92, 24, 72, 24);
            input.Minimum = min;
            input.Maximum = max;
            input.DecimalPlaces = decimals;
            input.Increment = step;
            input.ValueChanged += delegate { if (!binding) ApplySettings(); };
            tips.SetToolTip(input, tip);
            tips.SetToolTip(label, tip);
            settings.Controls.Add(input);
        }

        /// <summary>Rebuilds everything that depends on which controls and modes the config has.</summary>
        void Rebind()
        {
            binding = true;
            string previousLayer = CurrentLayer;

            tabPanel.Controls.Clear();
            tabs.Clear();
            var layers = new List<string>();
            layers.Add(null);
            foreach (ModeDef mode in cfg.Modes) layers.Add(mode.Name);
            int gap = 4, width = (424 - gap * (layers.Count - 1)) / layers.Count;
            for (int i = 0; i < layers.Count; i++)
            {
                var tab = new RadioButton();
                tab.Appearance = Appearance.Button;
                tab.FlatStyle = FlatStyle.Flat;
                tab.FlatAppearance.BorderColor = Edge;
                tab.FlatAppearance.CheckedBackColor = AccentFill;
                tab.BackColor = Color.White;
                tab.TextAlign = ContentAlignment.MiddleCenter;
                tab.Tag = layers[i];
                tab.Bounds = R(i * (width + gap), 0, width, 30);
                tab.Checked = layers[i] == previousLayer;
                tab.CheckedChanged += OnTabChanged;
                tab.Click += delegate { followBox.Checked = false; };     // a manual choice ends following
                tabPanel.Controls.Add(tab);
                tabs.Add(tab);
            }
            if (CurrentLayer != previousLayer || !tabs.Exists(delegate(RadioButton t) { return t.Checked; })) tabs[0].Checked = true;

            rowsPanel.Controls.Clear();
            rows.Clear();
            int y = AddHeader("STICKS AND WHEEL", 0);
            foreach (AxisBinding axis in cfg.Axes) y = AddRow(axis.Name, AxisChoices, y);
            y = AddHeader("BUTTONS", y);
            foreach (ButtonBinding button in cfg.Buttons)
                if (!button.Name.StartsWith(ModePrefix)) y = AddRow(button.Name, ButtonChoices, y);
            y = AddHeader("WHEN THE MODE SWITCH ARRIVES AT  (optional extra action)", y);
            foreach (ButtonBinding button in cfg.Buttons)
                if (button.Name.StartsWith(ModePrefix)) y = AddRow(button.Name, ButtonChoices, y);

            deadzoneBox.Value = Clamp(deadzoneBox, (decimal)(cfg.Deadzone * 100));
            mouseSpeedBox.Value = Clamp(mouseSpeedBox, (decimal)cfg.MouseSpeed);
            mouseCurveBox.Value = Clamp(mouseCurveBox, (decimal)cfg.MouseCurve);
            binding = false;

            display = new Mapper(cfg);
            if (session != null) session.Apply(cfg);
            LoadEditors();
        }

        int AddHeader(string text, int y)
        {
            Label header = NewLabel(text, 2, y + 7, 420, 14);
            header.Font = headerFont;
            header.ForeColor = Faint;
            rowsPanel.Controls.Add(header);
            return y + 22;
        }

        int AddRow(string control, string[] choices, int y)
        {
            var row = new Row();
            row.Panel = new Panel();
            row.Panel.Bounds = R(0, y, 424, 28);

            row.Dot = NewLabel("\u25CF", 4, 6, 14, 16);
            row.Dot.ForeColor = Unlit;
            string friendly;
            if (!FriendlyNames.TryGetValue(control, out friendly)) friendly = control;
            row.Name = NewLabel(friendly, 22, 6, 162);

            row.Editor = new ComboBox();
            row.Editor.Bounds = R(188, 2, 192, 24);
            row.Editor.Items.AddRange(choices);
            row.Editor.Enter += delegate { SelectControl(control); };
            row.Editor.Leave += delegate { Commit(control); };
            row.Editor.SelectionChangeCommitted += delegate { BeginInvoke((MethodInvoker)delegate { Commit(control); }); };
            row.Editor.HandleCreated += delegate { ApplyCue(row); };
            row.Editor.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                Commit(control);
                e.SuppressKeyPress = true;
            };
            errors.SetIconAlignment(row.Editor, ErrorIconAlignment.MiddleLeft);
            errors.SetIconPadding(row.Editor, 2);

            row.Reset = new Button();
            row.Reset.Text = "\u00D7";
            row.Reset.Bounds = R(386, 2, 26, 24);
            row.Reset.FlatStyle = FlatStyle.Flat;
            row.Reset.FlatAppearance.BorderColor = Edge;
            row.Reset.TabStop = false;
            row.Reset.Click += delegate { ClearOverride(control); };
            tips.SetToolTip(row.Reset, "Remove this mode's own target and use the one from All modes.");

            EventHandler focus = delegate { FocusRow(control); };
            row.Panel.Click += focus;
            row.Name.Click += focus;
            row.Dot.Click += focus;
            row.Panel.Controls.Add(row.Dot);
            row.Panel.Controls.Add(row.Name);
            row.Panel.Controls.Add(row.Editor);
            row.Panel.Controls.Add(row.Reset);
            rowsPanel.Controls.Add(row.Panel);
            rows[control] = row;
            return y + 28;
        }

        static decimal Clamp(NumericUpDown box, decimal value)
        {
            return Math.Max(box.Minimum, Math.Min(box.Maximum, value));
        }

        static string Capitalise(string text)
        {
            return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
        }

        // ---- layers -----------------------------------------------------------------------------

        /// <summary>The mode being edited, or null for the base mapping.</summary>
        string CurrentLayer
        {
            get
            {
                foreach (RadioButton tab in tabs)
                    if (tab.Checked) return (string)tab.Tag;
                return null;
            }
        }

        void SelectLayer(string layer)
        {
            foreach (RadioButton tab in tabs)
                if ((string)tab.Tag == layer) tab.Checked = true;
        }

        void OnTabChanged(object sender, EventArgs e)
        {
            if (binding || !((RadioButton)sender).Checked) return;
            LoadEditors();
        }

        /// <summary>Tab captions: the name, how many targets the mode replaces, and a dot on the live mode.</summary>
        void UpdateTabs()
        {
            foreach (RadioButton tab in tabs)
            {
                string layer = (string)tab.Tag;
                string text = layer == null ? BaseLayerName : Capitalise(layer);
                Dictionary<string, string> overrides;
                if (layer != null && cfg.Layers.TryGetValue(layer, out overrides) && overrides.Count > 0) text += "  (" + overrides.Count + ")";
                if (layer != null && layer == liveMode) text = "\u25CF  " + text;
                tab.Text = text;
                tab.Font = tab.Checked ? boldFont : Font;
                tab.ForeColor = tab.Checked ? Accent : SystemColors.ControlText;
            }
        }

        void LoadEditors()
        {
            foreach (string control in rows.Keys) RefreshRow(control);
            string layer = CurrentLayer;
            layerHelp.Text = layer == null
                ? "These targets apply in every mode, unless a mode tab replaces them."
                : "Grey values come from All modes. Type or pick a target to replace it while the switch is in "
                    + Capitalise(layer) + ";  \u00D7 removes it again.";
            UpdateTabs();
            view.Invalidate();
        }

        // ---- editing ----------------------------------------------------------------------------

        string OwnTarget(string control)
        {
            string layer = CurrentLayer;
            return layer == null ? cfg.BaseTarget(control) : cfg.Override(layer, control);
        }

        void RefreshRow(string control)
        {
            Row row = rows[control];
            string own = OwnTarget(control);
            bool overrides = CurrentLayer != null && own != null;
            binding = true;
            row.Editor.SelectedIndex = -1;      // without this an empty text does not clear the box
            row.Editor.Text = own ?? "";
            binding = false;
            row.Cue = CurrentLayer != null ? cfg.BaseTarget(control) : "";
            ApplyCue(row);
            row.Reset.Visible = overrides;
            row.Name.Font = overrides ? boldFont : Font;
            errors.SetError(row.Editor, "");
        }

        static void ApplyCue(Row row)
        {
            if (row.Editor.IsHandleCreated) SendMessage(row.Editor.Handle, CbSetCueBanner, IntPtr.Zero, row.Cue);
        }

        /// <summary>Takes what is typed in a row, checks it and puts it into the mapping.</summary>
        void Commit(string control)
        {
            if (binding) return;
            Row row = rows[control];
            string layer = CurrentLayer;
            string before = OwnTarget(control);
            try
            {
                if (layer == null) cfg.SetBaseTarget(control, row.Editor.Text.Trim().Length == 0 ? Targets.None : row.Editor.Text);
                else cfg.SetOverride(layer, control, row.Editor.Text);
            }
            catch (FormatException e)
            {
                errors.SetError(row.Editor, e.Message + "\nExamples: key.SPACE, mouse.left, pad.A, tap:key.1, key.A|key.D");
                ShowMessage(e.Message + " - see the examples under the list.", 6000);
                return;
            }
            RefreshRow(control);
            if (OwnTarget(control) != before) Changed();
        }

        void ClearOverride(string control)
        {
            string layer = CurrentLayer;
            if (layer == null) return;
            cfg.SetOverride(layer, control, null);
            RefreshRow(control);
            Changed();
        }

        void ApplySettings()
        {
            cfg.Deadzone = (double)deadzoneBox.Value / 100;
            cfg.MouseSpeed = (double)mouseSpeedBox.Value;
            cfg.MouseCurve = (double)mouseCurveBox.Value;
            Changed();
        }

        /// <summary>The mapping was edited: use it at once and remember that it is not saved.</summary>
        void Changed()
        {
            dirty = true;
            display = new Mapper(cfg);
            session.Apply(cfg);
            UpdateTabs();
            UpdateButtons();
            view.Invalidate();
        }

        void SelectControl(string control)
        {
            foreach (KeyValuePair<string, Row> row in rows)
                row.Value.Panel.BackColor = row.Key == control ? AccentFill : Canvas;
            view.Selected = ControllerView.RegionOf(control);
            view.Invalidate();
        }

        void FocusRow(string control)
        {
            Row row;
            if (!rows.TryGetValue(control, out row)) return;
            if (rowsPanel.Enabled) row.Editor.Focus();
            else SelectControl(control);
        }

        /// <summary>A part of the picture was clicked: jump to its row, or to its layer for the mode switch.</summary>
        void OnPicked(string region)
        {
            if (region == ControllerView.ModeInfo)
            {
                if (liveMode != null && tabPanel.Enabled) SelectLayer(liveMode);
                return;
            }
            if (region.StartsWith(ModePrefix))
            {
                if (!tabPanel.Enabled) return;
                followBox.Checked = false;
                SelectLayer(region.Substring(ModePrefix.Length));
                return;
            }
            FocusRow(region == ControllerView.LeftStick ? "left_x" : region == ControllerView.RightStick ? "right_x" : region);
        }

        void UpdateButtons()
        {
            bool editable = session == null || !session.Enabled;
            Text = dirty ? Title + " *" : Title;
            saveButton.Enabled = dirty;
            saveButton.BackColor = dirty ? Accent : Unlit;
            revertButton.Enabled = dirty && editable && File.Exists(configPath);
            keyboardPresetButton.Enabled = editable;
            gamepadPresetButton.Enabled = editable;
        }

        void Save()
        {
            try
            {
                cfg.Save(configPath);
            }
            catch (Exception e)
            {
                MessageBox.Show(this, "Could not save " + configPath + ":\n" + e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            dirty = false;
            UpdateButtons();
            ShowMessage("Saved " + configPath, 3000);
        }

        void Revert()
        {
            try
            {
                cfg = Config.Load(configPath);
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            dirty = false;
            Rebind();
            UpdateButtons();
        }

        void UsePreset(Config preset)
        {
            if (dirty && MessageBox.Show(this, "Replace the mapping you are editing with the preset?\nYour unsaved changes will be lost.",
                    Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            preset.Port = cfg.Port;
            preset.Rate = cfg.Rate;
            cfg = preset;
            Rebind();
            dirty = true;
            UpdateButtons();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            if (keys == (Keys.Control | Keys.S))
            {
                if (dirty) Save();
                return true;
            }
            return base.ProcessCmdKey(ref message, keys);
        }

        // ---- driver and live preview ------------------------------------------------------------

        void SetDriver(bool on)
        {
            if (on)
            {
                ActiveControl = driverButton;       // leaves the row being edited, which commits it
                if (cfg.UsesPad())
                {
                    string problem = session.EnsurePad();
                    if (problem != null)
                    {
                        MessageBox.Show(this,
                            "This mapping uses gamepad targets, which need the ViGEmBus driver:\n" + problem
                            + "\n\nInstall ViGEmBus, or choose \"Keyboard preset\" to use keys and mouse.",
                            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                }
            }
            session.Enabled = on;
            ShowDriverState(on);
        }

        void ShowDriverState(bool on)
        {
            driverButton.Text = on ? "\u25A0   Stop driver" : "\u25B6   Start driver";
            driverButton.BackColor = on ? Halt : Go;
            driverNote.ForeColor = on ? Halt : Faint;
            driverNote.Text = on
                ? "RUNNING - keys, mouse and pad are being sent to Windows.\nEditing is locked until you stop the driver."
                : "Stopped - preview only, nothing is sent to Windows.\nStart the driver when the mapping looks right.";
            // While the driver types and clicks, everything it could type into or trigger is locked.
            rowsPanel.Enabled = !on;
            tabPanel.Enabled = !on;
            settings.Enabled = !on;
            UpdateButtons();
            // A mapped Space or Enter must not press the Stop button, so the focus goes to the picture.
            if (on) view.Focus();
        }

        void OnSessionState(SessionEvent what, string text)
        {
            switch (what)
            {
                case SessionEvent.Waiting: connectionText = "Waiting for the controller: " + text; break;
                case SessionEvent.Connected: connectionText = "Controller on " + text; break;
                case SessionEvent.Disconnected: connectionText = "Controller disconnected. Looking for it..."; break;
            }
        }

        /// <summary>Shows a one-off message in the status line for a while, then the live status returns.</summary>
        void ShowMessage(string text, int milliseconds)
        {
            statusText.Text = text;
            messageUntil = Environment.TickCount + milliseconds;
        }

        void UpdateLive()
        {
            if (Shutdown.Requested)
            {
                Close();
                return;
            }
            Dictionary<string, byte[]> snapshot = session.Snapshot;
            bool live = session.Connected && !session.Stale;
            string mode = live ? display.ActiveMode(snapshot) : null;

            view.Live = live;
            view.Mode = mode;
            view.LeftX = Axis(snapshot, "left_x");
            view.LeftY = Axis(snapshot, "left_y");
            view.RightX = Axis(snapshot, "right_x");
            view.RightY = Axis(snapshot, "right_y");
            view.Wheel = Axis(snapshot, "wheel");
            view.Down.Clear();
            foreach (ButtonBinding button in cfg.Buttons)
                if (Mapper.IsPressed(snapshot, button)) view.Down.Add(button.Name);
            view.Invalidate();

            foreach (KeyValuePair<string, Row> row in rows)
            {
                bool lit = live && (cfg.FindAxis(row.Key) != null ? Math.Abs(Axis(snapshot, row.Key)) > ActiveThreshold : view.Down.Contains(row.Key));
                if (lit == row.Value.IsLit) continue;
                row.Value.IsLit = lit;
                row.Value.Dot.ForeColor = lit ? Lit : Unlit;
            }

            if (mode != liveMode)
            {
                liveMode = mode;
                UpdateTabs();
                if (followBox.Checked && mode != null && tabPanel.Enabled) SelectLayer(mode);
            }

            statusDot.ForeColor = live ? Go : Waiting;
            if (unchecked(Environment.TickCount - messageUntil) >= 0)
            {
                string line = connectionText;
                if (live)
                    line += "    \u00B7    mode: " + (mode ?? "-") + "    \u00B7    " + session.Hz.ToString("0") + " updates/s    \u00B7    "
                        + (session.Enabled ? "SENDING to Windows" : "preview only");
                statusText.Text = line;
            }
        }

        double Axis(Dictionary<string, byte[]> snapshot, string control)
        {
            AxisBinding axis = cfg.FindAxis(control);
            return axis != null ? display.AxisValue(snapshot, axis) : 0;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (dirty && !Shutdown.Requested)
            {
                DialogResult answer = MessageBox.Show(this, "Save the changed mapping?", Title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel)
                {
                    e.Cancel = true;
                    return;
                }
                if (answer == DialogResult.Yes) Save();
            }
            timer.Stop();
            session.Dispose();
            base.OnFormClosing(e);
        }
    }
}
