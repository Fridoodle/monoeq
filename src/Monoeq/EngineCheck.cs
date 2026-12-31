using Microsoft.Win32;

namespace Monoeq;

/// <summary>Looks in the registry for reasons why Windows would not load the engine on a device. The values are those of engine/install.ps1.</summary>
public static class EngineCheck
{
    const string Audio = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio";
    const string Devices = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\";
    const string PreMix = "{CF98FB58-6959-422A-91F6-4FD09ED29C65}", PostMix = "{559F8AF8-7DF3-4B6E-8D8B-5D51369582D7}";
    const string Effects = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},";
    const string EnhancementsOff = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    const string EffectPack = "{c876062a-a276-4ed6-b15b-3962e69007f8},2", DeviceDefault = "{00D5B26C-4D0F-4A83-BB69-C2F12DC5FB10}";
    const string Enumerator = "{a45c254e-df1c-4efd-8020-67d146a850e0},24";

    /// <summary>Reads a value below HKEY_LOCAL_MACHINE, or null.</summary>
    public static object? Read(string key, string name) => Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, name, null);

    static string Key(Kind kind, string id) => Devices + (kind == Kind.Mic ? @"Capture\" : @"Render\") + id;

    public static bool Attached(Kind kind, string id, Func<string, string, object?> read)
    {
        // Combined Bluetooth headsets use slot 6 instead of 7. The microphone has one engine per app in slot 5.
        int[] slots = kind == Kind.Mic ? [6, 5] : [7, 6];
        return slots.Any(slot => Same(read(Key(kind, id) + @"\FxProperties", Effects + slot), kind == Kind.Mic ? PreMix : PostMix));
    }

    /// <returns>A text for the user, or null when nothing stands in the way.</returns>
    public static string? Problem(Kind kind, string id, Func<string, string, object?> read)
    {
        string engine = kind == Kind.Mic ? PreMix : PostMix;
        if (read($@"SOFTWARE\Classes\CLSID\{engine}\InprocServer32", "") is not string) return "The audio engine is not installed.";
        if (read(Audio, "DisableProtectedAudioDG") is not 1) return "Windows blocks the audio engine. Reinstall monoeq.";
        if (!Attached(kind, id, read)) return "The audio engine is not active on this device.";
        if (read(Key(kind, id) + @"\FxProperties", EnhancementsOff) is int and not 0)
            return "Audio enhancements are turned off for this device in Windows Settings.";
        if (!Same(read(Key(kind, id) + @"\Properties", EffectPack), DeviceDefault))
            return "Choose \"Device Default Effects\" under Audio enhancements for this device in Windows Settings.";
        return null;
    }

    /// <summary>Recording from a Bluetooth headset switches it to call quality, so its music would suffer.</summary>
    public static bool IsBluetooth(Kind kind, string id, Func<string, string, object?> read) =>
        read(Key(kind, id) + @"\Properties", Enumerator) is string bus && bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);

    static bool Same(object? value, string guid) => value is string text && text.Equals(guid, StringComparison.OrdinalIgnoreCase);
}
