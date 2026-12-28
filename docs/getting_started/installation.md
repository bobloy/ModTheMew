# Installation

ModTheMew supports Windows 64-bit editions of **Mewgenics `v1.0`, `v1.1`, and `v1.2+` ("Butch Jobs")**. Pick the installation method that matches your setup:

- **Most players (`v1.0`, `v1.1`, or `v1.2+`):** Install with **[Mewtator v1.1+](https://www.nexusmods.com/mewgenics/mods/1)**.
- **Manual setup on `v1.0` or `v1.1`:** Install with **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)**.
- **Mewgenics `v1.2+` without a mod manager:** Use the game's built-in `-loaddll` launch option.

!!! warning "Keep ModTheMew files inside `mods/`"
    Put every ModTheMew DLL inside `mods/`, not in the game root directory.

## Download

- **[Download ModTheMew v0.11.0 (`ModTheMew-v0.11.0-mewtator.zip`)](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip)**: Ready-to-import archive for Mewtator, manual Mewjector installs, and `v1.2+` `-loaddll`.
- **[All Releases & Source Code](https://github.com/bobloy/ModTheMew/releases)**: Full changelog, older builds, and GitHub repository releases.

## Choose an Installation Method

=== "Mewtator v1.1+ (Recommended)"

    1. Install **[Mewtator v1.1.0+](https://www.nexusmods.com/mewgenics/mods/1)** (NexusMods #1).
    2. On Mewgenics `v1.0` or `v1.1`, make sure **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)** (NexusMods #218, providing `version.dll` and `chainloader.ini`) is installed in `<Mewgenics>\`. On Mewgenics `v1.2+`, [Mewtator](https://www.nexusmods.com/mewgenics/mods/1) uses `modinfo.gon` and native DLL loading without a proxy DLL.
    3. Import [`ModTheMew-v0.11.0-mewtator.zip`](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip) into Mewtator and enable **ModTheMew**.
    4. Launch Mewgenics normally.

=== "Manual Install (Mewjector v3.5+ on v1.0 / v1.1)"

    1. Install **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)** (`version.dll` and `chainloader.ini`) into `<Mewgenics>\`.
    2. Copy `ModTheMewBoot.dll`, `ModTheMew.dll`, and `e_sqlite3.dll` into `<Mewgenics>\mods\`.
    3. Copy the `lua_mods\` folder into `<Mewgenics>\lua_mods\`.
    4. Copy the `arenas\` folder into `<Mewgenics>\arenas\`.
    5. Launch Mewgenics normally.

    Your game directory should look like this:

    ```text
    <Mewgenics>/
    ├── Mewgenics.exe
    ├── version.dll                 # From Mewjector v3.5+
    ├── chainloader.ini             # From Mewjector v3.5+
    ├── mods/
    │   ├── ModTheMewBoot.dll
    │   ├── ModTheMew.dll
    │   ├── e_sqlite3.dll
    │   └── plugins/                # Optional native C/C++/C# plugins
    ├── arenas/                     # Symmetric .lvl VS arenas + arenas.json
    └── lua_mods/                   # Bundled & third-party Lua mods
    ```

=== "Mewgenics v1.2+ Native (`-loaddll`)"

    Mewgenics `v1.2.21655+` supports official startup DLL loading gated by `modinfo.gon`, requiring no `version.dll` proxy.

    1. Place the `ModTheMew` folder (containing `modinfo.gon`, `mods\`, `arenas\`, and `lua_mods\`) into `<Mewgenics>\mods\ModTheMew\`.
    2. In Steam, open **Mewgenics -> Properties -> General -> Launch Options** and add:

        ```text
        -modpaths "mods/ModTheMew" -loaddll "mods/ModTheMew/mods/ModTheMewBoot.dll"
        ```

    3. Launch Mewgenics normally.

    !!! tip "Isolated test or multiplayer saves on v1.2+"
        Append `-savefilename vs_arena` to your Steam launch options to keep VS testing or Separate-House Co-op runs on separate `vs_arena01.sav`..`03.sav` files without touching your main campaign slots.

## Verifying Your Installation

Once Mewgenics reaches the Title Screen, confirm that ModTheMew loaded cleanly:

1. **Title Screen entry:** Look for the **`VERSUS / CO-OP`** button above `PLAY`.
2. **House entry:** Inside your House, look for the **`GAUNTLET / MP`** button next to End Day (and **`VERSUS / CO-OP`** in the House Pause Menu).
3. **Press `F8` (Lua Console HUD):** Opens the ModTheMew overlay showing loaded Lua mods, live log output, a **Reload Mods** button, and the **Script...** button for the pop-out multi-line Lua Script Editor.
4. **Press `F9` (VS Draft & Online Lobby):** Opens the retired-cat draft and matchmaking lobby for local Hotseat or online matches over `https://mp.mewvoice.com`.

!!! note "Save safety"
    Your campaign save is never modified. ModTheMew reads retired cats without writing to `.sav` files, spawns session-only clones inside multiplayer arenas, and stores persistent mod data separately in `mod_storage/`.

## Troubleshooting

### ModTheMew does not load or `F8` does nothing

- Confirm `ModTheMewBoot.dll`, `ModTheMew.dll`, and `e_sqlite3.dll` are all in the same `mods\` folder.
- On `v1.0` or `v1.1`, confirm `version.dll` from **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)** sits beside `Mewgenics.exe`.
- On `v1.2+`, double-check the quotes and relative path in `-modpaths` and `-loaddll`.
- Check `<Mewgenics>\modthemew.log` for initialization messages or error details.

### Windows Defender or antivirus quarantined a DLL

Because `ModTheMewBoot.dll` loads runtime hooks into `Mewgenics.exe`, some antivirus tools flag newly extracted builds. Restore the file or add an exclusion for `<Mewgenics>\mods\` if a DLL disappears after extraction.

### Running alongside other DLL or `.gon` mods

ModTheMew chains hooks cleanly alongside popular community mods such as **Scratchpost**, **Custom Status Framework (`csf_core.dll`)**, **RoomCatList**, **Combat Speed+**, and **Collar Crash Fix**. See [Community Mod Compatibility](../community_mod_compat.md) for the live-verified list and known external mod caveats.

## Next Steps

- Build and hot-reload your first script in [Your First Lua Mod](first_mod.md).
- Browse ready-to-use snippets in [Copy-Paste Recipes](../api/recipes.md).
- Explore the full namespace catalog in the [API Reference](../api/index.md).
