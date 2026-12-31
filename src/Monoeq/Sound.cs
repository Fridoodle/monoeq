namespace Monoeq;

/// <summary>An equalizer of three dots: bass shelf, middle bell and treble shelf. The templates are such equalizers too.</summary>
public static class Sound
{
    public const double MaxGain = 12;
    // How far each dot can move sideways, so that they keep their order in use.
    static readonly (double Low, double High)[] Range = [(40, 400), (200, 8000), (2000, 16000)];

    public static readonly IReadOnlyList<Band> Flat = Dots(100, 0, 1000, 0, 8000, 0);

    static readonly (string, IReadOnlyList<Band>)[] Mic =
    [
        // Cheap headset microphones sound thin, boxy and dull: more body, less of the box, more air.
        ("Studio", Dots(160, 3, 450, -3, 7000, 4)),
        ("Clear", Dots(200, -3, 3000, 4, 8000, 2)),
        ("Warm", Dots(200, 4, 3000, -2, 8000, -2)),
        ("Flat", Flat),
    ];
    static readonly (string, IReadOnlyList<Band>)[] Headset =
    [
        ("Flat", Flat),
        ("More bass", Dots(100, 6, 400, -1, 8000, 0)),
        ("Clear speech", Dots(150, -4, 2500, 4, 8000, 1)),
        ("Soft", Dots(120, 2, 3000, -2, 7000, -4)),
    ];

    public static IReadOnlyList<(string Name, IReadOnlyList<Band> Bands)> Templates(Kind kind) => kind == Kind.Mic ? Mic : Headset;

    /// <summary>What a new microphone starts with: everything on, and a template that suits most headsets.</summary>
    public static Eq NewMic => new(Mic[0].Item2, [], new MicSettings(Noise.Full, Echo: true, Level: true));

    /// <returns>Null when the profile has another equalizer, which the dots cannot show.</returns>
    public static IReadOnlyList<Band>? Dots(Eq eq)
    {
        if (eq.Skipped.Count > 0) return null;
        if (eq.Lines.Count == 0) return Flat;
        if (eq.Lines is not [Band { Type: "LSC", Q: not null } low, Band { Type: "PK", Q: not null } middle, Band { Type: "HSC", Q: not null } high]) return null;
        Band[] bands = [low, middle, high];
        return bands.Select((b, i) => Math.Abs(b.Gain) <= MaxGain && b.Freq >= Range[i].Low && b.Freq <= Range[i].High).All(ok => ok) ? bands : null;
    }

    public static IReadOnlyList<Band> Move(IReadOnlyList<Band> bands, int dot, double freq, double gain)
    {
        var moved = bands.ToArray();
        moved[dot] = moved[dot] with
        {
            Freq = Math.Round(Math.Clamp(freq, Range[dot].Low, Range[dot].High)),
            Gain = Math.Round(Math.Clamp(gain, -MaxGain, MaxGain) * 2) / 2,
        };
        return moved;
    }

    static Band[] Dots(double low, double lowGain, double middle, double middleGain, double high, double highGain) =>
        [new("LSC", low, lowGain, 0.7, null, null), new("PK", middle, middleGain, 0.9, null, null), new("HSC", high, highGain, 0.7, null, null)];
}
