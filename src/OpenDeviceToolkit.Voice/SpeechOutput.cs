using System.Diagnostics;
using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Voice;

/// <summary>
/// Optional spoken replies. Uses whatever the OS already has (spd-say/espeak-ng
/// on Linux, SAPI through PowerShell on Windows) and silently reports when no
/// engine exists, because voice output must never block the actual work.
/// </summary>
public static class SpeechOutput
{
    public sealed record SpeakResult(bool Spoken, string Message);

    public static SpeakResult Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new SpeakResult(false, "Nothing to say.");

        try
        {
            if (OperatingSystem.IsLinux())
            {
                if (Run("spd-say", $"-w -t \"{Escape(text)}\"")) return new SpeakResult(true, "spd-say");
                if (Run("espeak-ng", $"-s 160 \"{Escape(text)}\"")) return new SpeakResult(true, "espeak-ng");
                if (Run("espeak", $"-s 160 \"{Escape(text)}\"")) return new SpeakResult(true, "espeak");
                return new SpeakResult(false, "No speech output engine (install espeak-ng or speech-dispatcher).");
            }

            if (OperatingSystem.IsWindows())
            {
                var script = "Add-Type -AssemblyName System.Speech; " +
                             "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
                             $"$s.Speak([System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String('{ToBase64(text)}')))";
                if (Run("powershell", $"-NoProfile -NonInteractive -Command \"{script}\""))
                    return new SpeakResult(true, "Windows SAPI");
                return new SpeakResult(false, "Windows speech output is unavailable in this session.");
            }

            return new SpeakResult(false, $"No speech output engine known for {PlatformPaths.PlatformName}.");
        }
        catch (Exception ex)
        {
            return new SpeakResult(false, ex.Message);
        }
    }

    private static string Escape(string text) => text.Replace("\"", "'").Replace("\n", " ");
    private static string ToBase64(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));

    private static bool Run(string fileName, string arguments)
    {
        try
        {
            var info = new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            };
            using var process = Process.Start(info);
            if (process is null) return false;
            process.WaitForExit(15000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
