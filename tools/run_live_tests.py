#!/usr/bin/env python3
"""
run_live_tests.py -- Zero-mouse, zero-SendInput, zero-`-dev_mode`, error-aware live
verification suite for lean ModTheMew v0.11.0 on an installed Mewgenics build.

How it works (never touches the OS mouse cursor or keyboard, and launches WITHOUT `-dev_mode`):
  1. Verifies single-folder mods/ deployment (zero root MinHook.x64.dll / e_sqlite3.dll),
     syncs `mod/lua_mods/` -> `<Mewgenics>/lua_mods/`, and temporarily stages both compiled
     sample native plugins (`sample_plugin.dll` + `SamplePluginCSharp.dll`) into
     `<Mewgenics>/mods/plugins/` (cleaning them up in `finally`).
  2. Launches `Mewgenics.exe` WITHOUT `-dev_mode` (normal retail launch, plus optional
     `-savefilename <name>` via `--save-prefix <name>` for v1.2+) with:
       MODTHEMEW_DEV_RPC=1
       MODTHEMEW_AUTO_DISMISS_DIALOGS=1
     so every Win32 MessageBoxA/W error dialog is captured verbatim without hanging.
  3. Connects over 127.0.0.1:19429 (Dev RPC) and verifies end-to-end:
       - mew.version == "0.11.0", 143/143 GameResolver targets, 26/26 combat/campaign hooks,
         18/18 Lua SDK hooks, GonInjector installed, mew.resolver.* v1.2/RTTI introspection
       - 3 framework Lua mods loaded (`combat_logger`, `custom_class_chronomancer`,
         `difficulty_rework_demo`) + live `mew.json.encode/decode` round-trip
       - Live C & NativeAOT C# plugins (`nativePluginCount == 2`, `sample_add('19,23') == '42'`,
         `sample_mul('6,7') == '42'`)
       - Pop-Out Multi-Line Lua Script Editor (`script_editor` show/hide + `mew.ui.scriptShow/Hide`),
         F8 Console HUD toggle, and real multi-line `\n` Lua evaluation
       - Universal Custom Class Scanner (`mew.classes`), CatBlob validator & Lua Custom Class SDK
         (`chronomancer_class` activate/deactivate -> `contentHash` round-trip)
       - Core Lua SDK probes: `difficulty_rework` enable/disable, `mew.input.onKey`/`offKey`,
         `mew.text.set`/`get`/`remove`, `mew.ui.addButton`/`removeButton`/`toast`,
         `mew.house.state()`, `mew.audio.status()`, `mew.timers.after(...)`, `mew.cats.retired()`
  4. Closes Mewgenics cleanly via WM_CLOSE (Dev RPC QUIT) and removes staged test plugins &
     temporary steam_appid.txt.

Usage:
    python tools/run_live_tests.py [--game-dir PATH] [--save-prefix NAME] [--loaddlls [DLL ...]] [--extra-arg ARG] [--no-sync-lua] [--keep-open]
"""

from __future__ import annotations

import argparse
import os
import pathlib
import shutil
import subprocess
import sys
import time

REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent
TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from mew_ctl import rpc_call, rpc_json  # noqa: E402

DEFAULT_GAME_DIRS = [
    r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics",
    r"C:\Program Files\Steam\steamapps\common\Mewgenics",
    r"D:\SteamLibrary\steamapps\common\Mewgenics",
]

SAMPLE_PLUGIN_BINARIES = (
    REPO_ROOT / "samples" / "native_plugin_c" / "sample_plugin.dll",
    REPO_ROOT / "samples" / "native_plugin_csharp" / "SamplePluginCSharp.dll",
)


def find_game_dir(override: str | None) -> pathlib.Path:
    if override:
        p = pathlib.Path(override)
        if (p / "Mewgenics.exe").is_file():
            return p
    env_dir = os.environ.get("MEWGENICS_DIR")
    if env_dir and (pathlib.Path(env_dir) / "Mewgenics.exe").is_file():
        return pathlib.Path(env_dir)
    for d in DEFAULT_GAME_DIRS:
        p = pathlib.Path(d)
        if (p / "Mewgenics.exe").is_file():
            return p
    raise FileNotFoundError("Mewgenics.exe not found; pass --game-dir or set MEWGENICS_DIR")


