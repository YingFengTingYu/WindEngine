using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;

namespace WindEngine.Hosts.SDL3
{
    internal interface IWindowsSpeechVoice : IAccessibilitySpeechVoice { }

    /// <summary>Windows 系统语音输出。SAPI 与 OneCore 对象由同一后台线程拥有。</summary>
    internal sealed class WindowsAccessibilityOutput : ThreadedAccessibilityOutput
    {
        private static readonly Lazy<bool> support = new(ProbeSupport);
        internal static bool IsSupported => support.Value;

        private static bool ProbeSupport()
        {
            if (!OperatingSystem.IsWindows()) { return false; }
            try
            {
                using Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(
                    @"CLSID\{96749377-3391-11D2-9EE3-00C04F797396}\InprocServer32");
                return key != null;
            }
            catch { return false; }
        }

        internal WindowsAccessibilityOutput(Func<IWindowsSpeechVoice> createVoice = null)
            : base(createVoice ?? (() => new WindowsSpeechVoice())) { }

        internal static IReadOnlyList<AccessibilityVoice> GetInstalledVoices(string preferredVoiceId = "") =>
            SapiVoice.GetInstalledVoices(preferredVoiceId);

        internal readonly record struct VoiceRegistration(AccessibilityVoice Voice, string Engine, string DataPath);

