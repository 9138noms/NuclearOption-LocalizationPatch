using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KoreanPatch
{
    /// <summary>
    /// Bootstrap only. The game destroys BepInEx's manager object, and this component with it,
    /// during the first scene load. Everything that has to last is therefore static or lives on
    /// <see cref="PatchRunner"/>, and there is deliberately no OnDestroy: unpatching there would
    /// remove every hook before the main menu appears.
    /// </summary>
    [BepInPlugin("com.noms.localizationpatch", "Localization Patch", Version)]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Version = "4.1.0";

        private static readonly string[] PreferredLanguages =
            { "ko", "de", "ru", "es", "fr", "tr", "ja", "zh", "pt", "it", "pl", "nl", "ar", "th", "vi" };

        internal static ManualLogSource Log;
        internal static bool Enabled = true;
        internal static string Language;

        private static string pluginDir;
        private static string translationPath;
        private static int exportedCount;

        private void Awake()
        {
            Log = Logger;
            pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            string configured = Config.Bind("General", "Language", "auto",
                "Language code: auto (detect from the .json file next to the plugin), or a specific code (ko, de, ru, ...)").Value;
            Language = ResolveLanguage(configured.Trim().ToLowerInvariant());
            translationPath = Path.Combine(pluginDir, Language + ".json");

            LoadTranslations();
            FallbackFont.Setup(pluginDir);
            DisplayHooks.Apply(new Harmony("com.noms.localizationpatch"));

            var runner = new GameObject("LocalizationPatch") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(runner);
            runner.AddComponent<PatchRunner>();

            Log.LogInfo($"Localization Patch v{Version} loaded — lang={Language}, {Translator.Count} entries "
                + $"({Translator.TemplateCount} templates), font: {FallbackFont.Status}");
        }

        private static string ResolveLanguage(string configured)
        {
            if (configured.Length > 0 && configured != "auto") return configured;

            foreach (string code in PreferredLanguages)
                if (File.Exists(Path.Combine(pluginDir, code + ".json"))) return code;

            foreach (string file in Directory.GetFiles(pluginDir, "*.json"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (Regex.IsMatch(name, "^[A-Za-z]{2,3}([_-][A-Za-z]{2,4})?$")) return name; // blr, zh_tw
            }
            return "ko";
        }

        private static void LoadTranslations()
        {
            try
            {
                Translator.Load(File.ReadAllText(translationPath, Encoding.UTF8));
                exportedCount = 0;
                Log.LogInfo($"Loaded {Translator.Count} entries from {Path.GetFileName(translationPath)}");
            }
            catch (Exception e)
            {
                Log.LogError($"Could not load {translationPath}: {e.Message}");
            }
        }

        internal static void Reload()
        {
            LoadTranslations();
            RedrawAll();
        }

        /// <summary>Components keep their English text, so redrawing is all a language or on/off change needs.</summary>
        internal static void RedrawAll()
        {
            foreach (var text in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                if (!text.gameObject.scene.IsValid()) continue; // prefab asset
                text.havePropertiesChanged = true;
                text.SetAllDirty();
            }
            foreach (var text in Resources.FindObjectsOfTypeAll<Text>())
                if (text.gameObject.scene.IsValid()) text.SetAllDirty();
        }

        internal static void ExportUntranslated(bool onlyIfNew)
        {
            if (onlyIfNew && Translator.MissingCount == exportedCount) return;
            try
            {
                var list = Translator.GetMissing();
                using (var writer = new StreamWriter(Path.Combine(pluginDir, "untranslated.txt"), false, Encoding.UTF8))
                {
                    writer.WriteLine($"// Untranslated strings found in game ({list.Count} entries)");
                    writer.WriteLine($"// Add a translation and copy the line into {Language}.json");
                    writer.WriteLine();
                    foreach (string s in list)
                        writer.WriteLine("\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\": \"\",");
                }
                exportedCount = list.Count;
            }
            catch (Exception e)
            {
                Log.LogWarning($"Could not write untranslated.txt: {e.Message}");
            }
        }

        internal static void ExtractGameData()
        {
            GameDataExtractor.Run(pluginDir);
        }
    }

    /// <summary>Hotkeys, the F10 panel and periodic housekeeping, on an object the game does not destroy.</summary>
    internal class PatchRunner : MonoBehaviour
    {
        private const float ExportInterval = 30f;

        private float nextExport = ExportInterval;
        private bool showPanel;
        private Rect panelRect = new Rect(20, 100, 380, 230);

        private void Awake()
        {
            SceneManager.sceneLoaded += (scene, mode) => FallbackFont.LinkToLoadedFonts();
        }

        private void Update()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (Input.GetKeyDown(KeyCode.F10))
            {
                if (ctrl) Plugin.Reload();
                else showPanel = !showPanel;
            }
            if (ctrl && Input.GetKeyDown(KeyCode.F11)) Plugin.ExtractGameData();

            if (Time.unscaledTime >= nextExport)
            {
                nextExport = Time.unscaledTime + ExportInterval;
                Plugin.ExportUntranslated(onlyIfNew: true);
            }
        }

        private void OnGUI()
        {
            if (showPanel) panelRect = GUI.Window(9997, panelRect, DrawPanel, "Localization Patch v" + Plugin.Version);
        }

        private void DrawPanel(int id)
        {
            if (GUILayout.Button("Translation: " + (Plugin.Enabled ? "ON" : "OFF")))
            {
                Plugin.Enabled = !Plugin.Enabled;
                Plugin.RedrawAll();
            }
            GUILayout.Label($"Language: {Plugin.Language}, {Translator.Count} entries ({Translator.TemplateCount} templates)");
            GUILayout.Label($"Hooks: {DisplayHooks.Applied}/{DisplayHooks.Expected}   Untranslated seen: {Translator.MissingCount}");
            GUILayout.Label($"Font: {FallbackFont.Status}, linked to {FallbackFont.LinkedCount} game fonts");
            if (GUILayout.Button("Reload translations (Ctrl+F10)")) Plugin.Reload();
            if (GUILayout.Button("Export untranslated strings")) Plugin.ExportUntranslated(onlyIfNew: false);
            GUILayout.Label("F10 panel   Ctrl+F11 dump game text");
            GUI.DragWindow();
        }
    }
}
