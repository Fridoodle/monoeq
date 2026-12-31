namespace Monoeq.UI;

// The only window: opened from the Start menu, moved by any empty part of it, and closed with its X, which also ends the
// program. The first page has everything for one side (microphone or headset), Advanced its profiles. Every change is
// written at once.
internal sealed class Popup : Form
{
    const int LogicalWidth = 360, ScreenMargin = 12, MaxListed = 5, WriteInterval = 100;
    const string Custom = "Custom", Imported = "Imported";

    sealed class Side(Kind kind)
    {
        public readonly Kind Kind = kind;
        public readonly string Title = kind == Kind.Mic ? "Microphone" : "Headset";
        public IReadOnlyList<(string Id, string Name)> Connected = [];
        public Device? Device;
        /// <summary>The dots as the user last set them, so that trying a template does not lose them.</summary>
        public IReadOnlyList<Band>? Custom;
    }

    readonly Store store;
    readonly Side headset = new(Kind.Headset), mic = new(Kind.Mic);
    readonly Page basic = new(), advanced = new();
    readonly Label basicFeedback = new(), advancedFeedback = new(), title, warning = new(), note = new();
    readonly MonoComboBox device = new(), profile = new(), noise = new(), sound = new();
    readonly MonoToggle active = new(), echo = new(), levelling = new(), listen = new() { AccessibleName = "Listen to the microphone" };
    readonly TextBox name = new() { AccessibleName = "Profile name" };
    readonly CurveView curve = new() { AccessibleName = "Equalizer" };
    readonly LevelBar level = new() { AccessibleName = "Microphone level" };
    readonly (Side Side, MonoButton Button)[] tabs;
    readonly Row edit;
    readonly Card nameCard;
    readonly Control[] micBlocks;
    readonly System.Windows.Forms.Timer ticker = new() { Interval = 50 };
    Side open;
    AudioDevices.Meter? meter;
    string? meterFor;
    AudioDevices.Listener? listener;
    (string Mic, string Headset)? listeningTo;
    long written;
    bool filling, placed;

