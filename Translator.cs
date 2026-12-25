using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace KoreanPatch
{
    /// <summary>
    /// Pure string-in, string-out translation. Knows nothing about Unity, so it can be tested
    /// without the game.
    ///
    /// Input is always the game's original text: the display hooks never write a translation
    /// back into a component, so there is no translated text to recognise and skip.
    /// </summary>
    internal static class Translator
    {
        private const int MaxCacheEntries = 8192;
        private const int MaxMissing = 10000;
        private const int MaxDepth = 4;

        private static readonly Dictionary<string, string> entries = new Dictionary<string, string>();
        private static readonly List<Template> templates = new List<Template>();

        private static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> formatCache = new Dictionary<string, string>();
        private static readonly HashSet<string> missing = new HashSet<string>();

        // Entries for one place in the UI: "@IRToggleText|IR" applies only to text on, or under, a
        // GameObject called IRToggleText.
        private static readonly Dictionary<string, Dictionary<string, string>> scoped = new Dictionary<string, Dictionary<string, string>>();
        private static readonly Dictionary<string, Scope> scopes = new Dictionary<string, Scope>();
        private static Scope active;

        /// <summary>Changes on every load, so callers know when a Scope they hold is out of date.</summary>
        internal static int Generation { get; private set; }
        internal static bool HasScopes { get { return scoped.Count > 0; } }

        /// <summary>The scoped entries that apply to one component, innermost object first.</summary>
        internal sealed class Scope
        {
            internal readonly List<Dictionary<string, string>> Entries = new List<Dictionary<string, string>>();
            internal readonly Dictionary<string, string> Cache = new Dictionary<string, string>();
        }

        internal static int Count { get { return entries.Count; } }
        internal static int TemplateCount { get { return templates.Count; } }
        internal static int MissingCount { get { return missing.Count; } }
        internal static IEnumerable<string> Values
        {
            get
            {
                foreach (string value in entries.Values) yield return value;
                foreach (var map in scoped.Values)
                    foreach (string value in map.Values) yield return value;
            }
        }

        internal static List<string> GetMissing()
        {
            var list = new List<string>(missing);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        #region Loading

        internal static void Load(string json)
        {
            entries.Clear();
            templates.Clear();
            cache.Clear();
            formatCache.Clear();
            missing.Clear();
            scoped.Clear();
            scopes.Clear();
            Generation++;

            ParseSimpleJson(json);
            // The most specific template wins.
            templates.Sort((a, b) => b.LiteralLength.CompareTo(a.LiteralLength));
        }

        /// <summary>
        /// Language files are JSON plus whole-line // comments, and some values contain raw line
        /// breaks, so a strict JSON parser rejects them.
        /// </summary>
        private static void ParseSimpleJson(string json)
        {
            var clean = new List<string>();
            foreach (var line in json.Split('\n'))
                if (!line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    clean.Add(line);
            json = string.Join("\n", clean.ToArray());

            int i = json.IndexOf('{') + 1;
            while (i < json.Length)
            {
                while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
                if (i >= json.Length || json[i] == '}') break;

                string key = ReadJsonString(json, ref i);
                if (key == null) break;

                while (i < json.Length && json[i] != ':') i++;
                i++;

                string value = ReadJsonString(json, ref i);
                if (value == null) break;

                // An empty value is an entry nobody has translated yet, not a request to blank the text.
                string trimmedKey = NormalizeNewlines(key).Trim();
                if (trimmedKey.Length > 0 && value.Length > 0)
                    AddEntry(trimmedKey, value);

                while (i < json.Length && (char.IsWhiteSpace(json[i]) || json[i] == ',')) i++;
            }
        }

        private static void AddEntry(string key, string value)
        {
            int bar = key[0] == '@' ? key.IndexOf('|') : -1;
            if (bar > 1 && bar < key.Length - 1)
            {
                string name = key.Substring(1, bar - 1);
                Dictionary<string, string> map;
                if (!scoped.TryGetValue(name, out map)) scoped[name] = map = new Dictionary<string, string>();
                map[key.Substring(bar + 1)] = value;
                return;
            }

            // "{0#}" only matters to the template; SetText("{0} found", n) looks the plain form up.
            string plain = Template.PlainKey(key);
            entries[plain] = value;
            if (plain.IndexOf('{') >= 0) templates.RemoveAll(t => t.Key == plain);
            var template = Template.TryCreate(key, plain, value);
            if (template != null) templates.Add(template);
        }

        private static string ReadJsonString(string json, ref int i)
        {
            while (i < json.Length && json[i] != '"') i++;
            if (i >= json.Length) return null;
            i++;

            var sb = new StringBuilder();
            while (i < json.Length && json[i] != '"')
            {
                if (json[i] == '\\' && i + 1 < json.Length)
                {
                    i++;
                    switch (json[i])
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 < json.Length)
                            {
                                sb.Append((char)Convert.ToInt32(json.Substring(i + 1, 4), 16));
                                i += 4;
                            }
                            break;
                        default: sb.Append(json[i]); break;
                    }
                }
                else
                {
                    sb.Append(json[i]);
                }
                i++;
            }
            if (i < json.Length) i++;
            return sb.ToString();
        }

        #endregion

        #region Public lookups

        /// <summary>
        /// The scope for a component, given its own object name and its parents' names outwards.
        /// Null when no scoped entry applies.
        /// </summary>
        internal static Scope FindScope(IEnumerable<string> objectNames)
        {
            string id = null;
            foreach (string raw in objectNames)
            {
                string name = raw.EndsWith("(Clone)", StringComparison.Ordinal) ? raw.Substring(0, raw.Length - 7) : raw;
                if (scoped.ContainsKey(name)) id = id == null ? name : id + "\n" + name;
            }
            if (id == null) return null;

            Scope scope;
            if (!scopes.TryGetValue(id, out scope))
            {
                scopes[id] = scope = new Scope();
                foreach (string name in id.Split('\n')) scope.Entries.Add(scoped[name]);
            }
            return scope;
        }

        internal static string Translate(string text, Scope scope)
        {
            if (scope == null) return Translate(text);
            if (string.IsNullOrEmpty(text)) return text;

            string result;
            if (scope.Cache.TryGetValue(text, out result)) return result;

            active = scope;
            try { result = TranslateUncached(text) ?? text; }
            finally { active = null; }
            Store(scope.Cache, text, result);
            return result;
        }

        /// <summary>Translate display text. Returns the same instance when there is nothing to do.</summary>
        internal static string Translate(string text)
        {
            if (string.IsNullOrEmpty(text) || entries.Count == 0) return text;

            string result;
            if (cache.TryGetValue(text, out result)) return result;

            result = TranslateUncached(text) ?? text;
            Store(cache, text, result);
            return result;
        }

        private static readonly Regex Placeholder = new Regex(@"\{(\d)(:[^{}]*)?\}", RegexOptions.CultureInvariant);

        /// <summary>
        /// Translate a TMP number format such as "NOZZLE {0:1}°". Entries are written without the
        /// precision part ("NOZZLE {0}°"); it is put back into the translation here.
        /// </summary>
        internal static string TranslateFormat(string format)
        {
            if (string.IsNullOrEmpty(format) || entries.Count == 0) return format;

            string result;
            if (formatCache.TryGetValue(format, out result)) return result;

            var specs = new string[10];
            string plain = Placeholder.Replace(format, m =>
            {
                int n = m.Groups[1].Value[0] - '0';
                specs[n] = m.Groups[2].Value;
                return "{" + n + "}";
            });

            result = TranslateUncached(plain);
            result = result == null
                ? format
                : Placeholder.Replace(result, m =>
                {
                    int n = m.Groups[1].Value[0] - '0';
                    return "{" + n + specs[n] + "}";
                });

            Store(formatCache, format, result);
            return result;
        }

        private static void Store(Dictionary<string, string> target, string key, string value)
        {
            // Live readouts produce an endless stream of distinct strings.
            if (target.Count >= MaxCacheEntries) target.Clear();
            target[key] = value;
        }

        #endregion

        #region Matching

        private static string TranslateUncached(string text)
        {
            // TMP_InputField always appends a zero-width space to what the player typed. Changing
            // that text would put the caret in the wrong place.
            if (text[text.Length - 1] == '\u200b') return null;
            if (!HasLetter(text)) return null;

            int start = 0, end = text.Length;
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
            if (start == end) return null;

            string core = NormalizeNewlines(text.Substring(start, end - start));
            string translated = Lookup(core, 0);
            if (translated == null)
            {
                RecordMissing(core);
                return null;
            }
            return text.Substring(0, start) + translated + text.Substring(end);
        }

        /// <summary>Null means "no entry". An entry that maps to itself returns the same text.</summary>
        private static string Lookup(string text, int depth)
        {
            string value = Exact(text);
            if (value != null) return value;
            if (depth >= MaxDepth) return null;

            // "Taxi to Runway 32 1.2km" — map and HUD markers append a distance to any label.
            var distance = TrailingDistance.Match(text);
            if (distance.Success && (value = Lookup(distance.Groups[1].Value, depth + 1)) != null)
                return value + distance.Groups[2].Value;

            foreach (var template in templates)
            {
                value = template.Apply(text);
                if (value != null) return value;
            }

            return MatchPattern(text)
                ?? MatchInsideTags(text, depth)
                ?? MatchLines(text, depth);
        }

        private static readonly Regex TrailingDistance = new Regex(
            @"^([^\n]*[^\s:\n])( [\d.,]+(?:km|m|nmi|nm|ft|yd))$", RegexOptions.CultureInvariant);

        private static string Exact(string text)
        {
            string value;
            if (active != null)
                foreach (var map in active.Entries)
                    if (map.TryGetValue(text, out value)) return value;
            return entries.TryGetValue(text, out value) ? value : null;
        }

        /// <summary>A name that may itself carry a count or suffix: "Runway 32", "AGM-48 x2".</summary>
        private static string Part(string text)
        {
            return Exact(text) ?? MatchPattern(text);
        }

        /// <summary>Text built from a fixed word and a runtime value, so one entry covers them all.</summary>
        private static string MatchPattern(string text)
        {
            if (text.Length < 2 || text.IndexOf('\n') >= 0) return null;
            string hit;

            // "^Unit name" — a unit carried by another
            if (text[0] == '^') return (hit = Part(text.Substring(1))) == null ? null : "^" + hit;

            // "Weapon name x4"
            var count = TrailingCount.Match(text);
            if (count.Success && (hit = Part(count.Groups[1].Value)) != null) return hit + count.Groups[2].Value;

            // "Word (N)" / "Word [N]"
            if (text[text.Length - 1] == ')' || text[text.Length - 1] == ']')
            {
                int open = text.LastIndexOf(text[text.Length - 1] == ')' ? " (" : " [", StringComparison.Ordinal);
                if (open > 0 && (hit = Part(text.Substring(0, open))) != null)
                    return hit + text.Substring(open);
            }

            // "01. Mission name"
            int dot = text.IndexOf(". ", StringComparison.Ordinal);
            if (dot >= 1 && dot <= 3 && (hit = Exact(text.Substring(dot + 2))) != null)
                return text.Substring(0, dot + 2) + hit;

            int dash = text.IndexOf(" - ", StringComparison.Ordinal);

            // "Tutorial N - Description"
            if (dash > 9 && text.StartsWith("Tutorial ", StringComparison.Ordinal))
            {
                string description = text.Substring(dash + 3);
                return (Exact("Tutorial") ?? "Tutorial") + text.Substring(8, dash - 8) + " - "
                    + (Exact(description) ?? description);
            }

            // "Free Flight - Map name"
            if (dash > 0 && (hit = Exact(text.Substring(0, dash))) != null)
            {
                string after = text.Substring(dash + 3);
                return hit + " - " + (Exact(after) ?? after);
            }

            // "PALA Unit name ($45.9m)"
            foreach (var faction in Factions)
            {
                if (!text.StartsWith(faction, StringComparison.Ordinal)) continue;
                string rest = text.Substring(faction.Length);
                int price = rest.LastIndexOf(" ($", StringComparison.Ordinal);
                if (price > 0 && rest[rest.Length - 1] == ')' && (hit = Exact(rest.Substring(0, price))) != null)
                    return faction + hit + rest.Substring(price);
                if ((hit = Exact(rest)) != null) return faction + hit;
            }

            // "Buy Aircraft name"
            if (text.StartsWith("Buy ", StringComparison.Ordinal) && (hit = Exact("Buy")) != null)
            {
                string item = text.Substring(4);
                return hit + " " + (Exact(item) ?? item);
            }

            // "Label: value" — the entry may include the colon or not, and the game is inconsistent
            // about a space before it.
            int colon = text.IndexOf(':');
            if (colon > 0 && colon < 30 && colon < text.Length - 1)
            {
                if ((hit = Exact(text.Substring(0, colon + 1))) != null)
                    return hit + text.Substring(colon + 1);
                string label = text.Substring(0, colon).TrimEnd();
                if ((hit = Exact(label)) != null)
                    return hit + text.Substring(label.Length);
            }

            // "RPM 285", "NOZZLE 30°", "Runway 14L"
            for (int i = text.IndexOf(' '); i > 0 && i < text.Length - 1; i = text.IndexOf(' ', i + 1))
            {
                string rest = text.Substring(i + 1);
                if (HasLetter(rest) && !IsMeasurementOnly(rest) && !RunwayNumber.IsMatch(rest)) continue;
                if ((hit = Exact(text.Substring(0, i))) != null) return hit + text.Substring(i);
                break;
            }

            return null;
        }

        private static readonly Regex TrailingCount = new Regex(@"^(.*\S)( +x ?\d+)$", RegexOptions.CultureInvariant);

        private static readonly Regex RunwayNumber = new Regex(@"^\d{1,2}[LRC]$", RegexOptions.CultureInvariant);

        private static readonly string[] Factions = { "PALA ", "BDF " };

        private static readonly Regex Tagged = new Regex(
            @"^((?:<[^<>\n]+>\s*)*)(.*?)((?:\s*<[^<>\n]+>)*)$",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        /// <summary>"&lt;b&gt;READY&lt;/b&gt;" — translate what the surrounding rich-text tags enclose.</summary>
        private static string MatchInsideTags(string text, int depth)
        {
            if (text[0] != '<' && text[text.Length - 1] != '>') return null;

            var m = Tagged.Match(text);
            if (!m.Success || m.Groups[2].Length == 0 || m.Groups[2].Length == text.Length) return null;
            if (text.IndexOf('\n') >= 0 && !Encloses(m)) return null;

            string inner = Lookup(m.Groups[2].Value, depth + 1);
            return inner == null ? null : m.Groups[1].Value + inner + m.Groups[3].Value;
        }

        /// <summary>
        /// False for "A &lt;b&gt;On&lt;/b&gt;\nB &lt;b&gt;Off&lt;/b&gt;", where the last tag belongs to the last line only
        /// and the text has to be taken line by line.
        /// </summary>
        private static bool Encloses(Match m)
        {
            if (m.Groups[1].Length == 0) return false;

            int open = 0;
            foreach (Match tag in AnyTag.Matches(m.Groups[2].Value))
            {
                open += tag.Value[1] == '/' ? -1 : 1;
                if (open < 0) return false;
            }
            return true;
        }

        /// <summary>Feeds and reports stack independent lines in a single component.</summary>
        private static string MatchLines(string text, int depth)
        {
            if (text.IndexOf('\n') < 0) return null;

            var lines = text.Split('\n');
            var known = new bool[lines.Length];
            bool any = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || !HasLetter(line)) { known[i] = true; continue; }

                string hit = Lookup(line, depth + 1);
                if (hit == null) continue;

                lines[i] = lines[i].Replace(line, hit);
                known[i] = any = true;
            }
            if (!any) return null;

            for (int i = 0; i < lines.Length; i++)
                if (!known[i]) RecordMissing(lines[i].Trim());
            return string.Join("\n", lines);
        }

        /// <summary>An entry such as "Requires Rank {0}" whose placeholders match any text.</summary>
        private sealed class Template
        {
            // "{0#}" accepts numbers only, for words too common to match against anything.
            private static readonly Regex Slot = new Regex(@"\{(\d)(#?)\}", RegexOptions.CultureInvariant);
            private static readonly Regex Number = new Regex(@"^[+\-$]?\d[\d.,:/%]*$", RegexOptions.CultureInvariant);

            private string[] literals;   // always one more than slots
            private int[] slots;
            private bool[] numeric;
            private string output;

            internal int LiteralLength { get; private set; }

            internal string Key { get; private set; }

            internal static string PlainKey(string key)
            {
                return key.IndexOf("#}", StringComparison.Ordinal) < 0 ? key : Slot.Replace(key, "{$1}");
            }

            internal static Template TryCreate(string key, string plain, string value)
            {
                var matches = Slot.Matches(key);
                if (matches.Count == 0) return null;

                var t = new Template
                {
                    Key = plain,
                    numeric = new bool[matches.Count],
                    literals = new string[matches.Count + 1],
                    slots = new int[matches.Count],
                    output = value,
                };
                int pos = 0;
                for (int i = 0; i < matches.Count; i++)
                {
                    t.literals[i] = key.Substring(pos, matches[i].Index - pos);
                    // Two slots with nothing between them cannot be told apart.
                    if (i > 0 && t.literals[i].Length == 0) return null;
                    t.slots[i] = key[matches[i].Index + 1] - '0';
                    t.numeric[i] = matches[i].Groups[2].Length > 0;
                    pos = matches[i].Index + matches[i].Length;
                }
                t.literals[matches.Count] = key.Substring(pos);

                string all = string.Concat(t.literals);
                if (!HasLetter(all)) return null;
                t.LiteralLength = all.Length;
                return t;
            }

            internal string Apply(string text)
            {
                string first = literals[0], last = literals[literals.Length - 1];
                if (text.Length <= LiteralLength
                    || !text.StartsWith(first, StringComparison.Ordinal)
                    || !text.EndsWith(last, StringComparison.Ordinal)) return null;

                var values = new string[10];
                int pos = first.Length;
                int limit = text.Length - last.Length;
                for (int i = 0; i < slots.Length; i++)
                {
                    int end = limit;
                    if (i < slots.Length - 1)
                    {
                        if (pos >= limit) return null;
                        end = text.IndexOf(literals[i + 1], pos, limit - pos, StringComparison.Ordinal);
                    }
                    if (end <= pos) return null;

                    string captured = text.Substring(pos, end - pos);
                    if (captured.IndexOf('\n') >= 0) return null;
                    if (numeric[i] && !Number.IsMatch(captured)) return null;
                    values[slots[i]] = Part(captured) ?? MatchInsideTags(captured, MaxDepth - 1) ?? captured;
                    pos = end + literals[i + 1].Length;
                }

                return Josa.Resolve(Slot.Replace(output, m => values[m.Groups[1].Value[0] - '0'] ?? m.Value));
            }
        }

        #endregion

        #region Missing-string collection

        private static readonly HashSet<string> MeasurementUnits = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "m", "km", "cm", "mm", "nm", "nmi", "ft", "yd", "s", "ms", "min", "h",
            "g", "kg", "t", "kt", "lb", "lbs", "tnt",
            "km/h", "m/s", "mph", "kts", "fpm", "rpm", "px", "fps",
            "kw", "mw", "w", "kn", "kj", "b", "k", "x", "%", "°", "/", "kw/kg", "lb/hp",
        };

        /// <summary>
        /// Nothing but numbers and their units: "$1.25m", "1060km/h", "0.25kg TNT", "x 120", "{0}%".
        /// Anything with a real word in it ("40mm GMG") is not.
        /// </summary>
        internal static bool IsMeasurementOnly(string s)
        {
            if (s.IndexOf('{') >= 0) s = Placeholder.Replace(s, "0");

            bool sawDigit = false;
            foreach (var token in s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = token.TrimStart('$', '+', '-', '~', '(', '[').TrimEnd(')', ']', ',', '.');
                int i = 0;
                while (i < t.Length && (char.IsDigit(t[i]) || t[i] == '.' || t[i] == ',' || t[i] == ':' || t[i] == '/')) i++;
                if (i > 0) sawDigit = true;
                if (i < t.Length && !MeasurementUnits.Contains(t.Substring(i))) return false;
            }
            return sawDigit;
        }

        private static readonly Regex AnyTag = new Regex(@"<[^<>\n]+>", RegexOptions.CultureInvariant);

        /// <summary>Map grid references ("Kh79") and names of internal objects ("[01/16]FuelGauge").</summary>
        private static readonly Regex Noise = new Regex(@"^(?:[A-Z][a-j]\d{2,3}|\[\d+/\d+\]\w+)$", RegexOptions.CultureInvariant);

        private static void RecordMissing(string text)
        {
            // Encyclopedia descriptions run to several hundred characters.
            if (text.Length < 2 || text.Length > 2000 || missing.Count >= MaxMissing) return;
            if (IsMeasurementOnly(text) || !HasLetter(AnyTag.Replace(text, "")) || Noise.IsMatch(text)) return;

            bool hasAsciiLetter = false;
            foreach (char c in text)
            {
                if (NeedsFallbackFont(c)) return;   // player names, chat, already localised mission text
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) hasAsciiLetter = true;
            }
            if (hasAsciiLetter) missing.Add(text);
        }

        #endregion

        #region Character helpers

        /// <summary>Scripts the game's own fonts do not cover.</summary>
        internal static bool NeedsFallbackFont(char c)
        {
            return (c >= 0xAC00 && c <= 0xD7AF)   // Hangul syllables
                || (c >= 0x3131 && c <= 0x318E)   // Hangul jamo
                || (c >= 0x0400 && c <= 0x04FF)   // Cyrillic
                || (c >= 0x4E00 && c <= 0x9FFF)   // CJK
                || (c >= 0x3040 && c <= 0x30FF)   // Japanese kana
                || (c >= 0x0E00 && c <= 0x0E7F)   // Thai
                || (c >= 0x0600 && c <= 0x06FF);  // Arabic
        }

        private static bool HasLetter(string s)
        {
            foreach (char c in s) if (char.IsLetter(c)) return true;
            return false;
        }

        private static string NormalizeNewlines(string s)
        {
            return s.IndexOf('\r') < 0 ? s : s.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        #endregion
    }
}
