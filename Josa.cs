using System;
using System.Text.RegularExpressions;

namespace KoreanPatch
{
    /// <summary>
    /// Korean particles depend on the last sound of the word before them, which is unknown when a
    /// template is written. Entries spell out both forms — "{0}(으)로", "{0}이(가)" — and the right
    /// one is chosen once the value is filled in.
    /// </summary>
    internal static class Josa
    {
        private static readonly Regex Marker = new Regex(@"\(으\)로|이\(가\)|을\(를\)|은\(는\)|과\(와\)", RegexOptions.CultureInvariant);

        internal static string Resolve(string text)
        {
            if (text.IndexOf(')') < 0) return text;
            return Marker.Replace(text, m =>
            {
                char last = LastSpoken(text, m.Index);
                if (last == '\0') return m.Value;

                bool rieul;
                bool closed = EndsInConsonant(last, out rieul);
                switch (m.Value[0])
                {
                    case '(': return closed && !rieul ? "으로" : "로";
                    case '이': return closed ? "이" : "가";
                    case '을': return closed ? "을" : "를";
                    case '은': return closed ? "은" : "는";
                    default: return closed ? "과" : "와";
                }
            });
        }

        /// <summary>The last letter or digit before the particle, looking past quotes, brackets and tags.</summary>
        private static char LastSpoken(string text, int end)
        {
            for (int i = end - 1; i >= 0; i--)
            {
                if (text[i] == '\n') break;
                if (text[i] == '>')
                {
                    int open = text.LastIndexOf('<', i);
                    if (open >= 0) { i = open; continue; }
                }
                if (char.IsLetterOrDigit(text[i])) return text[i];
            }
            return '\0';
        }

        private static bool EndsInConsonant(char c, out bool rieul)
        {
            if (c >= 0xAC00 && c <= 0xD7A3)
            {
                int final = (c - 0xAC00) % 28;
                rieul = final == 8;
                return final != 0;
            }
            c = char.ToLowerInvariant(c);
            rieul = "178lr".IndexOf(c) >= 0;
            return rieul || "036mn".IndexOf(c) >= 0;
        }
    }
}
