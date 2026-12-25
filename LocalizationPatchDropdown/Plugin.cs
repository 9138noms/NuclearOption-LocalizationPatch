using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;
using UnityEngine.UI;

namespace LocalizationPatchDropdown
{
    // Addon for LocalizationPatch — adds dropdown option translation that the
    // TMP_Text.text setter hook misses. Calls LocalizationPatch's Translate()
    // via reflection so we stay in sync with its dictionary.
    [BepInPlugin("com.noms.localizationpatch.dropdown", "LocalizationPatch Dropdown Addon", "1.1.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        static MethodInfo _translate;

        void Awake()
        {
            Log = Logger;

            if (!TryResolveTranslate())
            {
                Log.LogWarning("LocalizationPatch.Plugin.Translate not found — addon disabled. " +
                               "Make sure LocalizationPatch.dll is installed in the same plugins folder.");
                return;
            }

            new Harmony("com.noms.localizationpatch.dropdown").PatchAll();
            Log.LogInfo("LocalizationPatch Dropdown Addon v1.1.0 loaded.");
        }

        static bool TryResolveTranslate()
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name;
                try { name = asm.GetName().Name; } catch { continue; }
                if (name != "LocalizationPatch") continue;

                Type t = null;
                try { t = asm.GetType("KoreanPatch.Plugin", throwOnError: false); } catch { }
                if (t == null) continue;

                _translate = t.GetMethod("Translate",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (_translate != null) return true;
            }
            return false;
        }

        internal static string Translate(string s)
        {
            if (_translate == null || string.IsNullOrEmpty(s)) return s;
            try { return (string)_translate.Invoke(null, new object[] { s }); }
            catch { return s; }
        }

        internal static List<string> TranslatedCopy(List<string> options)
        {
            if (options == null) return null;
            var copy = new List<string>(options.Count);
            for (int i = 0; i < options.Count; i++)
                copy.Add(Translate(options[i]));
            return copy;
        }
    }

    // The prefixes below take `ref` and hand the dropdown a NEW list rather than
    // translating the caller's list in place.
    //
    // Callers routinely pass a list they keep and use as data, not just as display
    // text. NuclearOption's FactionDataField is the case that bit us: it passes its
    // own `factionNames` field to AddOptions, then reads the selected faction back
    // out of that same list by index. Translating it in place meant the editor
    // stored "보스칼리" as a faction name, which matches no faction, so setting a
    // unit's faction silently did nothing.

    [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.AddOptions), new Type[] { typeof(List<string>) })]
    internal static class Patch_TMP_Dropdown_AddOptions_Strings
    {
        static void Prefix(ref List<string> options)
        {
            options = Plugin.TranslatedCopy(options);
        }
    }

    [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.AddOptions), new Type[] { typeof(List<TMP_Dropdown.OptionData>) })]
    internal static class Patch_TMP_Dropdown_AddOptions_OptionData
    {
        static void Prefix(ref List<TMP_Dropdown.OptionData> options)
        {
            if (options == null) return;
            var copy = new List<TMP_Dropdown.OptionData>(options.Count);
            foreach (var o in options)
                copy.Add(o == null ? null : new TMP_Dropdown.OptionData(Plugin.Translate(o.text), o.image));
            options = copy;
        }
    }

    [HarmonyPatch(typeof(Dropdown), nameof(Dropdown.AddOptions), new Type[] { typeof(List<string>) })]
    internal static class Patch_UI_Dropdown_AddOptions_Strings
    {
        static void Prefix(ref List<string> options)
        {
            options = Plugin.TranslatedCopy(options);
        }
    }

    [HarmonyPatch(typeof(Dropdown), nameof(Dropdown.AddOptions), new Type[] { typeof(List<Dropdown.OptionData>) })]
    internal static class Patch_UI_Dropdown_AddOptions_OptionData
    {
        static void Prefix(ref List<Dropdown.OptionData> options)
        {
            if (options == null) return;
            var copy = new List<Dropdown.OptionData>(options.Count);
            foreach (var o in options)
                copy.Add(o == null ? null : new Dropdown.OptionData(Plugin.Translate(o.text), o.image));
            options = copy;
        }
    }
}