def is_v12_or_newer_binary(exe_path: pathlib.Path) -> bool:
    """Detect Mewgenics v1.2+ binaries via native `-savefilename` and `-loaddlls` markers."""
    try:
        raw = exe_path.read_bytes()
    except OSError:
        return False
    return b"-savefilename" in raw and b"-loaddlls" in raw


def resolve_save_prefix(
    exe_path: pathlib.Path,
    requested_prefix: str | None,
    extra_args: list[str] | None = None,
) -> tuple[str | None, bool]:
    """Return `(save_prefix, auto_enforced)` ensuring v1.2+ binaries always isolate saves."""
    if requested_prefix:
        return requested_prefix, False
    if extra_args and "-savefilename" in extra_args:
        return None, False
    if is_v12_or_newer_binary(exe_path):
        return "v12test", True
    return None, False


def prepare_loaddlls_args(
    game_dir: pathlib.Path,
    loaddlls_opt: list[str] | None,
) -> tuple[list[str], list[pathlib.Path]]:
    """
    Build v1.2 `-loaddlls <count> <dll1> ...` arguments and stage `modinfo.gon` if missing.

    Mewgenics v1.2 `ProcessCmds` checks `parent_path(dll)/modinfo.gon` then
    `parent_path(parent_path(dll))/modinfo.gon` before calling `LoadLibraryA`.
    Explicit `<count>` prevents `-loaddlls` from swallowing subsequent CLI flags.
    """
    if loaddlls_opt is None:
        return [], []

    dll_args = list(loaddlls_opt) if len(loaddlls_opt) > 0 else ["mods/ModTheMewBoot.dll"]
    staged_manifests: list[pathlib.Path] = []
    src_modinfo = REPO_ROOT / "mod" / "modinfo.gon"

    for raw_dll in dll_args:
        rel_or_abs = pathlib.Path(raw_dll)
        resolved = rel_or_abs if rel_or_abs.is_absolute() else (game_dir / rel_or_abs)
        assert resolved.is_file(), f"--loaddlls target DLL not found: {resolved}"

        parent1_manifest = resolved.parent / "modinfo.gon"
        # Mirror v1.2 C++ `parent_path().parent_path().string() + "/"` behavior:
        # for a 1-folder relative path like `mods/ModTheMewBoot.dll`, parent2 is "" -> "/modinfo.gon" (drive root).
        has_valid_parent2 = rel_or_abs.is_absolute() or len(rel_or_abs.parent.parts) >= 2
        parent2_manifest = (resolved.parent.parent / "modinfo.gon") if has_valid_parent2 else None

        has_manifest = parent1_manifest.is_file() or (parent2_manifest is not None and parent2_manifest.is_file())
        if not has_manifest:
            assert src_modinfo.is_file(), f"Missing repo manifest to stage for --loaddlls: {src_modinfo}"
            shutil.copy2(src_modinfo, parent1_manifest)
            staged_manifests.append(parent1_manifest)

    return ["-loaddlls", str(len(dll_args)), *dll_args], staged_manifests


def cleanup_staged_manifests(staged_manifests: list[pathlib.Path]) -> None:
    """Remove only exact `modinfo.gon` files temporarily staged by `--loaddlls`."""
    for mf in staged_manifests:
        for _ in range(8):
            try:
                if mf.is_file():
                    mf.unlink()
                break
            except PermissionError:
                time.sleep(0.25)


def build_launch_cmd(
    exe: pathlib.Path,
    save_prefix: str | None = None,
    loaddlls_args: list[str] | None = None,
    extra_args: list[str] | None = None,
) -> list[str]:
    """Assemble Mewgenics.exe command line with `-savefilename` first and zero `-dev_mode`."""
    cmd = [str(exe)]
    if save_prefix:
        cmd.extend(["-savefilename", save_prefix])
    if extra_args:
        cmd.extend(extra_args)
    if loaddlls_args:
        cmd.extend(loaddlls_args)
    assert "-dev_mode" not in cmd, "Live verification must launch WITHOUT -dev_mode"
    return cmd


