# Nuclear Option — LocalizationPatch (source)

Source code for the BepInEx plugins behind every Nuclear Option language patch published
under this account:

| Assembly | Source | Role |
|---|---|---|
| `LocalizationPatch.dll` | this folder | the translation plugin itself |
| `LocalizationPatchDropdown.dll` | [`LocalizationPatchDropdown/`](LocalizationPatchDropdown) | addon for v3.x only. v4 translates dropdowns itself, and the addon disables itself when it finds v4 |

The plugin itself contains **no translations**. It loads a `<lang>.json` file that sits
next to it and substitutes text at runtime, so one binary serves all languages. Each
language patch ships this same DLL plus its own JSON and font.

## Language patches built on this plugin

| Language | Repository |
|---|---|
| Korean | [NuclearOption-KoreanPatch](https://github.com/9138noms/NuclearOption-KoreanPatch) |
| Ukrainian | [NuclearOption-UkrainianPatch](https://github.com/9138noms/NuclearOption-UkrainianPatch) |
| Russian | [NuclearOption-RussianPatch](https://github.com/9138noms/NuclearOption-RussianPatch) |
| Belarusian | [NuclearOption-BelarusianPatch](https://github.com/9138noms/NuclearOption-BelarusianPatch) |
| German | [NuclearOption-GermanPatch](https://github.com/9138noms/NuclearOption-GermanPatch) |
| French | [NuclearOption-FrenchPatch](https://github.com/9138noms/NuclearOption-FrenchPatch) |
| Spanish | [NuclearOption-SpanishPatch](https://github.com/9138noms/NuclearOption-SpanishPatch) |
| Italian | [NuclearOption-ItalianPatch](https://github.com/9138noms/NuclearOption-ItalianPatch) |
| Portuguese (BR) | [NuclearOption-PortuguesePatch](https://github.com/9138noms/NuclearOption-PortuguesePatch) |
| Turkish | [NuclearOption-TurkishPatch](https://github.com/9138noms/NuclearOption-TurkishPatch) |
| Chinese (Traditional) | [NuclearOption-TraditionalChinesePatch](https://github.com/9138noms/NuclearOption-TraditionalChinesePatch) |
| Norwegian | [NuclearOption-NorwegianPatch](https://github.com/9138noms/NuclearOption-NorwegianPatch) |

Want a language that isn't listed? See the
[Translation Toolkit](https://github.com/9138noms/NuclearOption-TranslationToolkit) —
no programming required.

## Building

Requires the .NET SDK (any version that can target `net472`), a copy of Nuclear Option,
and BepInEx 5 installed into the game folder. The project references the game's own
assemblies, so they are never redistributed here.

```
dotnet build -c Release
```

If the game is not at the default Steam path:

```
dotnet build -c Release -p:NuclearOptionDir="D:\Games\Nuclear Option"
```

Output lands in `bin/Release/net472/LocalizationPatch.dll`. The dropdown addon builds the
same way from `LocalizationPatchDropdown/`.

Builds are not byte-identical between machines — .NET writes a fresh module MVID on
every compile and embeds source paths. To confirm a released DLL matches this source,
compare the decompiled IL rather than file hashes.

## How it works

The game's text components are never modified. Translation happens as text is turned into a
mesh, so English is never drawn and there is nothing to flicker. Game code that reads a label
back still sees the English it wrote.

| File | Role |
|---|---|
| `Translator.cs` | string lookup; no Unity dependency |
| `DisplayHooks.cs` | Harmony hooks on TextMeshPro and legacy UI text |
| `TextFit.cs` | shrinks a translation that would not fit where the English did |
| `UiScope.cs` | finds the entries that apply to one UI element only |
| `Josa.cs` | picks the Korean particle after an inserted value |
| `FallbackFont.cs` | builds a font for scripts the game's fonts lack |
| `Plugin.cs` | startup, hotkeys, F10 panel |

Lookup is an exact, whole-string match after trimming. If that fails, these are tried:

- entries with placeholders: `"Requires Rank {0}": "..."` matches any value in that position
- `{0#}` instead of `{0}` matches numbers only
- common shapes: `Word (N)`, `Word [N]`, `NN. Name`, `LABEL: value`, `LABEL 123`
- the text inside surrounding rich-text tags
- each line separately

When one English word needs different translations in different places, prefix the key with
`@`, the name of the UI object (or of any object above it) and `|`:

```json
"IR": "적외선",
"@IRToggleText|IR": "플레어"
```

In Korean templates write particles as `(으)로`, `이(가)`, `을(를)`, `은(는)` or `과(와)` right after the
placeholder; the right form is chosen when the text is shown.

Text in input fields is left alone.

Non-Latin scripts need a font the game does not ship. The plugin uses the alphabetically
first `.ttf`/`.otf` next to it.

Strings with no match are written to `untranslated.txt` in the plugin folder.

## Configuration

`BepInEx/config/com.noms.localizationpatch.cfg`

| Key | Default | Meaning |
|---|---|---|
| `Language` | `auto` | Language code. `auto` picks the single `<lang>.json` in the folder. |

## Hotkeys

| Key | Action |
|---|---|
| `F10` | Toggle the status panel (translation on/off, reload, export) |
| `Ctrl+F10` | Reload the translation JSON without restarting |
| `Ctrl+F11` | Dump game strings for translation work |

## License

No obfuscation is used anywhere in this project, and nothing here talks to the network,
starts processes, or touches anything outside the game's own folder.

Reuse and adaptation for Nuclear Option mods is welcome; please credit the original.
