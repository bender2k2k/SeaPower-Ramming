# Ramming & Collisions for Sea Power

Solid hulls, collision damage and a Ram order for vessels and submarines in Sea Power.

- **Steam Workshop:** https://steamcommunity.com/sharedfiles/filedetails/?id=3840587254
- **Version:** 1.1.4
- **Requires:** Anchor Chain
- **Manual:** [docs/MANUAL.md](docs/MANUAL.md)

This repository holds the source code of `RammingCollisions.dll`. To play, subscribe on the Workshop: you do not need anything from here.

## Building

You need the .NET SDK 8 (see `global.json`), Sea Power with BepInEx 5, and Anchor Chain from the Workshop.

```
dotnet build src/RammingCollisions/RammingCollisions.csproj -c Release
```

If the game is not in the default Steam folder:

```
dotnet build src/RammingCollisions/RammingCollisions.csproj -c Release /p:GameDir="D:\SteamLibrary\steamapps\common\Sea Power"
```

The result is in `src/<project>/bin/Release/netstandard2.1/`. The build is deterministic: the same source, the same game and Anchor Chain versions and the same SDK give the same file. No game, BepInEx or Anchor Chain files are included here; they are read from your own installation.

## License

[MIT](LICENSE). Sea Power is by Triassic Games and published by MicroProse; this is an unofficial mod.
