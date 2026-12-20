using System;
using System.Collections.Generic;
using System.Linq;

namespace WindEngine
{
    /// <summary>按游戏语言筛选平台语音；语言缺失的条目不混入选择列表。</summary>
    public static class AccessibilityVoiceCatalog
    {
        public static bool MatchesLanguage(string? voiceLanguages, string language)
        {
            string requested = Normalize(language);
            if (requested.Length == 0)
            {
                return false;
            }

            foreach (string item in (voiceLanguages ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Normalize(item);
                if (candidate == requested)
                {
                    return true;
                }

                if (requested is "zh-cn" or "zh-tw")
                {
                    // 不把粤语等其他中文语种混作普通话；未指定地区的普通话适用于两种中文界面。
                    if (candidate is "zh" or "cmn")
                    {
                        return true;
                    }

                    if (requested == "zh-cn" && (candidate is "zh-sg" or "cmn-cn" || HasPrefix(candidate, "zh-hans")))
                    {
                        return true;
                    }

                    if (requested == "zh-tw" && (candidate == "cmn-tw" || HasPrefix(candidate, "zh-hant")))
                    {
                        return true;
                    }
                }
                else if (candidate.Split('-')[0] == requested.Split('-')[0])
                {
                    return true;
                }
            }

            return false;
        }

        public static string ResolveVoiceId(IEnumerable<AccessibilityVoice> voices, string language, string preferredVoiceId)
        {
            foreach (AccessibilityVoice voice in voices)
            {
                if (string.Equals(voice.Id, preferredVoiceId, StringComparison.OrdinalIgnoreCase) && MatchesLanguage(voice.Language, language))
                {
                    return voice.Id;
                }
            }

            return string.Empty;
        }

        public static IReadOnlyList<AccessibilityVoice> ForLanguage(IEnumerable<AccessibilityVoice> voices, string language, string preferredVoiceId = "")
        {
            List<AccessibilityVoice> result = new();
            HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
            foreach (AccessibilityVoice voice in voices)
            {
                if (!MatchesLanguage(voice.Language, language) || !ids.Add(voice.Id))
                {
                    continue;
                }

                // 仅合并平台明确提供音质等级的同名、同地区版本；不合并第三方引擎的同名角色。
                int existing = voice.Quality > 0 ? result.FindIndex(item => item.Quality > 0 && string.Equals(item.Name, voice.Name, StringComparison.OrdinalIgnoreCase) && Normalize(item.Language) == Normalize(voice.Language)) : -1;
                if (existing >= 0)
                {
                    AccessibilityVoice previous = result[existing];
                    if (string.Equals(voice.Id, preferredVoiceId, StringComparison.OrdinalIgnoreCase) || !string.Equals(previous.Id, preferredVoiceId, StringComparison.OrdinalIgnoreCase) && voice.Quality > previous.Quality)
                    {
                        result[existing] = voice;
                    }
                }
                else
                {
                    result.Add(voice);
                }
            }

            result.Sort((left, right) =>
            {
                int name = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
                if (name != 0)
                {
                    return name;
                }

                int locale = StringComparer.OrdinalIgnoreCase.Compare(left.Language, right.Language);
                return locale != 0 ? locale : StringComparer.OrdinalIgnoreCase.Compare(left.Id, right.Id);
            });
            foreach (IGrouping<string, AccessibilityVoice> group in result.ToArray().GroupBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (group.Count() < 2)
                {
                    continue;
                }

                foreach (AccessibilityVoice voice in group)
                {
                    int index = result.FindIndex(item => item.Id == voice.Id);
                    result[index] = voice with
                    {
                        Name = $"{voice.Name} ({voice.Language})"
                    };
                }
            }

            return result;
        }

        private static string Normalize(string language) => (language ?? string.Empty).Trim().Replace('_', '-').ToLowerInvariant();
        private static bool HasPrefix(string value, string prefix) => value == prefix || value.StartsWith(prefix + "-", StringComparison.Ordinal);
    }
}
