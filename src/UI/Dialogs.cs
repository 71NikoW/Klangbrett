namespace KlangBrett.UI;

/// <summary>Fragt eine Taste/Tastenkombination ab.</summary>
internal sealed class KeyCaptureDialog : Form
{
    private const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    private readonly bool singleKey;
    private readonly Label keyLabel;
    private readonly Button okButton;

    public Keys Result { get; private set; }

    /// <param name="singleKey">true = einzelne Taste inkl. Maustaste 4/5 (Push-to-Talk), false = Hotkey-Kombination.</param>
    public KeyCaptureDialog(string title, Keys current, bool singleKey)
    {
        this.singleKey = singleKey;
        Result = current;
        SuspendLayout();
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 170);

        var info = new Label
        {
            Text = singleKey
                ? "Drücke jetzt die Taste (auch Maustaste 4/5 möglich)."
                : "Drücke jetzt die gewünschte Taste oder Kombination\n(z. B. Num 1, F13, Strg + Alt + 1).",
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 50,
            TextAlign = ContentAlignment.MiddleCenter
        };
        keyLabel = new Label
        {
            Text = current == Keys.None ? "—" : KeyText.Format(current),
            Font = new Font(Font.FontFamily, 16f, FontStyle.Bold),
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 50,
            TextAlign = ContentAlignment.MiddleCenter
        };
        okButton = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 100 };
        var clear = new Button { Text = "Entfernen", Width = 100 };
        clear.Click += (_, _) => { Result = Keys.None; DialogResult = DialogResult.OK; };
        var cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Width = 100 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 45, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[] { cancel, okButton, clear });

        Controls.Add(buttons);
        Controls.Add(keyLabel);
        Controls.Add(info);
        CancelButton = cancel;

        if (singleKey)
        {
            MouseDown += OnAnyMouseDown;
            foreach (Control c in Controls) HookMouse(c);
        }
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
    }

    private void HookMouse(Control c)
    {
        c.MouseDown += OnAnyMouseDown;
        foreach (Control child in c.Controls) HookMouse(child);
    }

    private void OnAnyMouseDown(object? sender, MouseEventArgs e)
    {
        Keys k = e.Button switch
        {
            MouseButtons.XButton1 => Keys.XButton1,
            MouseButtons.XButton2 => Keys.XButton2,
            MouseButtons.Middle => Keys.MButton,
            _ => Keys.None
        };
        if (k != Keys.None) SetResult(k);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (msg.Msg is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            var code = keyData & Keys.KeyCode;
            if (code == Keys.Escape && (keyData & Keys.Modifiers) == 0)
            {
                DialogResult = DialogResult.Cancel;
                return true;
            }
            if (singleKey)
            {
                SetResult(code);
            }
            else if (KeyText.IsModifierKey(code))
            {
                var mods = new List<string>();
                if ((keyData & Keys.Control) != 0) mods.Add("Strg");
                if ((keyData & Keys.Shift) != 0) mods.Add("Umschalt");
                if ((keyData & Keys.Alt) != 0) mods.Add("Alt");
                if (mods.Count > 0) keyLabel.Text = string.Join(" + ", mods) + " + …";
            }
            else
            {
                SetResult(keyData);
            }
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void SetResult(Keys k)
    {
        Result = k;
        keyLabel.Text = KeyText.Format(k);
        okButton.Focus();
    }
}

/// <summary>Lautstärke eines einzelnen Sounds.</summary>
internal sealed class VolumeDialog : Form
{
    private readonly TrackBar bar;
    public int Value => bar.Value;

    public VolumeDialog(string name, int value)
    {
        SuspendLayout();
        Text = "Lautstärke – " + name;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 140);

        var label = new Label { Dock = DockStyle.Top, Height = 30, TextAlign = ContentAlignment.MiddleCenter };
        bar = new TrackBar { Minimum = 0, Maximum = 300, TickFrequency = 25, SmallChange = 5, LargeChange = 25, Dock = DockStyle.Top, Value = Math.Clamp(value, 0, 300) };
        void Update() => label.Text = $"{bar.Value} %  (100 % = unverändert)";
        bar.ValueChanged += (_, _) => Update();
        Update();

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 100 };
        var reset = new Button { Text = "100 %", Width = 100 };
        reset.Click += (_, _) => bar.Value = 100;
        var cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Width = 100 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 45, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[] { cancel, ok, reset });

        Controls.Add(buttons);
        Controls.Add(bar);
        Controls.Add(label);
        AcceptButton = ok;
        CancelButton = cancel;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
    }
}
