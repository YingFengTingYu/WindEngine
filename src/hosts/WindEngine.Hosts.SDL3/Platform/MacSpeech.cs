using System.Diagnostics;
using System.Globalization;

namespace WindEngine.Hosts.SDL3
{
    // Use the system speech client without requiring the macOS .NET workload.
    internal sealed class MacSpeech : IAccessibilitySpeechVoice
    {
        private const string Say = "/usr/bin/say";
        private AccessibilitySpeechSettings settings;
        private Process speech;
        public bool IsSpeaking => speech is { HasExited: false };

        internal static SpeechPlatform Create()
        {
            if (!File.Exists(Say))
            {
                return SpeechPlatform.Unavailable;
            }

            Lazy<Task<IReadOnlyList<AccessibilityVoice>>> voices = new(LoadVoices);
            return new(static () => true, _ => voices.Value,
                static () => new ThreadedAccessibilityOutput(static () => new MacSpeech()));
        }

        private static async Task<IReadOnlyList<AccessibilityVoice>> LoadVoices()
        {
            ProcessStartInfo info = new(Say) { UseShellExecute = false, RedirectStandardOutput = true, ArgumentList = { "-v", "?" } };
            using Process process = Process.Start(info);
            List<AccessibilityVoice> voices = [];
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                string description = line.Split('#', 2)[0].Trim();
                int separator = description.LastIndexOfAny([' ', '\t']);
                if (separator < 1)
                {
                    continue;
                }

                string name = description[..separator].Trim();
                voices.Add(new(name, name, description[(separator + 1)..].Replace('_', '-')));
            }
            await process.WaitForExitAsync().ConfigureAwait(false);
            return voices;
        }

        public void Configure(AccessibilitySpeechSettings value) => settings = value;

        public void Speak(string text, bool interrupt)
        {
            Stop();
            ProcessStartInfo info = new(Say) { UseShellExecute = false, RedirectStandardInput = true };
            if (!string.IsNullOrEmpty(settings.VoiceId))
            {
                info.ArgumentList.Add("-v");
                info.ArgumentList.Add(settings.VoiceId);
            }
            info.ArgumentList.Add("-r");
            info.ArgumentList.Add(((int)(180 * Math.Pow(2, settings.Rate / 10d))).ToString(CultureInfo.InvariantCulture));
            speech = Process.Start(info);
            using StreamWriter input = speech.StandardInput;
            string volume = (Math.Clamp(settings.Volume, 0, 100) / 100d).ToString(CultureInfo.InvariantCulture);
            input.Write($"[[volm {volume}]]");
            input.Write(text.Replace('[', '［'));
        }

        public void Stop()
        {
            if (speech == null)
            {
                return;
            }

            try
            {
                if (!speech.HasExited)
                {
                    speech.Kill();
                }
            }
            catch (InvalidOperationException) { }
            finally { speech.Dispose(); speech = null; }
        }

        public void Dispose() => Stop();
    }
}
