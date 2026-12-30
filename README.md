# HEVSuitMod

This mod will eventually bring Half-Life's HEV suit (and hopefully, many other things) to Escape From Tarkov (SPT or Official mod support if possible after 1.0).

Please see https://github.com/landonk89/HEVSuitAssets for the related asset files for this mod.

Right now, this is early in development. I want to eventually have a fully functioning HEV suit experience in EFT
but my modelling/texturing skills are extremely limited, so this is a learning project for me as well.

This is the first version that I consider somewhat functional.

* Hud mostly works (the suit-power counter shows the suit's built-in armour durability).
* Taking damage will display the direction it came from and type (like bullets, barbed wire, fire, etc etc)
* Major injuries will play a voiceline and automatically inject a relevant stim like morphine (doesn't need to be on your pmc)
* The suit keeps you in the fight: limbs, stomach, and chest take damage but never black out, and death is denied while your whole-body health is above zero — the head is not protected
* A crosshair shows where your bullets will hit in the world and highlight red when over a player/bot
* Working flashlight, toggled with 'J' by default (configurable in settings)
* Picking up items in the world will display a notification icon on the right side
* Weapon selection will show an icon and ammo level of the weapon at the top
* Pressing the raid timer key ('O' by default) makes the HEV voice announce the remaining raid time

## Getting the HEV suit

The suit is a custom item registered by the server mod, so the server mod must be deployed first: copy `Server/bin/Release/net10.0/com.Landonk89.hevsuitmod.server.dll` and the `Server/db/` folder into `<SPT>/SPT_Runtime/user/mods/HEVSuitMod/`, then restart the SPT server. (`./build-bundle.sh --deploy-server` builds the server mod and copies both for you.)

With the server mod running, the suit can be obtained three ways:

* **Ragman** sells it at loyalty level 1 for ₽30,000, unlimited stock.
* It appears in the **Collection** (handbook) under rigs.
* **Flea-market** bot listings show up once you reach flea-market level 15.

And if you just want it now: in-raid, run `impulse 103` in the console to spawn and equip the suit instantly. (`impulse 1` plays a random voice line, `impulse 101` restores health/ammo/magazines, `impulse 102` dumps inventory state to the BepInEx log.)

The suit has **built-in armour** — class 5, Heavy, Combined material, 100 durability — covering the torso, arms, legs, and neck (20 armour zones; deliberately no head, so helmets still matter). There are no plate or soft-armour slots to fill or upgrade: the protection is part of the suit itself, and the HUD suit-power counter tracks its durability as it takes hits. Its 8 storage pouches are each one cell larger in every direction than the Strandhogg rig it is cloned from (1x3→2x4, 1x1→2x2, 2x2→3x3), and the mod re-packs them on the rig card so the enlarged pouches don't overlap, resizing the equipment-screen rows and the container window around the packed card. Everything is tunable in `Server/db/CustomItems/hevsuit.json` (`armorClass`, `Durability`/`MaxDurability`, `armorColliders`, `Grids`).

## Building and installing

The solution contains two projects: the **client mod** (`HEVSuitMod.csproj`, a BepInEx 6 / IL2CPP plugin for SPT 5.0) and the **server mod** (`Server/HEVSuitMod.Server.csproj`, which registers the HEV suit as a custom item). The client build never touches the server sources.

### Client mod

The client compiles entirely from NuGet references — BepInEx 6, hollow IL2CPP reference copies of the game and SPT assemblies, and SPT's patching helpers, with the feeds and source mapping configured in `NuGet.Config`. **No game install or SPT directory is needed to build it:**

```bash
dotnet build -c Release
```

The DLL lands in `bin/Release/net10.0/com.Landonk89.hevsuitmod.dll`. There is no post-build copy step: copy it **and** `hevsuit.bundle` into `<SPT>/BepInEx/plugins/HEVSuitMod/` yourself.

`hevsuit.bundle` (voice lines, sprites, HUD icons) is not built by `dotnet build` — it comes from the companion [HEVSuitAssets](https://github.com/landonk89/HEVSuitAssets) Unity project. With that repo checked out next to this one (`../HEVSuitAssets`), `./build-bundle.sh` rebuilds it headlessly via Unity batch mode (needs the pinned editor, currently Unity `2022.3.62f3`, installed via Unity Hub — or point `UNITY_EDITOR` at any usable editor binary), and `--deploy` copies the result into your SPT install.

### Server mod

The server mod needs a working **SPT 5.0** server install plus **WTT Common Lib 4.0.0** installed into `<SPT>/SPT_Runtime/user/mods/` (SPT 5.0 does not ship it). Point the build at your install with whichever of these suits you; first match wins:

| How | Example |
|---|---|
| Command line (wins over everything) | `dotnet build Server/HEVSuitMod.Server.csproj -c Release -p:SptDir='C:\Games\spt'` |
| `Spt.props` at the repo root (gitignored) | see below |
| `SPT_DIR` environment variable | `export SPT_DIR='C:\Games\spt'` |
| Default baked into the server csproj | `/mnt/Secondary/Games/spt` |

For a permanent local setting, drop a gitignored `Spt.props` next to `HEVSuitMod.csproj`:

```xml
<Project>
  <PropertyGroup>
    <SptDir>C:\Games\spt</SptDir>
  </PropertyGroup>
</Project>
```

A trailing slash is optional and mixing `/` and `\` is fine. If the path doesn't point at a real SPT install — or WTT Common Lib is missing — the build fails immediately with a message saying so, instead of a wall of missing-reference errors.

Then deploy with:

```bash
./build-bundle.sh --deploy-server
```

which builds the server mod and copies `com.Landonk89.hevsuitmod.server.dll` **and** the `db/` folder into `<SPT>/SPT_Runtime/user/mods/HEVSuitMod/` — restart the SPT server afterwards. The script resolves its own install root via `SPT_DIR` (default `/mnt/Secondary/Games/SPT5`, the SPT 5.0 install) and builds against it. Manual equivalent: `dotnet build Server/HEVSuitMod.Server.csproj -c Release`, then copy the DLL from `Server/bin/Release/net10.0/` and the `Server/db/` folder into that mods directory yourself.

Any contributions or advice are welcome,
hopefully some talented people who love these two games as much as I do will stumble into this project and find interest!

The voice clips found in the Unity project's 'sounds' directory are generated by VoxCPM using the original HEV voice from Half-Life
as a prompt/training file.

The 'sentences.txt' file in 'scripts' is used to define HEV sentences in a (loosely) similar way to Half-Life's original code.
See code comments and comments in sentences.txt to understand how it works.