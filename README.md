# Time to Stop

A mod for Melvor Idle 2 that shows how long until an action's stop condition is reached. The game already shows "21m 48s until Raw Beef depleted" in the skill footer; with a stop set, the mod adds the time until the stop to that line, for example "21m 48s until Raw Beef depleted · 12m 30s until stop".

![Time to Stop in the skill footer: 17m 20s until Raw Beef depleted, and 4m 36s until stop. Below it, the settings window](docs/nexus-main.png)

Requires [Melvor Mod Loader](https://github.com/falorfrozen-cmd/MelvorModLoader) 0.3.1 or newer.

## Install

1. Install Melvor Mod Loader.
2. Download `TimeToStop-<version>.zip` from [Releases](https://github.com/Pdiddy973/MelvorTimeToStopCondition/releases) or [Nexus Mods](https://www.nexusmods.com/melvoridle2/mods/77).
3. Extract it into the game folder (Steam > right-click Melvor Idle 2 > Manage > Browse local files). The mod ends up in `mods\TimeToStop\TimeToStop.dll`.

To uninstall, delete `mods\TimeToStop`.

## Settings

Open **Time to Stop** in the loader's Mods menu (top-bar **Mods** button, F1) to choose what the footer shows: the time until stop, and the "measuring" message shown until a time is known. With the Action Queue mod loaded there are two more: the time until the queue's step ends, and until its loop ends. All are on by default. The choices are kept in `mods\TimeToStop\settings.json`.

![The Time to Stop settings window with four tick boxes: time until stop, Action Queue time until step ends, Action Queue time until loop ends, and measuring message](docs/settings.png)

<details>
<summary>How it works</summary>

It works with every stop the game offers: reach a level, make a number of items, gain or own a number of an item, spend or keep a number of an ingredient. A level stop is counted in XP, so the time is right between levels too.

The time comes from how fast the stop's progress has moved over the last five minutes, measured between the moments an action finished, so it follows changes in speed. Between actions it counts down. It reads "measuring time until stop" until two actions have finished. With no stop set, the footer line is left as the game shows it.

With the [Action Queue](https://github.com/falorfrozen-cmd/MelvorModLoader) mod installed, the footer of a skill the queue is running also shows the time until the queue's step ends, for example "12m 30s until queue step ends". For a step with several goals it is the goal that comes first, once each has had up to two minutes to be measured. For a step in a "Loop until" the time until the loop ends is shown too; it is measured from round to round, so it reads "measuring time until queue loop ends" until two rounds have finished. When the loop's goal is reached in the middle of a round, it reads "queue loop ends after this round". A step with no goal ("until it stops by itself") adds nothing. Action Queue is not required.

</details>

<details>
<summary>Translations</summary>

The mod's own texts can be shown in other languages; item and skill names always come from the game. A language is a file in `lang/` next to the mod, named by its code (`de.json`, `pt-BR.json`). The mod uses the game's language when it has a file for it, and English otherwise. To pick another language, put its code in a file `language.txt` next to the mod, for example `mods\TimeToStop\language.txt` holding `de`.

To add or fix a language, copy [`lang/en.json`](lang/en.json) and translate the text on the right of each line, keeping `{0}`, `{1}` and the like. A line you leave out shows in English. Then [open a translation issue](https://github.com/Pdiddy973/MelvorTimeToStopCondition/issues/new?template=translation.yml) with the file, or a pull request that adds it to `lang/`.

For developers: every text shown in the game goes through `Lang.T("...")`. After adding or changing one, run `python3 .github/check-lang.py --update` to rewrite `lang/en.json`. The Build workflow runs the same check without `--update` and fails when a file is out of date or a translation is broken.

</details>

<details>
<summary>Build from source</summary>

Needs the game, Melvor Mod Loader and the .NET 10 SDK.

```powershell
dotnet build -c Release
```

The DLL goes straight to `<game>\mods\TimeToStop\`. If the game is in another Steam library, add `-p:GameDir="D:\SteamLibrary\steamapps\common\Melvor Idle 2"`. Close the game first, because it locks the DLL.

To make a release zip in `dist\`:

```powershell
powershell -File package.ps1
```

Without the game installed (Linux, macOS or GitHub Actions), build against the stand-in assemblies in `refs/`. They hold only the names the mod uses, with no game code, and give the same DLL:

```bash
bash refs/build-refs.sh
dotnet build -c Release -p:GameDir="$PWD/refs/game" -p:OutputPath="$PWD/build/"
```

</details>

<details>
<summary>After a game update</summary>

The mod reads a few private parts of the game's skill footer. If a game update renames them, the mod writes one line to `MelvorModLoader.log` and does nothing, so the game keeps working. The same goes for the parts of the Action Queue mod it reads: if an update changes them, only the queue's times go away. Open an issue if that happens.

</details>

## Made with Claude

This mod was written with the help of Claude, Anthropic's AI assistant, and tested in game by Pdiddy973.

## License

MIT. Not affiliated with Games by Malcs or Jagex; includes none of the game's files.
