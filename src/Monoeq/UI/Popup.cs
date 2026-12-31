namespace Monoeq.UI;

// The only window: opened from the Start menu, moved by any empty part of it, and closed with its X, which also ends the
// program. It shows everything for one side (microphone or headset). Every change is written at once.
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
    readonly Page page = new();
    readonly Label feedback = new(), warning = new();
    readonly MonoComboBox device = new(), sound = new();
    readonly StepSlider noise = new("Off", "Light", "Full");
    readonly MonoToggle active = new(), echo = new(), levelling = new();
    readonly IconToggle listen = new("\uE7F6") { AccessibleName = "Listen to the microphone" };
    readonly MonoButton files, setUp;
    readonly ToolTip tips = new();
    readonly CurveView curve = new() { AccessibleName = "Equalizer" };
    readonly LevelBar level = new() { AccessibleName = "Microphone level" };
    readonly (Side Side, MonoButton Button)[] tabs;
    readonly Control[] micBlocks;
    readonly System.Windows.Forms.Timer ticker = new() { Interval = 50 };
    Side open;
    Eq? shownEq;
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
        using (var icon = typeof(Popup).Assembly.GetManifestResourceStream("monoeq.ico")!) Icon = new Icon(icon);
        Text = "monoeq"; BackColor = Look.Page; ForeColor = Look.Text; Font = Look.Body(); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; KeyPreview = true;
        ClientSize = new Size(LogicalToDeviceUnits(LogicalWidth), LogicalToDeviceUnits(480));
        Controls.Add(page);

        page.Add(new Header("MONOEQ", 12, right: IconButton("\uE8BB", "Close", Close)), 0);
        tabs = [.. new[] { mic, headset }.Select(side => (side, MakeButton(side.Title, () => ShowSide(side))))];
        foreach (var (_, button) in tabs) button.AccessibleRole = AccessibleRole.PageTab;
        page.Add(new Row([.. tabs.Select(t => t.Button)]));
        page.Add(warning);
        setUp = MakeButton("Set up", SetUp); page.Add(new Row(setUp));
        StyleCombo(device); page.Add(new Card("Device", device, 250));
        micBlocks =
        [
            page.Add(new Row(new Card("Level", level, stretch: true), listen)),
            page.Add(new Card("Remove noise", noise, 200)),
            page.Add(new Row(new Card("Remove echo", echo), new Card("Even volume", levelling))),
        ];
        StyleCombo(sound); page.Add(new Card("Sound", sound, 200));
        page.Add(curve);
        files = IconButton("\uE8B5", "Import or export the equalizer", ShowFiles);
        files.BackColor = curve.BackColor = Look.Card;
        curve.Controls.Add(files);
        curve.Layout += (_, _) => { int size = LogicalToDeviceUnits(26), edge = LogicalToDeviceUnits(3); files.SetBounds(edge, curve.Height - size - edge, size, size); };
        page.Add(new Card("On", active));
        feedback.ForeColor = Look.Muted; page.Add(feedback, 10);
        foreach (Control icon in new Control[] { listen, files }) tips.SetToolTip(icon, icon.AccessibleName);

        device.SelectedIndexChanged += (_, _) =>
        {
            if (filling || device.SelectedIndex < 0 || device.SelectedIndex >= open.Connected.Count) return;
            string id = open.Connected[device.SelectedIndex].Id;
            Apply(open, open.Device is { } d ? d with { Id = id } : new Device(id, open.Kind, null));
        };
        active.CheckedChanged += (_, _) => { if (!filling && open.Device is { } d) Apply(open, d with { Bypass = !active.Checked }); };
        noise.ValueChanged += (_, _) => ApplyMic();
        echo.CheckedChanged += (_, _) => ApplyMic();
        levelling.CheckedChanged += (_, _) => ApplyMic();
        listen.CheckedChanged += (_, _) => UpdateListener();
        sound.SelectedIndexChanged += (_, _) =>
        {
            if (filling || sound.SelectedItem is not string choice) return;
            var bands = Sound.Templates(open.Kind).FirstOrDefault(t => t.Name == choice).Bands ?? (choice == Custom ? open.Custom : null);
            if (bands != null) ApplyEq(bands);
        };
        curve.Moved += () =>
        {
            // Heard while dragging, but not written for every pixel.
            if (curve.Dragging && Environment.TickCount64 - written < WriteInterval) return;
            ApplyEq(curve.Dots!);
            written = Environment.TickCount64;
        };
        feedback.UseMnemonic = warning.UseMnemonic = false;
        page.HandleCreated += (_, _) => WindowChrome.DarkScrollbars(page.Handle);
        foreach (var part in page.Controls.Cast<Control>().SelectMany(c => c is Header ? c.Controls.Cast<Control>().Prepend(c) : [c]).Where(c => c is Label or Header).Append(page))
            part.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) WindowChrome.Drag(Handle); };
        ticker.Tick += (_, _) => { level.Show(meter?.Peak ?? 0); if (listener is { Playing: false }) listen.Checked = false; };
        DpiChanged += (_, _) => BeginInvoke(Place);
        LoadDevices();
        SwitchOn();
        Fill();
    }

    async void SetUp()
    {
        if (MessageBox.Show(this, "monoeq will be set up for the chosen microphone and headset. All sound stops for a few seconds.\n\n"
            + "Windows will then also load audio effects that are not signed by Microsoft. A few apps with copy protection may refuse to play because of this. Uninstalling monoeq undoes it.",
            "monoeq", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        // Windows audio restarts, so nothing may hold on to a device.
        listen.Checked = false;
        meter?.Dispose(); meter = null;
        page.Enabled = false;
        Feedback("Setting up…");
        Place();
        string result;
        try { result = await EngineSetup.Run(headset.Device?.Id, mic.Device?.Id); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or FormatException) { result = e.Message; }
        if (IsDisposed) return;
        page.Enabled = true;
        meterFor = null; // opens the microphone again
        LoadDevices();
        Fill();
        Feedback(result.Length > 0 ? result : "Ready. Apps that were already playing or recording may need a restart.");
        Place();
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
    // everything on, also one without settings, and a headset with a flat curve.
    void LoadDevices()
    {
        IReadOnlyList<Device> saved = [];
        bool readable = Try(() => saved = store.Read());
        foreach (var side in new[] { headset, mic })
        {
            side.Connected = AudioDevices.List(side.Kind);
            side.Device = saved.FirstOrDefault(d => d.Kind == side.Kind);
            if (side.Device != null) continue;
            string? id = side.Connected.Select(d => d.Id).FirstOrDefault(d => EngineCheck.Attached(side.Kind, d, EngineCheck.Read)) ?? AudioDevices.Default(side.Kind);
            if (id == null) continue;
            side.Device = new Device(id, side.Kind, null);
        }
        if (!readable || mic.Device is not { Profile: null } m) return;
        Try(() =>
        {
            string first = store.Profiles(Kind.Mic).FirstOrDefault(p => p == NewName(Kind.Mic)) ?? store.Create(Kind.Mic, NewName(Kind.Mic), Sound.NewMic);
            var next = m with { Profile = first };
            store.Write(new[] { headset.Device, next }.OfType<Device>());
            mic.Device = next;
        });
    }

    // Opening the window switches both sides on again. Always written, because a window that was killed while listening
    // leaves echo cancelling paused.
    void SwitchOn()
    {
        if (headset.Device == null && mic.Device == null) return;
        var off = new[] { headset, mic }.Where(s => s.Device is { Bypass: true }).ToList();
        foreach (var side in off) side.Device = side.Device! with { Bypass = false };
        if (Try(Write)) return;
        foreach (var side in off) side.Device = side.Device! with { Bypass = true };
    }

    // The own voice on the headset counts as echo, so that is not cancelled while listening.
    void Write() => store.Write(new[] { headset.Device, mic.Device }.OfType<Device>(), pauseEcho: listener != null);

    static string NewName(Kind kind) => kind == Kind.Mic ? "Voice" : "Music";

    // The window only shows what was really written: after an error it goes back to the old values.
    void Apply(Side side, Device next)
    {
        var old = side.Device;
        side.Device = next;
        if (!Try(Write)) side.Device = old;
        Fill();
    }

    MicSettings ShownMic => new((Noise)noise.Value, echo.Checked, levelling.Checked);

    void ApplyMic() => Change(p => store.SetMic(p, ShownMic), () => new Eq([], [], ShownMic));

    // An equalizer that the dots cannot show came from the user's own file. That file stays, and a new one takes over.
    void ApplyEq(IReadOnlyList<EqLine> lines) => Change(curve.Dots == null ? null : p => store.SetEq(open.Kind, p, lines),
        () => new(lines, [], open.Kind == Kind.Mic ? ShownMic : null));

    // The settings of a side are one file. Without it, the first change creates it.
    void Change(Action<string>? change, Func<Eq> fresh)
    {
        if (filling || open.Device is not { } d) return;
        string? target = change != null && store.Profiles(open.Kind).Contains(d.Profile, StringComparer.OrdinalIgnoreCase) ? d.Profile : null;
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

    void Feedback(string text) => feedback.Text = text;

    void Fill()
    {
        filling = true;
        try
        {
            bool any = open.Device != null;
            foreach (var (side, button) in tabs) { button.BackColor = side == open ? Look.Text : Look.Card; button.ForeColor = side == open ? Look.Page : Look.Text; }
            var names = open.Connected.Select(d => d.Name).ToList();
            int selected = names.Count == 0 ? -1 : open.Connected.ToList().FindIndex(d => d.Id == open.Device?.Id);
            if (selected < 0 && any) { selected = names.Count; names.Add("Not connected"); }
            FillCombo(device, names, selected);
            warning.Text = Warning(open, out var eq);
            // Also repairs what was changed in Windows Settings.
            page.SetShown(setUp.Parent!, EngineSetup.Available && open.Device is { } o && open.Connected.Any(c => c.Id == o.Id)
                && EngineCheck.Problem(open.Kind, o.Id, EngineCheck.Read) != null);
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
            shownEq = eq;

            var voice = eq?.Mic ?? new MicSettings();
            noise.Value = (int)voice.Noise; echo.Checked = voice.Echo; levelling.Checked = voice.Level;
            noise.Enabled = echo.Enabled = levelling.Enabled = any;
            foreach (var block in micBlocks) page.SetShown(block, open.Kind == Kind.Mic);
        }
        finally { filling = false; }
        listen.Enabled = mic.Device != null && headset.Device != null;
        UpdateListener();
        UpdateMeter();
        if (Visible && !curve.Dragging) Place(); // the dot must stay under the mouse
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
            catch (FileNotFoundException) { problem ??= "The settings file is missing. The sound is unchanged."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { problem ??= e.Message + " The sound is unchanged."; }
        if (d.Bypass) problem ??= "Switched off. The sound is unchanged.";
        return problem ?? "";
    }

    static string Skipped(IReadOnlyList<string> lines) => lines.Count == 0 ? "" : "Not supported and left out:\n"
        + string.Join("\n", lines.Take(MaxListed).Select(l => l.Length > 60 ? l[..60] + "…" : l))
        + (lines.Count > MaxListed ? $"\nand {lines.Count - MaxListed} more" : "");

    void ShowFiles()
    {
        var menu = MonoComboBox.MakeList(files, LogicalToDeviceUnits(110), [("Import…", PickImport), ("Export…", PickExport)]);
        menu.Items[1].Enabled = shownEq != null;
        menu.Closed += (_, _) => { if (IsHandleCreated) BeginInvoke(menu.Dispose); };
        menu.Show(files, new Point(0, -menu.GetPreferredSize(Size.Empty).Height - LogicalToDeviceUnits(4)));
    }

    const string FileTypes = "Equalizer files (*.txt)|*.txt|All files (*.*)|*.*";

    void PickImport()
    {
        using var picker = new OpenFileDialog { Title = "Import equalizer", Filter = FileTypes };
        if (picker.ShowDialog(this) == DialogResult.OK) Import(picker.FileName);
    }

    void PickExport()
    {
        using var picker = new SaveFileDialog { Title = "Export equalizer", Filter = FileTypes, DefaultExt = "txt", FileName = $"monoeq {open.Title.ToLowerInvariant()}" };
        if (picker.ShowDialog(this) == DialogResult.OK) Export(picker.FileName);
    }

    // Replaces only the equalizer. The other settings of the side stay.
    internal void Import(string file)
    {
        Eq? eq = null;
        if (Try(() => eq = Store.ReadFile(file)))
        {
            ApplyEq(eq!.Lines);
            // An error from writing matters more.
            if (feedback.Text.Length == 0) Feedback(string.Join("\n", new[] { "Imported.", Skipped(eq.Skipped) }.Where(t => t.Length > 0)));
        }
        Place();
    }

    internal void Export(string file)
    {
        if (shownEq is not { } eq) return;
        // An empty file could not be imported again.
        if (Try(() => File.WriteAllText(file, new Eq(eq.Lines.Count == 0 ? Sound.Flat : eq.Lines, []).ToString()))) Feedback("Exported.");
        Place();
    }

    void ShowSide(Side side) { open = side; Feedback(""); Fill(); }
    // The meter records from the microphone while its page is on screen. Not on Bluetooth, where that would spoil the
    // music; there the bar only moves while another app records.
    void UpdateMeter()
    {
        bool shown = Visible && WindowState != FormWindowState.Minimized && open == mic;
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
        bool paused = listener != null;
        listener?.Dispose();
        listener = null;
        listeningTo = wanted;
        if (wanted is not var (from, to)) { if (paused) Try(Write); return; }
        listener = new AudioDevices.Listener(from, to);
        if (listener.Playing) { ticker.Enabled = true; Try(Write); return; }
        listen.Checked = false;
        Feedback("The microphone cannot be played on the headset.");
        Place();
    }

    // As tall as its content. First above the taskbar at the right, afterwards wherever the user put it.
    void Place()
    {
        if (!IsHandleCreated || WindowState == FormWindowState.Minimized) return;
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
        // While setting up, Windows audio is away for a moment.
        if (!placed || !page.Enabled || new[] { headset, mic }.All(s => AudioDevices.List(s.Kind).SequenceEqual(s.Connected))) return;
        LoadDevices();
        Fill();
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (placed) UpdateMeter(); }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape || new[] { device, sound }.Any(c => c is { Focused: true, DroppedDown: true })) return base.ProcessCmdKey(ref msg, keyData);
        Close();
        return true;
    }
    // The engine works without this program, which is not obvious after closing it.
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        listen.Checked = false; // also turns echo cancelling on again
        if (e.CloseReason != CloseReason.UserClosing || new[] { headset, mic }.All(s => Warning(s, out _).Length > 0)) return;
        Hide(); // the first notification takes a moment
        Notification.Show("monoeq is still running in the background", "Your sound settings stay active. Open monoeq to change them.");
    }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ClassStyle |= WindowChrome.DropShadow; p.Style |= WindowChrome.MinimizeBox | WindowChrome.SystemMenu; return p; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); WindowChrome.RoundedFrame(Handle); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { ticker.Dispose(); tips.Dispose(); meter?.Dispose(); meter = null; listener?.Dispose(); listener = null; }
        base.Dispose(disposing);
    }
}
