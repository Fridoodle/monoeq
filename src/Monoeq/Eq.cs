using System.Text.RegularExpressions;

namespace Monoeq;

/// <summary>One line of a profile. ToString writes it the way the engine reads it.</summary>
public abstract record EqLine;

public sealed record Preamp(double Gain) : EqLine
{
    public override string ToString() => FormattableString.Invariant($"Preamp: {Gain:0.##} dB");
}

/// <summary>Following lines apply to these channels only.</summary>
public sealed record Channels(IReadOnlyList<string> Names) : EqLine
{
    public override string ToString() => "Channel: " + string.Join(' ', Names);
}

public sealed record GraphicEq(IReadOnlyList<(double Freq, double Gain)> Nodes) : EqLine
{
    public override string ToString() =>
        "GraphicEQ: " + string.Join("; ", Nodes.Select(n => FormattableString.Invariant($"{n.Freq:0.##} {n.Gain:0.##}")));

    // As in GainIterator.cpp: linear in dB over the logarithm of the frequency, flat outside.
    public double GainAt(double freq)
    {
        if (freq <= Nodes[0].Freq) return Nodes[0].Gain;
        for (int i = 1; i < Nodes.Count; i++)
        {
            var (a, b) = (Nodes[i - 1], Nodes[i]);
            if (freq <= b.Freq) return a.Gain + Math.Log(freq / a.Freq) / Math.Log(b.Freq / a.Freq) * (b.Gain - a.Gain);
        }
        return Nodes[^1].Gain;
    }
}

/// <summary>At most one of Q, Bandwidth (octaves) and Slope (dB per octave) is set. None means the engine's default.</summary>
public sealed record Band(string Type, double Freq, double Gain, double? Q, double? Bandwidth, double? Slope) : EqLine
{
    public override string ToString() => FormattableString.Invariant(
        $"Filter: ON {Type}{Slope:' '0.####' dB'} Fc {Freq:0.##} Hz{(HasGain ? $" Gain {Num(Gain)} dB" : "")}{Q:' Q '0.####}{Bandwidth:' BW Oct '0.####}");

    static string Num(double value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public bool HasGain => Type is "PK" or "PEQ" or "Modal" || IsShelf;
    public bool IsShelf => Type is "LS" or "HS" or "LSC" or "HSC";

    /// <summary>Same formulas as BiQuadFilterFactory.cpp, BiQuadFilter.cpp and BiQuad.cpp, so the preamp fits what is heard.</summary>
    public Func<double, double> Response(double rate)
    {
        double a = Math.Pow(10, Gain / 40), freq = Freq;
        double? s = Slope / 12;
        if (IsShelf && Q == null && Slope == null) s = 0.9;
        else if (IsShelf && !Type.EndsWith('C'))
        {
            double steepness = s ?? 1 / ((1 / (Q!.Value * Q.Value) - 2) / (a + 1 / a) + 1);
            double factor = Math.Pow(10, Math.Abs(Gain) / 80 / steepness);
            freq = Type == "LS" ? freq * factor : freq / factor;
        }
        double w = 2 * Math.PI * Math.Min(freq, rate * 0.49) / rate, sn = Math.Sin(w), cs = Math.Cos(w);
        double alpha = s is { } slope ? sn / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2)
            : Bandwidth is { } octaves ? sn * Math.Sinh(Math.Log(2) / 2 * octaves * w / sn)
            : sn / (2 * (Q ?? (Type == "NO" ? 30 : Math.Sqrt(0.5))));
        double beta = 2 * Math.Sqrt(a) * alpha;

        var (b0, b1, b2, a0, a1, a2) = Type switch
        {
            "LP" or "LPQ" => ((1 - cs) / 2, 1 - cs, (1 - cs) / 2, 1 + alpha, -2 * cs, 1 - alpha),
            "HP" or "HPQ" => ((1 + cs) / 2, -(1 + cs), (1 + cs) / 2, 1 + alpha, -2 * cs, 1 - alpha),
            "BP" => (alpha, 0, -alpha, 1 + alpha, -2 * cs, 1 - alpha),
            "NO" => (1, -2 * cs, 1, 1 + alpha, -2 * cs, 1 - alpha),
            "AP" => (1 - alpha, -2 * cs, 1 + alpha, 1 + alpha, -2 * cs, 1 - alpha),
            "LS" or "LSC" => (a * (a + 1 - (a - 1) * cs + beta), 2 * a * (a - 1 - (a + 1) * cs), a * (a + 1 - (a - 1) * cs - beta),
                a + 1 + (a - 1) * cs + beta, -2 * (a - 1 + (a + 1) * cs), a + 1 + (a - 1) * cs - beta),
            "HS" or "HSC" => (a * (a + 1 + (a - 1) * cs + beta), -2 * a * (a - 1 + (a + 1) * cs), a * (a + 1 + (a - 1) * cs - beta),
                a + 1 - (a - 1) * cs + beta, 2 * (a - 1 - (a + 1) * cs), a + 1 - (a - 1) * cs - beta),
            _ => (1 + alpha * a, -2 * cs, 1 - alpha * a, 1 + alpha / a, -2 * cs, 1 - alpha / a),
        };
        return f =>
        {
            var z = System.Numerics.Complex.FromPolarCoordinates(1, -2 * Math.PI * f / rate);
            return 20 * Math.Log10(((b0 + b1 * z + b2 * z * z) / (a0 + a1 * z + a2 * z * z)).Magnitude);
        };
    }
}

