<p align="center">
  <img src="images/icon.png" width="128" alt="Aftercore logo">
</p>

<h1 align="center">Aftercore</h1>

<p align="center">
  A Dalamud plugin for Final Fantasy XIV that takes work off the CPU in crowded scenes,<br>and measures whether it helped.
</p>

<p align="center">
  <a href="https://github.com/AdysonLN/Aftercore/actions/workflows/build.yml"><img src="https://github.com/AdysonLN/Aftercore/actions/workflows/build.yml/badge.svg?branch=main" alt="Build status"></a>
  <a href="https://github.com/AdysonLN/Aftercore/releases/latest"><img src="https://img.shields.io/github/v/release/AdysonLN/Aftercore" alt="Latest release"></a>
  <a href="https://github.com/AdysonLN/Aftercore/releases"><img src="https://img.shields.io/github/downloads/AdysonLN/Aftercore/Aftercore.zip?label=downloads&amp;color=blue" alt="Downloads"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/AdysonLN/Aftercore" alt="License"></a>
</p>

> [!WARNING]
> **Pre-release.** Aftercore changes the game's memory while it runs, and a mistake there can crash the game. After a patch, native features stay off until an Aftercore release supports the new game build. Check for updates in `/xlplugins`.

<p align="center">
  <img src="images/home.png" width="380" alt="The Home tab: six presets, and a preset for each kind of place">
  <img src="images/stats.png" width="380" alt="The Stats tab: where the time of a frame goes, part by part">
  <br><sub>Drawn by the tests, with example numbers.</sub>
</p>

## What it does

In a crowd the game waits for one busy CPU thread, and a faster graphics card changes little. Aftercore gives that thread fewer things to do: shadows from lamps and far away, hair and cloth physics, furniture effects, and, if you want, the number of characters shown.

- **Presets.** Light, Balanced and Max FPS, or your own mix. Max FPS - Experimental also stops all hair and cloth physics, on you too.
- **Places.** Crowds, houses and duties can each have their own preset. Group pose and cutscenes stay untouched unless you choose otherwise.
- **Adaptive scaling.** Set a target FPS. Aftercore tries one change at a time and rolls back ineffective changes to shadows, physics or character limits. It waits a minute before retrying a failed step.
- **Stats.** See where the frame goes, how much managed memory the game process allocates and how long frames take with and without garbage collection pauses.
- **Plugins.** Compare a plugin on, off and on again. You switch it yourself. Enable **Detailed plugin tests** for P95, P99, garbage collection and shared bone, physics and HUD measurements. Detailed profiling adds work. A shared phase includes the game and other plugins. The tab also warns when LivePose is enabled in Simple Heels.
- **Tests.** Compare settings in your scene. A crowd change within a round or a consistent increase in P95 or P99 can make a median gain inconclusive. With experimental physics unlocked for everyone, **Compare presets** tests Max FPS against Experimental while keeping shadows and furniture identical. **Test physics** still isolates the limit with other controls at game defaults.

## Will it help you?

It depends on the scene, far more than on the preset. Two paired tests of version 0.7.1, on two different PCs:

| Scene | Without | Balanced | Saved per frame |
|---|---:|---:|---:|
| A venue with 99 players and many shadow lamps | 245 ms (4 FPS) | 43 ms (23 FPS) | 202 ± 24 ms |
| An ordinary place with 55 players | 32.3 ms (31 FPS) | 30.8 ms (32 FPS) | 1.5 ± 0.5 ms |

The first is an extreme case. Expect something like the second, and use the **Test** tab to see what it does for you.

**Good for** crowded venues, hunts, parties, and houses full of lamps and effects.

**Little or nothing to gain** when few characters or lamps are around, a frame limit or VSync already holds your FPS, the graphics card is the limit, or other plugins take most of the frame.

## What it leaves alone

- **Your game settings.** Nothing is ever saved over them. They are back when you switch Aftercore off, open the game's settings or remove the plugin.
- **Mods and sync.** With Penumbra or a known sync client loaded, Aftercore protects physics, visibility and individual shadows by default. **Always protect characters** also covers unrecognized clients and blocks the experiment.
- **Experimental physics.** With Penumbra or a sync client loaded, physics stays on until you unlock it. With Max FPS - Experimental active, hold the button below the presets to stop it for everyone. With Custom active, hold the one in Advanced to keep it only on yourself, and then change the range as you like. This affects the whole scene, including synced models, NPCs and weapons. Redraws may cause visual glitches or a game crash. Consent expires when you leave the area, switch presets, change loaded plugins or disable Aftercore. Use **Test physics** on the Test tab to compare the selected limit with game physics alone.
- **Duties.** No character is ever hidden there.

## Install

1. In game, open `/xlsettings` → **Experimental** → **Custom Plugin Repositories** and add

   ```
   https://raw.githubusercontent.com/AdysonLN/angelsgarden/listing/repo.json
   ```

2. Save, then find **Aftercore** in `/xlplugins`.
   The link is for the whole collection, [angelsgarden](https://github.com/AdysonLN/angelsgarden).
3. `/aftercore` opens it. `/aftercore on` and `/aftercore off` switch it.

It is a third-party plugin, not reviewed by the Dalamud team. Please don't ask for help with it in their Discord. [Open an issue](https://github.com/AdysonLN/Aftercore/issues) here instead.

## How AI was used

**Most of Aftercore was written with AI assistants**, Claude Code and OpenAI Codex: the code, the tests, the research into the game, these texts and the logo. Adyson decides what is built, sets the limits it has to keep, and tests it in the game.

What that means for you:

- Every change has to pass the automated tests. They cover what can be checked without the game, which is not everything.
- The numbers above are measurements from the game, not estimates by an AI.
- The plugin itself contains no AI, and it sends nothing anywhere.
- The rules the assistants work by are public: [AGENTS.md](AGENTS.md).

## Build it yourself

You need Windows, the .NET 10 SDK, and Dalamud's files, which are there once you have started the game with XIVLauncher. On a PC without them, run `.github\setup.ps1` first.

```
dotnet test Tests -c Release
```

That builds the plugin, runs the tests and leaves the package in `bin\Release\Aftercore\latest.zip`. To change something, read [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[AGPL-3.0](LICENSE). Aftercore is a fan project and not affiliated with Square Enix. FINAL FANTASY XIV © SQUARE ENIX.
