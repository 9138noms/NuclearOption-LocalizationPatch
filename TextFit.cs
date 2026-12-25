using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KoreanPatch
{
    /// <summary>
    /// Shrinks a translation that would not fit where the English did. Nothing on the component
    /// changes: TextMeshPro text gets a size tag for this one drawing, and legacy text has its
    /// font size put back as soon as the mesh is built.
    ///
    /// The space available is the component's rectangle, or the width of the English text if that
    /// already spilled out of it — many labels in the game do so on purpose.
    /// </summary>
    internal static class TextFit
    {
        private const float MinScale = 0.55f;    // smaller than this is harder to read than an overflow
        private const float Tolerance = 1.02f;   // measuring by glyph advance is not exact
        private const int LabelLength = 24;      // up to here it is a label, which must stay on one line

        private sealed class Fitted
        {
            internal string Source, Result;
            internal float Width, Height, Size, Scale;
        }

        #region TextMeshPro

        private static readonly AccessTools.FieldRef<TMP_Text, bool> Measuring =
            AccessTools.FieldRefAccess<TMP_Text, bool>("m_isCalculatingPreferredValues");
        private static readonly ConditionalWeakTable<TMP_Text, Fitted> tmpCache = new ConditionalWeakTable<TMP_Text, Fitted>();

        internal static string Apply(TMP_Text text, string english, string translated)
        {
            // Layout has to see the size the text would like to be, not the size it was cut down to.
            if (Measuring(text) || text.enableAutoSizing || !text.richText || text.font == null) return translated;
            if (translated.IndexOf("<size", StringComparison.Ordinal) >= 0
                || translated.IndexOf("<pos", StringComparison.Ordinal) >= 0) return translated;

            Rect rect = text.rectTransform.rect;
            Vector4 margin = text.margin;
            float width = rect.width - margin.x - margin.z;
            float height = rect.height - margin.y - margin.w;
            if (width <= 0f || height <= 0f) return translated;

            var fitted = tmpCache.GetOrCreateValue(text);
            if (fitted.Source != english || fitted.Width != width || fitted.Height != height || fitted.Size != text.fontSize
                || fitted.Result == null || !fitted.Result.EndsWith(translated, StringComparison.Ordinal))
            {
                float scale = Scale(text, english, translated, width, height);
                fitted.Source = english;
                fitted.Width = width;
                fitted.Height = height;
                fitted.Size = text.fontSize;
                fitted.Result = scale > 0.99f ? translated : "<size=" + Mathf.FloorToInt(scale * 100f) + "%>" + translated;
            }
            return fitted.Result;
        }

        private static float Scale(TMP_Text text, string english, string translated, float width, float height)
        {
            var after = LineWidths(text, translated);
            float widest = Max(after);
            if (widest <= width && after.Count == 1) return 1f;

            var before = LineWidths(text, english);
            if (text.textWrappingMode == TextWrappingModes.NoWrap || text.textWrappingMode == TextWrappingModes.PreserveWhitespaceNoWrap)
            {
                float scale = Mathf.Max(width, Max(before)) / widest;
                // "FLA" may become two short lines instead of one long one.
                float row = text.font.faceInfo.lineHeight * EmScale(text, text.font);
                if (after.Count > before.Count && row > 0f)
                    scale = Mathf.Min(scale, Mathf.Max(height, row * before.Count) / (row * after.Count));
                return Limit(scale);
            }

            // Korean wraps between any two letters, so here even one pixel too many starts a new line.
            if (before.Count == 1 && translated.Length <= LabelLength && before[0] <= width * Tolerance)
                return Mathf.Clamp(width * 0.98f / widest, MinScale, 1f);

            var face = text.font.faceInfo;
            float lineHeight = face.lineHeight * EmScale(text, text.font);
            int englishRows = Rows(before, width, 1f);
            for (float scale = 1f; scale > MinScale; scale -= 0.05f)
            {
                int fits = lineHeight > 0f ? Mathf.FloorToInt(height * Tolerance / (lineHeight * scale)) : 0;
                if (Rows(after, width, scale) <= Mathf.Max(englishRows, fits)) return scale;
            }
            return MinScale;
        }

        private static float Limit(float scale)
        {
            return scale * Tolerance >= 1f ? 1f : Mathf.Max(scale, MinScale);
        }

        private static int Rows(List<float> lines, float width, float scale)
        {
            int rows = 0;
            foreach (float line in lines) rows += Mathf.Max(1, Mathf.CeilToInt(line * scale / (width * Tolerance)));
            return rows;
        }

        private static float Max(List<float> lines)
        {
            float max = 0f;
            foreach (float line in lines) if (line > max) max = line;
            return max;
        }

        private static float EmScale(TMP_Text text, TMP_FontAsset font)
        {
            var face = font.faceInfo;
            return face.pointSize <= 0f ? 0f : text.fontSize / face.pointSize * face.scale * (text.isOrthographic ? 1f : 0.1f);
        }

        private static List<float> LineWidths(TMP_Text text, string s)
        {
            var fallback = FallbackFont.Asset;
            float em = text.fontSize * (text.isOrthographic ? 1f : 0.1f);
            bool upper = (text.fontStyle & (FontStyles.UpperCase | FontStyles.SmallCaps)) != 0;
            bool allBold = (text.fontStyle & FontStyles.Bold) != 0;
            int boldTags = 0;

            var lines = new List<float>();
            float line = 0f;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\n' || c == '\v') { lines.Add(line); line = 0f; continue; }
                if (c == '\r') continue;
                if (c == '<')
                {
                    int close = s.IndexOf('>', i);
                    if (close > i + 1 && (char.IsLetter(s[i + 1]) || s[i + 1] == '/' || s[i + 1] == '#'))
                    {
                        if (string.CompareOrdinal(s, i, "<sprite", 0, 7) == 0) line += em;
                        else if (string.CompareOrdinal(s, i, "<b>", 0, 3) == 0) boldTags++;
                        else if (string.CompareOrdinal(s, i, "</b>", 0, 4) == 0) boldTags--;
                        i = close;
                        continue;
                    }
                }
                if (upper) c = char.ToUpperInvariant(c);

                TMP_Character glyph;
                var font = text.font;
                if ((font.characterLookupTable.TryGetValue(c, out glyph)
                        || (fallback != null && fallback.characterLookupTable.TryGetValue(c, out glyph)))
                    && glyph.glyph != null)
                {
                    // TextMeshPro caches fallback glyphs in the table of the font that asked for
                    // them, so the table does not say which font a glyph belongs to.
                    font = glyph.textAsset as TMP_FontAsset ?? font;
                    line += glyph.glyph.metrics.horizontalAdvance * glyph.scale * glyph.glyph.scale * EmScale(text, font);
                }
                else
                    line += em * (Translator.NeedsFallbackFont(c) ? 0.92f : 0.55f);

                // Bold is drawn by widening the letters, and TextMeshPro spaces them out to match.
                float spacing = text.characterSpacing + font.normalSpacingOffset;
                if (allBold || boldTags > 0) spacing += font.boldSpacing;
                if (c == ' ') spacing += text.wordSpacing;
                line += spacing * 0.01f * em;
            }
            lines.Add(line);
            return lines;
        }

        #endregion

        #region Legacy UnityEngine.UI.Text

        private static readonly ConditionalWeakTable<Text, Fitted> legacyCache = new ConditionalWeakTable<Text, Fitted>();
        private static TextGenerator generator;
        private static bool busy;

        /// <summary>The font size to draw a legacy text's translation at.</summary>
        internal static int LegacySize(Text text, string english, string translated)
        {
            int size = text.fontSize;
            // Measuring can rebuild the font texture, which redraws other texts from inside this call.
            if (busy || text.resizeTextForBestFit || text.font == null || size <= 1) return size;

            Vector2 rect = text.rectTransform.rect.size;
            if (rect.x <= 0f || rect.y <= 0f) return size;

            var fitted = legacyCache.GetOrCreateValue(text);
            if (fitted.Source != english || fitted.Result != translated || fitted.Width != rect.x || fitted.Height != rect.y || fitted.Size != size)
            {
                busy = true;
                try { fitted.Scale = LegacyScale(text, english, translated, rect); }
                finally { busy = false; }
                fitted.Source = english;
                fitted.Result = translated;
                fitted.Width = rect.x;
                fitted.Height = rect.y;
                fitted.Size = size;
            }
            return fitted.Scale > 0.99f ? size : Mathf.Max(1, Mathf.FloorToInt(size * fitted.Scale));
        }

        private static float LegacyScale(Text text, string english, string translated, Vector2 rect)
        {
            if (generator == null) generator = new TextGenerator();
            float perUnit = text.pixelsPerUnit;
            var unbounded = text.GetGenerationSettings(Vector2.zero);

            float after = generator.GetPreferredWidth(translated, unbounded) / perUnit;
            bool oneLine = translated.IndexOf('\n') < 0;
            if (after <= rect.x && oneLine) return 1f;

            float before = generator.GetPreferredWidth(english, unbounded) / perUnit;
            if (text.horizontalOverflow == HorizontalWrapMode.Overflow)
                return Limit(Mathf.Max(rect.x, before) / after);
            if (oneLine && translated.Length <= LabelLength && before <= rect.x * Tolerance)
                return Limit(rect.x / after);

            var wrapped = text.GetGenerationSettings(new Vector2(rect.x, 0f));
            float tall = generator.GetPreferredHeight(translated, wrapped) / perUnit;
            if (tall <= rect.y) return 1f;
            float allowed = Mathf.Max(rect.y, generator.GetPreferredHeight(english, wrapped) / perUnit);
            // Smaller letters are both lower and narrower, so the height falls with the square.
            return Limit(Mathf.Sqrt(allowed / tall));
        }

        #endregion
    }
}