public enum Noise { Off, Light, Full }

/// <summary>What the engine does with a microphone besides the EQ. ToString writes it the way the engine reads it.</summary>
public sealed partial record MicSettings(Noise Noise = Noise.Off, bool Echo = false, bool Level = false)
{
    public override string ToString() =>
        $"Mic: Noise {Noise.ToString().ToLowerInvariant()} Echo {(Echo ? "on" : "off")} Level {(Level ? "on" : "off")}";

    /// <returns>Null when this is not exactly what ToString writes.</returns>
    public static MicSettings? Parse(string value) => Pattern().Match(value.Trim()) is { Success: true } m
        ? new(Enum.Parse<Noise>(m.Groups[1].Value, ignoreCase: true), m.Groups[2].Value == "on", m.Groups[3].Value == "on") : null;

    [GeneratedRegex(@"^Noise (off|light|full) Echo (on|off) Level (on|off)\z")] private static partial Regex Pattern();
}

/// <summary>Reads Equalizer APO, REW, AutoEq and GraphicEQ text. Only lines it fully understands get through.</summary>
public sealed partial record Eq(IReadOnlyList<EqLine> Lines, IReadOnlyList<string> Skipped, MicSettings? Mic = null)
{
    const int MaxLines = 256;
    static readonly string[] Types = ["PK", "PEQ", "Modal", "LP", "HP", "LPQ", "HPQ", "BP", "LS", "HS", "LSC", "HSC", "NO", "AP"];
    static readonly string[] Speakers = ["L", "R", "C", "LFE", "SUB", "RL", "RR", "RC", "SL", "SR", "ALL", "1", "2", "3", "4", "5", "6", "7", "8"];
    // Commands that change the sound but are not supported. Other text, such as REW headers, is ignored silently.
    static readonly string[] Unsupported = ["Include", "VSTPlugin", "Convolution", "Copy", "Delay", "LoudnessCorrection", "Eval"];

    public override string ToString() => string.Concat(Lines.Select(l => l + "\r\n")) + (Mic == null ? "" : Mic + "\r\n");

