using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine.UI;

namespace KoreanPatch
{
    /// <summary>
    /// Translates text on its way into the mesh, leaving the component's own text in English.
    ///
    /// Two things follow from that. English is never drawn, so there is nothing to flicker. And
    /// game code that reads a label back — the HUD compares weaponName.text with the weapon's name
    /// every refresh — still sees what it wrote, instead of deciding the label is stale and
    /// rewriting it.
    /// </summary>
    internal static class DisplayHooks
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static int Applied { get; private set; }
        internal static int Expected { get; private set; }

        internal static void Apply(Harmony harmony)
        {
            // Every string-based TMP path ends here: rendering, layout measurement, SetText(string).
            Patch(harmony, "TMP text", typeof(TMP_Text).GetMethod("PopulateTextBackingArray", Any, null,
                new[] { typeof(string), typeof(int), typeof(int) }, null), prefix: nameof(TmpString));

            // Feeds and reports assembled in a StringBuilder.
            Patch(harmony, "TMP StringBuilder", typeof(TMP_Text).GetMethod("PopulateTextBackingArray", Any, null,
                new[] { typeof(StringBuilder), typeof(int), typeof(int) }, null), prefix: nameof(TmpStringBuilder));

            // SetText("{0} found", n) — the shorter overloads all forward to this one.
            var f = typeof(float);
            Patch(harmony, "TMP number format", typeof(TMP_Text).GetMethod("SetText", Any, null,
                new[] { typeof(string), f, f, f, f, f, f, f, f }, null), prefix: nameof(TmpFormat));

            // Legacy UI text has no equivalent choke point; these are its only readers for display.
            Patch(harmony, "Legacy text", typeof(Text).GetMethod("OnPopulateMesh", Any, null, new[] { typeof(VertexHelper) }, null),
                prefix: nameof(LegacyMeshBefore), finalizer: nameof(LegacyMeshAfter));
            foreach (string property in new[] { "preferredWidth", "preferredHeight" })
                Patch(harmony, "Legacy " + property, typeof(Text).GetProperty(property, Any)?.GetGetMethod(),
                    prefix: nameof(LegacyBefore), finalizer: nameof(LegacyAfter));

            // Button-prompt tags are replaced by icons before the text reaches TMP, after which it
            // no longer matches any entry.
            Patch(harmony, "Dialogue binding tags", typeof(DialogueBox).GetMethod("ReplaceBindTags", Any, null,
                new[] { typeof(string) }, null), prefix: nameof(TaggedText));
            Patch(harmony, "Rewired glyph tags",
                AccessTools.TypeByName("Rewired.Glyphs.UnityUI.UnityUITextMeshProGlyphHelper")?.GetMethod("ParseText", Any),
                prefix: nameof(TaggedText));

            string summary = $"Display hooks: {Applied}/{Expected} active";
            if (Applied == Expected) Plugin.Log.LogInfo(summary);
            else Plugin.Log.LogWarning(summary + " — some text will stay in English");
        }

        private static void Patch(Harmony harmony, string label, MethodBase target, string prefix, string finalizer = null)
        {
            Expected++;
            if (target == null)
            {
                Plugin.Log.LogWarning($"Hook target not found: {label}");
                return;
            }
            try
            {
                harmony.Patch(target,
                    prefix: new HarmonyMethod(typeof(DisplayHooks).GetMethod(prefix, Any)),
                    finalizer: finalizer == null ? null : new HarmonyMethod(typeof(DisplayHooks).GetMethod(finalizer, Any)));
                Applied++;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Hook failed: {label}: {e.Message}");
            }
        }

        #region TextMeshPro

        private static void TmpString(TMP_Text __instance, ref string sourceText, int start, ref int length)
        {
            if (!Plugin.Enabled || string.IsNullOrEmpty(sourceText) || start != 0 || length != sourceText.Length) return;
            try
            {
                string translated = Translator.Translate(sourceText, UiScope.Of(__instance));
                if (ReferenceEquals(translated, sourceText)) return;
                FallbackFont.LinkTo(__instance.font);
                sourceText = TextFit.Apply(__instance, sourceText, translated);
                length = sourceText.Length;
            }
            catch (Exception e) { ReportOnce(e); }
        }