        internal static IReadOnlyList<AccessibilityVoice> MergeVoiceRegistrations(
            IEnumerable<VoiceRegistration> registrations, string preferredVoiceId)
        {
            List<AccessibilityVoice> voices = new();
            HashSet<string> tokenIds = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> microsoftVoices = new(StringComparer.OrdinalIgnoreCase);
            foreach (VoiceRegistration registration in registrations)
            {
                AccessibilityVoice voice = registration.Voice;
                if (!tokenIds.Add(voice.Id)) { continue; }
                // 微软桌面与 OneCore 常为同一语音的两个注册入口；康康和瑶瑶虽共用数据文件，名称不同。
                if (voice.Name.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(registration.Engine) && !string.IsNullOrEmpty(registration.DataPath))
                {
                    string identity = voice.Name + "\0" + voice.Language + "\0" + registration.Engine + "\0" + registration.DataPath;
                    if (microsoftVoices.TryGetValue(identity, out int existing))
                    {
                        if (string.Equals(voice.Id, preferredVoiceId, StringComparison.OrdinalIgnoreCase))
                        {
                            voices[existing] = voice;
                        }
                        continue;
                    }
                    microsoftVoices.Add(identity, voices.Count);
                }
                voices.Add(voice);
            }
            voices.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));
            return voices.ToArray();
        }

        internal static unsafe string ParseVoiceLanguages(string languageIds)
        {
            const int LocaleNameMaxLength = 85;
            const uint LocaleAllowNeutralNames = 0x08000000;
            char* localeName = stackalloc char[LocaleNameMaxLength];
            List<string> languages = new();
            foreach (string value in (languageIds ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!uint.TryParse(value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lcid)) { continue; }
                int length = LCIDToLocaleName(lcid, localeName, LocaleNameMaxLength, LocaleAllowNeutralNames);
                if (length <= 1) { continue; }
                string language = new(localeName, 0, length - 1);
                if (!languages.Contains(language)) { languages.Add(language); }
            }
            return string.Join(';', languages);
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern unsafe int LCIDToLocaleName(uint locale, char* name, int length, uint flags);

        internal static string GetVoiceDisplayName(string name)
        {
            string displayName = (name ?? string.Empty).Trim();
            if (displayName.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase))
            {
                int details = displayName.IndexOf(" - ", StringComparison.Ordinal);
                if (details >= 0) { displayName = displayName.Substring(0, details); }
                const string desktop = " Desktop";
                if (displayName.EndsWith(desktop, StringComparison.OrdinalIgnoreCase))
                {
                    displayName = displayName.Substring(0, displayName.Length - desktop.Length);
                }
            }
            return displayName;
        }

        private sealed class WindowsSpeechVoice : IWindowsSpeechVoice
        {
            private readonly SapiVoice sapi = new();
            private WindowsOneCoreSpeech oneCore;
            private AccessibilitySpeechSettings? previous;
            private bool useOneCore;

            public bool IsSpeaking => NeedsUpdate || sapi.IsSpeaking;
            public bool NeedsUpdate => oneCore?.HasPendingSynthesis == true;

            public void Configure(AccessibilitySpeechSettings settings)
            {
                if (previous == settings) { return; }
                if (previous?.VoiceId != settings.VoiceId)
                {
                    Stop();
                    useOneCore = false;
                    if (WindowsOneCoreSpeech.IsVoiceId(settings.VoiceId) && WindowsOneCoreSpeech.IsSupported)
                    {
                        oneCore ??= new WindowsOneCoreSpeech();
                        useOneCore = oneCore.SelectVoice(settings.VoiceId);
                    }
                }
                if (useOneCore) { sapi.ConfigurePlayback(settings.Volume); }
                else { sapi.Configure(settings with { VoiceId = WindowsOneCoreSpeech.IsVoiceId(settings.VoiceId) ? string.Empty : settings.VoiceId }); }
                previous = settings;
            }

            public void Speak(string text, bool interrupt)
            {
                if (useOneCore)
                {
                    if (interrupt) { Stop(); }
                    oneCore.Start(text, previous?.Rate ?? 0);
                }
                else { sapi.Speak(text, interrupt); }
            }

            public void Update()
            {
                byte[] wave = oneCore?.TakeCompletedAudio();
                if (wave != null) { sapi.SpeakWave(wave); }
            }

            public void Stop() { oneCore?.Cancel(); sapi.Stop(); }
            public void Dispose()
            {
                try { oneCore?.Dispose(); }
                finally { sapi.Dispose(); }
            }
        }

        // 按 Windows SDK sapi.h 的 ISpVoice vtable 调用，不依赖动态 COM、反射或 System.Speech，兼容 NativeAOT。
        private sealed unsafe class SapiVoice : IWindowsSpeechVoice
        {
            private static readonly string[] VoiceCategories =
            [
                "HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Speech\\Voices",
            "HKEY_CURRENT_USER\\SOFTWARE\\Microsoft\\Speech\\Voices",
            "HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Speech_OneCore\\Voices",
            "HKEY_CURRENT_USER\\SOFTWARE\\Microsoft\\Speech_OneCore\\Voices"
            ];
            private nint voice;
            private nint defaultVoice;
            private bool initialized;
            private AccessibilitySpeechSettings? previousSettings;

            public bool IsSpeaking => voice != 0 &&
                ((delegate* unmanaged[Stdcall]<nint, uint, int>)(*(nint**)voice)[32])(voice, 0) == 1;

            internal SapiVoice()
            {
                Check(CoInitializeEx(0, 0));
                initialized = true;
                Guid classId = new("96749377-3391-11D2-9EE3-00C04F797396");
                Guid interfaceId = new("6C44DF74-72B9-4992-A1EC-EF996E0422D4");
                int result = CoCreateInstance(in classId, 0, 1, in interfaceId, out voice);
                if (result < 0)
                {
                    Dispose();
                    Check(result);
                }
                nint token = 0;
                ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)voice)[19])(voice, &token);
                defaultVoice = token;
            }

            public void Configure(AccessibilitySpeechSettings settings)
            {
                if (previousSettings == settings) { return; }
                nint* table = *(nint**)voice;
                if (previousSettings?.Language != settings.Language || previousSettings?.VoiceId != settings.VoiceId)
                {
                    SelectLanguage(settings.Language, settings.VoiceId);
                }
                Check(((delegate* unmanaged[Stdcall]<nint, int, int>)table[28])(voice, settings.Rate));
                Check(((delegate* unmanaged[Stdcall]<nint, ushort, int>)table[30])(voice, (ushort)settings.Volume));
                previousSettings = settings;
            }

            internal void ConfigurePlayback(int volume)
            {
                // OneCore 已经合成出 PCM；播放阶段不再选择另一个 TTS 引擎或二次调整语速。
                nint* table = *(nint**)voice;
                Check(((delegate* unmanaged[Stdcall]<nint, int, int>)table[28])(voice, 0));
                Check(((delegate* unmanaged[Stdcall]<nint, ushort, int>)table[30])(voice, (ushort)volume));
                previousSettings = null;
            }

            private void SelectLanguage(string language, string voiceId)
            {
                // 仅枚举已安装的 SAPI 语音；没有匹配项时保留系统默认语音，不下载语音包。
                string filter = language switch
                {
                    "zh-CN" => "Language=804",
                    "zh-TW" => "Language=404",
                    "es" => "Language=C0A",
                    _ => "Language=409"
                };
                nint token = string.IsNullOrEmpty(voiceId) ? 0 : FindVoice(null, voiceId);
                if (token == 0) { token = FindVoice(filter); }
                if (token == 0 && language == "zh-TW") { token = FindVoice("Language=804"); }
                if (token == 0 && language == "es") { token = FindVoice("Language=40A"); }
                try
                {
                    nint selected = token != 0 ? token : defaultVoice;
                    if (selected != 0)
                    {
                        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)voice)[18])(voice, selected));
                    }
                }
                finally { Release(token); }
            }

            internal static IReadOnlyList<AccessibilityVoice> GetInstalledVoices(string preferredVoiceId)
            {
                Check(CoInitializeEx(0, 0));
                try
                {
                    List<VoiceRegistration> voices = new();
                    Dictionary<string, AccessibilityVoice> modern = new(StringComparer.OrdinalIgnoreCase);
                    foreach (AccessibilityVoice voice in WindowsOneCoreSpeech.GetInstalledVoices()) { modern[voice.Id] = voice; }
                    VisitVoices(null, token =>
                    {
                        string id = ReadTokenString(token, true);
                        if (!string.IsNullOrEmpty(id))
                        {
                            if (WindowsOneCoreSpeech.IsVoiceId(id) && !modern.ContainsKey(id)) { return true; }
                            string name = ReadTokenString(token, false);
                            AccessibilityVoice voice = modern.TryGetValue(id, out AccessibilityVoice systemVoice) ? systemVoice :
                                new(id, GetVoiceDisplayName(string.IsNullOrWhiteSpace(name) ? id.Substring(id.LastIndexOf('\\') + 1) : name), ReadTokenLanguages(token));
                            voices.Add(new(voice,
                                ReadTokenString(token, false, "CLSID"), ReadTokenString(token, false, "VoicePath")));
                        }
                        return true;
                    });
                    foreach (AccessibilityVoice voice in modern.Values)
                    {
                        if (!voices.Exists(registration => string.Equals(registration.Voice.Id, voice.Id, StringComparison.OrdinalIgnoreCase)))
                        {
                            voices.Add(new(voice, null, null));
                        }
                    }
                    return MergeVoiceRegistrations(voices, preferredVoiceId);
                }
                finally { CoUninitialize(); }
            }

            private static string ReadTokenLanguages(nint token)
            {
                nint attributes = 0;
                try
                {
                    fixed (char* key = "Attributes")
                    {
                        // ISpDataKey.OpenKey 只读打开属性，Language 为分号分隔的十六进制 LCID。
                        int result = ((delegate* unmanaged[Stdcall]<nint, char*, nint*, int>)(*(nint**)token)[9])(token, key, &attributes);
                        return result < 0 || attributes == 0 ? string.Empty : ParseVoiceLanguages(ReadTokenString(attributes, false, "Language"));
                    }
                }
                finally { Release(attributes); }
            }

            private static string ReadTokenString(nint token, bool readId, string valueName = null)
            {
                nint text = 0;
                try
                {
                    nint* table = *(nint**)token;
                    fixed (char* name = valueName)
                    {
                        int result = readId
                            ? ((delegate* unmanaged[Stdcall]<nint, nint*, int>)table[16])(token, &text)
                            : ((delegate* unmanaged[Stdcall]<nint, char*, nint*, int>)table[6])(token, name, &text);
                        return result < 0 || text == 0 ? null : Marshal.PtrToStringUni(text);
                    }
                }
                finally { if (text != 0) { Marshal.FreeCoTaskMem(text); } }
            }

            private static nint FindVoice(string filter, string voiceId = null)
            {
                nint selected = 0;
                VisitVoices(filter, token =>
                {
                    if (voiceId != null && !string.Equals(ReadTokenString(token, true), voiceId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)token)[1])(token);
                    selected = token;
                    return false;
                }, includeOneCore: false);
                return selected;
            }

            // visitor 只在当前 COM 线程借用 token；需要保留时必须先 AddRef。
            private static void VisitVoices(string filter, Func<nint, bool> visitor, bool includeOneCore = true)
            {
                foreach (string categoryId in VoiceCategories)
                {
                    if (!includeOneCore && WindowsOneCoreSpeech.IsVoiceId(categoryId)) { continue; }
                    if (!VisitVoiceCategory(categoryId, filter, visitor)) { return; }
                }
            }

            private static bool VisitVoiceCategory(string categoryId, string filter, Func<nint, bool> visitor)
            {
                Guid classId = new("A910187F-0C7A-45AC-92CC-59EDAFB77B53");
                Guid interfaceId = new("2D3D3845-39AF-4850-BBF9-40B49780011D");
                nint category = 0;
                nint enumerator = 0;
                try
                {
                    if (CoCreateInstance(in classId, 0, 1, in interfaceId, out category) < 0) { return true; }
                    fixed (char* id = categoryId)
                    {
                        // 旧系统没有 OneCore 目录时直接跳过，不创建或改写系统注册表。
                        if (((delegate* unmanaged[Stdcall]<nint, char*, int, int>)(*(nint**)category)[15])(category, id, 0) < 0) { return true; }
                    }
                    fixed (char* attributes = filter)
                    {
                        if (((delegate* unmanaged[Stdcall]<nint, char*, char*, nint*, int>)(*(nint**)category)[18])(
                            category, attributes, null, &enumerator) < 0 || enumerator == 0) { return true; }
                    }
                    while (true)
                    {
                        nint token = 0;
                        uint fetched = 0;
                        try
                        {
                            int result = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)(*(nint**)enumerator)[3])(
                                enumerator, 1, &token, &fetched);
                            if (result < 0 || fetched != 1 || token == 0) { return true; }
                            if (!visitor(token)) { return false; }
                        }
                        finally { Release(token); }
                    }
                }
                finally
                {
                    Release(enumerator);
                    Release(category);
                }
            }

            private static void Release(nint instance)
            {
                if (instance != 0) { ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)instance)[2])(instance); }
            }

            public void Speak(string text, bool interrupt)
            {
                // SPF_ASYNC | SPF_IS_NOT_XML，打断时追加 SPF_PURGEBEFORESPEAK。
                uint flags = 1u | 16u | (interrupt ? 2u : 0u);
                fixed (char* characters = text)
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, char*, uint, uint*, int>)(*(nint**)voice)[20])(
                        voice, characters, flags, null));
                }
            }

            internal void SpeakWave(byte[] wave)
            {
                // 复用共享 WAV 解码器；只把解码后的 PCM 交给 SAPI 的异步播放队列。
                Pcm16SoundBuffer pcm = WavPcmDecoder.Decode(wave, new AudioFormat(24000, 2));
                if (pcm == null) { throw new InvalidDataException("Invalid OneCore speech audio."); }
                nint memory = 0;
                nint stream = 0;
                try
                {
                    Check(CreateStreamOnHGlobal(0, 1, out memory));
                    uint size = checked((uint)pcm.Samples.Length * sizeof(short));
                    uint written = 0;
                    fixed (short* samples = pcm.Samples)
                    {
                        Check(((delegate* unmanaged[Stdcall]<nint, short*, uint, uint*, int>)(*(nint**)memory)[4])(memory, samples, size, &written));
                    }
                    if (written != size) { throw new IOException("Incomplete speech audio stream."); }
                    Check(((delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)(*(nint**)memory)[5])(memory, 0, 0, null));
                    Guid classId = new("715D9C59-4442-11D2-9605-00C04F8EE628");
                    Guid interfaceId = new("12E3CCA9-7518-44C5-A5E7-BA5A79CB929E");
                    Check(CoCreateInstance(in classId, 0, 1, in interfaceId, out stream));
                    Guid formatId = new("C31ADBAE-527F-4FF5-A230-F62BB61FF70C");
                    WaveFormat format = new() { Tag = 1, Channels = 2, SampleRate = 24000, BytesPerSecond = 96000, BlockAlign = 4, BitsPerSample = 16 };
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, WaveFormat*, int>)(*(nint**)stream)[15])(stream, memory, &formatId, &format));
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint*, int>)(*(nint**)voice)[21])(voice, stream, 3, null));
                }
                finally { Release(stream); Release(memory); }
            }

            [StructLayout(LayoutKind.Sequential, Pack = 2)]
            private struct WaveFormat
            {
                internal ushort Tag;
                internal ushort Channels;
                internal uint SampleRate;
                internal uint BytesPerSecond;
                internal ushort BlockAlign;
                internal ushort BitsPerSample;
                internal ushort ExtraSize;
            }

            public void Stop()
            {
                if (voice != 0) { Speak(string.Empty, true); }
            }

            public void Dispose()
            {
                if (voice != 0)
                {
                    Release(voice);
                    voice = 0;
                }
                Release(defaultVoice);
                defaultVoice = 0;
                if (initialized)
                {
                    CoUninitialize();
                    initialized = false;
                }
            }

            private static void Check(int result)
            {
                if (result < 0) { throw new COMException("SAPI operation failed.", result); }
            }

            [DllImport("ole32.dll", ExactSpelling = true)]
            private static extern int CoInitializeEx(nint reserved, uint coInit);
            [DllImport("ole32.dll", ExactSpelling = true)]
            private static extern void CoUninitialize();
            [DllImport("ole32.dll", ExactSpelling = true)]
            private static extern int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint result);
            [DllImport("ole32.dll", ExactSpelling = true)]
            private static extern int CreateStreamOnHGlobal(nint memory, int deleteOnRelease, out nint stream);
        }
    }
}
