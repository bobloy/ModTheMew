# ModTheMew Native C Plugin Sample (`sample_plugin.dll`)

This sample shows how to write a standalone C99 or C++17 native plugin targeting ModTheMew's public C-ABI (`include/modthemew_api.h`) with **zero `.lib` import dependencies**, **zero bundled MinHook**, and **zero hardcoded RVAs**.

## What This Sample Demonstrates

1. **`MTM_PluginInit(const MTM_HostApi* api)`**: Automatic discovery and fault-isolated initialization by `ModTheMewBoot.dll` after `ModTheMew.dll` finishes initializing.
2. **`MTM_ResolveTarget("BeginTurn")`**: Querying self-healing function addresses resolved by `GameResolver` (anchors and multi-version byte signatures).
3. **`MTM_RegisterNativeFn("sample", "sample_add", ...)`**: Exposing a native C function to Lua as `mew.sample.sample_add("19,23")` -> `"42"`, automatically preserved across Lua hot-reloads.
4. **`MTM_FireCustomEvent("sample.ready", ...)`**: Broadcasting a structured payload onto ModTheMew's `EventBus` for Lua packages subscribed via `mew.hooks.postfix("sample.ready", ...)`.
5. **ABI v3 Runtime Context & Core Services**: Queries `MTM_GetCoreContext` and `MTM_CallCoreService("core.ping", ...)` (and supports `"core.status"` / `"core.resolver"` for runtime v1.2/RTTI Component TypeID inspection).
6. **RIP-Safe Priority Hook Chaining**: Plugins can also install priority-ordered inline hooks via `MTM_InstallHookByName("BeginTurn", &MyDetour, (void**)&o_BeginTurn, MTM_PRIORITY_DEFAULT, "sample_plugin_c")` or `MTM_InstallHookRaw(...)`.

## Building

Requires Visual Studio 2022 C++ x64 Build Tools (`cl.exe`). From the repository root (or from this folder), run:

```bat
samples\native_plugin_c\build.bat
```

This produces `samples\native_plugin_c\sample_plugin.dll` with `/W4 /WX` (zero warnings).

## Installing

1. Create a `plugins` subfolder next to `ModTheMewBoot.dll` (for example `<Mewgenics>\mods\plugins\`).
2. Copy `sample_plugin.dll` into `<Mewgenics>\mods\plugins\sample_plugin.dll`.
3. Launch Mewgenics (via Mewjector v3.5+, Mewtator v1.1+, or Mewgenics v1.2 `-loaddlls`).
4. Open the ModTheMew HUD with `F8` (or inspect `modthemew_boot.log`) and run:

```lua
return mew.sample.sample_add("19,23")
```

Expected console output: `42`.
