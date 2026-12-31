# Native C-ABI v3 Plugins & ModTheMew-MP

ModTheMew exposes a stable, header-only C-ABI v3 plugin interface (`include/modthemew_api.h`, `MTM_API_VERSION = 3`) so C, C++, and C# plugins can hook game functions safely, run on the main thread, subscribe to the EventBus, add menu buttons, call core services, and extend the `mew.*` Lua SDK without modifying ModTheMew itself.

The standalone **`ModTheMew-MP`** multiplayer suite is built on this exact C-ABI v3 contract.

## 1. Plugin Discovery & Lifecycle

Place compiled Windows x64 plugin DLLs in `<Mewgenics>\mods\plugins\*.dll` (or inside a Mewtator / `-modpaths` mod's `mods\plugins\` directory). Once `ModTheMew.dll` finishes initializing, `ModTheMewBoot.dll` loads every plugin in deterministic alphabetical order and invokes:

```c
MTM_PLUGIN_EXPORT int __cdecl MTM_PluginInit(const MTM_HostApi* api);
```

- Return `MTM_OK` (`0`) on success or a negative `MTM_Status` error code on failure.
- Validate `api != NULL && api->apiVersion >= MTM_API_VERSION && api->structSize >= (int)sizeof(MTM_HostApi)` before calling v3 pointers.
- ABI v2 plugins remain binary-compatible: all v2 function pointers keep their original offsets in `MTM_HostApi`.

## 2. Public C-ABI v3 Surface (`modthemew_api.h`)

`ModTheMewBoot.dll` exports 79 C-ABI symbols wrapped as header-only inline helpers in [`include/modthemew_api.h`](https://github.com/bobloy/ModTheMew/blob/main/include/modthemew_api.h) (no `.lib` import library needed):

| Capability | Host API / Export Symbols | Purpose |
|---|---|---|
| **Symbol Resolution & Hooks** | `MTM_ResolveTarget`, `MTM_GetSymbolRva`, `MTM_InstallHookByName`, `MTM_InstallHookRaw`, `MTM_RemoveHookRaw`, `MTM_GetHookCount`, `MTM_GetHookInfo` | Look up self-healing game targets and install priority-chained inline hooks (`MTM_PRIORITY_FRAMEWORK` .. `MTM_PRIORITY_OBSERVER`). |
| **Main-Thread Scheduling & Ticks** | `MTM_EnqueueMainThread`, `MTM_RegisterTick`, `MTM_UnregisterTick` | Run one-shot work or recurring `deltaSec` callbacks safely on the game main thread. |
| **EventBus Integration** | `MTM_SubscribeEvent`, `MTM_UnsubscribeEvent`, `MTM_FireCustomEvent` | Subscribe native callbacks to exact events or `"*"` wildcards (return `0` to cancel cancellable events) and emit custom events to Lua. |
| **Lua & Hot-Reload Bridge** | `MTM_RegisterNativeFn`, `MTM_EvalLua`, `MTM_RequestReloadMods` | Bind `mew.<ns>.<fn>(arg)` callbacks that rebind automatically across Lua hot-reloads; subscribe to `core.luaApiReady` to rebuild rich Lua wrapper tables before mods reload. |
| **In-Game Menu Actions** | `MTM_RegisterMenuAction`, `MTM_UnregisterMenuAction` | Inject native menu buttons onto Title Screen (`mainmenu:*`), House (`house:*`), or Pause Menu (`pause:*`) anchored directly to native game buttons. |
| **Native Flash/SWF Player UI & Dev Overlay** | `MTM_SwfIsAvailable`, `MTM_SwfLoadSwf`, `MTM_SwfShowConfirm`, `MTM_OverlayUpsertPanel`, `MTM_OverlaySetPanelVisible`, `MTM_OverlayRemovePanel`, `MTM_OverlaySetActionCallback`, `MTM_OverlayShowToast`, `MTM_Lobby*` | Render player-facing panels, forms, toasts, lobbies, and `YesNoPrompt` dialogs natively inside Mewgenics's Flash/SWF renderer (reserving Dear ImGui for `F8` dev tools or explicit `"renderer": "imgui"` dev panels). |
| **DevRpc & Runtime Context** | `MTM_RegisterDevRpcHandler`, `MTM_UnregisterDevRpcHandler`, `MTM_GetCoreContext` | Register custom DevRpc command prefixes and read live `MTM_CoreContext` snapshots (`gameBase`, `gameSize`, `directorPtr`, `housePtr`, `activeScene`, `activeTurnTaker`). |
| **Core Service Bus** | `MTM_CallCoreService` | Synchronous UTF-8 JSON or binary RPC into ModTheMew's core modules without sharing managed heap pointers across DLLs. |

### Built-In Core Service Operations (`MTM_CallCoreService`)

| Service Op | Purpose |
|---|---|
| `core.ping` | Liveness and ABI version check (`version`, `apiVersion`, `uptimeMs`, `activeScene`, `hasMainThreadTick`, `isV12OrNewer`, `sceneCreateMainMenuTakesEntity`). |
| `core.status` | Runtime status snapshot including `isV12OrNewer`, `sceneCreateMainMenuTakesEntity`, resolver target counts (`resolverResolved`/`resolverTotal`), and cached RTTI `typeIds`. |
| `core.resolver` | Query `isV12OrNewer`, `sceneCreateMainMenuTakesEntity`, cached RTTI `typeIds`, plus optional on-demand lookup by `typeName`/`className`/`rttiName`, `target`/`key`/`name`, or `includeTargets: true`. |
| `catdb.listRetired` | List living, retired cats from the active `.sav` without touching SQLite directly. |
| `catdb.getBlob` | Fetch raw LZ4 v19 `CatData` bytes (raw binary, base64, or hex) for a save cat ID. |
| `catspawner.findAbility` | Resolve an attached ability pointer on a live character by GON name. |
| `catspawner.findActiveWorld` | Locate the validated active Battle `TurnControl`, `World`, and board dimensions. |
| `catspawner.spawnFromBlob` | Spawn a session-cloned cat onto the live Battle grid (marshaled safely onto the main thread). |
| `classreg.getDigest` | Read the loaded custom-class fingerprint (`"vanilla"` or `"modded:<hash>"`) and class list. |
| `combat.getBoardSnapshot` | Capture live combatants, HP, shields, tiles, facings, stats, and active turn-taker. |
| `combat.readAbilityName` | Read the portable GON name for a live ability pointer. |
| `hud.showToast` | Display a timed native SWF notification banner through the core UI engine. |
| `hud.appendLog` | Append a diagnostic line to the `F8` HUD log (and optionally `modthemew.log`). |
| `cat.getVoice` | Read a live cat's voice bank and pitch by save cat ID. |
| `cat.setVoice` | Override a live cat's voice bank and pitch by save cat ID. |
| `swf.status` | Read native Flash/SWF UI engine availability, active panels, custom scenes, and toast count. |
| `swf.loadSwf` | Register a runtime `.swf` (or `v1.2` `file.swf|ID`) asset append. |
| `swf.showConfirm` | Open Mewgenics's native `YesNoPrompt` confirmation modal with custom prompt and button labels. |

## 3. Minimal Native Plugin Examples

ModTheMew ships buildable C and C# plugin templates in [`samples/`](https://github.com/bobloy/ModTheMew/tree/main/samples):

=== "C Plugin (`samples/native_plugin_c`)"

    Full buildable sample: [`samples/native_plugin_c/sample_plugin.c`](https://github.com/bobloy/ModTheMew/blob/main/samples/native_plugin_c/sample_plugin.c)

    ```c
    #include "modthemew_api.h"

    static const char* __cdecl SampleAdd(const char* argUtf8) {
        return "42";
    }

    MTM_PLUGIN_EXPORT int __cdecl MTM_PluginInit(const MTM_HostApi* api) {
        if (!api || api->apiVersion < MTM_API_VERSION || api->structSize < (int)sizeof(MTM_HostApi))
            return MTM_ERR_INVALID_ARG;

        MTM_Log("my_plugin", "Loaded native C plugin (ABI v3)");
        MTM_RegisterNativeFn("my_plugin", "answer", &SampleAdd);
        MTM_FireCustomEvent("my_plugin.ready", "{\"ok\":true}");

        char buf[128];
        int outLen = 0;
        if (MTM_CallCoreService("core.ping", NULL, 0, buf, (int)sizeof(buf), &outLen) == MTM_OK) {
            MTM_Log("my_plugin", buf);
        }
        return MTM_OK;
    }
    ```

=== "C# Plugin (`samples/native_plugin_csharp`)"

    Full buildable sample: [`samples/native_plugin_csharp/Plugin.cs`](https://github.com/bobloy/ModTheMew/blob/main/samples/native_plugin_csharp/Plugin.cs)

    ```csharp
    [UnmanagedCallersOnly(EntryPoint = "MTM_PluginInit", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int PluginInit(MtmHostApi* api)
    {
        if (api == null || api->ApiVersion < 3 || api->StructSize < sizeof(MtmHostApi))
            return -1;

        MtmCoreContext ctx = default;
        ctx.StructSize = sizeof(MtmCoreContext);
        if (api->GetCoreContext != null && api->GetCoreContext(&ctx) == 0)
        {
            // Inspect active scene, game base, or director pointers safely
        }
        return 0;
    }
    ```

## 4. Dual Mewgenics `v1.1` + `v1.2` Beta ("Butch Jobs") Compatibility

ModTheMew ships one Windows x64 binary build covering both **Mewgenics `v1.1.21239`** and **Mewgenics `v1.2` beta ("Butch Jobs")**. Native C, C++, and C# plugins built on ABI v3 can stay build-independent across both releases by following four rules:

### 1. Resolve Targets Dynamically (Never Hardcode Build RVAs)

Look up engine functions through `MTM_ResolveTarget` / `MTM_GetSymbolRva` (or `MTM_InstallHookByName`) rather than storing hardcoded RVAs. ModTheMew's self-healing resolver covers 143 targets combining demangled C++ string anchors with multi-version AOB signatures verified on both `v1.1` and `v1.2` beta.

### 2. Query Runtime MSVC RTTI Component TypeIDs

Mewgenics `v1.2` shifts several ECS Component TypeIDs (including `House`, `MainMenu`, `MewDirector`, `TacticsObject`, `TurnControl`, `Passive`, `Status`, `Level`, `PauseMenu`, and `PlayerBrain`). Never index `Scene.ComponentLists` with hardcoded `v1.1` TypeIDs:

- **In Lua:** Query `mew.resolver.isV12()`, `mew.resolver.typeId(name)` (accepting short class names like `"House"` or `"TurnControl"` or full MSVC RTTI names like `".?AVHouse@glaiel@@"`), and `mew.resolver.typeIds()`.
- **In native plugins:** Call `MTM_CallCoreService("core.status", ...)` for the full cached `typeIds` map and version flags, or `MTM_CallCoreService("core.resolver", "{\"typeName\":\"House\"}", ...)` for on-demand RTTI Component TypeID or target lookup.

### 3. Check the `SceneCreateMainMenu` v1.2 2-Arg ABI Change

!!! warning "`SceneCreateMainMenu` changes from 1 argument on `v1.1` to 2 arguments on `v1.2+`"
    - On **Mewgenics `v1.1`**, `SceneCreateMainMenu` resolves to the 1-argument helper `Scene::Create<MainMenu>(Scene* scene)`.
    - On **Mewgenics `v1.2` beta**, MSVC inlined the 1-argument helper into its callers, so `SceneCreateMainMenu` resolves to the 2-argument `Scene::CreateComponent<MainMenu>(Scene* scene, Entity* entity)`.

    Native plugins that hook or call `SceneCreateMainMenu` directly must check `sceneCreateMainMenuTakesEntity` (from `core.ping`, `core.status`, `core.resolver`, or `mew.resolver.typeIds()`) before selecting a 1-arg vs. 2-arg function pointer signature.

### 4. Account for Dual Struct Layouts (`butchstorage`, `Level`, `MapNode`, `SpawnDatabase`)

ModTheMew's core services and Lua SDK switch automatically between `v1.1` and `v1.2` layouts. Native plugins that inspect engine structures directly should account for these `v1.2` beta layout changes:

| Engine Structure | `v1.1` -> `v1.2` Change | How ModTheMew Handles It |
|---|---|---|
| **Adventure `Inventory`** | Inserts a 5th `butchstorage` container (`inventory_butchstorage`) between `trash` and `equipped`, shifting `equipped`, adventure coins, food, and boxes by `+0x40` bytes. | `mew.inventory.*` adapts automatically and exposes the `"butchstorage"` bucket on `v1.2+`. |
| **`SpawnDatabase`** | Preserves all 32 existing embedded GON tables and appends `butch_quest_config` and `butch_quest_rewards`. | `mew.gon.get(...)` and live GON patching automatically index both Butch quest tables on `v1.2+`. |
| **`Level` & `MapNode`** | `Level` shifts `won`, `lost`, and `filename` by `+0x10` bytes; `MapNode` shifts `index` and `type` by `+0x20` bytes. | Core combat/map EventBus hooks and `combat.getBoardSnapshot` switch offsets automatically. |

## 5. How `ModTheMew-MP` Extends ModTheMew

Multiplayer modes (Retired-Cat VS Arenas, symmetric `.lvl` maps, Online Spectator Tournaments, Shared-HP Raids, Prestige Gauntlet, 2-4 Player Co-op Campaign, and the `mp.mewvoice.com` matchmaker relay) live in the companion **`ModTheMew-MP`** plugin (`mods/plugins/ModTheMewMP.dll`) rather than inside the lean ModTheMew framework.

When `ModTheMewMP.dll` is installed in `<Mewgenics>\mods\plugins\`, it wires itself cleanly through ABI v3:

1. **Lua multiplayer namespaces:** Registers native dispatch hooks via `MTM_RegisterNativeFn` and subscribes to `core.luaApiReady` so `mew.vs`, `mew.arena`, `mew.lobby`, `mew.rng`, `mew.sync`, `mew.net` (`.p2p`, `.matchmaker`, `.raids`, `.tournaments`, `.gauntlet`), `mew.menu`, and `mew.ui.lobby*` are installed before Lua mods load and survive every hot-reload.
2. **In-game menu entries:** Registers `VERSUS / CO-OP`, `GAUNTLET / MP`, and `LEAVE VS MATCH` via `MTM_RegisterMenuAction`.
3. **Transport & combat sync:** Pumps TCP, Steam P2P, and WebSocket relay frames via `MTM_RegisterTick`, installs turn-lock and RNG-isolation hooks via `MTM_InstallHookByName`, and reads retired cats, board snapshots, ability names, and custom-class digests via `MTM_CallCoreService`.
4. **Custom-class isolation:** Queries `classreg.getDigest` (`mew.classes.contentHash()`) and `mew.classes.validateCat()` so vanilla and modded rooms stay cleanly separated.

### Writing Lua Mods That Cooperate With `ModTheMew-MP`

If you write a single-player gameplay rework or custom class in Lua, guard optional multiplayer checks so your mod works whether or not `ModTheMew-MP` is installed:

```lua
-- Leave VS arena matches untouched when ModTheMew-MP is installed
mod.postfix("combat.spawnCharacter", function(ctx)
    if mew.vs and mew.vs.state and mew.vs.state().active then
        return
    end
    -- Apply single-player campaign encounter scaling here
end)
```

For optional Co-op synchronization, list `"loadAfter": ["coop_campaign"]` in `mod.json` (never `"dependencies"`) and check `local coop = mew.api.get("coop_campaign")` before registering a sync channel.

## Related Reference Pages

- [Lua API Reference](../api/index.md)
- [Combat API](../api/combat.md)
- [Custom Classes & GON Data](custom_classes.md)
- [Community Mod Compatibility](../community_mod_compat.md)