def sync_repo_lua_mods(game_dir: pathlib.Path) -> int:
    """Copy packaged `mod/lua_mods/*` into `<game_dir>/lua_mods/` so runtime assets match repo HEAD."""
    src_root = REPO_ROOT / "mod" / "lua_mods"
    dst_root = game_dir / "lua_mods"
    synced_mods = 0
    if src_root.is_dir():
        dst_root.mkdir(parents=True, exist_ok=True)
        for item in sorted(src_root.iterdir()):
            if item.name.startswith("."):
                continue
            target = dst_root / item.name
            if item.is_dir():
                target.mkdir(parents=True, exist_ok=True)
                for sub in sorted(item.rglob("*")):
                    if sub.is_file():
                        rel = sub.relative_to(item)
                        out_f = target / rel
                        out_f.parent.mkdir(parents=True, exist_ok=True)
                        shutil.copy2(sub, out_f)
                synced_mods += 1
            elif item.is_file() and item.suffix.lower() == ".lua":
                shutil.copy2(item, target)
                synced_mods += 1
    return synced_mods


def stage_sample_plugins(
    game_dir: pathlib.Path,
    boot_dir: pathlib.Path | None = None,
) -> tuple[list[pathlib.Path], bool]:
    """Stage compiled C and NativeAOT C# sample plugins into `<boot_dir>/plugins/`."""
    plugins_dir = (boot_dir if boot_dir is not None else (game_dir / "mods")) / "plugins"
    created_dir = not plugins_dir.exists()
    plugins_dir.mkdir(parents=True, exist_ok=True)

    staged: list[pathlib.Path] = []
    for src_dll in SAMPLE_PLUGIN_BINARIES:
        assert src_dll.is_file(), f"Compiled sample plugin missing (run its build.bat first): {src_dll}"
        dst_dll = plugins_dir / src_dll.name
        existed_before = dst_dll.exists()
        shutil.copy2(src_dll, dst_dll)
        if not existed_before:
            staged.append(dst_dll)
    return staged, created_dir


def cleanup_staged_plugins(
    game_dir: pathlib.Path,
    staged: list[pathlib.Path],
    created_dir: bool,
    boot_dir: pathlib.Path | None = None,
) -> None:
    """Remove only the exact sample plugin DLL files staged by this test run."""
    for dll_path in staged:
        for _ in range(8):
            try:
                if dll_path.is_file():
                    dll_path.unlink()
                break
            except PermissionError:
                time.sleep(0.25)
    plugins_dir = (boot_dir if boot_dir is not None else (game_dir / "mods")) / "plugins"
    if created_dir and plugins_dir.is_dir():
        try:
            if not any(plugins_dir.iterdir()):
                plugins_dir.rmdir()
        except OSError:
            pass


def wait_for(desc: str, predicate, timeout: float = 20.0, interval: float = 0.25, proc=None):
    deadline = time.monotonic() + timeout
    last_err = None
    while time.monotonic() < deadline:
        if proc is not None and proc.poll() is not None:
            raise RuntimeError(f"Mewgenics.exe exited early with code {proc.returncode} while waiting for {desc}")
        try:
            val = predicate()
            if val:
                return val
        except Exception as e:
            last_err = e
        time.sleep(interval)
    raise TimeoutError(f"Timed out waiting for {desc} (last={last_err})")


def eval_lua(code: str, port: int) -> str:
    """Evaluate single-line or multi-line (`\\n`) Lua on Mewgenics's main thread via JSON Dev RPC."""
    res = rpc_json("eval", {"code": code}, port=port)
    assert res.get("ok"), f"Lua EVAL failed ({res.get('error')}): {code}"
    return str(res.get("result", ""))


def assert_zero_native_errors(port: int, step_label: str) -> None:
    errs = rpc_call("ERRORS", port=port).get("errors", [])
    assert len(errs) == 0, f"Captured native/Lua errors after {step_label}: {errs}"


