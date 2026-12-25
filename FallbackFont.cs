using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace KoreanPatch
{
    /// <summary>
    /// Supplies glyphs the game's fonts lack, by building a TMP font from the .ttf/.otf next to
    /// the plugin and registering it as a fallback. The game's own fonts still draw everything
    /// they can.
    /// </summary>
    internal static class FallbackFont
    {
        private const int SamplingPointSize = 48;
        private const int AtlasPadding = 5;
        private const int AtlasSize = 4096;

        private static TMP_FontAsset asset;
        private static readonly HashSet<TMP_FontAsset> linked = new HashSet<TMP_FontAsset>();

        internal static TMP_FontAsset Asset { get { return asset; } }
        internal static bool Ready { get { return asset != null; } }
        internal static string Status { get; private set; } = "Not needed";
        internal static int LinkedCount { get { return linked.Count; } }

        internal static void Setup(string pluginDir)
        {
            string characters = CollectCharacters();
            if (characters.Length == 0)
            {
                Plugin.Log.LogInfo("Translations use Latin script only — no fallback font needed");
                return;
            }

            try
            {
                string path = FindFontFile(pluginDir);
                if (path == null)
                {
                    Status = "No font file";
                    Plugin.Log.LogError($"No .ttf or .otf file found in {pluginDir} — translated text will show as boxes");
                    return;
                }

                FontEngine.InitializeFontEngine();
                asset = TMP_FontAsset.CreateFontAsset(path, 0, SamplingPointSize, AtlasPadding,
                    GlyphRenderMode.SDFAA, AtlasSize, AtlasSize);
                if (asset == null)
                {
                    Status = "Font creation failed";
                    Plugin.Log.LogError($"TextMeshPro could not load {Path.GetFileName(path)}");
                    return;
                }

                asset.name = "LocalizationPatch_" + Path.GetFileNameWithoutExtension(path);
                asset.hideFlags = HideFlags.HideAndDontSave;

                // Rendering every glyph now avoids a hitch the first time each one appears.
                string missing;
                asset.TryAddCharacters(characters, out missing);
                int missingCount = missing == null ? 0 : missing.Length;

                var global = TMP_Settings.fallbackFontAssets;
                if (global != null && !global.Contains(asset)) global.Add(asset);

                Status = Path.GetFileName(path);
                Plugin.Log.LogInfo($"Fallback font ready: {Status}, {characters.Length - missingCount}/{characters.Length} glyphs, "
                    + $"{asset.atlasTextures.Length} atlas texture(s)");
                if (missingCount > 0)
                    Plugin.Log.LogWarning($"{Status} has no glyph for: {missing}");
            }
            catch (Exception e)
            {
                asset = null;
                Status = "Error: " + e.Message;
                Plugin.Log.LogError($"Fallback font setup failed: {e}");
            }
        }

        /// <summary>
        /// Attach the fallback to one game font, so glyphs resolve even if TMP's global fallback
        /// list was unavailable or is replaced later.
        /// </summary>
        internal static void LinkTo(TMP_FontAsset font)
        {
            if (asset == null || font == null || font == asset || !linked.Add(font)) return;

            if (font.fallbackFontAssetTable == null)
                font.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (!font.fallbackFontAssetTable.Contains(asset))
                font.fallbackFontAssetTable.Add(asset);
        }

        internal static void LinkToLoadedFonts()
        {
            if (asset == null) return;
            foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                LinkTo(font);
        }

        /// <summary>Alphabetically first font file, so users can drop one in without renaming it.</summary>
        private static string FindFontFile(string dir)
        {
            string found = null;
            foreach (string file in Directory.GetFiles(dir))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".ttf" && ext != ".otf") continue;
                if (found == null || string.Compare(Path.GetFileName(file), Path.GetFileName(found), StringComparison.OrdinalIgnoreCase) < 0)
                    found = file;
            }
            return found;
        }

        private static string CollectCharacters()
        {
            var set = new HashSet<char>();
            foreach (string value in Translator.Values)
                foreach (char c in value)
                    if (Translator.NeedsFallbackFont(c)) set.Add(c);
            var chars = new char[set.Count];
            set.CopyTo(chars);
            return new string(chars);
        }
    }
}
