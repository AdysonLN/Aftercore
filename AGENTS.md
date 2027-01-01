# For coding agents (and people) who change this repository

Aftercore runs inside somebody's game and writes to its memory. A mistake here doesn't fail a build. It crashes the game, breaks the mods a player's friends see, or loses the settings they spent an evening on. **Your job is the change you were asked for, with the promises below intact.** A change that gains FPS but breaks one of them is not finished.

If the person you work for asks for something that would break a rule, say so first, name the rule, and propose the way that keeps it. Don't break it silently, and don't switch a check off.

## Before you write anything

1. Find where it belongs in the table below, and search there for what you need. Say in a line or two, before the first edit, which class will own the change and what you reuse.
2. If `docs/` is on your disk, read `docs/PLAN.md` and the stage note of your area. They are the maintainer's working notes and not in the repository, so a fresh clone doesn't have them. Without them, this page is enough.
3. Make a branch. `main` only changes by pull request.
4. Switch on the check before each commit, once per clone: `git config core.hooksPath .githooks`

| Where | What it owns | May use |
|---|---|---|
| `src/Core` | Decisions: presets, places, protection, adaptive scaling, the saved configuration | Nothing of the game, so that all of it can be tested |
| `src/Game` | The only code that changes the game: shadows, characters, furniture, name plates | Core |
| `src/Diagnostics` | Measuring: frame timing, the breakdown, A/B tests, reports. Its hooks look at the clock and change nothing | Core |
| `src/UI` | Windows and the server info bar. `Theme` holds every shared control | All of the above, through `Plugin` |
| `Plugin.cs` | Makes the classes, asks them in order once a frame, cleans up | Everything |

The way of one frame: `Places` picks the preset, `CharacterPolicy.Filter` takes out what isn't allowed right now, and `Plugin.Apply` hands the rest to `src/Game`. There is no second way to the game.

## Never

- **Never write the game's settings.** Every change is in memory only, and the game's own value comes back when Aftercore is switched off, unloaded, or the game's settings window opens. Hold a value with `Held<T>`. `Tests/SafetyTests.cs` looks for this in the built plugin.
- **Never go round `CharacterPolicy`.** With Penumbra or a known sync client loaded, leave draw limits and individual shadows alone. Physics stays protected except for the player's explicit, area-local unlock while Custom or Max FPS - Experimental is active, and its dedicated A/B test. Never save consent or enable it through a preset or scaler: choosing the experimental preset alone leaves protected physics on. That a character isn't in a client's list is no permission.
- **Never touch these at all:** level of detail (reported to crash synced characters), the HighFpsPhysics plugin and what it changes, character models, redraws, skeleton synchronization, and reusing one character's pose for another.
- **Never hide characters in a duty,** and never change Group pose or cutscenes unless the player chose a preset for them. Vanilla means that nothing is changed.
- **Never trust an address after a patch.** Hooks and signatures belong to one game version (`GameVersion.Built`). What isn't found is switched off and says so.
- **Never let an exception out of a hook,** never call the game's own function twice or not at all, and never keep an address longer than what it points to.
- **Never name a culprit the numbers don't show.** Shared parts of the frame hold the game's work and other plugins' together.
- **Never make a check pass by loosening it.** A limit in a test is a promise about cost. Do what the failure says instead.
- **Never rewrite what works on the way.** No renaming, reformatting or moving outside the task. Mention what you noticed.
- **Never put in a commit** tokens, email addresses, names of players, reports, paths with a user's name, or anything of `docs/` and `releases/`.

## Always

- **Fewer things, not cheaper things.** The game's main thread is the limit. What helps is that it handles fewer shadow views, simulated bodies or effects. Resolution and anti-aliasing are the graphics card's.
- **A new control brings its own proof:** the part of the frame it should shorten, the smallest change that can be undone, a way to see that it took effect, and an A/B test in `TestPlans`. It gets into a preset only after measurements in the game, with p95 and p99 as well as the median.
- **Nothing on the frame's path allocates or waits** without need. `CostTests` and `The_window_is_cheap` hold the limits.
- **What begins also ends:** hooks, events, windows and held values are undone in `Plugin.Dispose`, on the game's thread where the game is touched.
- **Saved settings of older versions still load.** A changed meaning raises `Configuration.Latest` and gets a step in `Migrate`.
- **Everything is in English,** in the code, the window and the texts, in short plain sentences.
- **Write as the code around you is written:** `if(` without a space, braces on the same line, names that say what a thing is, and a comment only where the reason can't be seen in the code.
- **What players get needs a new `<Version>`** in `Aftercore.csproj`. Each version is released once, from `main`, by itself, and [angelsgarden](https://github.com/AdysonLN/angelsgarden) offers it to players within about an hour. Keep the names `Aftercore.zip` and `repo.json`, the collection looks for them. Without a new number a merge releases nothing.

## The window

For every new, changed or reviewed screen. If `docs/design/review.md` is on your disk, go through all of it, with the three video references. In short:

- Use the controls in `Theme`. The same decision looks and works the same everywhere.
- Feedback starts where the player acts, the hit area doesn't move, and the result can be read from position, shape or text, also with reduced motion.
- Flat surfaces, one icon set, few borders, one main action. No glow, no gradient, no emoji, no sparkles.
- A colour means something and never stands alone. A status shows a real state.
- Every number has a source. Measured, estimated, missing and zero look different. "Saved" appears after saving worked.
- A button names what it does and to what. Plain words, no promises.
- Look at the result. Set `AFTERCORE_SHOTS` to a folder and run the tests: they save pictures of each screen. Check 100% and 150%, a short window, long values, disabled and failed states.

## Before you say it is done

```
dotnet test Tests -c Release          everything that can be checked without the game, a few seconds
sh .githooks/check-files --cached     what you staged: no secrets, builds or private paths
```

The package is in `bin/Release/Aftercore/latest.zip`. Don't install it into a running game, and don't commit, push or merge unless you were asked to.

Tests that draw share one ImGui context and stay in the class `WindowTests`. Fix a bug together with a test that fails without the fix.

Then read your own diff once with these questions:

1. Does every changed line belong to the task?
2. Is there now a second way to do something that had one?
3. What happens when a hook isn't found, the step throws, the area changes, or Aftercore is switched off half way?
4. What does it do with Penumbra or a sync client loaded, in a duty, in Group pose?
5. Does a text in the window or the README say something that is no longer true?

Report honestly: which tests ran and how they ended, what was seen in the game and what was only read. "It compiles" is not a test, and passing tests say nothing about the game. If nobody ran it there, say so.
