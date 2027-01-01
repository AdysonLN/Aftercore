# Contributing

Thank you for helping. `main` only changes by pull request, and each new version on it goes straight to players, so every change is checked first.

## Set up

1. Fork the repository and clone your fork.
2. You need Windows, the .NET 10 SDK, and Dalamud's files. They are there once you have started the game with XIVLauncher. Without it, run `.github\setup.ps1`.
3. `git config core.hooksPath .githooks` switches on the check before each commit. It refuses secrets, private paths, builds and commits on `main`, and runs the tests when code changed.
4. `dotnet test Tests -c Release` builds and tests everything, so you know what passed before you began.

## A pull request

1. Make a branch in your fork, and keep it to one subject.
2. Read the rules in [AGENTS.md](AGENTS.md). They hold for people too. The ones that matter most: the game's settings are never written, synced characters are left alone, and there is no level of detail control.
3. For a new control, bring measurements from the **Test** tab: the scene, the number of players, and p95 and p99 as well as the median.
4. If players should get the change, raise `<Version>` in `Aftercore.csproj`.
5. Open the pull request against `main` and say what you saw in the game. "Not tried in the game" is a fine answer, silence isn't.

GitHub runs the same checks and tests. Once they pass and the change is merged, a new version is released by itself.

**If you work with a coding agent,** say so in the pull request. Most agents read [AGENTS.md](AGENTS.md) by themselves. You answer for what it writes, so read the diff.

## Bugs

[Open an issue](https://github.com/AdysonLN/Aftercore/issues) with what you did, what you saw and what you expected, the versions of Aftercore and the game, and whether Penumbra or a sync client was loaded. Look through logs before you attach them: they can contain names.
