using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace EarthUnscripted
{
    public enum RaceSpeechPlatform { Unsupported, Mac, Windows, Linux }

    /// <summary>Platform adapters write mono PCM WAVs into the same radio cache.
    /// All spoken text goes through stdin; neither user text nor file paths are
    /// interpolated into an executable script. No network/API credentials.
    /// Windows needs an installed English SAPI voice of the selected gender;
    /// Linux needs eSpeak NG. Missing engines/voices retain subtitles.</summary>
    public static class RaceSpeechBackend
    {
        const string WindowsScript = "$ErrorActionPreference='Stop';[Console]::InputEncoding=[System.Text.UTF8Encoding]::new($false);Add-Type -AssemblyName System.Speech;"
            + "$s=New-Object System.Speech.Synthesis.SpeechSynthesizer;"
            + "$v=@($s.GetInstalledVoices()|Where-Object {$_.Enabled -and $_.VoiceInfo.Gender.ToString() -eq $env:EARTH_SPEECH_GENDER -and $_.VoiceInfo.Culture.TwoLetterISOLanguageName -eq 'en'});"
            + "if($v.Count -eq 0){throw 'Requested English voice is not installed'};"
            + "$s.SelectVoice($v[0].VoiceInfo.Name);"
            + "$f=[System.Speech.AudioFormat.SpeechAudioFormatInfo]::new(24000,[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,[System.Speech.AudioFormat.AudioChannel]::Mono);"
            + "$s.SetOutputToWaveFile($env:EARTH_SPEECH_OUTPUT,$f);$s.Speak([Console]::In.ReadToEnd());$s.Dispose();";
        static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        public static ProcessStartInfo Command(RaceSpeechPlatform platform, RaceRadioVoice gender, string output)
        {
            var info = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardError = true, StandardInputEncoding = Encoding.UTF8 };
            switch (platform)
            {
                case RaceSpeechPlatform.Mac:
                    info.FileName = "/usr/bin/say";
                    info.Arguments = "-v " + Quote(gender == RaceRadioVoice.Male ? "Daniel" : "Samantha")
                        + " -r 165 --file-format=WAVE --data-format=LEI16@24000 -o " + Quote(output) + " -f -";
                    break;
                case RaceSpeechPlatform.Windows:
                    info.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
                    info.Arguments = "-NoProfile -NonInteractive -Command " + Quote(WindowsScript);
                    info.EnvironmentVariables["EARTH_SPEECH_OUTPUT"] = output;
                    info.EnvironmentVariables["EARTH_SPEECH_GENDER"] = gender.ToString();
                    break;
                case RaceSpeechPlatform.Linux:
                    info.FileName = "espeak-ng";
                    info.Arguments = "-v " + (gender == RaceRadioVoice.Male ? "en-gb+m3" : "en-gb+f3") + " -s 165 -w " + Quote(output) + " --stdin";
                    break;
                default: throw new PlatformNotSupportedException("Speech adapter unavailable");
            }
            return info;
        }
    }
}