    /// <exception cref="FormatException">Dropping parts of this file would give a different sound, or it is far too long.</exception>
    public static Eq Parse(string text)
    {
        var lines = new List<EqLine>();
        var skipped = new List<string>();
        int devices = 0, stages = 0;
        bool channelKnown = true;
        MicSettings? mic = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            string key = line[..colon].Trim(), value = line[(colon + 1)..];
            if (key is "If" or "ElseIf" or "Else" or "EndIf")
                throw new FormatException("This file uses conditions, which are not supported.");
            if (key == "Device" && ++devices > 1 || key == "Stage" && ++stages > 1)
                throw new FormatException("This file has settings for several devices. Import the file of one device.");

            EqLine? parsed = null;
            if (key == "Mic")
            {
                if (MicSettings.Parse(value) is { } settings) mic = settings; else skipped.Add(line);
                continue;
            }
            if (key.StartsWith("Filter", StringComparison.Ordinal))
            {
                // Empty and switched-off slots in REW files
                if (!OnFilter().IsMatch(value) || EmptyFilter().IsMatch(value)) continue;
                parsed = ParseBand(value);
            }
            else if (key == "Preamp") parsed = ParsePreamp(value);
            else if (key == "GraphicEQ") parsed = ParseGraphicEq(value);
            else if (key == "Channel")
            {
                var names = value.ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                channelKnown = names.Length > 0 && names.All(Speakers.Contains);
                if (channelKnown) { lines.Add(new Channels(names)); continue; }
            }
            else if (!Unsupported.Contains(key)) continue;

            // Without its channel a filter would apply to the wrong one. Backticks are inline expressions.
            if (parsed == null || !channelKnown || value.Contains('`')) skipped.Add(line);
            else lines.Add(parsed);
            if (lines.Count > MaxLines) throw new FormatException($"This file has more than {MaxLines} filters.");
        }
        return new Eq(lines, skipped, mic);
    }

    static Preamp? ParsePreamp(string value) =>
        Number(PreampGain().Match(value.Replace(',', '.'))) is { } gain && Math.Abs(gain) <= 60 ? new Preamp(gain) : null;

    static GraphicEq? ParseGraphicEq(string value)
    {
        if (!value.Contains('.')) value = value.Replace(',', '.');
        var nodes = new SortedDictionary<double, double>();
        foreach (string pair in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = pair.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || Number(parts[0]) is not { } freq || Number(parts[1]) is not { } gain) return null;
            // Rounded as written, because two nodes on one frequency would divide by zero in the engine.
            freq = Math.Round(freq, 2);
            if (freq is < 0.01 or > 100000 || Math.Abs(gain) > 100) return null;
            nodes[freq] = gain;
        }
        return nodes.Count is 0 or > 4096 ? null : new GraphicEq([.. nodes.Select(n => (n.Key, n.Value))]);
    }

    static Band? ParseBand(string value)
    {
        value = value.Replace(',', '.');
        var match = OnFilter().Match(value);
        string type = match.Groups[1].Value, rest = value[match.Length..];
        if (!Types.Contains(type) || Freq(FreqPart().Match(rest)) is not (>= 1 and <= 24000 and var freq)) return null;

        double? gain = Number(GainPart().Match(rest)), q = Number(QPart().Match(rest));
        double? bandwidth = Number(BandwidthPart().Match(rest)), slope = Number(SlopePart().Match(rest));
        var band = new Band(type, freq, 0, q, bandwidth, slope);
        // The engine ignores what does not fit the type, and prefers bandwidth or slope over Q.
        if (band.IsShelf) band = band with { Bandwidth = null, Q = slope == null ? q : null };
        else band = band with { Slope = null, Q = bandwidth == null ? q : null };
        if (band.HasGain)
        {
            if (gain is not (>= -60 and <= 60)) return null;
            band = band with { Gain = gain.Value };
        }
        if (band.Q is < 0.01 or > 1000 || band.Bandwidth is < 0.01 or > 10 || band.Slope is < 0.1 or > 100) return null;
        if (type is "PK" or "PEQ" or "Modal" or "AP" && band.Q == null && band.Bandwidth == null) return null;
        // A shelf that is too steep for its gain has no real solution. The engine would output silence or noise.
        return double.IsNaN(band.Response(48000)(1000)) ? null : band;
    }

    static double? Freq(Match match)
    {
        string text = match.Groups[1].Value.Replace("\u00A0", "").Replace("\u202F", "");
        if (Number(text) is not { } freq) return null;
        // REW writes 8.000 for 8000 Hz. The engine does the same, but would also turn 105.123 into 105123.
        return text.Length >= 5 && text[^4] == '.' && freq * 1000 <= 24000 ? freq * 1000 : freq;
    }

    static double? Number(Match match) => match.Success ? Number(match.Groups[1].Value) : null;

    static double? Number(string text) => double.TryParse(text, System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    /// <summary>The loudest point of the curve in dB, over all channels and the usual sample rates.</summary>
    public double PeakGain()
    {
        var freqs = Enumerable.Range(0, 540).Select(i => 10 * Math.Pow(2, i / 48.0))
            .Concat(Lines.OfType<Band>().Select(b => b.Freq))
            .Concat(Lines.OfType<GraphicEq>().SelectMany(g => g.Nodes.Select(n => n.Freq))).ToArray();
        // "" stands for all channels that are never named
        var channels = Lines.OfType<Channels>().SelectMany(c => c.Names).Select(Speaker).Append("").Distinct();
        double peak = double.NegativeInfinity;
        foreach (double rate in new[] { 44100.0, 48000.0, 96000.0 })
        foreach (string channel in channels)
        {
            var gain = Response(rate, channel);
            foreach (double freq in freqs)
                if (freq < rate / 2) peak = Math.Max(peak, gain(freq));
        }
        return peak;
    }

    /// <summary>The gain in dB at a frequency for one channel, such as "L".</summary>
    public Func<double, double> Response(double rate, string channel)
    {
        var active = new List<Func<double, double>>();
        bool selected = true;
        foreach (var line in Lines)
        {
            if (line is Channels c) selected = c.Names.Any(n => n == "ALL" || Speaker(n) == channel);
            else if (selected) active.Add(line switch
            {
                Band b => b.Response(rate),
                GraphicEq g => g.GainAt,
                _ => _ => ((Preamp)line).Gain,
            });
        }
        return freq => active.Sum(gain => gain(freq));
    }

    // shortcut: numbers are mapped as on 7.1 devices. Pass in the real layout if a surround device needs an exact preamp.
    static string Speaker(string name) => name switch
    {
        "1" => "L", "2" => "R", "3" => "C", "4" or "SUB" => "LFE", "5" or "7" or "SL" => "RL", "6" or "8" or "SR" => "RR", _ => name,
    };

    [GeneratedRegex(@"^\s*ON\s+([A-Za-z]+)")] private static partial Regex OnFilter();
    [GeneratedRegex(@"^\s*ON\s+None\b")] private static partial Regex EmptyFilter();
    [GeneratedRegex(@"\s+Fc\s*([-+0-9.eE\u00A0\u202F]+)\s*H\s*z")] private static partial Regex FreqPart();
    [GeneratedRegex(@"\s+Gain\s*([-+0-9.eE]+)\s*dB")] private static partial Regex GainPart();
    [GeneratedRegex(@"\s+Q\s*([-+0-9.eE]+)")] private static partial Regex QPart();
    [GeneratedRegex(@"\s+BW\s+Oct\s*([-+0-9.eE]+)")] private static partial Regex BandwidthPart();
    [GeneratedRegex(@"^\s*([-+0-9.eE]+)\s*dB")] private static partial Regex SlopePart();
    [GeneratedRegex(@"^\s*([-+0-9.eE]+)")] private static partial Regex PreampGain();
}
