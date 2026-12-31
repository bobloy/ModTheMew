# Installation

ModTheMew supports Windows 64-bit editions of **Mewgenics `v1.0`, `v1.1`, and `v1.2` beta ("Butch Jobs")** from a single binary build. At startup, ModTheMew resolves engine functions via self-healing anchors and multi-version signatures, queries MSVC RTTI Component TypeIDs at runtime, and switches automatically between `v1.1` and `v1.2` memory layouts (including `v1.2`'s `butchstorage` inventory bucket and Butch quest GON tables).

Pick the installation method that matches your setup:

- **Most players (`v1.0`, `v1.1`, or `v1.2` beta):** Install with **[Mewtator v1.1+](https://www.nexusmods.com/mewgenics/mods/1)**.
- **Manual setup on `v1.0` or `v1.1`:** Install with **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)**.
- **Mewgenics `v1.2` beta ("Butch Jobs") without a mod manager:** Use the game's built-in `-loaddlls <count> <dll>` launch option (zero `version.dll` proxy required).

!!! warning "Keep ModTheMew files inside `mods/`"
    Put every ModTheMew DLL inside `mods/`, not in the game root directory.

## Download

- **[Download ModTheMew v0.11.0 (`ModTheMew-v0.11.0-mewtator.zip`)](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip)**: Ready-to-import archive for Mewtator, manual Mewjector installs, and `v1.2+` `-loaddlls`.
- **[All Releases & Source Code](https://github.com/bobloy/ModTheMew/releases)**: Full changelog, older builds, and GitHub repository releases.

## Choose an Installation Method

=== "Mewtator v1.1+ (Recommended)"

    1. Install **[Mewtator v1.1.0+](https://www.nexusmods.com/mewgenics/mods/1)** (NexusMods #1).
    2. On Mewgenics `v1.0` or `v1.1`, make sure **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)** (NexusMods #218, providing `version.dll` and `chainloader.ini`) is installed in `<Mewgenics>\`. On Mewgenics `v1.2+`, [Mewtator](https://www.nexusmods.com/mewgenics/mods/1) uses `modinfo.gon` (`requires_version [1.0 1.1 1.2]`) and native `-loaddlls` loading without a proxy DLL.
    3. Import [`ModTheMew-v0.11.0-mewtator.zip`](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip) into Mewtator and enable **ModTheMew**.
    4. Launch Mewgenics normally (on `v1.2+` with native `-loaddlls`, click **Yes** on the startup `"WARNING"` modal).

=== "Manual Install (Mewjector v3.5+ on v1.0 / v1.1)"

    1. Install **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)** (`version.dll` and `chainloader.ini`) into `<Mewgenics>\`.
    2. Copy `ModTheMewBoot.dll`, `ModTheMew.dll`, and `e_sqlite3.dll` into `<Mewgenics>\mods\`.
    3. Copy the `lua_mods\` folder into `<Mewgenics>\lua_mods\`.
    4. Launch Mewgenics normally.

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
    │   └── plugins/                # Optional native C/C++/C# plugins (such as ModTheMewMP.dll)
    └── lua_mods/                   # Bundled & third-party Lua mods
    ```

=== "Mewgenics v1.2+ Native (`-loaddlls`)"

    Mewgenics `v1.2` beta ("Butch Jobs", build `1.2.21655+`) supports official native DLL loading via `-loaddlls [count] <dll>` gated by `modinfo.gon`, requiring no `version.dll` proxy.

    1. Extract the `ModTheMew` folder (keeping `modinfo.gon`, `mods\`, and `lua_mods\` together) into `<Mewgenics>\mods\ModTheMew\`:

        ```text
        <Mewgenics>/
        └── mods/
            └── ModTheMew/
                ├── modinfo.gon         # Declares requires_version [1.0 1.1 1.2]
                ├── mods/
                │   ├── ModTheMewBoot.dll
                │   ├── ModTheMew.dll
                │   ├── e_sqlite3.dll
                │   └── plugins/        # Optional native C/C++/C# plugins
                └── lua_mods/
        ```

        If you instead copy the DLLs flat into `<Mewgenics>\mods\`, also copy `modinfo.gon` into `<Mewgenics>\mods\modinfo.gon`. Mewgenics `v1.2+` validates `modinfo.gon` (without `#include` directives) in either the DLL's **parent** folder (`mods\modinfo.gon`) or **grandparent** folder (`mods\ModTheMew\modinfo.gon`) before calling `LoadLibraryA`.

    2. In Steam, open **Mewgenics -> Properties -> General -> Launch Options** and add:

        ```text
        -savefilename v12test -loaddlls 1 "mods/ModTheMew/mods/ModTheMewBoot.dll"
        ```

        If you also load external `.gon`/`.swf` mod folders through `-modpaths`, include them alongside `-loaddlls` (for example `-savefilename v12test -modpaths 1 "mods/ModTheMew" -loaddlls 1 "mods/ModTheMew/mods/ModTheMewBoot.dll"`).

    3. Launch Mewgenics and click **Yes** on the mandatory native `"WARNING"` confirmation dialog (*"Mewgenics was launched with mods that are attempting to run their own code... Do you wish to continue?"*). Mewgenics `v1.2+` shows this modal on every `-loaddlls` launch before executing any mod DLL.

    !!! tip "Always isolate beta saves with `-savefilename <name>`"
        Place `-savefilename v12test` (or any custom prefix) **before** `-loaddlls` when running the `v1.2` beta branch so Mewgenics reads and writes separate `v12test01.sav`..`03.sav` files instead of modifying your `v1.1` `steamcampaign01.sav` slots.

## Verifying Your Installation

Once Mewgenics reaches the Title Screen, confirm that ModTheMew loaded cleanly:

1. **Press `F8` (Lua Console HUD):** Opens the ModTheMew overlay showing loaded Lua mods, live log output, a **Reload Mods** button, and the **Script...** button for the pop-out multi-line Lua Script Editor.
2. **Check loaded packages and version detection:** Click **Script...** in the `F8` HUD and run `mew.mods.list()` or `mew.resolver.isV12()` (or inspect `<Mewgenics>\modthemew.log`) to confirm your installed Lua mods, native plugins, and `v1.1`/`v1.2` runtime layout loaded cleanly.
3. **Optional multiplayer plugin:** If you also install the companion **`ModTheMew-MP`** plugin into `mods/plugins/`, the `VERSUS / CO-OP` and `GAUNTLET / MP` buttons and `F9` lobby activate automatically (see [Native C-ABI v3 Plugins & ModTheMew-MP](../guides/multiplayer_dev.md)).

!!! note "Save safety"
    Your campaign save is never modified by default. ModTheMew reads save data via read-only SQLite queries and stores persistent mod config and runtime data separately in `lua_mods/<id>/config.json` and `mod_storage/`.

## Troubleshooting

### ModTheMew does not load or `F8` does nothing

- Confirm `ModTheMewBoot.dll`, `ModTheMew.dll`, and `e_sqlite3.dll` are all in the same `mods\` folder.
- On `v1.0` or `v1.1`, confirm `version.dll` from **[Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218)** sits beside `Mewgenics.exe`.
- On `v1.2+`, confirm your launch options use the plural **`-loaddlls <count> "<path>"`** flag (for example `-loaddlls 1 "mods/ModTheMew/mods/ModTheMewBoot.dll"`), confirm `modinfo.gon` (`requires_version [1.0 1.1 1.2]`) exists in the DLL's parent or grandparent folder, and click **Yes** on the startup `"WARNING"` modal.
- Check `<Mewgenics>\modthemew.log` for initialization messages or error details.

### Windows Defender or antivirus quarantined a DLL

Because `ModTheMewBoot.dll` loads runtime hooks into `Mewgenics.exe`, some antivirus tools flag newly extracted builds. Restore the file or add an exclusion for `<Mewgenics>\mods\` if a DLL disappears after extraction.

### Running alongside other DLL or `.gon` mods

ModTheMew chains hooks cleanly alongside popular community mods such as **Scratchpost**, **Custom Status Framework (`csf_core.dll`)**, **RoomCatList**, **Combat Speed+**, and **Collar Crash Fix**. See [Community Mod Compatibility](../community_mod_compat.md) for the live-verified list and known external mod caveats.

## Next Steps

- Build and hot-reload your first script in [Your First Lua Mod](first_mod.md).
- Browse ready-to-use snippets in [Copy-Paste Recipes](../api/recipes.md).
- Explore the full namespace catalog in the [API Reference](../api/index.md).
