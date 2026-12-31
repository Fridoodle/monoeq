namespace Monoeq.UI;

// The only window: opened from the Start menu, closed by a click elsewhere, which also ends the program. The home page
// switches profiles, the details page shows one side (headset or microphone). Every change is written at once.
internal sealed class Popup : Form
{
    const int LogicalWidth = 360, ScreenMargin = 12, MaxListed = 5;

    sealed class Side(Kind kind)
    {
        public readonly Kind Kind = kind;
        public readonly string Title = kind == Kind.Mic ? "Microphone" : "Headset";
        public readonly MonoComboBox Profile = new();
        public readonly MonoToggle Active = new();
        public readonly Label Warning = new();
        public IReadOnlyList<(string Id, string Name)> Connected = [];
        public Device? Device;
    }

    readonly Store store;
    readonly Side headset = new(Kind.Headset), mic = new(Kind.Mic);
    readonly Page home = new(), details = new();
    readonly Label homeFeedback = new(), detailsFeedback = new(), title, detailsWarning = new(), curveNote = new();
    readonly MonoComboBox device = new(), profile = new(), noise = new();
    readonly MonoToggle echo = new(), levelling = new(), listen = new() { AccessibleName = "Listen to the microphone" };
    readonly TextBox name = new() { AccessibleName = "Profile name" };
    readonly CurveView curve = new() { AccessibleName = "Equalizer curve" };
    readonly LevelBar level = new() { AccessibleName = "Microphone level" };
    readonly ButtonRow edit;
    readonly Card nameCard;
    readonly Card[] micCards;
    readonly System.Windows.Forms.Timer ticker = new() { Interval = 50 };
    Side open;
    AudioDevices.Meter? meter;
    string? meterFor;
    AudioDevices.Listener? listener;
    (string Mic, string Headset)? listeningTo;
    bool filling, dialog;

