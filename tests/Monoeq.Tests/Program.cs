using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Monoeq;

// A decimal comma, so that numbers written with the user's culture show up.
CultureInfo.CurrentCulture = new CultureInfo("de-DE");
int failed = 0;
void Test(string name, Action body) { try { body(); Console.WriteLine("ok   " + name); } catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); } }
void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"expected {expected}, got {actual}"); }
void Near(double expected, double actual, double tolerance) { if (!(Math.Abs(expected - actual) <= tolerance)) throw new Exception($"expected {expected}, got {actual}"); }
void Throws<T>(Action body) where T : Exception { try { body(); } catch (T) { return; } throw new Exception("expected " + typeof(T).Name); }
string One(string text) => Eq.Parse(text).ToString().TrimEnd();

string samples = Path.Combine(AppContext.BaseDirectory, "samples");
string root = Path.Combine(Path.GetTempPath(), "monoeq-tests-" + Guid.NewGuid());
string Import(Store store, Kind kind, string file) => store.Create(kind, Path.GetFileNameWithoutExtension(file), Store.ReadFile(file));
const string headset = "{11111111-2222-3333-4444-555555555555}", mic = "{66666666-2222-3333-4444-555555555555}";

Test("REW file with decimal commas", () =>
{
    var eq = Eq.Parse(File.ReadAllText(Path.Combine(samples, "rew.txt")));
    Equal(14, eq.Lines.Count);
    Equal(0, eq.Skipped.Count);
    Equal("Filter: ON PK Fc 50 Hz Gain -10 dB Q 2.5", eq.Lines[0].ToString());
    Equal("Filter: ON LP Fc 8000 Hz", eq.Lines[2].ToString());
    Equal("Filter: ON LS 12 dB Fc 2000 Hz Gain -5 dB", eq.Lines[8].ToString());
});
Test("AutoEq file", () =>
{
    var eq = Eq.Parse(File.ReadAllText(Path.Combine(samples, "autoeq.txt")));
    Equal(6, eq.Lines.Count);
    Equal("Preamp: -6.4 dB", eq.Lines[0].ToString());
    Equal("Filter: ON LSC Fc 105 Hz Gain 6.2 dB Q 0.7", eq.Lines[1].ToString());
});
Test("numbers", () =>
{
    Equal("GraphicEQ: 20 -1.5; 100 0; 1000 2", One("GraphicEQ: 100 0; 20 -1,5; 1000 2"));
    Equal("Filter: ON PK Fc 105.12 Hz Gain 1 dB Q 1", One("Filter 1: ON PK Fc 105.123 Hz Gain 1 dB Q 1"));
    Equal("Filter: ON PK Fc 1000 Hz Gain 1 dB BW Oct 0.5", One("Filter: ON PK Fc 1\u00A0000 Hz Gain 1 dB BW Oct 0.5"));
});
Test("bad and dangerous lines never get through", () =>
{
    foreach (string line in new[] { "VSTPlugin: Library evil.dll", @"Include: \\host\x.txt", "Convolution: a.wav", "Copy: L=R", "Delay: 5 ms",
        "Filter: ON IIR Order 2 Coefficients 1 0 0 1 0 0", "Filter: ON PK Fc 100 Hz Gain 3 dB", "Filter: ON PK Fc 99999 Hz Gain 3 dB Q 1",
        "Filter: ON PK Fc 100 Hz Gain 3 dB Q -1", "Filter: ON LSC 48 dB Fc 100 Hz Gain 20 dB", "Filter: ON LP Fc 100 Hz Q `x`",
        "Preamp: 1e9 dB", "Mic: Noise full", "Mic: Noise full Echo on Level on x", "Mic: Noise 2 Echo on Level on", "Mic: noise full echo on level on", "GraphicEQ: 0 5; 10 1", "GraphicEQ: 20 1; 30", "GraphicEQ:" })
    {
        var eq = Eq.Parse(line);
        if (eq.Lines.Count != 0 || eq.Skipped.Count != 1) throw new Exception(line);
    }
    Throws<FormatException>(() => Eq.Parse("Device: a\nPreamp: 1 dB\nDevice: b\nPreamp: 2 dB"));
    Throws<FormatException>(() => Eq.Parse("If: x == 1\nPreamp: 1 dB\nEndIf:"));
    Throws<FormatException>(() => Eq.Parse(string.Concat(Enumerable.Repeat("Preamp: 0 dB\n", 257))));
    // The filter for an unknown channel must not land on all channels.
    Equal("Channel: R\r\nPreamp: -2 dB", One("Channel: L2\nPreamp: -1 dB\nChannel: R\nPreamp: -2 dB"));
});
Test("peak gain", () =>
{
    Near(6, Eq.Parse("Filter: ON PK Fc 1000 Hz Gain 6 dB Q 1").PeakGain(), 0.001);
    Near(0, Eq.Parse("Preamp: -6 dB\nFilter: ON PK Fc 1000 Hz Gain 6 dB Q 1").PeakGain(), 0.001);
    Near(5, Eq.Parse("Channel: L\nPreamp: 3 dB\nChannel: R\nPreamp: 5 dB").PeakGain(), 0.001);
    Near(8, Eq.Parse("Channel: 1\nPreamp: 3 dB\nChannel: L\nPreamp: 5 dB").PeakGain(), 0.001);
    Near(0, Eq.Parse("").PeakGain(), 0.001);
});
Test("import, choose, bypass", () =>
{
    var store = new Store(root);
    Equal(0, store.Read().Count);
    string file = Path.Combine(samples, "autoeq.txt");
    Equal("autoeq", Import(store, Kind.Headset, file));
    File.WriteAllText(Path.Combine(root, "headset", "autoeq.txt"), "Preamp: -1 dB\nVSTPlugin: Library evil.dll\nFilter: ON PK Fc 100 Hz Gain 11.5 dB Q 1");
    Equal("autoeq (2)", Import(store, Kind.Headset, file));
    Equal("autoeq|autoeq (2)", string.Join('|', store.Profiles(Kind.Headset)));
    Equal(0, store.Profiles(Kind.Mic).Count);

    File.WriteAllText(Path.Combine(root, "mic", "..", "voice.txt"), "Preamp: 6 dB");
    Import(store, Kind.Mic, Path.Combine(root, "voice.txt"));
    Device[] devices = [new(headset, Kind.Headset, "autoeq"), new(mic, Kind.Mic, "voice")];
    Equal(0, store.Write(devices).Count);
    string config = File.ReadAllText(Path.Combine(root, "config.txt"));
    Equal(true, config.Contains("# Profile: autoeq\r\nPreamp: -10.5 dB\r\nPreamp: -1 dB\r\nFilter: "));
    Equal(true, config.EndsWith("# Profile: voice\r\nPreamp: 6 dB\r\nMic: Noise off Echo off Level off\r\n"));
    Equal(false, config.Contains("VSTPlugin"));
    Equal(true, store.Read().SequenceEqual(devices));

    devices[0] = devices[0] with { Bypass = true };
    devices[1] = devices[1] with { Profile = "gone" };
    Equal(1, store.Write(devices).Count);
    Equal(false, File.ReadAllText(Path.Combine(root, "config.txt")).Contains("Preamp"));
    Equal(true, store.Read().SequenceEqual(devices));
    Equal(1, store.Write([new(mic, Kind.Mic, @"..\voice")]).Count);
    Equal(false, File.Exists(Path.Combine(root, "config.txt.tmp")));
});
Test("microphone settings", () =>
{
    var store = new Store(Path.Combine(root, "voice"));
    var on = new MicSettings(Noise.Full, Echo: true, Level: true);
    Equal("Mic: Noise full Echo on Level on", on.ToString());
    foreach (var noise in Enum.GetValues<Noise>()) Equal(new MicSettings(noise, true, false), Eq.Parse(new MicSettings(noise, true, false).ToString()).Mic);
    Equal("Voice", store.Create(Kind.Mic, "Voice", new Eq([], [], on)));
    Equal("Voice (2)", store.Create(Kind.Mic, "Voice", new Eq([], [], on)));

    // Changing them keeps whatever else is in the file.
    string file = Path.Combine(root, "voice", "mic", "Voice.txt");
    File.WriteAllText(file, "# mine\nMic: Noise light Echo off Level off\nPreamp: 2 dB\n mic: x\n Mic : old\n\n");
    store.SetMic("Voice", on);
    Equal("# mine\r\nPreamp: 2 dB\r\n mic: x\r\nMic: Noise full Echo on Level on\r\n", File.ReadAllText(file));
    Equal("Voice|Voice (2)", string.Join('|', store.Profiles(Kind.Mic)));
    Throws<FormatException>(() => store.SetMic(@"..\headset\x", on));

    // An equalizer file never brings them along, and a headset never gets them.
    string source = Path.Combine(root, "voice", "source.txt");
    File.WriteAllText(source, on.ToString());
    Throws<FormatException>(() => Store.ReadFile(source));
    File.AppendAllText(source, "\nPreamp: -1 dB");
    Import(store, Kind.Headset, source);
    File.WriteAllText(Path.Combine(root, "voice", "headset", "source.txt"), "Mic: Noise full Echo on Level on\nPreamp: -1 dB");
    store.Write([new(headset, Kind.Headset, "source"), new(mic, Kind.Mic, "Voice")]);
    string config = File.ReadAllText(Path.Combine(root, "voice", "config.txt"));
    Equal(1, config.Split("\nMic: ").Length - 1);
    Equal(true, config.EndsWith("Preamp: 2 dB\r\nMic: Noise full Echo on Level on\r\n"));
    store.Write([new(mic, Kind.Mic, "Voice")], pauseEcho: true);
    Equal(true, File.ReadAllText(Path.Combine(root, "voice", "config.txt")).EndsWith("Mic: Noise full Echo off Level on\r\n"));
    Equal(on, store.Load(Kind.Mic, "Voice").Mic);
    store.Write([new(mic, Kind.Mic, "Voice", Bypass: true)]);
    Equal(false, File.ReadAllText(Path.Combine(root, "voice", "config.txt")).Contains("\nMic: "));
});
Test("a file being read by the engine is waited for", () =>
{
    var store = new Store(root);
    var reader = new FileStream(Path.Combine(root, "config.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
    var release = Task.Run(() => { Thread.Sleep(60); reader.Dispose(); });
    store.Write([]);
    release.Wait();
    Equal(0, store.Read().Count);
});
Test("files of the user are left alone", () =>
{
    var store = new Store(root);
    string config = Path.Combine(root, "config.txt");
    File.WriteAllText(config, "Preamp: -3 dB");
    Throws<InvalidOperationException>(() => store.Write([]));
    Equal("Preamp: -3 dB", File.ReadAllText(config));
    string junk = Path.Combine(root, "junk.txt");
    File.WriteAllText(junk, "Hello: world");
    Throws<FormatException>(() => Import(store, Kind.Headset, junk));
    File.WriteAllText(junk, "Preamp: 0 dB\nInclude: other.txt");
    Throws<FormatException>(() => Import(store, Kind.Headset, junk));
    Equal(false, store.Profiles(Kind.Headset).Contains("junk"));
});

Test("sound templates and dots", () =>
{
    foreach (var kind in Enum.GetValues<Kind>())
    foreach (var (name, bands) in Sound.Templates(kind))
        if (Sound.Dots(Eq.Parse(new Eq(bands, []).ToString())) is not { } read || !read.SequenceEqual(bands)) throw new Exception(name);
    Equal(true, Sound.Dots(Eq.Parse(""))!.SequenceEqual(Sound.Flat));
    string flat = new Eq(Sound.Flat, []).ToString();
    foreach (string other in new[] { "Preamp: -1 dB\n" + flat, flat + "Include: x.txt", flat.Replace("Gain 0 dB", "Gain 20 dB"), "Filter: ON PK Fc 100 Hz Gain 1 dB Q 1" })
        Equal(null, Sound.Dots(Eq.Parse(other)));
    var far = Sound.Move(Sound.Flat, 0, 9999, 99.3);
    Equal(400.0, far[0].Freq);
    Equal(12.0, far[0].Gain);
    Equal(-1.5, Sound.Move(far, 0, 100, -1.6)[0].Gain);

    var store = new Store(Path.Combine(root, "dots"));
    store.Create(Kind.Mic, "Voice", Sound.NewMic);
    string file = Path.Combine(root, "dots", "mic", "Voice.txt");
    File.WriteAllText(file, "# mine\n" + File.ReadAllText(file));
    store.SetEq(Kind.Mic, "Voice", Sound.Flat);
    Equal($"# mine\r\n{Sound.NewMic.Mic}\r\n{flat}", File.ReadAllText(file));
});
Test("engine check names the first obstacle", () =>
{
    const string pre = "{CF98FB58-6959-422A-91F6-4FD09ED29C65}", capture = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\" + mic;
    var registry = new Dictionary<string, object>();
    string Problem() => EngineCheck.Problem(Kind.Mic, mic, (key, value) => registry.GetValueOrDefault(key + "|" + value)) ?? "";
    void Next(string problem, string value, object data) { if (!Problem().Contains(problem)) throw new Exception($"expected {problem}, got {Problem()}"); registry[value] = data; }
    Next("not installed", $@"SOFTWARE\Classes\CLSID\{pre}\InprocServer32|", "engine.dll");
    Next("blocks", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio|DisableProtectedAudioDG", 1);
    Next("not active", capture + @"\FxProperties|{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5", pre.ToLowerInvariant());
    Next("Device Default Effects", capture + @"\Properties|{c876062a-a276-4ed6-b15b-3962e69007f8},2", "{00D5B26C-4D0F-4A83-BB69-C2F12DC5FB10}");
    Equal("", Problem());
    registry[capture + @"\FxProperties|{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5"] = 1;
    Next("turned off", "", 0);
});
Test("setup command", () =>
{
    Equal($"-NoProfile -ExecutionPolicy Bypass -File \"C:\\Program Files\\monoeq\\install.ps1\" -Headset {headset} -Mic {mic}",
        EngineSetup.Arguments(@"C:\Program Files\monoeq\install.ps1", headset, mic));
    Equal("-NoProfile -ExecutionPolicy Bypass -File \"a\" -Mic " + mic, EngineSetup.Arguments("a", null, mic));
    Throws<FormatException>(() => EngineSetup.Arguments("a", headset + " -Trace", mic));
});
// Never shown, so it does not open a microphone. The devices are made up and count as not connected.
Test("popup", () =>
{
    Exception? error = null;
    var thread = new Thread(() =>
    {
        try
        {
            string folder = Path.Combine(root, "popup");
            var store = new Store(folder);
            Import(store, Kind.Headset, Path.Combine(samples, "autoeq.txt"));
            Import(store, Kind.Headset, Path.Combine(samples, "rew.txt"));
            Device[] devices = [new(headset, Kind.Headset, "autoeq"), new(mic, Kind.Mic, "gone")];
            store.Write(devices);
            using var popup = new Monoeq.UI.Popup(store);
            T Find<T>(string name) where T : Control => All(popup).OfType<T>().Single(c => c.AccessibleName == name);
            IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
            // The last match, which is the one of the microphone. PerformClick does nothing in a window that is not shown.
            void Click(Func<Button, bool> which) => typeof(Button).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(All(popup).OfType<Button>().Last(which), [EventArgs.Empty]);
            void Tab(string name) => Click(b => b.Text == name);
            var sound = Find<ComboBox>("Sound");
            Equal(true, store.Read().SequenceEqual(devices));
            Equal(true, Find<CheckBox>("On").Checked);
            Find<CheckBox>("On").Checked = false;
            devices[1] = devices[1] with { Bypass = true };
            Equal(true, store.Read().SequenceEqual(devices));
            // Opening the window switches it on again.
            using (new Monoeq.UI.Popup(store)) { }
            Equal(false, store.Read()[1].Bypass);
            Find<CheckBox>("On").Checked = true;
            Tab("Headset");

            // Someone's own equalizer is never replaced: a template makes a new file.
            Equal("Imported", (string)sound.SelectedItem!);
            string before = store.Load(Kind.Headset, "autoeq").ToString();
            sound.SelectedItem = "More bass";
            Equal("Music", store.Read()[0].Profile);
            Equal(before, store.Load(Kind.Headset, "autoeq").ToString());
            Equal(false, sound.Items.Contains("Imported"));

            // Moving a dot leaves the template, and trying another template does not lose the dots.
            var curve = Find<Monoeq.UI.CurveView>("Equalizer");
            void Key(Keys key) => typeof(Control).GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(curve, [new KeyEventArgs(key)]);
            Key(Keys.Up); Key(Keys.Space); Key(Keys.Right);
            Equal("Custom", (string)sound.SelectedItem!);
            Equal("Filter: ON LSC Fc 100 Hz Gain 6.5 dB Q 0.7\r\nFilter: ON PK Fc 440 Hz Gain -1 dB Q 0.9\r\nFilter: ON HSC Fc 8000 Hz Gain 0 dB Q 0.7\r\n",
                store.Load(Kind.Headset, "Music").ToString());
            sound.SelectedItem = "Soft";
            sound.SelectedItem = "Custom";
            Equal(6.5, Sound.Dots(store.Load(Kind.Headset, "Music"))![0].Gain);
            Equal("Music", store.Read()[0].Profile);

            // Import replaces the dots, and what was exported gives the same sound again.
            string exported = Path.Combine(root, "exported.txt");
            popup.Import(Path.Combine(samples, "rew.txt"));
            Equal("Imported", (string)sound.SelectedItem!);
            Equal("Music", store.Read()[0].Profile);
            popup.Export(exported);
            Equal(Eq.Parse(File.ReadAllText(Path.Combine(samples, "rew.txt"))).ToString(), File.ReadAllText(exported));
            sound.SelectedItem = "Flat";
            Equal("Music (2)", store.Read()[0].Profile);

            // Made-up devices cannot be opened.
            Tab("Microphone");
            Find<CheckBox>("Listen to the microphone").Checked = true;
            Equal(false, Find<CheckBox>("Listen to the microphone").Checked);
            Equal(true, All(popup).Any(c => c.Text.Contains("cannot be played")));
            // The settings file is gone, so the first change creates one.
            Find<TrackBar>("Remove noise").Value = 2;
            Equal("Voice", store.Read()[1].Profile);
            Find<CheckBox>("Remove echo").Checked = true;
            Find<CheckBox>("Even volume").Checked = true;
            // The mouse picks the nearest step: press on the left end, drag to the middle.
            using (var slider = new Monoeq.UI.StepSlider("Off", "Light", "Full") { Size = new(200, 24), Value = 2 })
            {
                void Mouse(int message, int x)
                {
                    var m = Message.Create(slider.Handle, message, 0, x);
                    typeof(Control).GetMethod("WndProc", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(slider, [m]);
                }
                Mouse(0x0201, 3); Equal(0, slider.Value);
                Mouse(0x0200, 80); Equal(1, slider.Value);
                Mouse(0x0202, 80); Mouse(0x0200, 150); Equal(1, slider.Value);
            }
            Find<TrackBar>("Remove noise").Value = 1;
            sound.SelectedItem = "Studio";
            Equal(new MicSettings(Noise.Light, true, true), store.Load(Kind.Mic, "Voice").Mic);
            Equal(Sound.NewMic.ToString().Split("Mic:")[0], store.Load(Kind.Mic, "Voice").ToString().Split("Mic:")[0]);
            Equal(1, store.Profiles(Kind.Mic).Count);
            // An import leaves the other settings of the microphone alone.
            popup.Import(exported);
            Equal(new MicSettings(Noise.Light, true, true), store.Load(Kind.Mic, "Voice").Mic);
            store.SetMic("Voice", new MicSettings());
            Tab("Microphone");
            Equal(false, Find<CheckBox>("Remove echo").Checked);
            // A change that cannot be written must not look as if it was.
            File.WriteAllText(Path.Combine(folder, "config.txt"), "Preamp: -3 dB");
            Find<CheckBox>("On").Checked = false;
            Equal(true, Find<CheckBox>("On").Checked);
            Equal(true, All(popup).Any(c => c.Text.Contains("was not written by monoeq")));

            // The first start switches everything on. Needs a microphone, whose id only goes to the test folder.
            if (AudioDevices.Default(Kind.Mic) == null) { Console.WriteLine("skip first start: no microphone"); return; }
            var empty = new Store(Path.Combine(root, "first"));
            using (new Monoeq.UI.Popup(empty)) { }
            Equal("Voice", empty.Read().Single(d => d.Kind == Kind.Mic).Profile);
            Equal(Sound.NewMic.ToString(), empty.Load(Kind.Mic, "Voice").ToString());
            // A microphone without settings gets them too.
            empty.Write([new(mic, Kind.Mic, null)]);
            using (new Monoeq.UI.Popup(empty)) { }
            Equal("Voice", empty.Read().Single(d => d.Kind == Kind.Mic).Profile);
        }
        catch (Exception e) { error = e; }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if (error != null) throw error;
});

// The real engine must play what this code calculates. Needs engine\build.ps1 to have run.
string? repo = AppContext.BaseDirectory;
while (repo != null && !Directory.Exists(Path.Combine(repo, "engine"))) repo = Path.GetDirectoryName(repo);
string engine = Path.Combine(repo ?? "", "engine", "build", "Benchmark.exe");
if (!File.Exists(engine)) Console.WriteLine("skip engine comparison: build the engine first");
else Test("the engine plays the calculated curve", () =>
{
    string[] all = ["Filter: ON PK Fc 1000 Hz Gain 6 dB BW Oct 1.5", "Filter: ON BP Fc 1000 Hz Q 0.3", "Filter: ON LSC Fc 1234.56 Hz Gain -7 dB Q 0.9",
        "Filter: ON HS Fc 3000 Hz Gain 8 dB Q 0.6", "Filter: ON LS 9 dB Fc 200 Hz Gain -6 dB", "Filter: ON HSC 6 dB Fc 12000 Hz Gain 10 dB",
        "Filter: ON NO Fc 800 Hz", "Filter: ON NO Fc 800 Hz Q 2", "GraphicEQ: 20 -3; 200 4; 3000 -8; 10000 5",
        "Preamp: -4 dB\nChannel: L\nPreamp: 3 dB\nFilter: ON PK Fc 60 Hz Gain 5 dB Q 2",
        .. File.ReadAllLines(Path.Combine(samples, "rew.txt")).Where(l => l.Contains(": ON") && !l.Contains("None")),
        File.ReadAllText(Path.Combine(samples, "rew.txt")), File.ReadAllText(Path.Combine(samples, "autoeq.txt"))];
    // Each case starts the engine once. Half the cores keep the PC usable.
    Parallel.For(0, all.Length, new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, index =>
    {
        string text = all[index], folder = Path.Combine(root, "engine" + index), source = Path.Combine(folder, "case.txt");
        Directory.CreateDirectory(folder);
        var store = new Store(folder);
        File.WriteAllText(source, text);
        string profile = Import(store, Kind.Headset, source);
        store.Write([new(mic, Kind.Headset, "case"), new(headset, Kind.Headset, profile)]);
        using var process = Process.Start(new ProcessStartInfo(engine, ["--response", Path.Combine(folder, "config.txt")]) { RedirectStandardOutput = true })!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        var eq = store.Load(Kind.Headset, profile);
        double cut = Math.Max(0, Store.SafeCut(eq)), loudest = double.NegativeInfinity;
        var rows = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Equal(73, rows.Length);
        foreach (string row in rows)
        {
            var n = row.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            for (int side = 0; side < 2; side++)
            {
                bool selected = true;
                double expected = -cut;
                foreach (var line in eq.Lines)
                    if (line is Channels c) selected = c.Names.Contains(side == 0 ? "L" : "R");
                    else if (selected) expected += line is Band b ? b.Response(48000)(n[0]) : line is GraphicEq g ? g.GainAt(n[0]) : ((Preamp)line).Gain;
                // Far below hearing, rounding inside the engine decides.
                if (expected > -80) try { Near(expected, n[1 + side], 0.3); } catch (Exception e) { throw new Exception($"{text} at {n[0]} Hz: {e.Message}"); }
                loudest = Math.Max(loudest, n[1 + side]);
            }
        }
        if (loudest > 0.05) throw new Exception($"{text} is boosted above full scale by {loudest} dB");
    });
});

Directory.Delete(root, true);
Console.WriteLine(failed == 0 ? "all tests passed" : $"{failed} tests failed");
return failed == 0 ? 0 : 1;