        private static void TmpStringBuilder(TMP_Text __instance, ref StringBuilder sourceText, ref int start, ref int length)
        {
            if (!Plugin.Enabled || sourceText == null || length <= 0) return;
            try
            {
                string original = sourceText.ToString(start, length);
                string translated = Translator.Translate(original, UiScope.Of(__instance));
                if (ReferenceEquals(translated, original)) return;
                FallbackFont.LinkTo(__instance.font);
                translated = TextFit.Apply(__instance, original, translated);
                // The builder belongs to the game and is reused, so it must not be modified.
                sourceText = new StringBuilder(translated);
                start = 0;
                length = translated.Length;
            }
            catch (Exception e) { ReportOnce(e); }
        }

        private static void TmpFormat(TMP_Text __instance, ref string sourceText)
        {
            if (!Plugin.Enabled || string.IsNullOrEmpty(sourceText)) return;
            try
            {
                string translated = Translator.TranslateFormat(sourceText);
                if (ReferenceEquals(translated, sourceText)) return;
                FallbackFont.LinkTo(__instance.font);
                sourceText = translated;
            }
            catch (Exception e) { ReportOnce(e); }
        }

        #endregion

        #region Legacy UnityEngine.UI.Text

        private static readonly AccessTools.FieldRef<Text, string> TextField = AccessTools.FieldRefAccess<Text, string>("m_Text");
        private static readonly ConditionalWeakTable<Text, object> InputTexts = new ConditionalWeakTable<Text, object>();
        private static readonly object Yes = new object(), No = new object();

        // Swaps the raw field, not the property, so the component is not marked dirty.
        private static void LegacyBefore(Text __instance, out string __state)
        {
            __state = null;
            if (!Plugin.Enabled) return;
            try
            {
                string original = TextField(__instance);
                if (string.IsNullOrEmpty(original) || IsInputText(__instance)) return;
                string translated = Translator.Translate(original, UiScope.Of(__instance));
                if (ReferenceEquals(translated, original)) return;
                __state = original;
                TextField(__instance) = translated;
            }
            catch (Exception e) { ReportOnce(e); }
        }

        // A finalizer runs even if the original throws, so the English text is always restored.
        private static void LegacyAfter(Text __instance, string __state)
        {
            if (__state != null) TextField(__instance) = __state;
        }

        private static readonly AccessTools.FieldRef<Text, FontData> FontField = AccessTools.FieldRefAccess<Text, FontData>("m_FontData");

        private struct MeshState
        {
            internal string English;
            internal int FontSize;
        }

        private static void LegacyMeshBefore(Text __instance, out MeshState __state)
        {
            __state = new MeshState();
            LegacyBefore(__instance, out __state.English);
            if (__state.English == null) return;
            try
            {
                int size = __instance.fontSize;
                int fitted = TextFit.LegacySize(__instance, __state.English, TextField(__instance));
                if (fitted == size) return;
                __state.FontSize = size;
                FontField(__instance).fontSize = fitted;
            }
            catch (Exception e) { ReportOnce(e); }
        }

        private static void LegacyMeshAfter(Text __instance, MeshState __state)
        {
            LegacyAfter(__instance, __state.English);
            if (__state.FontSize > 0) FontField(__instance).fontSize = __state.FontSize;
        }

        /// <summary>What the player types must be drawn as typed or the caret lands in the wrong place.</summary>
        private static bool IsInputText(Text text)
        {
            return ReferenceEquals(InputTexts.GetValue(text, t =>
            {
                var field = t.GetComponentInParent<InputField>(true);
                return field != null && field.textComponent == t ? Yes : No;
            }), Yes);
        }

        #endregion

        private static void TaggedText(ref string text)
        {
            if (!Plugin.Enabled || string.IsNullOrEmpty(text)) return;
            try { text = Translator.Translate(text); }
            catch (Exception e) { ReportOnce(e); }
        }

        private static bool reported;

        private static void ReportOnce(Exception e)
        {
            if (reported) return;
            reported = true;
            Plugin.Log.LogError($"Translation hook error (further ones are not logged): {e}");
        }
    }
}