def main() -> int:
    ap = argparse.ArgumentParser(description="Zero-mouse, zero-dev_mode automated live verification for lean ModTheMew v0.11.0")
    ap.add_argument("--game-dir", help="Path to Mewgenics install directory")
    ap.add_argument("--rpc-port", type=int, default=19429)
    ap.add_argument(
        "--save-prefix",
        help="Optional v1.2+ isolated save prefix passed via -savefilename <name> (auto-defaults to 'v12test' on v1.2+ binaries)",
    )
    ap.add_argument(
        "--loaddlls",
        nargs="*",
        default=None,
        metavar="DLL_PATH",
        help="Use Mewgenics v1.2 native -loaddlls <count> <dll...> loader (defaults to mods/ModTheMewBoot.dll)",
    )
    ap.add_argument(
        "--extra-arg",
        action="append",
        default=[],
        metavar="ARG",
        help="Pass an additional CLI argument to Mewgenics.exe (repeatable; -dev_mode is disallowed)",
    )
    ap.add_argument("--no-sync-lua", action="store_true", help="Do not sync repo mod/lua_mods/ before launch")
    ap.add_argument("--keep-open", action="store_true", help="Leave game open after tests finish")
    args = ap.parse_args()

    game_dir = find_game_dir(args.game_dir)
    exe = game_dir / "Mewgenics.exe"
    appid_file = game_dir / "steam_appid.txt"
    created_appid = False
    staged_plugins: list[pathlib.Path] = []
    created_plugins_dir = False
    staged_manifests: list[pathlib.Path] = []
    proc = None

    # 1. Verify single-folder mods/ layout (no stray root MinHook/sqlite DLLs)
    assert not (game_dir / "MinHook.x64.dll").exists(), "Found stray root MinHook.x64.dll"
    assert not (game_dir / "e_sqlite3.dll").exists(), "Found stray root e_sqlite3.dll"
    boot_dir = game_dir / "mods"
    if args.loaddlls is not None and len(args.loaddlls) > 0:
        first_dll = pathlib.Path(args.loaddlls[0])
        boot_dir = first_dll.parent if first_dll.is_absolute() else (game_dir / first_dll).parent
    for req in ("ModTheMewBoot.dll", "ModTheMew.dll", "e_sqlite3.dll"):
        assert (boot_dir / req).is_file(), f"Missing {boot_dir / req}"
    print(f"[PASS] Single-folder layout verified in {boot_dir} (zero stray root DLLs)")

    if not args.no_sync_lua:
        n_mods = sync_repo_lua_mods(game_dir)
        print(f"[INFO] Synced {n_mods} Lua mod package(s)/script(s) -> {game_dir / 'lua_mods'}")

    try:
        staged_plugins, created_plugins_dir = stage_sample_plugins(game_dir, boot_dir=boot_dir)
        print(f"[INFO] Staged {len(staged_plugins)} sample native plugin(s) into {boot_dir / 'plugins'}")

        save_prefix, auto_save = resolve_save_prefix(exe, args.save_prefix, args.extra_arg)
        if auto_save:
            print(f"[INFO] Detected Mewgenics v1.2+ binary; auto-enforcing -savefilename {save_prefix}")
        loaddlls_args, staged_manifests = prepare_loaddlls_args(game_dir, args.loaddlls)
        if staged_manifests:
            print(f"[INFO] Staged v1.2 modinfo.gon for --loaddlls -> {', '.join(str(p) for p in staged_manifests)}")

        if not appid_file.exists():
            appid_file.write_text("686060", encoding="ascii")
            created_appid = True

        env = os.environ.copy()
        env["MODTHEMEW_DEV_RPC"] = "1"
        env["MODTHEMEW_DEV_RPC_PORT"] = str(args.rpc_port)
        env["MODTHEMEW_AUTO_DISMISS_DIALOGS"] = "1"

        launch_cmd = build_launch_cmd(
            exe,
            save_prefix=save_prefix,
            loaddlls_args=loaddlls_args,
            extra_args=args.extra_arg,
        )

        creationflags = getattr(subprocess, "DETACHED_PROCESS", 0) | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
        proc = subprocess.Popen(
            launch_cmd,
            cwd=str(game_dir),
            env=env,
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=creationflags,
        )
        cli_note = " ".join(launch_cmd[1:])
        cli_suffix = f", args={cli_note}" if cli_note else ""
        print(
            f"[INFO] Launched Mewgenics.exe WITHOUT -dev_mode (PID={proc.pid}{cli_suffix}) "
            f"with Dev RPC :{args.rpc_port} & native error auto-capture"
        )
        if loaddlls_args:
            print(
                "[INFO] Note: Mewgenics v1.2 -loaddlls displays a startup 'WARNING' (Yes/No) "
                "security confirmation dialog before calling LoadLibraryA (No is default)."
            )

        # 2. Wait for Dev RPC ready & verify 143/143 resolver, 26/26 combat/campaign hooks, 18/18 SDK hooks, and 2 Native Plugins
        ping = wait_for("Dev RPC PING", lambda: rpc_call("PING", port=args.rpc_port), timeout=30.0, proc=proc)
        assert ping.get("ok"), f"PING failed: {ping}"
        status = rpc_call("STATUS", port=args.rpc_port)

        res_ok = status.get("resolverResolved", status.get("resolverOk", 0))
        res_total = status.get("resolverTotal", 0)
        p5_hooks = status.get("phase5Hooks")
        if p5_hooks is None:
            p5_hooks = int(eval_lua("local p=mew.hooks.phase5(); return tostring(p and p.installed or 0)", args.rpc_port) or "0")

        native_plugins = status.get("nativePluginCount")
        if native_plugins is None:
            native_plugins = int(eval_lua("return tostring(mew.mods.plugins())", args.rpc_port) or "0")

        sdk_hooks = status.get("sdkHooks")
        if sdk_hooks is None:
            sdk_hooks = int(eval_lua("local s=mew.hooks.sdk(); return tostring(s and s.installed or 0)", args.rpc_port) or "0")

        mew_ver = eval_lua("return tostring(mew.version)", args.rpc_port)
        print(
            f"[PASS] Startup STATUS v{mew_ver}: resolver={res_ok}/{res_total} phase5Hooks={p5_hooks} "
            f"sdkHooks={sdk_hooks} nativePlugins={native_plugins} "
            f"gonInjector={status.get('gonInjectorInstalled')} "
            f"mods={status['modsLoaded']}/{status['modsTotal']} apis={status['apis']}"
        )

        assert mew_ver == "0.11.0", f"Expected mew.version == '0.11.0', got {mew_ver!r}"
        assert res_ok == res_total and res_total >= 143, f"Expected 143/143 GameResolver targets, got {res_ok}/{res_total}"
        assert int(p5_hooks) >= 26, f"Expected 26/26 combat/campaign hooks installed, got {p5_hooks}"
        assert int(sdk_hooks) >= 18, f"Expected 18/18 Lua SDK hooks installed, got {sdk_hooks}"
        assert status.get("gonInjectorInstalled") is True, f"GonInjector not installed: {status}"
        assert status["modsLoaded"] == status["modsTotal"] and status["modsLoaded"] >= 3, (
            f"Expected >= 3 framework Lua mods loaded, got {status['modsLoaded']}/{status['modsTotal']}"
        )
        assert int(native_plugins) >= 2, f"Expected nativePluginCount >= 2, got {native_plugins}"

        expected_v12 = is_v12_or_newer_binary(exe)
        rtti_probe = eval_lua(
            "local is12 = mew.resolver.isV12(); "
            "local tids = mew.resolver.typeIds(); "
            "local h1 = mew.resolver.typeId('House'); "
            "local h2 = mew.resolver.typeId('.?AVHouse@glaiel@@'); "
            "local pb = mew.resolver.typeId('PlayerBrain'); "
            "local ginv = mew.game.inventory(); "
            "local a1 = mew.resolver.get('BrainDrawAbilityAOE'); "
            "local a2 = mew.resolver.get('Brain::DrawAbilityAOE'); "
            "local a3 = mew.resolver.get('Director::Update'); "
            "local a4 = mew.resolver.get('Scene::unlocked_update'); "
            "local a5 = mew.resolver.get('TurnOrderPortrait::update'); "
            "local aobsOk = (a1 and a1.ok and a2 and a2.ok and a1.rva == a2.rva and a3 and a3.ok and a4 and a4.ok and a5 and a5.ok); "
            "return string.format('is12=%s|tidsIs12=%s|h=%d:%d|pb=%d|ginv=%s:%s|aobs=%s', "
            "  tostring(is12), tostring(tids and tids.isV12OrNewer), h1 or 0, h2 or 0, pb or 0, "
            "  tostring(type(ginv) == 'table' and type(ginv.butchStorageCount) == 'number'), tostring(ginv and ginv.isV12), tostring(aobsOk))",
            args.rpc_port,
        )
        rtti_kv = dict(part.split("=", 1) for part in rtti_probe.split("|") if "=" in part)
        exp_str = "true" if expected_v12 else "false"
        assert rtti_kv.get("is12") == exp_str and rtti_kv.get("tidsIs12") == exp_str, (
            f"mew.resolver.isV12() mismatch (expected {exp_str}): {rtti_probe}"
        )
        h_vals = rtti_kv.get("h", "0:0").split(":")
        assert len(h_vals) == 2 and int(h_vals[0]) > 0 and h_vals[0] == h_vals[1], f"typeId('House') failed: {rtti_probe}"
        assert int(rtti_kv.get("pb", "0")) > 0, f"typeId('PlayerBrain') failed: {rtti_probe}"
        assert rtti_kv.get("ginv") == f"true:{exp_str}", f"mew.game.inventory() check failed: {rtti_probe}"
        assert rtti_kv.get("aobs") == "true", f"Promoted AOB targets/aliases failed: {rtti_probe}"
        print(f"[PASS] Live mew.resolver.* RTTI + v1.2 introspection + 4 promoted AOBs verified: {rtti_probe}")

        c_plugin_res = eval_lua("return tostring(mew.sample and mew.sample.sample_add('19,23'))", args.rpc_port)
        cs_plugin_res = eval_lua("return tostring(mew.csharp_sample and mew.csharp_sample.sample_mul('6,7'))", args.rpc_port)
        assert c_plugin_res == "42", f"MSVC C sample plugin failed: expected '42', got {c_plugin_res!r}"
        assert cs_plugin_res == "42", f"NativeAOT C# sample plugin failed: expected '42', got {cs_plugin_res!r}"
        print(f"[PASS] Live Native Plugin SDK v3 (79 boot exports) verified: C sample_add={c_plugin_res}, C# sample_mul={cs_plugin_res}")

        mods_and_apis = eval_lua(
            "local j = mew.json.decode(mew.json.encode({ ver = '0.11.0', ok = true, nums = { 1, 2, 3 } })); "
            "return tostring("
            "  type(j) == 'table' and j.ver == '0.11.0' and j.ok == true and j.nums[3] == 3 and "
            "  mew.mods.isLoaded('combat_logger') and "
            "  mew.mods.isLoaded('difficulty_rework_demo') and mew.api.get('difficulty_rework') ~= nil and "
            "  mew.mods.isLoaded('custom_class_chronomancer') and mew.api.get('chronomancer_class') ~= nil"
            ")",
            args.rpc_port,
        )
        assert mods_and_apis == "true", f"Core framework Lua mods / mew.json check failed: {mods_and_apis}"
        print("[PASS] Verified mew.json + 3 framework Lua mods (combat_logger, custom_class_chronomancer, difficulty_rework_demo)")

        # 3. Pop-Out Multi-Line Lua Script Editor, F8 HUD & Multi-Line `\n` Eval
        se_show = rpc_json("script_editor", {"visible": True}, port=args.rpc_port)
        assert se_show.get("ok") is True and se_show.get("visible") is True, f"script_editor(true) failed: {se_show}"
        se_hide = rpc_json("script_editor", {"visible": False}, port=args.rpc_port)
        assert se_hide.get("ok") is True and se_hide.get("visible") is False, f"script_editor(false) failed: {se_hide}"

        multiline_lua = (
            "-- Real multi-line Lua snippet with line comments and \\n newlines\n"
            "mew.ui.scriptShow()\n"
            "mew.ui.scriptHide()\n"
            "local cats = mew.cats.list()\n"
            "return tostring(type(cats) == 'table')"
        )
        assert eval_lua(multiline_lua, args.rpc_port) == "true"

        eval_lua("mew.ui.show()", args.rpc_port)
        assert wait_for("HUD visible", lambda: rpc_call("STATUS", port=args.rpc_port).get("hudVisible"), timeout=5.0) is True
        eval_lua("mew.ui.hide()", args.rpc_port)
        print("[PASS] Pop-Out Multi-Line Script Editor, F8 Console HUD & multi-line Lua eval verified")

        # 4. Universal Custom Class Scanner (`mew.classes`) & Lua Custom Class SDK
        cls_probe = eval_lua(
            "local scan0 = mew.classes.scan(); "
            "local chrono = mew.api.get('chronomancer_class'); "
            "local okAct = chrono.activate(false); "
            "local hashMod = mew.classes.contentHash(); "
            "local hasChrono = mew.classes.has('Chronomancer'); "
            "chrono.deactivate(false); "
            "local hashRestored = mew.classes.contentHash(); "
            "return string.format('db=%s|vanCnt=%d|abils=%d|act=%s|modHash=%s|hasC=%s|restored=%s', "
            "  tostring(scan0.spawnDbReady), scan0.vanillaCount or 0, scan0.abilityCount or 0, "
            "  tostring(okAct), tostring(hashMod), tostring(hasChrono), tostring(hashRestored))",
            args.rpc_port,
        )
        cls_kv = dict(part.split("=", 1) for part in cls_probe.split("|") if "=" in part)
        assert cls_kv.get("act") == "true" and cls_kv.get("hasC") == "true", f"Custom class activation failed: {cls_probe}"
        assert cls_kv.get("modHash", "").startswith("modded:") and cls_kv.get("restored") == "vanilla", (
            f"Expected modded->vanilla contentHash round-trip: {cls_probe}"
        )
        print(f"[PASS] Live Custom Class Registry & Lua SDK verified: {cls_probe}")

        # Wait for Mewgenics to finish intro splash and tick the main game thread (`Button::update` / `Level::update`)
        first_fc = wait_for(
            "main-thread game tick (mew.world.frameCount() > 0)",
            lambda: (lambda n: n if n > 0 else None)(int(eval_lua("return tostring(math.floor(mew.world.frameCount()))", args.rpc_port) or "0")),
            timeout=90.0,
            interval=0.4,
            proc=proc,
        )
        print(f"[PASS] Main-thread game tick active (frameCount={first_fc})")

        # 5. Core Lua SDK Verification (Timers, Hotkeys, Text, UI Buttons/Toasts, Audio, House & Difficulty Rework Demo)
        sdk_probe = eval_lua(
            "local hkId = mew.input.onKey('Ctrl+Shift+F11', function() end); "
            "local hkCnt = #mew.input.listKeys(); local hkOff = mew.input.offKey(hkId); "
            "mew.text.set('TEST_KEY', 'HelloSDK'); local txtOk = (mew.text.get('TEST_KEY') == 'HelloSDK'); mew.text.remove('TEST_KEY'); "
            "local btnId = mew.ui.addButton('MainMenu', 'SDK TEST', function() end); "
            "local btnCnt = #mew.ui.listButtons(); local btnRem = mew.ui.removeButton(btnId); "
            "mew.ui.toast('v0.11.0 SDK Live', 1200, 3); local toastOk = (mew.ui.activeToast() == 'v0.11.0 SDK Live'); "
            "local hs = mew.house.state(); local au = mew.audio.status(); "
            "local dr = mew.api.get('difficulty_rework'); "
            "local drEn = dr.enable(2, false); local drSt1 = dr.status(); "
            "dr.disable(false); local drSt0 = dr.status(); "
            "_G.__sdkTimerFired = false; "
            "mew.timers.after(30, function() _G.__sdkTimerFired = true end); "
            "return string.format('hk=%s:%d:%s|txt=%s|btn=%s:%d:%s|toast=%s|hs=%s|au=%s|dr=%s:%d:%s|el=%d|fc=%d', "
            "  tostring(hkId > 0), hkCnt, tostring(hkOff), tostring(txtOk), "
            "  tostring(btnId > 0), btnCnt, tostring(btnRem), tostring(toastOk), "
            "  tostring(type(hs) == 'table'), tostring(type(au) == 'table'), "
            "  tostring(drEn and drSt1.active), drSt1.tier or 0, tostring(not drSt0.active), "
            "  math.floor(mew.world.elapsedMs()), math.floor(mew.world.frameCount()))",
            args.rpc_port,
        )
        sdk_kv = dict(part.split("=", 1) for part in sdk_probe.split("|") if "=" in part)
        assert sdk_kv.get("txt") == "true" and sdk_kv.get("toast") == "true", f"Live text/toast failed: {sdk_probe}"
        assert sdk_kv.get("hk", "").startswith("true:") and sdk_kv.get("hk", "").endswith(":true"), (
            f"Live hotkey register/unregister failed: {sdk_probe}"
        )
        assert sdk_kv.get("btn", "").startswith("true:") and sdk_kv.get("btn", "").endswith(":true"), (
            f"Live custom SWF button register/remove failed: {sdk_probe}"
        )
        assert sdk_kv.get("dr") == "true:2:true", f"Live difficulty_rework_demo cycle failed: {sdk_probe}"
        assert int(sdk_kv.get("el", "0")) > 0 and int(sdk_kv.get("fc", "0")) > 0, (
            f"Live elapsedMs/frameCount failed: {sdk_probe}"
        )

        timer_fired = wait_for(
            "mew.timers.after(30, ...) main-thread callback firing",
            lambda: "true" if eval_lua("return tostring(_G.__sdkTimerFired == true)", args.rpc_port) == "true" else None,
            timeout=4.0,
            proc=proc,
        )
        assert timer_fired == "true"
        assert_zero_native_errors(args.rpc_port, "Live lean v0.11.0 Lua SDK Verification")
        print(f"[PASS] Live lean v0.11.0 Lua SDK verified (timerFired=true): {sdk_probe}")

        final_errs = rpc_call("ERRORS", port=args.rpc_port)["errors"]
        assert len(final_errs) == 0, f"Captured errors during run: {final_errs}"
        print("[PASS] Zero native error dialogs, zero VEH exceptions, zero Lua errors!")
        print("\n=== ALL LEAN CORE v0.11.0 ZERO-MOUSE LIVE VERIFICATION TESTS PASSED ===")
        return 0

    except Exception as ex:
        print(f"\n[FAIL] {ex}", file=sys.stderr)
        try:
            errs = rpc_call("ERRORS", port=args.rpc_port)
            print("[DIAG] Captured errors:", errs, file=sys.stderr)
            logs = rpc_call("LOG 40", port=args.rpc_port)
            print("[DIAG] Recent modthemew.log:", file=sys.stderr)
            for line in logs.get("lines", []):
                print("  ", line, file=sys.stderr)
        except Exception:
            for log_name in ("modthemew_errors.log", "modthemew.log", "modthemew_boot.log", os.path.join("mod_logs", "chainloader.log")):
                lf = game_dir / log_name
                if lf.exists():
                    tail = "\n".join(lf.read_text(errors="replace").splitlines()[-25:])
                    print(f"[DIAG] {log_name} (tail):\n{tail}", file=sys.stderr)
        return 1

    finally:
        if proc is not None and not args.keep_open:
            try:
                rpc_call("QUIT", port=args.rpc_port, timeout=2.0)
                proc.wait(timeout=6.0)
            except Exception:
                if proc.poll() is None:
                    proc.terminate()
                    try:
                        proc.wait(timeout=4.0)
                    except Exception:
                        proc.kill()
        if not args.keep_open:
            cleanup_staged_plugins(game_dir, staged_plugins, created_plugins_dir, boot_dir=boot_dir)
            cleanup_staged_manifests(staged_manifests)
        if created_appid and appid_file.exists():
            appid_file.unlink()


if __name__ == "__main__":
    sys.exit(main())
