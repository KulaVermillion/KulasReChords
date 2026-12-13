# Kula's Re-Chords

A Dalamud plugin for FINAL FANTASY XIV that plays and replaces in-game music, with large buttons that work on a touch screen (Steam Deck) as well as with a mouse.

- Browse the game's music by expansion, patch and type
- Replace dungeon, boss, trial and zone themes with songs you prefer, and try a song before choosing it
- Playlists, favourites, and a Deep Dungeon mode
- Import existing replacements, playlists and favourites from Orchestrion

Open it in game with `/rechords`.

## Install

1. In game, type `/xlsettings` and open **Experimental**.
2. Under **Custom Plugin Repositories**, add this link, tick **Enabled**, and save:

   ```
   https://raw.githubusercontent.com/KulaVermillion/KulasReChords/main/repo.json
   ```

3. Type `/xlplugins`, search for **Kula's Re-Chords**, and install it.

Turn Orchestrion off while using this plugin, so the two do not both change the music.

## What's new

See the [changelog](CHANGELOG.md). The newest entry also shows in the plugin installer.

## What it relies on

- **Dalamud**, the plugin framework, and the game library that ships with it. Music is read and changed through that library, so the plugin carries no memory signatures of its own.
- **The game's own data** for which songs exist, where each one plays (zones, duties, mounts, FATEs) and what kind of song it is.
- **A bundled song list** for titles and lengths. The game does not store a title for its background tracks, so these cannot come from the game. Songs newer than the bundled list are named after their music file, and their length is read from the file.

Nothing is downloaded unless **Online updates** is switched on in Settings. With it on, titles are refreshed from the community song sheet and patch numbers from [xivapi/ffxiv-datamining-patches](https://github.com/xivapi/ffxiv-datamining-patches) at startup.

It does not need Orchestrion or any other plugin installed. Importing from Orchestrion is optional and only reads its settings file.

## Credits

- The bundled song titles are from the community song sheet started for the [Orchestrion](https://github.com/perchbirdd/OrchestrionPlugin) plugin.
- Replacement rules behave the same way as Orchestrion's, so imported replacements keep working. Orchestrion is MIT licensed; see `licenses/Orchestrion-LICENSE.txt`.

This is an unofficial third-party plugin. FINAL FANTASY XIV is a registered trademark of Square Enix Holdings Co., Ltd.