    public Popup(Store store)
    {
        this.store = store;
        open = mic;
        Text = "monoeq"; BackColor = Look.Page; ForeColor = Look.Text; Font = Look.Body(); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; KeyPreview = true;
        ClientSize = new Size(LogicalToDeviceUnits(LogicalWidth), LogicalToDeviceUnits(480));
        Controls.Add(advanced); Controls.Add(basic); advanced.Visible = false;

        basic.Add(new Header("MONOEQ", 12, right: IconButton("\uE8BB", "Close", Close)), 0);
        tabs = [.. new[] { mic, headset }.Select(side => (side, MakeButton(side.Title, () => ShowSide(side))))];
        foreach (var (_, button) in tabs) button.AccessibleRole = AccessibleRole.PageTab;
        basic.Add(new Row([.. tabs.Select(t => t.Button)]));
        basic.Add(warning);
        StyleCombo(device); basic.Add(new Card("Device", device, 250));
        StyleCombo(noise); noise.Items.AddRange(["Off", "Light", "Full"]);
        micBlocks =
        [
            basic.Add(new Row(new Card("Level", level, 88), new Card("Listen", listen))),
            basic.Add(new Card("Remove noise", noise, 200)),
            basic.Add(new Row(new Card("Remove echo", echo), new Card("Even volume", levelling))),
        ];
        StyleCombo(sound); basic.Add(new Card("Sound", sound, 200));
        basic.Add(curve);
        basic.Add(new Row(MakeButton("Advanced…", ShowAdvanced), new Card("On", active)));
        basicFeedback.ForeColor = Look.Muted; basic.Add(basicFeedback, 10);

        var header = new Header("", 11, left: IconButton("\uE72B", "Back", ShowBasic), right: IconButton("\uE8BB", "Close", Close));
        title = header.Controls.OfType<Label>().Single();
        advanced.Add(header, 0);
        advanced.Section("PROFILE");
        StyleCombo(profile); advanced.Add(new Card("Profile", profile, 230));
        nameCard = advanced.Add(new Card("Name", new Field(name), 230));
        edit = advanced.Add(new Row(MakeButton("Rename", RenameProfile), MakeButton("Copy", CopyProfile), MakeButton("Delete", DeleteProfile)));
        advanced.Add(new Row(MakeButton("Import…", PickFile)));
        note.ForeColor = Look.Muted; advanced.Add(note, 10);
        advancedFeedback.ForeColor = Look.Muted; advanced.Add(advancedFeedback, 10);

        device.SelectedIndexChanged += (_, _) =>
        {
            if (filling || device.SelectedIndex < 0 || device.SelectedIndex >= open.Connected.Count) return;
            string id = open.Connected[device.SelectedIndex].Id;
            Apply(open, open.Device is { } d ? d with { Id = id } : new Device(id, open.Kind, null));
        };
        active.CheckedChanged += (_, _) => { if (!filling && open.Device is { } d) Apply(open, d with { Bypass = !active.Checked }); };
        // The first entry stands for no profile.
        profile.SelectedIndexChanged += (_, _) =>
        {
            if (filling || open.Device is not { } d) return;
            open.Custom = null;
            Apply(open, d with { Profile = profile.SelectedIndex <= 0 ? null : (string)profile.SelectedItem! });
        };
        noise.SelectedIndexChanged += (_, _) => ApplyMic();
        echo.CheckedChanged += (_, _) => ApplyMic();
        levelling.CheckedChanged += (_, _) => ApplyMic();
        listen.CheckedChanged += (_, _) => UpdateListener();
        sound.SelectedIndexChanged += (_, _) =>
        {
            if (filling || sound.SelectedItem is not string choice) return;
            var bands = Sound.Templates(open.Kind).FirstOrDefault(t => t.Name == choice).Bands ?? (choice == Custom ? open.Custom : null);
            if (bands != null) ApplySound(bands);
        };
        curve.Moved += () =>
        {
            // Heard while dragging, but not written for every pixel.
            if (curve.Dragging && Environment.TickCount64 - written < WriteInterval) return;
            ApplySound(curve.Dots!);
            written = Environment.TickCount64;
        };
        name.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RenameProfile(); } };

        foreach (var label in new[] { basicFeedback, advancedFeedback, warning, note }) label.UseMnemonic = false;
        foreach (var page in new[] { basic, advanced })
        {
            page.HandleCreated += (_, _) => WindowChrome.DarkScrollbars(page.Handle);
            foreach (var part in page.Controls.Cast<Control>().SelectMany(c => c is Header ? c.Controls.Cast<Control>().Prepend(c) : [c]).Where(c => c is Label or Header).Append(page))
                part.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) WindowChrome.Drag(Handle); };
        }
        ticker.Tick += (_, _) => { level.Show(meter?.Peak ?? 0); if (listener is { Playing: false }) listen.Checked = false; };
        DpiChanged += (_, _) => BeginInvoke(Place);
        LoadDevices();
        Fill();
    }

    static MonoButton IconButton(string glyph, string name, Action click)
    {
        var b = MakeButton(glyph, click);
        b.BackColor = Look.Page; b.ForeColor = Look.Muted; b.Font = Look.Icons(10); b.AccessibleName = name;
        return b;
    }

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

    // Before anything was chosen: the device that has the engine, else the one Windows uses. A microphone then starts with
    // everything on, and a headset with a flat curve.
    void LoadDevices()
    {
        IReadOnlyList<Device> saved = [];
        bool readable = Try(() => saved = store.Read()), fresh = false;
        foreach (var side in new[] { headset, mic })
        {
            side.Connected = AudioDevices.List(side.Kind);
            side.Device = saved.FirstOrDefault(d => d.Kind == side.Kind);
            if (side.Device != null) continue;
            string? id = side.Connected.Select(d => d.Id).FirstOrDefault(d => EngineCheck.Attached(side.Kind, d, EngineCheck.Read)) ?? AudioDevices.Default(side.Kind);
            if (id == null) continue;
            side.Device = new Device(id, side.Kind, null);
            fresh = true;
        }
        if (!readable || !fresh || saved.Any(d => d.Kind == Kind.Mic) || mic.Device is not { } m) return;
        Try(() =>
        {
            string first = store.Profiles(Kind.Mic).FirstOrDefault(p => p == NewName(Kind.Mic)) ?? store.Create(Kind.Mic, NewName(Kind.Mic), Sound.NewMic);
            var next = m with { Profile = first };
            store.Write(new[] { headset.Device, next }.OfType<Device>());
            mic.Device = next;
        });
    }

    static string NewName(Kind kind) => kind == Kind.Mic ? "Voice" : "Music";

    // The window only shows what was really written: after an error it goes back to the old values.
    void Apply(Side side, Device next)
    {
        var old = side.Device;
        side.Device = next;
        if (!Try(() => store.Write(new[] { headset.Device, mic.Device }.OfType<Device>()))) side.Device = old;
        Fill();
    }

    MicSettings ShownMic => new((Noise)noise.SelectedIndex, echo.Checked, levelling.Checked);

    void ApplyMic() => Change(p => store.SetMic(p, ShownMic), () => new Eq([], [], ShownMic));

    void ApplySound(IReadOnlyList<Band> bands)
    {
        Eq Fresh() => new(bands, [], open.Kind == Kind.Mic ? ShownMic : null);
        // An equalizer that the dots cannot show came from the user's own file. It stays, and a new profile takes over.
        if (curve.Dots != null || open.Device?.Profile is not { } old) { Change(p => store.SetBands(open.Kind, p, bands), Fresh); return; }
        Change(null, Fresh);
        if (open.Device?.Profile is not { } now || now == old || basicFeedback.Text.Length > 0) return;
        Feedback($"{old} is unchanged. This is the new profile {now}.");
        Place();
    }

    // These settings are part of the profile. Without one, the first change creates it.
    void Change(Action<string>? change, Func<Eq> fresh)
    {
        if (filling || open.Device is not { } d) return;
        string? target = change == null ? null : d.Profile;
        if (Try(() => { if (target == null) target = store.Create(open.Kind, NewName(open.Kind), fresh()); else change!(target); })) Apply(open, d with { Profile = target });
        else Fill();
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

    void Feedback(string text) => basicFeedback.Text = advancedFeedback.Text = text;

    void Fill()
    {
        filling = true;
        try
        {
            bool any = open.Device != null;
            foreach (var (side, button) in tabs) { button.BackColor = side == open ? Look.Text : Look.Card; button.ForeColor = side == open ? Look.Page : Look.Text; }
            title.Text = open.Title;
            var names = open.Connected.Select(d => d.Name).ToList();
            int selected = names.Count == 0 ? -1 : open.Connected.ToList().FindIndex(d => d.Id == open.Device?.Id);
            if (selected < 0 && any) { selected = names.Count; names.Add("Not connected"); }
            FillCombo(device, names, selected);
            FillProfiles();
            warning.Text = Warning(open, out var eq);
            active.Checked = open.Device is { Bypass: false }; active.Enabled = any;

            // Without a profile the curve is flat. A profile that cannot be read has none.
            if (eq == null && open.Device is { Profile: null }) eq = new Eq([], []);
            var dots = eq == null ? null : Sound.Dots(eq);
            var templates = Sound.Templates(open.Kind);
            string? current = dots == null ? Imported : templates.FirstOrDefault(t => t.Bands.SequenceEqual(dots)).Name;
            if (current == null) { current = Custom; open.Custom = dots; }
            List<string> sounds = [.. templates.Select(t => t.Name)];
            if (open.Custom != null) sounds.Add(Custom);
            if (dots == null && any) sounds.Add(Imported);
            FillCombo(sound, sounds, sounds.IndexOf(current));
            sound.Enabled = curve.Enabled = any;
            curve.Show(eq, dots);

            double cut = eq != null && open.Kind == Kind.Headset ? Math.Max(0, Store.SafeCut(eq)) : 0;
            note.Text = eq == null ? "" : string.Join("\n", new[]
            {
                string.Join(", ", eq.Lines.OfType<Preamp>().Select(p => $"Preamp {p.Gain:0.##} dB")),
                cut > 0 ? $"Turned down by {cut:0.0} dB so that boosts do not distort." : "",
                Skipped(eq.Skipped),
            }.Where(t => t.Length > 0));
            var voice = eq?.Mic ?? new MicSettings();
            noise.SelectedIndex = (int)voice.Noise; echo.Checked = voice.Echo; levelling.Checked = voice.Level;
            noise.Enabled = echo.Enabled = levelling.Enabled = any;
            foreach (var block in micBlocks) basic.SetShown(block, open.Kind == Kind.Mic);
            name.Text = open.Device?.Profile ?? "";
            foreach (var part in new Control[] { nameCard, edit }) advanced.SetShown(part, open.Device?.Profile != null);
        }
        finally { filling = false; }
        listen.Enabled = mic.Device != null && headset.Device != null;
        UpdateListener();
        UpdateMeter();
        if (Visible && !curve.Dragging) Place(); // the dot must stay under the mouse
    }

    void FillProfiles()
    {
        var names = store.Profiles(open.Kind).ToList();
        // Windows ignores case in file names, so a name written differently in config.txt still works.
        int selected = open.Device?.Profile is { } current ? names.FindIndex(n => n.Equals(current, StringComparison.OrdinalIgnoreCase)) : -2;
        if (selected == -1) { selected = names.Count; names.Add(open.Device!.Profile!); }
        FillCombo(profile, ["None", .. names], selected < 0 ? 0 : selected + 1);
        profile.Enabled = open.Device != null;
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

    void PickFile()
    {
        using var picker = new OpenFileDialog { Title = "Import equalizer settings", Filter = "Equalizer files (*.txt)|*.txt|All files (*.*)|*.*" };
        if (picker.ShowDialog(this) == DialogResult.OK) Import(picker.FileName);
    }

    void Import(string file)
    {
        (string Profile, IReadOnlyList<string> Skipped) result = ("", []);
        if (!Try(() => result = store.Import(open.Kind, file))) { Place(); return; }
        open.Custom = null;
        if (open.Device is { } d) Apply(open, d with { Profile = result.Profile }); else Fill();
        // An error from writing the choice matters more.
        if (advancedFeedback.Text.Length == 0) Feedback(string.Join("\n", new[] { $"Imported as {result.Profile}.", Skipped(result.Skipped) }.Where(t => t.Length > 0)));
        Place();
    }

    void CopyProfile()
    {
        if (open.Device is not { Profile: { } old } d) return;
        string copy = old;
        if (Try(() => copy = store.Create(open.Kind, old, store.Load(open.Kind, old)))) Apply(open, d with { Profile = copy });
        else Place();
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
        bool deleted = Try(() => store.Delete(open.Kind, old));
        Fill();
        if (deleted) Feedback($"{old} is in the recycle bin.");
        Place();
    }

    void ShowSide(Side side) { open = side; Feedback(""); Fill(); }
    void ShowAdvanced() => ShowPage(advanced, basic);
    void ShowBasic() => ShowPage(basic, advanced);

    void ShowPage(Page shown, Page hidden)
    {
        Feedback("");
        shown.Visible = true; hidden.Visible = false;
        shown.AutoScrollPosition = Point.Empty;
        Fill();
        (shown == advanced ? (Control)profile : device).Focus();
    }

    // The meter records from the microphone while its page is on screen. Not on Bluetooth, where that would spoil the
    // music; there the bar only moves while another app records.
    void UpdateMeter()
    {
        bool shown = Visible && WindowState != FormWindowState.Minimized && basic.Visible && open == mic;
        string? wanted = shown && mic.Device is { } d && mic.Connected.Any(c => c.Id == d.Id) ? d.Id : null;
        if (wanted == meterFor) return;
        meter?.Dispose();
        meter = wanted == null ? null : new AudioDevices.Meter(wanted, record: !EngineCheck.IsBluetooth(Kind.Mic, wanted, EngineCheck.Read));
        meterFor = wanted;
        ticker.Enabled = meter != null || listener != null;
    }

    // Plays the microphone on the headset until it is switched off or the window closes.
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

    // As tall as the open page. First above the taskbar at the right, afterwards wherever the user put it.
    void Place()
    {
        if (!IsHandleCreated || WindowState == FormWindowState.Minimized) return;
        var page = basic.Visible ? basic : advanced;
        page.PerformLayout();
        var work = placed ? Screen.FromControl(this).WorkingArea : Screen.PrimaryScreen!.WorkingArea;
        int margin = LogicalToDeviceUnits(ScreenMargin), width = LogicalToDeviceUnits(LogicalWidth), height = Math.Min(page.ContentHeight, work.Height - 2 * margin);
        int left = placed ? Left : work.Right - margin - width, top = placed ? Math.Max(work.Top, Math.Min(Top, work.Bottom - height)) : work.Bottom - margin - height;
        Bounds = new Rectangle(left, top, width, height);
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); Place(); }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Place();
        placed = true;
        WindowChrome.TakeForeground(Handle);
        Activate();
        BeginInvoke(UpdateMeter); // opening the microphone takes a moment, so the window is drawn first
    }
    // The window can stay open for long, so devices may have come or gone.
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (!placed || new[] { headset, mic }.All(s => AudioDevices.List(s.Kind).SequenceEqual(s.Connected))) return;
        LoadDevices();
        Fill();
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (placed) UpdateMeter(); }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape || new[] { device, profile, noise, sound }.Any(c => c is { Focused: true, DroppedDown: true })) return base.ProcessCmdKey(ref msg, keyData);
        if (advanced.Visible) ShowBasic(); else Close();
        return true;
    }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ClassStyle |= WindowChrome.DropShadow; p.Style |= WindowChrome.MinimizeBox | WindowChrome.SystemMenu; return p; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); WindowChrome.RoundedFrame(Handle); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { ticker.Dispose(); meter?.Dispose(); meter = null; listener?.Dispose(); listener = null; }
        base.Dispose(disposing);
    }
}
