using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace KoreanPatch
{
    /// <summary>Translator tooling only: dumps hint and encyclopedia text. Never runs on its own.</summary>
    internal static class GameDataExtractor
    {
        /// <summary>
        /// Extract game data: hints CSV, encyclopedia descriptions, etc.
        /// Triggered by Ctrl+F11
        /// </summary>
        internal static void Run(string outputDir)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("// ========== EXTRACTED GAME DATA ==========");
            sb.AppendLine($"// Extraction time: {DateTime.Now}");
            sb.AppendLine();

            int totalExtracted = 0;

            // 1. Extract hints CSV from HintsTipsDisplay
            try
            {
                sb.AppendLine("// ========== DID YOU KNOW? HINTS ==========");
                var hintDisplays = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
                foreach (var mb in hintDisplays)
                {
                    if (mb.GetType().Name != "HintsTipsDisplay") continue;

                    // Get hintsCSV field
                    var csvField = mb.GetType().GetField("hintsCSV",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (csvField != null)
                    {
                        var textAsset = csvField.GetValue(mb) as TextAsset;
                        if (textAsset != null && !string.IsNullOrEmpty(textAsset.text))
                        {
                            sb.AppendLine($"// Raw CSV ({textAsset.text.Length} chars):");
                            sb.AppendLine(textAsset.text);
                            sb.AppendLine();

                            // Parse CSV lines
                            sb.AppendLine("// --- Parsed Hints for ko.json ---");
                            var lines = textAsset.text.Split('\n');
                            foreach (var line in lines)
                            {
                                if (string.IsNullOrWhiteSpace(line)) continue;
                                // CSV format is likely: id,type,text
                                var parts = ParseCSVLine(line);
                                if (parts.Count >= 3)
                                {
                                    string hintType = parts[1].Trim();
                                    string hintText = parts[2].Trim();
                                    if (!string.IsNullOrEmpty(hintText) && hintText.Length > 1)
                                    {
                                        string escaped = hintText.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
                                        sb.AppendLine($"// Type: {hintType}");
                                        sb.AppendLine($"\"{escaped}\": \"\",");
                                        totalExtracted++;
                                    }
                                }
                                else if (parts.Count >= 2)
                                {
                                    string hintText = parts[parts.Count - 1].Trim();
                                    if (!string.IsNullOrEmpty(hintText) && hintText.Length > 1)
                                    {
                                        string escaped = hintText.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
                                        sb.AppendLine($"\"{escaped}\": \"\",");
                                        totalExtracted++;
                                    }
                                }
                            }
                            Plugin.Log.LogInfo($"Extracted {lines.Length} hint lines from CSV");
                        }
                        else
                            sb.AppendLine("// hintsCSV TextAsset is null or empty");
                    }
                    else
                        sb.AppendLine("// hintsCSV field not found");
                    break;
                }
            }
            catch (Exception e)
            {
                sb.AppendLine($"// Error extracting hints: {e.Message}");
                Plugin.Log.LogWarning($"Hint extraction error: {e.Message}");
            }

            sb.AppendLine();

            // 2. Extract encyclopedia unit descriptions
            try
            {
                sb.AppendLine("// ========== ENCYCLOPEDIA DESCRIPTIONS ==========");
                var allSOs = Resources.FindObjectsOfTypeAll<ScriptableObject>();
                foreach (var so in allSOs)
                {
                    if (so.GetType().Name != "Encyclopedia") continue;

                    // Get all list fields (aircraft, vehicles, ships, buildings, missiles)
                    string[] listFields = { "aircraft", "vehicles", "ships", "buildings", "missiles", "scenery", "otherUnits" };
                    foreach (var fieldName in listFields)
                    {
                        var field = so.GetType().GetField(fieldName,
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        if (field == null) continue;

                        var list = field.GetValue(so) as System.Collections.IList;
                        if (list == null) continue;

                        sb.AppendLine($"// --- {fieldName} ({list.Count} entries) ---");
                        foreach (var item in list)
                        {
                            if (item == null) continue;
                            // UnitDefinition has name/description fields
                            var nameField = item.GetType().GetField("name",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            var descField = item.GetType().GetField("description",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                            // Also try property
                            string unitName = null;
                            string unitDesc = null;

                            if (nameField != null)
                                unitName = nameField.GetValue(item) as string;
                            if (descField != null)
                                unitDesc = descField.GetValue(item) as string;

                            // Try properties if fields didn't work
                            if (unitName == null)
                            {
                                var nameProp = item.GetType().GetProperty("name",
                                    BindingFlags.Public | BindingFlags.Instance);
                                if (nameProp != null)
                                    unitName = nameProp.GetValue(item) as string;
                            }
                            if (unitDesc == null)
                            {
                                var descProp = item.GetType().GetProperty("description",
                                    BindingFlags.Public | BindingFlags.Instance);
                                if (descProp != null)
                                    unitDesc = descProp.GetValue(item) as string;
                            }

                            // Also search for "jsonKey" which might be the display name
                            var jsonKeyField = item.GetType().GetField("jsonKey",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            string jsonKey = null;
                            if (jsonKeyField != null)
                                jsonKey = jsonKeyField.GetValue(item) as string;

                            // Try to get displayName
                            var displayNameField = item.GetType().GetField("displayName",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            string displayName = null;
                            if (displayNameField != null)
                                displayName = displayNameField.GetValue(item) as string;

                            sb.AppendLine($"// Unit: {unitName ?? "(null)"} | JsonKey: {jsonKey ?? "(null)"} | DisplayName: {displayName ?? "(null)"}");

                            if (!string.IsNullOrEmpty(unitDesc))
                            {
                                string escaped = unitDesc.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");
                                sb.AppendLine($"\"{escaped}\": \"\",");
                                totalExtracted++;
                            }
                            else
                            {
                                sb.AppendLine("// (no description)");
                            }
                        }
                    }
                    break;
                }
            }
            catch (Exception e)
            {
                sb.AppendLine($"// Error extracting encyclopedia: {e.Message}");
                Plugin.Log.LogWarning($"Encyclopedia extraction error: {e.Message}");
            }

            // 3. Also dump all fields of UnitDefinition type to understand structure
            try
            {
                sb.AppendLine();
                sb.AppendLine("// ========== UNIT DEFINITION STRUCTURE ==========");
                var allSOs = Resources.FindObjectsOfTypeAll<ScriptableObject>();
                foreach (var so in allSOs)
                {
                    string typeName = so.GetType().Name;
                    if (typeName.Contains("Definition") && so.GetType().BaseType != null)
                    {
                        sb.AppendLine($"// Type: {typeName} (Base: {so.GetType().BaseType.Name})");
                        foreach (var f in so.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                        {
                            object val = null;
                            try { val = f.GetValue(so); } catch { }
                            string valStr = val != null ? val.ToString() : "(null)";
                            if (valStr.Length > 200) valStr = valStr.Substring(0, 200) + "...";
                            sb.AppendLine($"//   {f.FieldType.Name} {f.Name} = {valStr}");
                        }
                        break; // Just dump one to understand structure
                    }
                }
            }
            catch (Exception e)
            {
                sb.AppendLine($"// Error: {e.Message}");
            }

            string outputPath = Path.Combine(outputDir, "extracted_gamedata.txt");
            File.WriteAllText(outputPath, sb.ToString(), System.Text.Encoding.UTF8);
            Plugin.Log.LogInfo($"Game data extracted! {totalExtracted} entries saved to extracted_gamedata.txt");
        }

        /// <summary>
        /// Simple CSV line parser that handles quoted fields
        /// </summary>
        private static List<string> ParseCSVLine(string line)
        {
            var result = new List<string>();
            bool inQuotes = false;
            var current = new System.Text.StringBuilder();

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (c == ',' && !inQuotes)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
            result.Add(current.ToString());
            return result;
        }
    }
}
