using System.Text;
using System.Text.RegularExpressions;

namespace Monoeq;

public enum Kind { Headset, Mic }

/// <summary>What one device uses. Id is its endpoint id, "{...}". Without a profile the sound is unchanged.</summary>
public sealed record Device(string Id, Kind Kind, string? Profile, bool Bypass = false);

/// <summary>The settings folder: one text file per profile, and the config.txt that the engine reads.</summary>
public sealed partial class Store(string folder)
{
    const string Header = "# Written by monoeq. Changes in this file are lost. Edit the profiles instead.";
    const int MaxFileSize = 1 << 20;

    public static Store Default => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "monoeq"));

    string ConfigPath => Path.Combine(folder, "config.txt");
    string ProfileFolder(Kind kind) => Path.Combine(folder, kind == Kind.Mic ? "mic" : "headset");

    public IReadOnlyList<string> Profiles(Kind kind) => !Directory.Exists(ProfileFolder(kind)) ? [] :
        [.. Directory.GetFiles(ProfileFolder(kind), "*.txt").Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.CurrentCultureIgnoreCase)];

    public Eq Load(Kind kind, string profile) => Eq.Parse(ReadText(ProfilePath(kind, profile)));

    string ProfilePath(Kind kind, string profile)
    {
        // The name can come from config.txt, which any user can edit.
        if (Path.GetFileName(profile) != profile) throw new FormatException("Invalid profile name.");
        return Path.Combine(ProfileFolder(kind), profile + ".txt");
    }

    /// <summary>Copies the understood lines of an EQ file into a new profile. An existing profile is never replaced.</summary>
    /// <returns>The profile name, and the lines that were left out.</returns>
    /// <exception cref="FormatException">The file cannot be used. The message is meant for the user.</exception>
    public (string Profile, IReadOnlyList<string> Skipped) Import(Kind kind, string file)
    {
        var eq = Eq.Parse(ReadText(file));
        if (kind == Kind.Headset) eq = eq with { Mic = null };
        if (eq.Mic == null && !eq.Lines.Any(l => l is Band or GraphicEq) && (eq.Skipped.Count > 0 || !eq.Lines.Any(l => l is Preamp)))
            throw new FormatException(eq.Skipped.Count == 0 ? "No equalizer settings found in this file."
                : "No supported equalizer settings found. Not supported: " + string.Join(" | ", eq.Skipped.Take(3)));

        string name = Path.GetFileNameWithoutExtension(file).Trim();
        return (Create(kind, name.Length == 0 ? "Imported" : name, eq), eq.Skipped);
    }

    /// <summary>Writes a new profile. An existing one is never replaced.</summary>
    /// <returns>The profile name, with a number if the name was taken.</returns>
    public string Create(Kind kind, string name, Eq eq)
    {
        Directory.CreateDirectory(ProfileFolder(kind));
        for (int n = 1; ; n++)
        {
            string profile = n == 1 ? name : $"{name} ({n})";
            string path = Path.Combine(ProfileFolder(kind), profile + ".txt");
            if (File.Exists(path)) continue;
            using var stream = new FileStream(path, FileMode.CreateNew);
            stream.Write(Encoding.UTF8.GetBytes(eq.ToString()));
            return profile;
        }
    }

    /// <summary>Changes the microphone settings in a profile and leaves every other line of it alone.</summary>
    public void SetMic(string profile, MicSettings settings) => Replace(Kind.Mic, profile, l => l.Split(':')[0].Trim() == "Mic", [settings.ToString()]);

    /// <summary>Changes the equalizer in a profile and leaves every other line of it alone.</summary>
    public void SetBands(Kind kind, string profile, IReadOnlyList<Band> bands) =>
        Replace(kind, profile, l => Eq.Parse(l).Lines.Count > 0, bands.Select(b => b.ToString()));

    void Replace(Kind kind, string profile, Func<string, bool> old, IEnumerable<string> added)
    {
        string path = ProfilePath(kind, profile), temp = path + ".tmp";
        var lines = ReadText(path).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !old(l)).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        File.WriteAllText(temp, string.Join("\r\n", [.. lines, .. added, ""]));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Renames a profile. The caller then writes the devices that use it.</summary>
    /// <returns>The new name as stored.</returns>
    /// <exception cref="FormatException">The name cannot be used. The message is meant for the user.</exception>
    public string Rename(Kind kind, string profile, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new FormatException("This name cannot be used.");
        string from = ProfilePath(kind, profile), to = ProfilePath(kind, name);
        // Changing only upper and lower case finds the profile itself.
        if (File.Exists(to) && !name.Equals(profile, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("There is already a profile with this name.");
        File.Move(from, to);
        return name;
    }

    /// <summary>Moves a profile to the recycle bin.</summary>
    public void Delete(Kind kind, string profile) => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(ProfilePath(kind, profile),
        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

    public IReadOnlyList<Device> Read()
    {
        var devices = new List<Device>();
        if (!File.Exists(ConfigPath)) return devices;
        foreach (string line in OwnConfig())
        {
            if (line.StartsWith("Device: ")) devices.Add(new Device(line[8..], Kind.Headset, null));
            else if (devices.Count == 0) continue;
            else if (line == "# Kind: mic") devices[^1] = devices[^1] with { Kind = Kind.Mic };
            else if (line.StartsWith("# Profile: ")) devices[^1] = devices[^1] with { Profile = line[11..] };
            else if (line == "# Bypass: on") devices[^1] = devices[^1] with { Bypass = true };
        }
        return devices;
    }

    /// <summary>Writes config.txt for exactly these devices. The engine picks it up by itself.</summary>
    /// <returns>Problems with profiles, one text each. Such a device passes sound through unchanged.</returns>
    public IReadOnlyList<string> Write(IEnumerable<Device> devices)
    {
        var problems = new List<string>();
        var text = new StringBuilder(Header + "\r\n");
        foreach (var device in devices)
        {
            if (!DeviceId().IsMatch(device.Id)) throw new ArgumentException("Invalid device id.", nameof(devices));
            text.Append($"\r\nDevice: {device.Id}\r\n# Kind: {(device.Kind == Kind.Mic ? "mic" : "headset")}\r\n");
            if (device.Bypass) text.Append("# Bypass: on\r\n");
            if (device.Profile == null) continue;
            if (device.Profile.AsSpan().IndexOfAny('\r', '\n') >= 0) throw new ArgumentException("Invalid profile name.", nameof(devices));
            text.Append($"# Profile: {device.Profile}\r\n");
            try
            {
                var eq = Load(device.Kind, device.Profile);
                if (device.Bypass) continue;
                // Boosts above full scale would distort. The mic gets a limiter instead, because it may need the gain.
                double cut = device.Kind == Kind.Headset ? SafeCut(eq) : 0;
                if (cut > 0) text.Append(new Preamp(-cut)).Append("\r\n");
                // Copied in, not included, so a profile edited by hand is checked too and one write changes everything.
                // The microphone always gets its line, because that also switches the limiter on.
                text.Append(eq with { Mic = device.Kind == Kind.Mic ? eq.Mic ?? new MicSettings() : null });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
            {
                problems.Add($"{device.Profile}: {e.Message}");
            }
        }

        if (File.Exists(ConfigPath)) OwnConfig();
        Directory.CreateDirectory(folder);
        // In the same folder, because a moved file keeps its access rights and the engine could not read one from Temp.
        string temp = ConfigPath + ".tmp";
        File.WriteAllText(temp, text.ToString());
        for (int attempt = 1; ; attempt++)
        {
            try { File.Move(temp, ConfigPath, overwrite: true); return problems; }
            // The engine is reading the old file, which takes a few milliseconds.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 50) { Thread.Sleep(10); }
        }
    }

    /// <summary>How far to turn down so that nothing exceeds full scale, in steps of 0.1 dB. Zero or less means not needed.</summary>
    public static double SafeCut(Eq eq) => Math.Ceiling(Math.Round(eq.PeakGain() * 10, 3)) / 10;

    string[] OwnConfig()
    {
        string[] lines = File.ReadAllLines(ConfigPath);
        return lines.FirstOrDefault() == Header ? lines
            : throw new InvalidOperationException($"{ConfigPath} was not written by monoeq. Move it away first.");
    }

    static string ReadText(string path)
    {
        if (new FileInfo(path).Length > MaxFileSize) throw new FormatException("This file is too large for an equalizer file.");
        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
            return reader.ReadToEnd();
        }
        // Older REW files use the Windows code page. Only the no-break space matters here, and Latin-1 has the same one.
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }

    [GeneratedRegex(@"^\{[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\}\z")] private static partial Regex DeviceId();
}
