# ModTheMew NativeAOT C# Plugin Sample (`SamplePluginCSharp.dll`)

This sample shows how third-party C# mod authors can compile a standalone, zero-dependency **.NET 8 NativeAOT** plugin targeting ModTheMew's public C-ABI v3 (`include/modthemew_api.h`) with **no Mewjector V4 runtime**, **no bundled MinHook**, and **no hardcoded RVAs**.

## What This Sample Demonstrates

1. **`[UnmanagedCallersOnly(EntryPoint = "MTM_PluginInit")]`**: Automatic discovery and SEH-isolated startup by `ModTheMewBoot.dll` from `<Mewgenics>\mods\plugins\SamplePluginCSharp.dll`.
2. **`MtmHostApi` C-ABI interop**: Direct `delegate* unmanaged[Cdecl]` calls into `ModTheMewBoot.dll` (`Log`, `ResolveTarget`, `GetSymbolRva`, `RegisterNativeFn`, `FireCustomEvent`, `InstallHookByName`, `InstallHookRaw`).
3. **`ResolveTarget("BeginTurn")`**: Querying self-healing game addresses from `GameResolver`.
4. **`RegisterNativeFn("csharp_sample", "sample_mul", ...)`**: Exposing an unmanaged C# callback to Lua as `mew.csharp_sample.sample_mul("6,7")` -> `"42"`, preserved across Lua hot-reloads.
5. **`FireCustomEvent("csharp_sample.ready", ...)`**: Emitting custom events onto ModTheMew's `EventBus`.

## Building

Requires the .NET 8 SDK and Visual Studio 2022 C++ x64 Build Tools (used by the NativeAOT linker). From the repository root (or this folder), run:

```bat
samples\native_plugin_csharp\build.bat
```

This publishes `samples\native_plugin_csharp\SamplePluginCSharp.dll` with zero warnings (`TreatWarningsAsErrors=true`).

## Installing

1. Copy `SamplePluginCSharp.dll` into `<Mewgenics>\mods\plugins\SamplePluginCSharp.dll`.
2. Launch Mewgenics (via Mewjector v3.5+, Mewtator v1.1+, or Mewgenics v1.2 `-loaddlls`).
3. Press `F8` in-game to open the ModTheMew Lua Console and run:

```lua
return mew.csharp_sample.sample_mul("6,7")
```

Expected console output: `42`.
