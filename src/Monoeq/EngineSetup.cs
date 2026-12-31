using System.Diagnostics;

namespace Monoeq;

/// <summary>Runs install.ps1, which ships beside the program, with administrator rights.</summary>
static class EngineSetup
{
    static string Script => Path.Combine(AppContext.BaseDirectory, "install.ps1");
    static string Messages => Path.Combine(AppContext.BaseDirectory, "setup-messages.txt");

    /// <summary>False for a build that was not installed by the setup program.</summary>
    public static bool Available => File.Exists(Script);

    /// <summary>Attaches the engine to these devices and to no others. Restarts Windows audio.</summary>
    /// <returns>What went wrong, for the user, or an empty text.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">Windows did not start it, for example because the user said no.</exception>
    public static async Task<string> Run(string? headset, string? mic)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), Arguments(Script, headset, mic))
        { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        string text = File.Exists(Messages) ? File.ReadAllText(Messages).Trim() : "";
        return process.ExitCode != 0 && text.Length == 0 ? "The setup did not finish." : text;
    }

    /// <exception cref="FormatException">An id is not a plain "{...}". They come from config.txt, which any user can edit.</exception>
    internal static string Arguments(string script, string? headset, string? mic) =>
        $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\""
        + (headset == null ? "" : $" -Headset {Guid.ParseExact(headset, "B"):B}") + (mic == null ? "" : $" -Mic {Guid.ParseExact(mic, "B"):B}");
}