    public Popup(Store store)
    {
        this.store = store;
        open = headset;
        Text = "monoeq"; BackColor = Look.Page; ForeColor = Look.Text; Font = Look.Body(); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; KeyPreview = true; TopMost = true;
        ClientSize = new Size(LogicalToDeviceUnits(LogicalWidth), LogicalToDeviceUnits(480));
        Controls.Add(details); Controls.Add(home); details.Visible = false;

        home.Add(new Header("MONOEQ", 12), 0);
        foreach (var side in new[] { headset, mic })
        {
            home.Section(side.Title.ToUpperInvariant());
            StyleCombo(side.Profile);
            side.Profile.AccessibleName = side.Title + " profile";
            home.Add(new Card("Profile", side.Profile, 200));
            side.Active.AccessibleName = side.Title + " on";
            home.Add(new Card("On", side.Active));
            if (side == mic) { home.Add(new Card("Level", level, 200)); home.Add(new Card("Listen", listen)); }
            home.Add(new ButtonRow(MakeButton("Details", () => ShowDetails(side)), MakeButton("Import…", () => PickFile(side))));
            home.Add(side.Warning, 6);
            side.Profile.SelectedIndexChanged += (_, _) => Choose(side, side.Profile);
            side.Active.CheckedChanged += (_, _) => { if (!filling && side.Device is { } d) Apply(side, d with { Bypass = !side.Active.Checked }); };
        }
        listen.CheckedChanged += (_, _) => UpdateListener();
        homeFeedback.ForeColor = Look.Muted; home.Add(homeFeedback, 10);

        var back = MakeButton("\uE72B", ShowHome);
        back.BackColor = Look.Page; back.ForeColor = Look.Muted; back.Font = Look.Icons(11); back.AccessibleName = "Back";
        var header = new Header("", 11, left: back);
        title = header.Controls.OfType<Label>().Single();
        details.Add(header, 0);
        StyleCombo(device); details.Add(new Card("Device", device, 230));
        details.Add(detailsWarning, 6);
        details.Section("PROFILE");
        StyleCombo(profile); details.Add(new Card("Profile", profile, 230));
        nameCard = details.Add(new Card("Name", new Field(name), 230));
        StyleCombo(noise); noise.Items.AddRange(["Off", "Light", "Full"]);
        micCards = [details.Add(new Card("Remove noise", noise, 200)), details.Add(new Card("Remove echo", echo)), details.Add(new Card("Even volume", levelling))];
        details.Add(curve);
        curveNote.ForeColor = Look.Muted; details.Add(curveNote, 6);
        edit = details.Add(new ButtonRow(MakeButton("Rename", RenameProfile), MakeButton("Delete", DeleteProfile)));
        details.Add(new ButtonRow(MakeButton("Import…", () => PickFile(open))));
        detailsFeedback.ForeColor = Look.Muted; details.Add(detailsFeedback, 10);
        device.SelectedIndexChanged += (_, _) =>
        {
            if (filling || device.SelectedIndex < 0 || device.SelectedIndex >= open.Connected.Count) return;
            string id = open.Connected[device.SelectedIndex].Id;
            Apply(open, open.Device is { } d ? d with { Id = id } : new Device(id, open.Kind, null));
        };
        profile.SelectedIndexChanged += (_, _) => Choose(open, profile);
        noise.SelectedIndexChanged += (_, _) => ApplyMic();
        echo.CheckedChanged += (_, _) => ApplyMic();
        levelling.CheckedChanged += (_, _) => ApplyMic();
        name.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RenameProfile(); } };

        foreach (var label in Labels()) label.UseMnemonic = false;
        home.HandleCreated += (_, _) => WindowChrome.DarkScrollbars(home.Handle);
        details.HandleCreated += (_, _) => WindowChrome.DarkScrollbars(details.Handle);
        ticker.Tick += (_, _) => { level.Show(meter?.Peak ?? 0); if (listener is { Playing: false }) listen.Checked = false; };
        DpiChanged += (_, _) => BeginInvoke(Place);
        LoadDevices();
        Fill();
    }

    IEnumerable<Label> Labels() => [homeFeedback, detailsFeedback, detailsWarning, curveNote, headset.Warning, mic.Warning];

    static MonoButton MakeButton(string text, Action click)
    {
        var b = new MonoButton { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, Cursor = Cursors.Hand, BackColor = Look.Card, ForeColor = Look.Text };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => click();
        return b;
    }

    static void StyleCombo(MonoComboBox c)
    {
        c.DropDownStyle = ComboBoxStyle.DropDownList; c.BackColor = Look.Field; c.ForeColor = Look.Text; c.FlatStyle = FlatStyle.Flat;
        c.DrawMode = DrawMode.OwnerDrawFixed;
        c.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool highlight = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using var background = new SolidBrush(highlight ? Look.Text : Look.Field);
            e.Graphics.FillRectangle(background, e.Bounds);
            TextRenderer.DrawText(e.Graphics, c.Items[e.Index]?.ToString() ?? "", c.Font, Rectangle.Inflate(e.Bounds, -4, 0), highlight ? Look.Page : Look.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
    }

    // Before anything was chosen: the device that has the engine, else the one Windows uses. Nothing is written yet.
    void LoadDevices()
    {
        IReadOnlyList<Device> saved = [];
        Try(() => saved = store.Read());
        foreach (var side in new[] { headset, mic })
        {
            side.Connected = AudioDevices.List(side.Kind);
            side.Device = saved.FirstOrDefault(d => d.Kind == side.Kind);
            string? id = side.Device?.Id ?? side.Connected.Select(d => d.Id).FirstOrDefault(d => EngineCheck.Attached(side.Kind, d, EngineCheck.Read))
                ?? AudioDevices.Default(side.Kind);
            if (id != null) side.Device ??= new Device(id, side.Kind, null);
        }
    }

    void Choose(Side side, ComboBox box)
    {
        // The first entry stands for no profile.
        if (!filling && side.Device is { } d) Apply(side, d with { Profile = box.SelectedIndex <= 0 ? null : (string)box.SelectedItem! });
    }

    // The window only shows what was really written: after an error it goes back to the old values.
    void Apply(Side side, Device next)
    {
        var old = side.Device;
        side.Device = next;
        if (!Try(() => store.Write(new[] { headset.Device, mic.Device }.OfType<Device>()))) side.Device = old;
        Fill();
    }

    // These settings are part of the profile. Without one, the first change creates it.
    void ApplyMic()
    {
        if (filling || open.Device is not { } d) return;
        var settings = new MicSettings((Noise)noise.SelectedIndex, echo.Checked, levelling.Checked);
        string? created = null;
        bool saved = Try(() => { if (d.Profile == null) created = store.Create(Kind.Mic, "Voice", new Eq([], [], settings)); else store.SetMic(d.Profile, settings); });
        if (!saved) { Fill(); return; }
        Apply(open, created == null ? d : d with { Profile = created });
        if (created != null && detailsFeedback.Text.Length == 0) { Feedback($"Saved as the new profile {created}."); Place(); }
    }

    bool Try(Action action)
    {
        Feedback("");
        try { action(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            Feedback(e.Message);
            return false;
        }
    }

    void Feedback(string text) => homeFeedback.Text = detailsFeedback.Text = text;

    void Fill()
    {
        filling = true;
        try
        {
            foreach (var side in new[] { headset, mic })
            {
                FillProfiles(side.Profile, side);
                side.Active.Checked = side.Device is { Bypass: false };
                side.Active.Enabled = side.Device != null;
                side.Warning.Text = Warning(side, out _);
            }
            title.Text = open.Title;
            var names = open.Connected.Select(d => d.Name).ToList();
            int selected = open.Connected.ToList().FindIndex(d => d.Id == open.Device?.Id);
            if (selected < 0 && open.Device != null) { selected = names.Count; names.Add("Not connected"); }
            FillCombo(device, names, selected);
            FillProfiles(profile, open);
            detailsWarning.Text = Warning(open, out var eq);
            name.Text = open.Device?.Profile ?? "";
            double cut = eq != null && open.Kind == Kind.Headset ? Math.Max(0, Store.SafeCut(eq)) : 0;
            curve.Show(eq, cut);
            curveNote.Text = eq == null ? "" : string.Join("\n", new[]
            {
                string.Join(", ", eq.Lines.OfType<Preamp>().Select(p => $"Preamp {p.Gain:0.##} dB")),
                cut > 0 ? $"Turned down by {cut:0.0} dB so that boosts do not distort." : "",
                Skipped(eq.Skipped),
            }.Where(t => t.Length > 0));
            var voice = eq?.Mic ?? new MicSettings();
            noise.SelectedIndex = (int)voice.Noise; echo.Checked = voice.Echo; levelling.Checked = voice.Level;
            foreach (var card in micCards) { card.Control!.Enabled = open.Device != null; details.SetShown(card, open.Kind == Kind.Mic); }
            foreach (var part in new Control[] { nameCard, curve, edit }) details.SetShown(part, open.Device?.Profile != null);
        }
        finally { filling = false; }
        listen.Enabled = mic.Device != null && headset.Device != null;
        UpdateListener();
        UpdateMeter();
        if (Visible) Place();
    }

    void FillProfiles(MonoComboBox box, Side side)
    {
        var names = store.Profiles(side.Kind).ToList();
        // Windows ignores case in file names, so a name written differently in config.txt still works.
        int selected = side.Device?.Profile is { } current ? names.FindIndex(n => n.Equals(current, StringComparison.OrdinalIgnoreCase)) : -2;
        if (selected == -1) { selected = names.Count; names.Add(side.Device!.Profile!); }
        FillCombo(box, ["None", .. names], selected < 0 ? 0 : selected + 1);
        box.Enabled = side.Device != null;
    }

    static void FillCombo(MonoComboBox box, IReadOnlyList<string> items, int selected)
    {
        // An open list would close if its rows were replaced.
        if (!box.Items.Cast<string>().SequenceEqual(items)) { box.BeginUpdate(); box.Items.Clear(); box.Items.AddRange([.. items]); box.EndUpdate(); }
        box.SelectedIndex = selected;
    }

    string Warning(Side side, out Eq? eq)
    {
        eq = null;
        if (side.Device is not { } d) return "No device found.";
        string? problem = side.Connected.Any(c => c.Id == d.Id) ? EngineCheck.Problem(side.Kind, d.Id, EngineCheck.Read) : "This device is not connected.";
        if (d.Profile != null)
            try { eq = store.Load(side.Kind, d.Profile); }
            catch (FileNotFoundException) { problem ??= "The file of this profile is missing. The sound is unchanged."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { problem ??= e.Message + " The sound is unchanged."; }
        if (d.Bypass) problem ??= "Switched off. The sound is unchanged.";
        return problem ?? "";
    }

    static string Skipped(IReadOnlyList<string> lines) => lines.Count == 0 ? "" : "Not supported and left out:\n"
        + string.Join("\n", lines.Take(MaxListed).Select(l => l.Length > 60 ? l[..60] + "…" : l))
        + (lines.Count > MaxListed ? $"\nand {lines.Count - MaxListed} more" : "");

    void PickFile(Side side)
    {
        string? file = null;
        // The file dialog takes the focus, but the popup must stay.
        dialog = true;
        try
        {
            using var picker = new OpenFileDialog { Title = "Import equalizer settings", Filter = "Equalizer files (*.txt)|*.txt|All files (*.*)|*.*" };
            if (picker.ShowDialog(this) == DialogResult.OK) file = picker.FileName;
        }
        finally { dialog = false; }
        if (file != null) Import(side, file);
    }

    void Import(Side side, string file)
    {
        (string Profile, IReadOnlyList<string> Skipped) result = ("", []);
        if (!Try(() => result = store.Import(side.Kind, file))) { Place(); return; }
        if (side.Device is { } d) Apply(side, d with { Profile = result.Profile }); else Fill();
        // An error from writing the choice matters more.
        if (homeFeedback.Text.Length == 0) Feedback(string.Join("\n", new[] { $"Imported as {result.Profile}.", Skipped(result.Skipped) }.Where(t => t.Length > 0)));
        Place();
    }

    void RenameProfile()
    {
        if (open.Device is not { Profile: { } old } d) return;
        string renamed = old;
        if (Try(() => renamed = store.Rename(open.Kind, old, name.Text))) Apply(open, d with { Profile = renamed });
        else Place();
    }

    void DeleteProfile()
    {
        if (open.Device is not { Profile: { } old } d) return;
        // Stop using it first, so that config.txt never names a file that is gone.
        Apply(open, d with { Profile = null });
        if (open.Device?.Profile != null) return;
        dialog = true;
        bool deleted;
        try { deleted = Try(() => store.Delete(open.Kind, old)); } finally { dialog = false; }
        Fill();
        if (deleted) Feedback($"{old} is in the recycle bin.");
        Place();
    }

    void ShowDetails(Side side)
    {
        open = side;
        Feedback("");
        details.Visible = true; home.Visible = false;
        details.AutoScrollPosition = Point.Empty;
        Fill();
        device.Focus();
    }

    void ShowHome()
    {
        Feedback("");
        home.Visible = true; details.Visible = false;
        Fill();
    }

    // The meter records from the microphone while the home page is open. Not on Bluetooth, where that would spoil the
    // music; there the bar only moves while another app records.
    void UpdateMeter()
    {
        string? wanted = Visible && !details.Visible && mic.Device is { } d && mic.Connected.Any(c => c.Id == d.Id) ? d.Id : null;
        if (wanted == meterFor) return;
        meter?.Dispose();
        meter = wanted == null ? null : new AudioDevices.Meter(wanted, record: !EngineCheck.IsBluetooth(Kind.Mic, wanted, EngineCheck.Read));
        meterFor = wanted;
        ticker.Enabled = meter != null || listener != null;
    }

    // Plays the microphone on the headset until it is switched off or the popup closes.
    void UpdateListener()
    {
        (string, string)? wanted = listen.Checked && mic.Device is { } m && headset.Device is { } h ? (m.Id, h.Id) : null;
        if (wanted == listeningTo) return;
        listener?.Dispose();
        listener = null;
        listeningTo = wanted;
        if (wanted is not var (from, to)) return;
        listener = new AudioDevices.Listener(from, to);
        if (listener.Playing) { ticker.Enabled = true; return; }
        listen.Checked = false;
        Feedback("The microphone cannot be played on the headset.");
        Place();
    }

    // Above the taskbar at the right, as tall as the open page.
    void Place()
    {
        if (!IsHandleCreated) return;
        var page = details.Visible ? details : home;
        page.PerformLayout();
        var work = Screen.PrimaryScreen!.WorkingArea;
        int margin = LogicalToDeviceUnits(ScreenMargin), width = LogicalToDeviceUnits(LogicalWidth), height = Math.Min(page.ContentHeight, work.Height - 2 * margin);
        Bounds = new Rectangle(work.Right - margin - width, work.Bottom - margin - height, width, height);
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); Place(); }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Place();
        WindowChrome.TakeForeground(Handle);
        Activate();
        BeginInvoke(UpdateMeter); // opening the microphone takes a moment, so the window is drawn first
    }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (!dialog && IsHandleCreated) BeginInvoke(Close); }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape || ActiveCombo() is { DroppedDown: true }) return base.ProcessCmdKey(ref msg, keyData);
        if (details.Visible) ShowHome(); else Close();
        return true;
    }
    ComboBox? ActiveCombo() => new ComboBox[] { headset.Profile, mic.Profile, device, profile, noise }.FirstOrDefault(c => c.Focused);
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ClassStyle |= WindowChrome.DropShadow; return p; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); WindowChrome.RoundedFrame(Handle); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { ticker.Dispose(); meter?.Dispose(); meter = null; listener?.Dispose(); listener = null; }
        base.Dispose(disposing);
    }
}
