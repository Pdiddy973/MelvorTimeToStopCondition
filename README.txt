Time to Stop 0.2.0  -  a mod for Melvor Idle 2
===============================================

Shows how long until an action's stop condition is reached, next to the game's own "until ...
depleted" time in the skill footer, for example
"21m 48s until Raw Beef depleted · 12m 30s until stop".
Works with every stop the game offers (level, items made, gained, owned, spent or kept). It reads
"measuring time until stop" until two actions have finished.

With the Action Queue mod installed, it also shows the time until the queue's running step ends
and, for a step in a "Loop until", until the loop ends. Action Queue is not required.

REQUIRES
--------
Melvor Mod Loader 0.3.1 or newer (install it first).

INSTALL
-------
Extract the zip into the game folder (Steam > right-click Melvor Idle 2 > Manage > Browse local
files). The mod ends up in mods\TimeToStop\TimeToStop.dll. Start the game.

SETTINGS
--------
Open Time to Stop in the loader's Mods menu (F1) to choose which times are shown. The Action
Queue options are only there when that mod is loaded. The choices are kept in settings.json next
to the DLL.

UNINSTALL
---------
Delete the folder mods\TimeToStop.

LANGUAGES
---------
The mod's texts follow the game's language when the lang folder has a file for it, and are in
English otherwise. To pick another language, put its code (de, fr, pt-BR...) in a file
language.txt in mods\TimeToStop. To add a language, copy lang\en.json, translate the text on
the right of each line and send it in: https://github.com/Pdiddy973/MelvorTimeToStopCondition/issues

TESTED WITH
-----------
Melvor Idle 2 0.11.7-alpha and Melvor Mod Loader 0.3.2.

This mod was written with the help of Claude, Anthropic's AI assistant, and tested in game by
Pdiddy973.

Nexus Mods: https://www.nexusmods.com/melvoridle2/mods/77
Source and license (MIT): https://github.com/Pdiddy973/MelvorTimeToStopCondition
