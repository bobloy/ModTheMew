# Built-In In-Game VS/Co-op Menu & Zero-`-dev_mode` Battle Launcher — Verified RE Targets, ABI & NativeAOT Recipes

Verified on **2026-12-27** against installed Steam `Mewgenics.exe` (`v1.1.21239`, buildid `25143593`, `22,019,072` bytes, SHA256 `4127CD6A792AE528BCA6F65A8873DD61789591937D87656C2B586A5E30EB77EA`, ImageBase `0x140000000`), matching `game/re/Mewgenics.pdb` (`83,370` symbols), `game/re/headers/` (`516` reconstructed C++ headers), and `game/unpacked/swfs/ui.swf` (`46,286,671` bytes, `1280x720` stage).

Re-verify every AOB signature in this document offline at any time with:

```powershell
python tools/ghidra_relocate.py --verify-doc docs/re_builtin_menu_targets.md
```

---

## 1. Zero-`-dev_mode` Programmatic Battle Arena Launch & Save Isolation

### 1.1 Trace of `-dev_mode` Startup & `Combat Debug` Click Pipeline

1. **Unconditional `MewDirector` Initialization in Normal Builds (`glaiel::GameBase::init` @ `0x750F90`):**
   - Before checking `dev_mode`, `GameBase::init` creates the persistent `"Shared"` scene and calls `Scene::CreateComponent<MewDirector>` (`0x758650`), which synchronously executes `MewDirector::init("test00.sav")` (`0x3A6B90`).
   - Because `"test00.sav"` is passed at startup, `MewDirector::init` sets `MewDirector::instance` (`.data` `0x13DAC30`, already resolved dynamically at runtime by `ModTheMewCore.CapturedDirector` via `"More than one mew director"`), sets `md->realsave = 0` (`+0x715`), and initializes `SpawnDatabase`, `cat_db` (`+0x598`), `progression` (`+0x5A8`), `inventory`, and `troll_engine` **even when `-dev_mode` is omitted**.
2. **Where `dev_mode` Is Checked (`0x75195E..0x751A25` inside `GameBase::init`):**
   - At `0x751985`, `GameBase::init` calls `AppSettings::GetBool(&app->Settings, "dev_mode", false, false)`.
   - **If `dev_mode == true` and `!GameBase::force_no_dev_menu` (`0x13C1950`):** calls `MewDirector::LoadDebugMenu()` (`0x3AF490`), which sets `md->debug_mode = 1` (`+0x78D`), calls `Director::AddScene("House")`, and attaches `glaiel::HousePlaceholder` (`HousePlaceholder::init` @ `0x314B80`), completely bypassing `MainMenu` (`TitleScreen`).
   - **If `dev_mode == false` (normal Steam launch):** reseeds `RandomState` at `TLS + 0x178` and `TLS + 0x198` (`0x94F0A0`) and plays `SwfCutscene::PlayCutscene("game_intro", cb@0x7599C0, ...)`. Completion callback `0x7599C0` calls `Director::AddScene(director, "MainMenu")` (`0x9D4950`) followed by `Scene::Create<MainMenu>(scene)` (`0x1BDEA0` -> `MainMenu::init` @ `0x1B8A90`).
3. **Exact Function Called by `Combat Debug` (`0x32FFE0`, bound in `HousePlaceholder` @ `0x32639D`):**
   - Clicking `Combat Debug` on `HousePlaceholder` invokes lambda `0x32FFE0`, which executes seven steps on the main game thread:
     1. `*(byte*)(md + 0x780) = 1;` (`md->combat_debug = true`)
     2. Copies `dbg_difficulty` (`0`) into `md->progression` (`*(nint*)(md + 0x5A8)`) at `+0x410`, `+0x428`, `+0x440`, and sets `*(int*)(md + 0x6DC) = 1` (`md->current_act = 1`).
     3. Marks the current scene for end-of-frame deletion: `*(byte*)(curScene + 0x4DB) = 1` (`Scene::deleted = true`).
     4. Reseeds combat RNG stream `TLS + 0x178` via `RandomState::reseed` (`0x94F0A0`).
     5. `Scene* battleScene = Director::AddScene(director, "Battle");` (`0x9D4950`)
     6. `Entity* entity = Scene::CreateEntity(battleScene);` (`0x96B3E0`)
     7. `TacticsTest* tt = Scene::CreateComponent<TacticsTest>(battleScene, entity);` (`0x31C3E0`)
   - `Scene::CreateComponent<TacticsTest>` allocates `TacticsTest` (`sizeof = 0x120`, `TypeId = 1991`) and synchronously runs `TacticsTest::init("blank", false, false, false)` (`0x833390`), instantiating:
     - `TacticsGrid` (`TypeId = 1989`, `10x10` `"blank"` tile board)
     - `TurnControl` (`TypeId = 2133`)
     - `Level` (`TypeId = 1214`, with `Level::spawn_players` @ `0x35C3E0`)
     - `CombatMenu` (`TypeId = 546`), `StatusMenu`, `TurnOrderUI`, and 7 combat `Camera` components (`TypeId = 19`).

### 1.2 Critical Save-Isolation Discovery: `combat_debug` (`+0x780`) + `combat_debug_nocats` (`+0x781`)

Disassembly of `Level::spawn_players` (`0x35C3E0`, specifically `0x35C936..0x35CA38`) and `MewDirector::DebugGenAdventureCats` (`0x3B24C0`) revealed a critical distinction between launching from `MainMenu` (`"test00.sav"`, `realsave == 0`) versus launching from an active `House` campaign session (`realsave == 1`):

- **Hazard if `combat_debug_nocats == 0`:** When `md->combat_debug == 1` (`+0x780`) and `md->combat_debug_nocats == 0` (`+0x781`), `Level::spawn_players` calls `MewDirector::DebugGenAdventureCats` (`0x3B24C0`), which allocates debug cats inside `md->cat_db` (`+0x598`) and overwrites `md->current_battle_cats` (`+0x5B8`).
- **Built-In Engine Bypass (`combat_debug_nocats = 1`):** Setting **both** `*(byte*)(md + 0x780) = 1` (`combat_debug = true`) **and** `*(byte*)(md + 0x781) = 1` (`combat_debug_nocats = true`) immediately before `SceneCreateTacticsTest` hits `0x35C936` inside `Level::spawn_players`:
  ```asm
  0x35C936: cmp  byte ptr [rax + 0x781], 0   ; md->combat_debug_nocats
  0x35C93D: je   0x35C949                    ; if 0 -> calls DebugGenAdventureCats (MUTATES cat_db!)
  0x35C93F: mov  byte ptr [rax + 0x781], 0   ; auto-clears combat_debug_nocats = 0
  0x35C946: jmp  0x35D05D                    ; skips straight to epilogue with 0 debug cats!
  ```
  `md->cat_db` and `md->current_battle_cats` are never read or mutated, and the `"Battle"` scene opens as a clean `10x10` empty grid ready for `CatSpawner` / `VsArena.StartMatch`.
- **Keep `md->debug_mode` (`+0x78D`) at `0`:** Never set `md->debug_mode = 1`. Leaving `debug_mode == 0` preserves real progression unlock checks and prevents `PauseMenu` / `ReturnToHouse*` from branching into `LoadDebugMenu()`.
- **Four Independent Proofs That Campaign Saves Cannot Be Touched During VS `"Battle"`:**
  1. **`Level::update` (`0x3611E0`):** Checks `if (md->combat_debug != 0)` at `0x3613F4` (win branch), `0x362270` (defeat branch), and `0x3624C4` (post-turn settlement), bypassing all campaign victory rewards, injuries, permadeath, `ReturnToMap`, `ReturnToHouseFail`, and `AutoSaveAdventure`.
  2. **`PauseMenuScene::AutoSaveForQuit` (`0x296BA0`):** At `0x296BE5`, calls `Director::GetActiveScene("Battle")`; when non-null, jumps straight to `0x296FA7` (`ret`) without calling `AutoSaveAdventure` or `AutoSaveHouse`.
  3. **`PauseMenuScene::TryCleanQuit` (`0x2972A0`):** At `0x2972EA`, checks `md->savescum_flag_on_quit` (`*(int*)(md + 0x710)`) and `md->savescum_took_action` (`*(byte*)(md + 0x714)`). Because `MewDirector::DoBattle` is never called (and our launcher explicitly zeroes `+0x710` and `+0x714`), quitting never displays `{POPUP_TRY_SAVESCUM_BATTLE}` and never triggers `TrollEngine::TriggerSaveScum`.
  4. **Read-Only SQLite & Summon-Clone Marker:** `CatDatabase.ReadRetiredCats()` opens the `.sav` file with `SQLITE_OPEN_READONLY` (`1`), and `CatSpawner` stamps `CatData.SaveId (+0xC48) = ~0ULL`.

### 1.3 Clean Return From VS `"Battle"` to `MainMenu` or `House`

- **Zero-Hardcoded-RVA Singleton Derivation:**
  Every `glaiel::Component` (including `MewDirector` at `ModTheMewCore.CapturedDirector`, `MainMenu`, `PauseMenu`, `Button`, and `TurnControl`) stores:
  - `Scene* scene = *(nint*)(comp + 0x20);`
  - `Director* director = *(nint*)(comp + 0x28);`
  - `ApplicationBase* app = director - 0x180;` (`Director` is an embedded value field at `ApplicationBase + 0x180`, verified in `Application.h` and `ApplicationBase` disassembly at `0x9BA6A4: lea rcx, [rsi + 0x180]`).
- **Primary Return Path — Non-Destructive `SuspendScene` / `ResumeScene`:**
  1. Before creating `"Battle"`, detect whether `"House"` or `"MainMenu"` is active via `Director::GetActiveScene` (`0x9D4AF0`), record `_originSceneName` (`"House"` or `"MainMenu"`), save `_savedCurrentAct = *(int*)(md + 0x6DC)`, and call **`Director::SuspendScene(director, _originSceneName)` (`0x9D4C80`)** (sets `scene->suspended = 1` at `Scene + 0x4DA`, freezing all updates, rendering, and input on `"House"` or `"MainMenu"` while preserving the entire scene intact in memory).
  2. When leaving the VS match (via the Pause Menu **`LEAVE VS MATCH`** button, Lobby UI, or Lua/DevRPC):
     - If `PauseMenuScene` (`TypeId = 1460` on `"Shared"`) has `paused != 0` (`+0xC0`), call `PauseMenuScene::unpause_now` (`0x289930`).
     - Reset `VsArena.Reset()`, `*(byte*)(md + 0x780) = 0` (`combat_debug = false`), `*(byte*)(md + 0x781) = 0`, `*(int*)(md + 0x6DC) = _savedCurrentAct`, `*(int*)(md + 0x710) = 0`, `*(byte*)(md + 0x714) = 0`.
     - Call **`Director::DestroyScene(director, "Battle")` (`0x9D4E00`)** (marks `battleScene->deleted = 1` at `+0x4DB` and flushes SWF atlas state at end of frame).
     - Call **`Director::ResumeScene(director, _originSceneName)` (`0x9D4D40`)** (clears `originScene->suspended = 0` at `+0x4DA`).
     - Re-activate the resumed scene's main `Camera*` (`TypeId = 19`) via **`Camera::make_main(cam)` (`0x978270`)** (for `"House"`, `*(nint*)(houseComp + 0x58)` is `House::maincam`; for `"MainMenu"`, `originScene->ComponentLists[19][0]`).
- **Fallback Title Screen Return Path (if no suspended origin scene exists):**
  - Destroy `"Battle"` via `Director::DestroyScene(director, "Battle")`, then call `Scene* s = Director::AddScene(director, "MainMenu")` (`0x9D4950`) + `Scene::Create<MainMenu>(s)` (`0x1BDEA0`) to enter `TitleScreen` immediately without replaying the boot cutscene (or set `*(byte*)(app + 0xDA0) = 1`, `ApplicationBase::soft_reset_requested = true`, matching `QuitToMenuTransition` @ `0x29FDFA`).

---

## 2. Built-In In-Game Button Injection: SWF Anatomy, Option A vs Option B & Concrete Recommendation

### 2.1 `ui.swf` Anatomy of `TitleScreen` (`MainMenu`) & `PauseMenu`

Parsed directly from `game/unpacked/swfs/ui.swf` (`1280x720` stage) and cross-checked against `MainMenu::init` (`0x1B8A90`) and `PauseMenu::SetupMainSidebar` (`0x28B620`):

- **`TitleScreen` (`DefineSprite charId = 2624`, attached by `MainMenu::init` @ `0x1B8A90`):**
  - `TitleScreen` contains **no hidden `Combat Debug` or developer button** in `ui.swf` (developer mode skips `MainMenu` altogether in `GameBase::init`).
  - `MainMenu::init` stores `MenuPanel* panel` at `MainMenu + 0x38` and registers **exact 4 buttons** inside `Symbol598_1115` (`charId = 2592`, placed at stage `(320.30, 566.30)`, `49` slide-in animation frames), spaced **`67.0 px`** apart vertically. Every row wraps the shared self-contained 80-frame button `DefineSprite` (`charId = 2587`, frame labels `'up'`, `'over'`, `'down'`, `'disabled'`, child `'label'` `DynamicTextBox` `[-2..295.75, -2..33.05]`, child `'bounds'` hitbox `[-86.1..281.1, -41.2..41.4]`) inside a **1-frame row wrapper sprite**:
    1. `"btn_play"` -> wrapper `charId = 2591` at local `(0, -100.5)` -> stage `(38.25, 465.80)` | loc key `"MAIN_MENU_PLAY"` | `Button+0x1F8` = `"MainMenu_Button_Play"`
    2. `"btn_settings"` -> wrapper `charId = 2590` at local `(0, -33.5)` -> stage `(38.25, 532.80)` | loc key `"MAIN_MENU_SETTINGS"` | `Button+0x1F8` = `"MainMenu_Button_Settings"`
    3. `"btn_feedback"` -> wrapper `charId = 2589` at local `(0, +33.5)` -> stage `(38.25, 599.80)` | loc key `"MAIN_MENU_MEOW"` (`"MEOW"` easter-egg SFX @ `0x1B9140`) | `Button+0x1F8` = `"MainMenu_Button_Meow"`
    4. `"btn_quit"` -> wrapper `charId = 2588` at local `(0, +100.5)` -> stage `(38.25, 666.80)` | loc key `"MAIN_MENU_QUIT"` | `Button+0x1F8` = `"MainMenu_Button_Quit"`
  - The Title Logo bottom sits at stage `y = 135.1`, leaving **`330.7 px` of open vertical space** above `PLAY` (`y = 465.8`). Placing our cloned button at `translatey - 67.0f` lands at stage **`(38.25, 398.80)`** — exact `67.0 px` visual rhythm above `PLAY`, `263.7 px` below the logo, zero overlap.
- **`PauseMenu` (`DefineSprite charId = 2732` / `PauseMenu2 charId = 1074`, configured by `PauseMenu::SetupMainSidebar` @ `0x28B620`):**
  - Registers `"pb_resume"` `(325.4, 384.45)`, `"pb_settings"` `(325.4, 446.55)`, **`"pb_abandon"` `(325.4, 508.65)`**, and `"pb_savequit"` `(325.4, 570.75)`.
  - At `0x28C022`, whenever `md->current_act == 0` (always true in `House`, and true when we keep `current_act == 0` or `combat_debug == 1` in VS `"Battle"`), `SetupMainSidebar` hides and disables `"pb_abandon"` (`pbAbandon->state = 4` at `+0x2F0`, `clip->flags &= ~0x20` at `+0x08`), leaving a genuine pre-positioned native `Button` slot unused right in the middle of the Pause sidebar.

### 2.2 Two Native SWF Traps Uncovered by Disassembly (Do NOT Do These)

1. **Trap 1 — Calling `MenuPanel::register_button` (`0x97C070` / `0x97C2B0`) with a non-existent SWF child name:**
   - If `MovieClip::getChildByName` returns `nullptr`, `MenuPanel::register_button` calls `DebugLogger::Error` and executes a hardcoded **`int3` (`0x97C4EA`)**, crashing the process immediately.
2. **Trap 2 — Calling virtual `vtable[13]` `DisplayObjectContainer::clone()` (`0x99BC10`) on a `MovieClip*`:**
   - `MovieClip` (`sizeof = 0xF0`) does **not** override `DisplayObjectContainer::clone()`, so `vtable[13]` allocates only `0xD0` bytes from `DisplayObjectContainer::_allocator` with `DisplayObjectContainer::vftable`. Passing that `0xD0` object to `Button` reads out-of-bounds `MovieClip` fields at `+0xD0..+0xEF` (`mcData`, `currentFrame`, `totalFrames`) and crashes.
   - **Verified Safe Native Allocator (`DefineSprite::createDisplayObject` @ `0xA583D0`):** Disassembly of `0xA583D0` proves it reads **only** `*(MovieClipData**)(rcx + 0x130)` (`DefineSprite::mcdata_merged`), resolves `MovieClip::_allocator` via RIP-relative `.text` addressing, allocates a full `0xF0`-byte `MovieClip`, and tail-calls `MovieClip::MovieClip(mem, mcData)` (`0x9A7C00`). Passing a stack-allocated `0x140`-byte buffer with `+0x130 = *(nint*)(playClip + 0xD0)` creates a 100% authentic `MovieClip*` with **zero `.data` RVAs**.

### 2.3 Option A vs Option B Comparison & Recommendation

| Criterion | **Option A (RECOMMENDED): Native SWF `MovieClip` Clone on `MainMenu::init` + Unused `pb_abandon` Reuse on `PauseMenu::SetupMainSidebar`** | Option B1: Relabel Vanilla `MEOW` (`btn_feedback`) on `TitleScreen` | Option B2: External `MewUI` DLL or Custom OpenGL/ImGui Overlay |
|---|---|---|---|
| **Zero `-dev_mode` required** | **Yes** — runs directly on retail `MainMenu`, `House`, and `Battle` | Yes | Yes (if present/hooked) |
| **Preserves all vanilla buttons** | **Yes** — `PLAY`, `SETTINGS`, `MEOW`, and `QUIT` stay 100% intact | **No** — destroys the beloved `MEOW` button and gets overwritten on `MainMenu::OnChangedLanguage` (`0x1B97C0`) | Yes |
| **Visual, audio & gamepad integration** | **100% Native** — authentic SWF typography, `Curves::EaseInOut` hover tween, `MainMenu_Button_Play_Click` FMOD SFX, intro slide-in animation, and D-pad/keyboard focus via `ButtonManager::generate_buttonnav` | Native look, wrong `"MainMenu_Button_Meow"` SFX unless patched | Non-native look; `MewUI` is an optional third-party mod often not installed; retail scenes do not render ImGui without custom GL swap hooks |
| **SWF timeline & GC safety** | **100% Safe** — attached to `btn_play`'s **1-frame** wrapper `Sprite 2591` (`frameCount == 1`, never timeline-purged; auto-freed with `MainMenu` scene) | Safe | N/A or GL context risk |
| **House & In-Battle exit coverage** | **Yes** — re-enables hidden `pb_abandon` in `PauseMenu` as **`VERSUS / CO-OP`** in `House` and **`LEAVE VS MATCH`** in VS `"Battle"` | Title Screen only | Requires separate pause hook anyway |
| **Zero-mouse `UiAutomation` / `mew_ctl.py` compatibility** | **100% Compatible** — `Button::update` + `Button::Click` (`0x97E8E0`) fire identically for mouse, gamepad, and `UiAutomation.ClickButtonSync("VERSUS / CO-OP")` | Compatible | Not visible to `Button::update` / `mew_ctl.py` |

**Concrete Recommendation:** Implement **Option A**:
1. **Post-hook `MainMenu::init` (`0x1B8A90`):** Clone `btn_play`'s `MovieClip` via `DefineSpriteCreateDisplayObject` (`0xA583D0`), shift `translatey` (`+0x74`) by `-67.0f` to stage `(38.25, 398.80)`, add to `btn_play`'s 1-frame parent `rowWrapper` (`DisplayObjectContainerAddChild` @ `0x999B90`), create a native `Button` component via `SceneCreateButtonBare` (`0x320120`), assign wide label `L"VERSUS / CO-OP"` (`StdWStringAssign` @ `0x05B150` + `ButtonFixLabel` @ `0x97EC60`), copy `btn_play`'s hover curve and `"MainMenu_Button_Play"` sound prefix (`StdStringAssign` @ `0x0520D0`), stamp `Button::userdata` (`+0x218`) = `0x4D544D5F56533031UL` (`"MTM_VS01"`), register label `"VERSUS / CO-OP"` with `UiAutomation`, and call `ButtonManagerGenerateNav(bmanager, 0.0)` (`0x981020`).
2. **Post-hook `PauseMenu::SetupMainSidebar` (`0x28B620`):** Look up `"pb_abandon"` via `MenuPanelGetButton` (`0x97C4F0`). Whenever `pb_abandon` is disabled/hidden (`*(int*)(pbAbandon + 0x2F0) == 4`):
   - If `"Battle"` is active and `(VsArena.CurrentMatch.Active || *(byte*)(md + 0x780) != 0)`: make `pb_abandon` visible (`clip->flags |= 0x20`) and enabled (`state = 0`), set label `L"LEAVE VS MATCH"`, and stamp `userdata = 0x4D544D5F56534558UL` (`"MTM_VSEX"`).
   - Else if `"House"` is active (`*(int*)(md + 0x6DC) == 0`): make `pb_abandon` visible and enabled, set label `L"VERSUS / CO-OP"`, and stamp `userdata = 0x4D544D5F56533031UL` (`"MTM_VS01"`).
3. **Hook `Button::Click` (`0x97E8E0`, already resolved as `ButtonClick`):** Inspect `*(ulong*)(thisBtn + 0x218)`. When `MTM_VS01` or `MTM_VSEX`, temporarily zero `*(nint*)(thisBtn + 0xF0)` (`onclick._Impl*`) across `_origButtonClick(thisBtn, force)` and restore it immediately afterward — playing the authentic FMOD click SFX and honoring `IsEnabled`/cooldown while guaranteeing `pb_abandon`'s `AbandonRun` lambda never executes and `~Button()` destroys `onclick` without leaking.
   - `MTM_VS01` opens the VS/Co-op Lobby (`LobbyBridge.SetVisible(true)` + refreshes retired-cat roster from `.sav`), and when `LobbyBridge` fires `"vs.lobby_launch"` while on `"MainMenu"` or `"House"`, the game-thread pump automatically calls `LaunchVsBattleArenaOnGameThread()` before `VsArena.StartMatch(...)`.
   - `MTM_VSEX` queues `ReturnFromVsBattleOnGameThread()`, unpausing, destroying `"Battle"`, and resuming `"House"` or `"MainMenu"` with zero save writes.

---

## 3. Verified Hook & Call Target Catalog (29/29 Unique on `v1.1.21239`)

Every AOB below resolves with **`matches == 1`**, **`LooksLikeFunctionStart == true`**, and **`RIP14:SAFE`** (`rip_safe_14b == true`, zero RIP-relative operands or PC-relative branches in the first 14+ prologue bytes) on `Mewgenics.exe` (`v1.1.21239`).

### 3A. Scene, Director & Zero-`-dev_mode` Battle Lifecycle Targets (13 Targets)

| Key | RVA (`v1.1.21239`) | C++ Prototype & MSVC x64 Register ABI | Stolen / RIP-Safety | Verified Unique Masked AOB |
|---|---|---|---|---|
| `MewDirectorInit` | `0x3A6B90` | `void glaiel::MewDirector::init(std::string saveFileName)`<br>`RCX`=MewDirector* this, `RDX`=std::string* saveFileName (**by-val, callee-destroyed**) -> `void` (hooks startup `"test00.sav"` & slot loads to cache `MewDirector*`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00` |
| `FindMewDirectorAnywhere` | `0x3640A0` | `glaiel::MewDirector* glaiel::Component::FindObjectOfTypeAnywhere<glaiel::MewDirector>()`<br>`RCX`=any Component* -> `RAX`=MewDirector* (scans `Director::scenes` for TypeId `1292` = `0x50C`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B 69 18 33 F6 48 8B 45 08 48 8B 10 48 8B 42 08 48 2B 02 48 C1 F8 03 48 85 C0 74 ?? 33 FF 0F 1F 40 00 66 0F 1F 84 00 00 00 00 00 48 8B 02 48 8B 1C 07 80 BB DB 04 00 00 00 75 ?? BA 0C 05 00 00` |
| `DirectorAddScene` | `0x9D4950` | `glaiel::Scene* glaiel::Director::AddScene(std::string sceneName)`<br>`RCX`=Director* this (`*(comp + 0x28)`), `RDX`=std::string* sceneName (**by-val, callee-destroyed**) -> `RAX`=Scene* *(already in `GameResolver.cs`)* | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 18 48 89 74 24 20 48 89 54 24 10 57 48 83 EC 20` |
| `DirectorGetScene` | `0x9D4A20` | `glaiel::Scene* glaiel::Director::GetScene(std::string sceneName)`<br>`RCX`=Director* this, `RDX`=std::string* sceneName (**by-val, callee-destroyed**) -> `RAX`=Scene* (includes suspended scenes, skips `deleted`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 20 4C 8B 21` |
| `DirectorGetActiveScene` | `0x9D4AF0` | `glaiel::Scene* glaiel::Director::GetActiveScene(std::string sceneName)`<br>`RCX`=Director* this, `RDX`=std::string* sceneName (**by-val, callee-destroyed**) -> `RAX`=Scene* (returns non-null only if `!suspended && !deleted`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 41 54 41 55 41 56 41 57 48 83 EC 20 4C 8B 29` |
| `DirectorSuspendScene` | `0x9D4C80` | `void glaiel::Director::SuspendScene(std::string sceneName)`<br>`RCX`=Director* this, `RDX`=std::string* sceneName (**by-val, callee-destroyed**) -> `void` (sets `scene->suspended = 1` at `+0x4DA`) | 5B:`5B`, 14B:`16B` / `RIP14:SAFE` | `48 89 5C 24 18 48 89 74 24 20 41 57 48 83 EC 20 48 8B 41 08 48 8B DA 48 8B 11 33 F6 48 2B C2 4C 8B F9 48 C1 F8 03 48 85 C0 74 ?? 48 89 7C 24 30 4C 89 74 24 38 44 8B F6 0F 1F 84 00 00 00 00 00 48 83 7B 18 0F 49 8B 3C 16 48 8B D3 48 8D 8F B8 04 00 00 76 ?? 48 8B 13 48 83 79 18 0F 4C 8B 41 10 76 ?? 48 8B 09 4C 3B 43 10 75 ?? 4D 85 C0 74 ?? E8 ?? ?? ?? ?? 85 C0 75 ?? C6 87 DA 04 00 00 01` |
| `DirectorResumeScene` | `0x9D4D40` | `void glaiel::Director::ResumeScene(std::string sceneName)`<br>`RCX`=Director* this, `RDX`=std::string* sceneName (**by-val, callee-destroyed**) -> `void` (clears `scene->suspended = 0` at `+0x4DA`) | 5B:`5B`, 14B:`16B` / `RIP14:SAFE` | `48 89 5C 24 18 48 89 74 24 20 41 57 48 83 EC 20 48 8B 41 08 48 8B DA 48 8B 11 33 F6 48 2B C2 4C 8B F9 48 C1 F8 03 48 85 C0 74 ?? 48 89 7C 24 30 4C 89 74 24 38 44 8B F6 0F 1F 84 00 00 00 00 00 48 83 7B 18 0F 49 8B 3C 16 48 8B D3 48 8D 8F B8 04 00 00 76 ?? 48 8B 13 48 83 79 18 0F 4C 8B 41 10 76 ?? 48 8B 09 4C 3B 43 10 75 ?? 4D 85 C0 74 ?? E8 ?? ?? ?? ?? 85 C0 75 ?? C6 87 DA 04 00 00 00` |
| `DirectorDestroyScene` | `0x9D4E00` | `void glaiel::Director::DestroyScene(std::string sceneName)`<br>`RCX`=Director* this, `RDX`=std::string* sceneName (**by-val, callee-destroyed**) -> `void` (marks `scene->deleted = 1` at `+0x4DB` & invalidates SWF atlas) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 81 EC 80 00 00 00 48 8B FA` |
| `SceneCreateEntity` | `0x96B3E0` | `glaiel::Entity* glaiel::Scene::CreateEntity()`<br>`RCX`=Scene* this -> `RAX`=Entity* | 5B:`6B`, 14B:`16B` / `RIP14:SAFE` | `40 57 48 83 EC 20 80 B9 B0 04 00 00 00 48 8B F9 74 ?? 33 C0 48 83 C4 20 5F C3 B9 40 00 00 00` |
| `SceneCreateTacticsTest` | `0x31C3E0` | `glaiel::TacticsTest* glaiel::Scene::CreateComponent<glaiel::TacticsTest>(glaiel::Entity* entity)`<br>`RCX`=Scene* battleScene, `RDX`=Entity* -> `RAX`=TacticsTest* (synchronously calls `TacticsTest::init("blank", false, false, false)`) | 5B:`5B`, 14B:`17B` / `RIP14:SAFE` | `48 89 5C 24 20 55 48 83 EC 50 80 B9 B0 04 00 00 00` |
| `SceneCreateMainMenu` | `0x1BDEA0` | `glaiel::MainMenu* glaiel::Scene::Create<glaiel::MainMenu>()`<br>`RCX`=Scene* mainMenuScene -> `RAX`=MainMenu* (creates `Entity` + `MainMenu` and calls `MainMenu::init()`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B F9 80 B9 B0 04 00 00 00 74 ?? 33 C0 48 8B 5C 24 38 48 8B 74 24 40 48 83 C4 20 5F C3 E8 ?? ?? ?? ?? 48 8B F0 80 BF B0 04 00 00 00 74 ??` |
| `CameraMakeMain` | `0x978270` | `void glaiel::Camera::make_main()`<br>`RCX`=Camera* this -> `void` (restores active render/input camera when resuming `"House"` or `"MainMenu"`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B 41 18 48 8B F9` |
| `RandomStateReseed` | `0x94F0A0` | `void glaiel::RandomState::reseed()`<br>`RCX`=RandomState* (`MTM_GetTlsRngStream()`) -> `void` (reseeds combat `TLS + 0x178` stream before arena creation) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 56 48 83 EC 40 48 8B 05 ?? ?? ?? ?? 49 BE B3 01 00 00 00 01 00 00` |

### 3B. Native SWF `MovieClip` Cloning, `MainMenu`, `PauseMenu` & `Button` Injection Targets (16 Targets)

| Key | RVA (`v1.1.21239`) | C++ Prototype & MSVC x64 Register ABI | Stolen / RIP-Safety | Verified Unique Masked AOB |
|---|---|---|---|---|
| `MainMenuInit` | `0x1B8A90` | `void glaiel::MainMenu::init()`<br>`RCX`=MainMenu* this -> `void` (post-hook clones `btn_play` into native `"VERSUS / CO-OP"` button on `TitleScreen`) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 00 FE FF FF` |
| `PauseMenuSetupMainSidebar` | `0x28B620` | `void glaiel::PauseMenu::SetupMainSidebar(bool animate)`<br>`RCX`=PauseMenu* this, `DL`=bool animate -> `void` (post-hook enables hidden `pb_abandon` as `"VERSUS / CO-OP"` in `House` or `"LEAVE VS MATCH"` in VS `"Battle"`) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 90` |
| `PauseMenuSceneUnpauseNow` | `0x289930` | `void glaiel::PauseMenuScene::unpause_now()`<br>`RCX`=PauseMenuScene* this -> `void` (closes pause overlay cleanly before destroying VS `"Battle"`) | 5B:`8B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 55 48 83 EC 70 80 B9 C0 00 00 00 00` |
| `HouseInit` | `0x1E02F0` | `void glaiel::House::init(bool isLoad, glaiel::MewSaveFile& save, bool flag)`<br>`RCX`=House* this, `DL`=bool isLoad, `R8`=MewSaveFile*, `R9B`=bool flag -> `void` (caches `House*` and `House::maincam` `+0x58`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D AC 24 E0 FE FF FF 48 81 EC 20 02 00 00 41 0F B6 F9` |
| `MenuPanelGetButton` | `0x97C4F0` | `glaiel::Button* glaiel::MenuPanel::get_button(std::string name, bool quiet)`<br>`RCX`=MenuPanel* this, `RDX`=std::string* name (**by-val, callee-destroyed**), `R8B`=bool quiet -> `RAX`=Button* (`nullptr` if absent without `int3`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 54 24 10 53 55 56 57 41 54 41 56 41 57 48 81 EC B0 00 00 00` |
| `DefineSpriteCreateDisplayObject` | `0xA583D0` | `glaiel::swf::DisplayObject* glaiel::swf::DefineSprite::createDisplayObject()`<br>`RCX`=DefineSprite* (reads **only** `*(MovieClipData**)(rcx + 0x130)`) -> `RAX`=genuine `0xF0`-byte `MovieClip*` allocated from `MovieClip::_allocator` | 5B:`6B`, 14B:`14B` / `RIP14:SAFE` | `40 53 48 83 EC 20 48 83 B9 30 01 00 00 00` |
| `DisplayObjectContainerAddChild` | `0x999B90` | `void glaiel::swf::DisplayObjectContainer::addChild(glaiel::swf::DisplayObject* child, bool notifyAdded)`<br>`RCX`=DisplayObjectContainer* parent, `RDX`=DisplayObject* child, `R8B`=bool (`1`) -> `void` | 5B:`5B`, 14B:`20B` / `RIP14:SAFE` | `48 89 5C 24 08 55 56 57 48 8D 6C 24 B9 48 81 EC C0 00 00 00 41 0F B6 F0` |
| `SceneCreateButtonBare` | `0x320120` | `glaiel::Button* glaiel::Scene::CreateComponent<glaiel::Button, glaiel::swf::MovieClip*, nullptr_t>(glaiel::Entity* entity, glaiel::swf::MovieClip*&& clip, nullptr_t&& cb)`<br>`RCX`=Scene*, `RDX`=Entity*, `R8`=MovieClip** (`&clipPtr`), `R9`=nint* (`&zeroPtr`) -> `RAX`=Button* (runs `Button::init` with empty `onclick` & `L""`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 4C 89 4C 24 20 57 41 56` |
| `ButtonInitClipW` | `0x97DFB0` | `void glaiel::Button::init(glaiel::swf::MovieClip* clip, std::function<void()> onClick, std::wstring label, glaiel::Camera* cam, glaiel::Renderer* renderer)`<br>`RCX`=Button*, `RDX`=MovieClip*, `R8`=std::function* (64B by-val), `R9`=std::wstring* (32B by-val), `[RSP+28]`=Camera*, `[RSP+30]`=Renderer* -> `void` | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `4C 89 4C 24 20 4C 89 44 24 18 55 53 56 57 41 54 41 56 41 57 48 8D 6C 24 E9` |
| `ButtonFixLabel` | `0x97EC60` | `void glaiel::Button::fix_label()`<br>`RCX`=Button* this -> `void` (formats `this->label` `+0x1B8` into SWF child `TextBox` `'label'` and updates `label_unformatted` `+0x1D8`) | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `4C 8B DC 49 89 5B 18 57 48 81 EC 80 00 00 00 48 8B F9 48 8B 59 48` |
| `ButtonManagerGenerateNav` | `0x981020` | `void glaiel::ButtonManager::generate_buttonnav(double angleBias)`<br>`RCX`=ButtonManager* (`*(btn + 0x90)`), `XMM1`=double (`0.0`) -> `void` (recomputes D-pad/arrow-key focus graph across all scene buttons) | 5B:`8B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 F2 0F 11 48 10 53 55 56 57 41 54` |
| `StdStringAssign` | `0x0520D0` | `std::string& std::string::assign(const char* ptr, size_t count)`<br>`RCX`=std::string* this, `RDX`=const byte* utf8, `R8`=nuint byteLen -> `RAX`=std::string* (allocates on game CRT heap if `count > 15`) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 6C 24 18 56 57 41 57 48 83 EC 20 48 8B 69 18` |
| `StdWStringAssign` | `0x05B150` | `std::wstring& std::wstring::assign(const wchar_t* ptr, size_t count)`<br>`RCX`=std::wstring* this, `RDX`=const char* utf16, `R8`=nuint charLen -> `RAX`=std::wstring* (allocates on game CRT heap if `count > 7`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 41 56 41 57 48 83 EC 20 48 8B 71 18` |
| `ButtonSetup` | `0x97E1F0` | `void glaiel::Button::Setup(std::string locKey, std::function<void()> onClick, ...)`<br>`RCX`=Button* this, `RDX`=std::string* locKey -> `void` *(already in `GameResolver.cs`)* | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `4C 8B DC 49 89 5B 08 49 89 6B 10 4D 89 4B 20 4D 89 43 18 56 57 41 56 48 81 EC 90 00 00 00 49 8B` |
| `ButtonUpdate` | `0x97E330` | `void glaiel::Button::late_update()`<br>`RCX`=Button* this -> `void` *(already in `GameResolver.cs` as `ButtonUpdate`; 60 FPS game-thread pump)* | 5B:`6B`, 14B:`14B` / `RIP14:SAFE` | `40 55 57 48 8B EC 48 83 EC 48 48 8B F9 48 8B 49` |
| `ButtonClick` | `0x97E8E0` | `void glaiel::Button::Click(bool force)`<br>`RCX`=Button* this, `DL`=bool force -> `void` *(already in `GameResolver.cs`; intercepts `userdata` `MTM_VS01` & `MTM_VSEX`)* | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 74 24 18 57 48 83 EC 60 33 F6 48 8B F9 40 38 71 59 74 ?? 84 D2 0F 84 ?? ?? ?? ?? 83 B9 FC 02 00 00 01` |

---

## 4. Exact Verified Struct Layouts & ECS Component TypeIds (`v1.1.21239`)

### 4.1 Core Engine & Director Layouts

```text
glaiel::Component (sizeof = 0x38)
  +0x00 : void**           vftable
  +0x08 : uint32_t         _objid
  +0x0E : bool             entity_enabled
  +0x0F : bool             deleted
  +0x10 : bool             enabled
  +0x18 : Entity*          entity
  +0x20 : Scene*           scene
  +0x28 : Director*        director          // == &ApplicationBase->director
  +0x30 : Transform*       transform

glaiel::ApplicationBase
  +0x180 : glaiel::Director director         // appPtr == directorPtr - 0x180 (verified @ 0x9BA6A4)
  +0xDA0 : bool             soft_reset_requested // set to 1 by QuitToMenuTransition @ 0x29FDFA

glaiel::Director (sizeof = 0x30)
  +0x00 : std::vector<Scene*> scenes         // [begin +0x00, end +0x08, cap +0x10]
  +0x18 : std::vector<Scene*> pending_scenes

glaiel::Scene (sizeof = 0x4E8)
  +0x18 : CustomVector<Component*>* ComponentLists // array indexed by TypeId (each slot = 0x10 B: int32 cap, int32 count, Component** data)
  +0x20 : CachedList**              CachedActiveComponentLists
  +0x4B0: bool                      shutting_down
  +0x4B8: std::string               name     // "Shared", "MainMenu", "House", "Battle"
  +0x4DA: bool                      suspended
  +0x4DB: bool                      deleted

glaiel::MewDirector : glaiel::Component
  +0x598 : CatDatabase*             cat_db
  +0x5A8 : AdventureProgression*    progression       // difficulty ints at +0x410, +0x428, +0x440
  +0x5B8 : std::vector<int64_t>     current_battle_cats
  +0x6DC : int32_t                  current_act       // 0 in House / MainMenu; >= 1 in campaign adventure
  +0x710 : int32_t                  savescum_flag_on_quit // keep 0 in VS mode!
  +0x714 : bool                     savescum_took_action  // keep 0 in VS mode!
  +0x715 : bool                     realsave          // 0 on "test00.sav", 1 on save slot 1..3
  +0x780 : bool                     combat_debug      // SET TO 1 for 100% campaign/save isolation!
  +0x781 : bool                     combat_debug_nocats // SET TO 1 before SceneCreateTacticsTest to skip DebugGenAdventureCats!
  +0x78D : bool                     debug_mode        // KEEP AT 0 (do not touch!)
```

### 4.2 UI, Menu & SWF Display Hierarchy Layouts

```text
glaiel::MainMenu : glaiel::Component (TypeId = 1243)
  +0x38 : MenuPanel*                panel             // "TitleScreen" MenuPanel

glaiel::PauseMenuScene : glaiel::Component (TypeId = 1460, lives on "Shared" scene)
  +0xC0 : bool                      paused

glaiel::PauseMenu : glaiel::Component
  +0x38 : PauseMenuScene*           owner_scene
  +0x48 : MenuPanel*                main_panel        // owns "pb_resume", "pb_settings", "pb_abandon", "pb_savequit"

glaiel::House : glaiel::Component (TypeId = 1094, lives on "House" scene)
  +0x58 : Camera*                   maincam

glaiel::MenuPanel : glaiel::Component
  +0x38 : Renderer*                 renderer
  +0x40 : MovieClip*                root
  +0x48 : std::map<std::string, Button*> buttons
  +0x58 : ButtonManager*            bmanager

glaiel::Button : glaiel::Component (sizeof = 0x308, TypeId = 16)
  +0x48 : swf::MovieClip*           clip
  +0x58 : bool                      selected
  +0x59 : bool                      disabled_flag
  +0x60 : double                    click_cooldown
  +0x68 : double                    cooldown_timer
  +0x90 : ButtonManager*            manager
  +0x98 : Renderer*                 renderer
  +0xA0 : Vec2D (double x, y)       center_offset     // 16 bytes (+0xA0..+0xAF)
  +0xB8 : std::function<void()>     onclick           // 64 bytes (+0xB8..+0xF7); _Impl* pointer is at +0xF0!
  +0x1B8: std::wstring              label             // 32 bytes; formatted into SWF TextBox by Button::fix_label()
  +0x1D8: std::wstring              label_unformatted // 32 bytes
  +0x1F8: std::string               sound_event_prefix// 32 bytes; Button::Click plays (prefix + "_Click")
  +0x218: int64_t / uint64_t        userdata          // 8 bytes; unused by vanilla MainMenu & pb_abandon!
  +0x2C8: CurveFunction*            tween_curve_hover // double(*)(double)
  +0x2D8: double                    tween_time_hover  // 0.1 on TitleScreen
  +0x2F0: int32_t                   state             // 0=UP, 1=OVER, 2=DOWN, 3=SELECTED, 4=DISABLED, 5=ENABLE
  +0x2FC: int32_t                   lock_mode

glaiel::swf::DisplayObject (sizeof = 0xB0)
  +0x08 : uint8_t  flags            // bit 0x20 = visible (1 = shown, 0 = hidden); copy mask 0x63 when cloning
  +0x0B : uint8_t  blendmode
  +0x18 : int32_t  clipdepth
  +0x38 : DisplayObjectContainer* parent
  +0x50 : Rect (4x float) rawbounds // 16 bytes (+0x50..+0x5F)
  +0x60 : Matrix3x2 (6x float) transform // +0x60=a, +0x64=b, +0x68=c, +0x6C=d, +0x70=translatex, +0x74=translatey
  +0x78 : ColorTransform xcolor     // 32 bytes (+0x78..+0x97)

glaiel::swf::DisplayObjectContainer : DisplayObject (sizeof = 0xD0)
glaiel::swf::MovieClip : DisplayObjectContainer (sizeof = 0xF0)
  +0xD0 : const MovieClipData*      mcData

glaiel::swf::DefineSprite (fake stack descriptor size = 0x140)
  +0x130: const MovieClipData*      mcdata_merged     // ONLY field read by DefineSprite::createDisplayObject @ 0xA583D0!
```

### 4.3 Verified `Scene->ComponentLists[TypeId]` Indices

Given `nint listsBase = *(nint*)(scene + 0x18);`, component list `typeId` has `int count = *(int*)(listsBase + typeId * 0x10 + 0x04);` and `nint* items = *(nint**)(listsBase + typeId * 0x10 + 0x08);`:

| Component Class | `TypeId` (Decimal) | `TypeId` (Hex) | `typeId * 0x10` | Scene |
|---|---|---|---|---|
| `glaiel::Button` | `16` | `0x010` | `0x0100` | Any UI scene |
| `glaiel::ButtonManager` | `17` | `0x011` | `0x0110` | Any UI scene |
| `glaiel::Camera` | `19` | `0x013` | `0x0130` | `"MainMenu"`, `"House"`, `"Battle"` |
| `glaiel::Character` | `505` | `0x1F9` | `0x1F90` | `"Battle"` |
| `glaiel::CombatMenu` | `546` | `0x222` | `0x2220` | `"Battle"` |
| `glaiel::House` | `1094` | `0x446` | `0x4460` | `"House"` |
| `glaiel::Level` | `1214` | `0x4BE` | `0x4BE0` | `"Battle"` |
| `glaiel::MainMenu` | `1243` | `0x4DB` | `0x4DB0` | `"MainMenu"` |
| `glaiel::MewDirector` | `1292` | `0x50C` | `0x50C0` | `"Shared"` |
| `glaiel::PauseMenuScene` | `1460` | `0x5B4` | `0x5B40` | `"Shared"` |
| `glaiel::PlayerBrain` | `1491` | `0x5D3` | `0x5D30` | `"Battle"` |
| `glaiel::TacticsGrid` | `1989` | `0x7C5` | `0x7C50` | `"Battle"` |
| `glaiel::TacticsTest` | `1991` | `0x7C7` | `0x7C70` | `"Battle"` |
| `glaiel::TurnControl` | `2133` | `0x855` | `0x8550` | `"Battle"` |

---

## 5. Ready-to-Paste `GameResolver.cs` Additions (25 New `SignatureCatalog` Entries)

`DirectorAddScene`, `ButtonSetup`, `ButtonUpdate`, and `ButtonClick` are already in `src/GameResolver.cs`. Add these 25 verified entries to `SignatureCatalog` and expose their typed property accessors:

```csharp
        // ── Built-In In-Game VS/Co-op Menu & Zero-DevMode Battle Launcher ──

        // void glaiel::MewDirector::init(std::string saveFileName)
        ("MewDirectorInit", new[] {
            "48 89 5C 24 08 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00",
        }),

        // glaiel::MewDirector* glaiel::Component::FindObjectOfTypeAnywhere<glaiel::MewDirector>()
        ("FindMewDirectorAnywhere", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B 69 18 33 F6 48 8B 45 08 48 8B 10 48 8B 42 08 48 2B 02 48 C1 F8 03 48 85 C0 74 ?? 33 FF 0F 1F 40 00 66 0F 1F 84 00 00 00 00 00 48 8B 02 48 8B 1C 07 80 BB DB 04 00 00 00 75 ?? BA 0C 05 00 00",
        }),

        // glaiel::Scene* glaiel::Director::GetScene(std::string sceneName)
        ("DirectorGetScene", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 20 4C 8B 21",
        }),

        // glaiel::Scene* glaiel::Director::GetActiveScene(std::string sceneName)
        ("DirectorGetActiveScene", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 41 54 41 55 41 56 41 57 48 83 EC 20 4C 8B 29",
        }),

        // void glaiel::Director::SuspendScene(std::string sceneName)
        ("DirectorSuspendScene", new[] {
            "48 89 5C 24 18 48 89 74 24 20 41 57 48 83 EC 20 48 8B 41 08 48 8B DA 48 8B 11 33 F6 48 2B C2 4C 8B F9 48 C1 F8 03 48 85 C0 74 ?? 48 89 7C 24 30 4C 89 74 24 38 44 8B F6 0F 1F 84 00 00 00 00 00 48 83 7B 18 0F 49 8B 3C 16 48 8B D3 48 8D 8F B8 04 00 00 76 ?? 48 8B 13 48 83 79 18 0F 4C 8B 41 10 76 ?? 48 8B 09 4C 3B 43 10 75 ?? 4D 85 C0 74 ?? E8 ?? ?? ?? ?? 85 C0 75 ?? C6 87 DA 04 00 00 01",
        }),

        // void glaiel::Director::ResumeScene(std::string sceneName)
        ("DirectorResumeScene", new[] {
            "48 89 5C 24 18 48 89 74 24 20 41 57 48 83 EC 20 48 8B 41 08 48 8B DA 48 8B 11 33 F6 48 2B C2 4C 8B F9 48 C1 F8 03 48 85 C0 74 ?? 48 89 7C 24 30 4C 89 74 24 38 44 8B F6 0F 1F 84 00 00 00 00 00 48 83 7B 18 0F 49 8B 3C 16 48 8B D3 48 8D 8F B8 04 00 00 76 ?? 48 8B 13 48 83 79 18 0F 4C 8B 41 10 76 ?? 48 8B 09 4C 3B 43 10 75 ?? 4D 85 C0 74 ?? E8 ?? ?? ?? ?? 85 C0 75 ?? C6 87 DA 04 00 00 00",
        }),

        // void glaiel::Director::DestroyScene(std::string sceneName)
        ("DirectorDestroyScene", new[] {
            "48 89 5C 24 08 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 81 EC 80 00 00 00 48 8B FA",
        }),

        // glaiel::Entity* glaiel::Scene::CreateEntity()
        ("SceneCreateEntity", new[] {
            "40 57 48 83 EC 20 80 B9 B0 04 00 00 00 48 8B F9 74 ?? 33 C0 48 83 C4 20 5F C3 B9 40 00 00 00",
        }),

        // glaiel::TacticsTest* glaiel::Scene::CreateComponent<glaiel::TacticsTest>(glaiel::Entity*)
        ("SceneCreateTacticsTest", new[] {
            "48 89 5C 24 20 55 48 83 EC 50 80 B9 B0 04 00 00 00",
        }),

        // glaiel::MainMenu* glaiel::Scene::Create<glaiel::MainMenu>()
        ("SceneCreateMainMenu", new[] {
            "48 89 5C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B F9 80 B9 B0 04 00 00 00 74 ?? 33 C0 48 8B 5C 24 38 48 8B 74 24 40 48 83 C4 20 5F C3 E8 ?? ?? ?? ?? 48 8B F0 80 BF B0 04 00 00 00 74 ??",
        }),

        // void glaiel::Camera::make_main()
        ("CameraMakeMain", new[] {
            "48 89 5C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B 41 18 48 8B F9",
        }),

        // void glaiel::RandomState::reseed()
        ("RandomStateReseed", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 56 48 83 EC 40 48 8B 05 ?? ?? ?? ?? 49 BE B3 01 00 00 00 01 00 00",
        }),

        // void glaiel::MainMenu::init()
        ("MainMenuInit", new[] {
            "48 89 5C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 00 FE FF FF",
        }),

        // void glaiel::PauseMenu::SetupMainSidebar(bool animate)
        ("PauseMenuSetupMainSidebar", new[] {
            "48 89 5C 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 90",
        }),

        // void glaiel::PauseMenuScene::unpause_now()
        ("PauseMenuSceneUnpauseNow", new[] {
            "48 8B C4 55 48 83 EC 70 80 B9 C0 00 00 00 00",
        }),

        // void glaiel::House::init(bool isLoad, glaiel::MewSaveFile& save, bool flag)
        ("HouseInit", new[] {
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D AC 24 E0 FE FF FF 48 81 EC 20 02 00 00 41 0F B6 F9",
        }),

        // glaiel::Button* glaiel::MenuPanel::get_button(std::string name, bool quiet)
        ("MenuPanelGetButton", new[] {
            "48 89 54 24 10 53 55 56 57 41 54 41 56 41 57 48 81 EC B0 00 00 00",
        }),

        // glaiel::swf::DisplayObject* glaiel::swf::DefineSprite::createDisplayObject()
        ("DefineSpriteCreateDisplayObject", new[] {
            "40 53 48 83 EC 20 48 83 B9 30 01 00 00 00",
        }),

        // void glaiel::swf::DisplayObjectContainer::addChild(glaiel::swf::DisplayObject* child, bool notifyAdded)
        ("DisplayObjectContainerAddChild", new[] {
            "48 89 5C 24 08 55 56 57 48 8D 6C 24 B9 48 81 EC C0 00 00 00 41 0F B6 F0",
        }),

        // glaiel::Button* glaiel::Scene::CreateComponent<glaiel::Button, glaiel::swf::MovieClip*, nullptr_t>(Entity*, MovieClip*&&, nullptr_t&&)
        ("SceneCreateButtonBare", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 4C 89 4C 24 20 57 41 56",
        }),

        // void glaiel::Button::init(MovieClip*, std::function<void()>, std::wstring, Camera*, Renderer*)
        ("ButtonInitClipW", new[] {
            "4C 89 4C 24 20 4C 89 44 24 18 55 53 56 57 41 54 41 56 41 57 48 8D 6C 24 E9",
        }),

        // void glaiel::Button::fix_label()
        ("ButtonFixLabel", new[] {
            "4C 8B DC 49 89 5B 18 57 48 81 EC 80 00 00 00 48 8B F9 48 8B 59 48",
        }),

        // void glaiel::ButtonManager::generate_buttonnav(double angleBias)
        ("ButtonManagerGenerateNav", new[] {
            "48 8B C4 F2 0F 11 48 10 53 55 56 57 41 54",
        }),

        // std::string& std::string::assign(const char* ptr, size_t count)
        ("StdStringAssign", new[] {
            "48 89 5C 24 10 48 89 6C 24 18 56 57 41 57 48 83 EC 20 48 8B 69 18",
        }),

        // std::wstring& std::wstring::assign(const wchar_t* ptr, size_t count)
        ("StdWStringAssign", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 41 56 41 57 48 83 EC 20 48 8B 71 18",
        }),
```

Typed `GameResolver` property accessors:

```csharp
    // Built-In In-Game Menu & Zero-DevMode Battle Launcher
    public static nint MewDirectorInit => GetAddr("MewDirectorInit");
    public static nint FindMewDirectorAnywhere => GetAddr("FindMewDirectorAnywhere");
    public static nint DirectorGetScene => GetAddr("DirectorGetScene");
    public static nint DirectorGetActiveScene => GetAddr("DirectorGetActiveScene");
    public static nint DirectorSuspendScene => GetAddr("DirectorSuspendScene");
    public static nint DirectorResumeScene => GetAddr("DirectorResumeScene");
    public static nint DirectorDestroyScene => GetAddr("DirectorDestroyScene");
    public static nint SceneCreateEntity => GetAddr("SceneCreateEntity");
    public static nint SceneCreateTacticsTest => GetAddr("SceneCreateTacticsTest");
    public static nint SceneCreateMainMenu => GetAddr("SceneCreateMainMenu");
    public static nint CameraMakeMain => GetAddr("CameraMakeMain");
    public static nint RandomStateReseed => GetAddr("RandomStateReseed");
    public static nint MainMenuInit => GetAddr("MainMenuInit");
    public static nint PauseMenuSetupMainSidebar => GetAddr("PauseMenuSetupMainSidebar");
    public static nint PauseMenuSceneUnpauseNow => GetAddr("PauseMenuSceneUnpauseNow");
    public static nint HouseInit => GetAddr("HouseInit");
    public static nint MenuPanelGetButton => GetAddr("MenuPanelGetButton");
    public static nint DefineSpriteCreateDisplayObject => GetAddr("DefineSpriteCreateDisplayObject");
    public static nint DisplayObjectContainerAddChild => GetAddr("DisplayObjectContainerAddChild");
    public static nint SceneCreateButtonBare => GetAddr("SceneCreateButtonBare");
    public static nint ButtonInitClipW => GetAddr("ButtonInitClipW");
    public static nint ButtonFixLabel => GetAddr("ButtonFixLabel");
    public static nint ButtonManagerGenerateNav => GetAddr("ButtonManagerGenerateNav");
    public static nint StdStringAssign => GetAddr("StdStringAssign");
    public static nint StdWStringAssign => GetAddr("StdWStringAssign");
```

---

## 6. Exact NativeAOT C# Call & Hook Recipes (Zero Hardcoded RVAs)

All scene/SWF mutations **must run on Mewgenics's main thread**. Because `ButtonUpdate` (`glaiel::Button::late_update` @ `0x97E330`) ticks on the main thread every frame on `MainMenu`, `House`, `PauseMenu`, and `Battle`, queuing async requests from `LobbyThread` / `DevRpc` and draining them inside the `ButtonUpdate` post-hook guarantees thread safety without installing an extra per-frame hook.

```csharp
using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

public static unsafe class BuiltinMenuBridge
{
    // Button::userdata (+0x218) tags
    private const ulong TAG_VS_OPEN_LOBBY = 0x4D544D5F56533031UL; // "MTM_VS01"
    private const ulong TAG_VS_LEAVE      = 0x4D544D5F56534558UL; // "MTM_VSEX"

    // Component TypeIds
    private const int TYPEID_CAMERA           = 19;
    private const int TYPEID_HOUSE            = 1094;
    private const int TYPEID_PAUSE_MENU_SCENE = 1460;
    private const int TYPEID_TURN_CONTROL     = 2133;

    private static nint _origMainMenuInit;
    private static nint _origPauseSetupSidebar;
    private static nint _origButtonClick;

    private static string _originSceneName = ""; // "House" or "MainMenu"
    private static int _savedCurrentAct;
    private static bool _vsSceneOwnedByMod;

    private static readonly ConcurrentQueue<Action> _gameThreadQueue = new();

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct SsoStdString
    {
        public fixed byte Buf[16];
        public ulong Size;
        public ulong Cap;
    }

    /// <summary>Build a stack-allocated SSO std::string (<= 15 ASCII bytes) safe for callee-destroyed by-val calls.</summary>
    private static void InitSsoAscii(SsoStdString* dst, ReadOnlySpan<byte> ascii)
    {
        int len = Math.Min(ascii.Length, 15);
        for (int i = 0; i < 16; i++) dst->Buf[i] = 0;
        for (int i = 0; i < len; i++) dst->Buf[i] = ascii[i];
        dst->Size = (ulong)len;
        dst->Cap = 15; // SSO capacity: _Tidy_deallocate will NOT call operator delete
    }

    public static void EnqueueOnGameThread(Action action)
    {
        if (action != null) _gameThreadQueue.Enqueue(action);
    }

    /// <summary>Call once per Button::update tick on the main game thread.</summary>
    public static void PumpGameThreadQueue()
    {
        while (_gameThreadQueue.TryDequeue(out var act))
        {
            try { act(); }
            catch (Exception ex) { ModTheMewCore.Log($"[BuiltinMenu] Game-thread task error: {ex.Message}"); }
        }
    }

    public static void InstallHooks()
    {
        if (GameResolver.MainMenuInit != 0)
            _origMainMenuInit = Hooker.Hook(GameResolver.MainMenuInit,
                (nint)(delegate* unmanaged[Cdecl]<nint, void>)&MainMenuInitDetour);

        if (GameResolver.PauseMenuSetupMainSidebar != 0)
            _origPauseSetupSidebar = Hooker.Hook(GameResolver.PauseMenuSetupMainSidebar,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&PauseSetupSidebarDetour);

        if (GameResolver.ButtonClick != 0)
            _origButtonClick = Hooker.Hook(GameResolver.ButtonClick,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&ButtonClickDetour);
    }

    // ── 1. Title Screen Native "VERSUS / CO-OP" Button Cloner ─────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MainMenuInitDetour(nint mainMenu)
    {
        ((delegate* unmanaged[Cdecl]<nint, void>)_origMainMenuInit)(mainMenu);
        try { InjectTitleScreenVersusButton(mainMenu); }
        catch (Exception ex) { ModTheMewCore.Log($"[BuiltinMenu] TitleScreen inject failed: {ex.Message}"); }
    }

    private static void InjectTitleScreenVersusButton(nint mainMenu)
    {
        nint scene = *(nint*)(mainMenu + 0x20);
        nint panel = *(nint*)(mainMenu + 0x38); // MainMenu::panel
        if (scene == 0 || panel == 0) return;

        SsoStdString keyStr;
        InitSsoAscii(&keyStr, "btn_play"u8);
        nint btnPlay = ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, byte, nint>)
            GameResolver.MenuPanelGetButton)(panel, &keyStr, 1);
        if (btnPlay == 0) return;

        nint playClip = *(nint*)(btnPlay + 0x48);       // MovieClip* (charId 2587)
        if (playClip == 0) return;
        nint rowWrapper = *(nint*)(playClip + 0x38);    // 1-frame wrapper Sprite 2591
        nint mcData = *(nint*)(playClip + 0xD0);        // const MovieClipData*
        if (rowWrapper == 0 || mcData == 0) return;

        // Allocate a genuine 0xF0-byte MovieClip* via DefineSprite::createDisplayObject
        byte* fakeDefSprite = stackalloc byte[0x140];
        for (int i = 0; i < 0x140; i++) fakeDefSprite[i] = 0;
        *(nint*)(fakeDefSprite + 0x130) = mcData;
        nint vsClip = ((delegate* unmanaged[Cdecl]<nint, nint>)
            GameResolver.DefineSpriteCreateDisplayObject)((nint)fakeDefSprite);
        if (vsClip == 0) return;

        // Copy DisplayObject transform, bounds, color & visibility flags (matches DisplayObject::clone_properties @ 0x9B1A10)
        byte srcFlags = *(byte*)(playClip + 0x08);
        *(byte*)(vsClip + 0x08) = (byte)((*(byte*)(vsClip + 0x08) & ~0x63) | (srcFlags & 0x63) | 0x20);
        *(byte*)(vsClip + 0x0B) = *(byte*)(playClip + 0x0B); // blendmode
        *(int*)(vsClip + 0x18)  = *(int*)(playClip + 0x18);  // clipdepth
        Buffer.MemoryCopy((void*)(playClip + 0x50), (void*)(vsClip + 0x50), 0x48, 0x48); // rawbounds + Matrix3x2 + ColorTransform
        *(float*)(vsClip + 0x74) = *(float*)(playClip + 0x74) - 67.0f; // 67px above PLAY -> stage (38.25, 398.80)

        // Attach to btn_play's 1-frame row wrapper so Sprite 2592's intro tween animates it and timeline playback never purges it
        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)
            GameResolver.DisplayObjectContainerAddChild)(rowWrapper, vsClip, 1);

        // Create Entity + bare Button component on MainMenu scene
        nint ent = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
        if (ent == 0) return;
        nint clipArg = vsClip;
        nint nullCb = 0;
        nint vsBtn = ((delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, nint>)
            GameResolver.SceneCreateButtonBare)(scene, ent, &clipArg, &nullCb);
        if (vsBtn == 0) return;

        // Assign label L"VERSUS / CO-OP" and push into SWF DynamicTextBox via Button::fix_label
        SetButtonWideLabel(vsBtn, "VERSUS / CO-OP");

        // Copy hover feel, center_offset & FMOD sound prefix from btn_play
        *(ulong*)(vsBtn + 0xA0)  = *(ulong*)(btnPlay + 0xA0);
        *(ulong*)(vsBtn + 0xA8)  = *(ulong*)(btnPlay + 0xA8);
        *(nint*)(vsBtn + 0x2C8)  = *(nint*)(btnPlay + 0x2C8);
        *(double*)(vsBtn + 0x2D8) = *(double*)(btnPlay + 0x2D8);
        ReadOnlySpan<byte> sfx = "MainMenu_Button_Play"u8;
        fixed (byte* pSfx = sfx)
        {
            ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)
                GameResolver.StdStringAssign)(vsBtn + 0x1F8, pSfx, (nuint)sfx.Length);
        }

        // Stamp userdata tag & register SetupLabel for zero-mouse UiAutomation / mew_ctl.py
        *(ulong*)(vsBtn + 0x218) = TAG_VS_OPEN_LOBBY;
        RegisterWithUiAutomation(vsBtn, "VERSUS / CO-OP");

        // Rebuild gamepad / keyboard navigation graph
        nint bm = *(nint*)(vsBtn + 0x90);
        if (bm != 0 && GameResolver.ButtonManagerGenerateNav != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, double, void>)
                GameResolver.ButtonManagerGenerateNav)(bm, 0.0);
        }
    }

    // ── 2. PauseMenu Sidebar Injection (House "VERSUS / CO-OP" & VS Battle "LEAVE VS MATCH") ──

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void PauseSetupSidebarDetour(nint pauseMenu, byte animate)
    {
        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origPauseSetupSidebar)(pauseMenu, animate);
        try
        {
            nint panel = *(nint*)(pauseMenu + 0x48); // PauseMenu::main_panel
            nint director = *(nint*)(pauseMenu + 0x28);
            nint md = ResolveMewDirector(pauseMenu);
            if (panel == 0 || director == 0 || md == 0) return;

            SsoStdString keyStr;
            InitSsoAscii(&keyStr, "pb_abandon"u8);
            nint pbAbandon = ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, byte, nint>)
                GameResolver.MenuPanelGetButton)(panel, &keyStr, 1);
            if (pbAbandon == 0) return;

            // Only repurpose pb_abandon when vanilla hid/disabled it (state == 4: House or VS combat_debug)
            bool inVsBattle = GetActiveScene(director, "Battle"u8) != 0 &&
                              (_vsSceneOwnedByMod || VsArena.CurrentMatch.Active || *(byte*)(md + 0x780) != 0);
            bool inHouse = !inVsBattle && GetActiveScene(director, "House"u8) != 0 && *(int*)(pbAbandon + 0x2F0) == 4;
            if (!inVsBattle && !inHouse) return;

            nint clip = *(nint*)(pbAbandon + 0x48);
            if (clip != 0) *(byte*)(clip + 0x08) |= 0x20; // visible = true
            *(byte*)(pbAbandon + 0x59) = 0;               // disabled_flag = false
            *(int*)(pbAbandon + 0x2F0) = 0;               // Button::State::UP

            string label = inVsBattle ? "LEAVE VS MATCH" : "VERSUS / CO-OP";
            SetButtonWideLabel(pbAbandon, label);
            *(ulong*)(pbAbandon + 0x218) = inVsBattle ? TAG_VS_LEAVE : TAG_VS_OPEN_LOBBY;
            RegisterWithUiAutomation(pbAbandon, label);
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[BuiltinMenu] PauseMenu inject failed: {ex.Message}");
        }
    }

    // ── 3. Button::Click Dispatcher (Safe FMOD SFX + Non-Leaking std::function Guard) ──

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ButtonClickDetour(nint thisBtn, byte force)
    {
        ulong tag = (thisBtn != 0 && ModTheMewCore.IsReadablePub(thisBtn + 0x218, 8))
            ? *(ulong*)(thisBtn + 0x218) : 0;

        if (tag == TAG_VS_OPEN_LOBBY || tag == TAG_VS_LEAVE)
        {
            // Temporarily mask onclick._Impl (+0xF0) so _origButtonClick plays native FMOD click SFX &
            // checks cooldown/enabled WITHOUT running pb_abandon's AbandonRun lambda or leaking onclick!
            nint savedImpl = *(nint*)(thisBtn + 0xF0);
            *(nint*)(thisBtn + 0xF0) = 0;
            try
            {
                ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origButtonClick)(thisBtn, force);
            }
            finally
            {
                *(nint*)(thisBtn + 0xF0) = savedImpl;
            }

            if (tag == TAG_VS_OPEN_LOBBY)
            {
                LobbyBridge.RefreshCatsFromSave();
                LobbyBridge.SetVisible(true);
            }
            else if (tag == TAG_VS_LEAVE)
            {
                EnqueueOnGameThread(ReturnFromVsBattleOnGameThread);
            }
            return;
        }

        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origButtonClick)(thisBtn, force);
    }

    // ── 4. Zero-DevMode Programmatic Battle Arena Launch & Clean Return ──

    /// <summary>
    /// Call on the main game thread before VsArena.StartMatch when no "Battle" scene is active.
    /// Transitions cleanly from non-dev_mode "MainMenu" OR "House" into a 0-cat 10x10 "Battle" grid
    /// with 100% campaign save isolation, and seeds CombatHooks with the new TurnControl*.
    /// </summary>
    public static bool EnsureVsBattleArenaOnGameThread(out nint outTurnControl, out string error)
    {
        outTurnControl = 0;
        error = "";

        nint md = ResolveMewDirector(0);
        if (md == 0) { error = "MewDirector not initialized"; return false; }
        nint director = *(nint*)(md + 0x28);
        if (director == 0) { error = "Director* null on MewDirector"; return false; }

        // Already inside an active Battle scene? Reuse its TurnControl*.
        nint existingBattle = GetActiveScene(director, "Battle"u8);
        if (existingBattle != 0)
        {
            outTurnControl = GetFirstSceneComponent(existingBattle, TYPEID_TURN_CONTROL);
            if (outTurnControl != 0) return true;
        }

        // Suspend origin scene ("House" or "MainMenu") non-destructively so we can resume it later
        _savedCurrentAct = *(int*)(md + 0x6DC);
        if (GetActiveScene(director, "House"u8) != 0)
        {
            _originSceneName = "House";
            CallDirectorSceneOp(GameResolver.DirectorSuspendScene, director, "House"u8);
        }
        else if (GetActiveScene(director, "MainMenu"u8) != 0)
        {
            _originSceneName = "MainMenu";
            CallDirectorSceneOp(GameResolver.DirectorSuspendScene, director, "MainMenu"u8);
        }
        else
        {
            _originSceneName = "";
        }

        // Close PauseMenu if open (e.g., player launched from House Pause Menu)
        UnpauseSharedPauseMenuIfOpen(md);

        // Arm save-isolation & zero-debug-cat flags (DO NOT touch md->debug_mode at +0x78D!)
        *(byte*)(md + 0x780) = 1; // combat_debug = true (isolates Level::update & saves)
        *(byte*)(md + 0x781) = 1; // combat_debug_nocats = true (skips DebugGenAdventureCats, leaving cat_db untouched!)
        *(int*)(md + 0x6DC)  = 0; // current_act = 0 (keeps PauseMenu pb_abandon in our LEAVE VS MATCH state)
        *(int*)(md + 0x710)  = 0; // savescum_flag_on_quit = 0
        *(byte*)(md + 0x714) = 0; // savescum_took_action = 0

        nint progression = *(nint*)(md + 0x5A8);
        if (progression != 0 && ModTheMewCore.IsReadablePub(progression + 0x440, 8))
        {
            *(int*)(progression + 0x410) = 0;
            *(int*)(progression + 0x428) = 0;
            *(int*)(progression + 0x440) = 0;
        }

        // Reseed combat RNG stream TLS+0x178
        nint tlsRng = Hooker.MTM_GetTlsRngStream();
        if (tlsRng != 0 && GameResolver.RandomStateReseed != 0)
            ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.RandomStateReseed)(tlsRng);

        // Director::AddScene("Battle") -> Scene::CreateEntity -> Scene::CreateComponent<TacticsTest>
        nint battleScene = CallDirectorScenePtr(GameResolver.DirectorAddScene, director, "Battle"u8);
        if (battleScene == 0) { error = "Director::AddScene(\"Battle\") returned null"; return false; }

        nint entity = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(battleScene);
        if (entity == 0) { error = "Scene::CreateEntity returned null"; return false; }

        nint tt = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)
            GameResolver.SceneCreateTacticsTest)(battleScene, entity);
        if (tt == 0) { error = "Scene::CreateComponent<TacticsTest> returned null"; return false; }

        _vsSceneOwnedByMod = true;
        outTurnControl = GetFirstSceneComponent(battleScene, TYPEID_TURN_CONTROL);
        if (outTurnControl == 0) { error = "TurnControl not found on new Battle scene"; return false; }

        // Seed CombatHooks immediately so VsArena.StartMatch can spawn drafted cats in the same tick!
        CombatHooks.SeedTurnControlFromScene(outTurnControl);
        return true;
    }

    /// <summary>
    /// Cleanly exits the VS "Battle" scene back to the suspended "House" or "MainMenu"
    /// (or creates a fresh "MainMenu") with zero campaign save writes.
    /// </summary>
    public static void ReturnFromVsBattleOnGameThread()
    {
        nint md = ResolveMewDirector(0);
        if (md == 0) return;
        nint director = *(nint*)(md + 0x28);
        if (director == 0) return;

        UnpauseSharedPauseMenuIfOpen(md);
        VsArena.Reset();

        // Restore MewDirector flags before resuming campaign House or MainMenu
        *(byte*)(md + 0x780) = 0; // combat_debug = false
        *(byte*)(md + 0x781) = 0; // combat_debug_nocats = false
        *(int*)(md + 0x6DC)  = _savedCurrentAct;
        *(int*)(md + 0x710)  = 0;
        *(byte*)(md + 0x714) = 0;
        _vsSceneOwnedByMod   = false;

        if (GetScene(director, "Battle"u8) != 0)
            CallDirectorSceneOp(GameResolver.DirectorDestroyScene, director, "Battle"u8);

        if (_originSceneName == "House" && GetScene(director, "House"u8) != 0)
        {
            CallDirectorSceneOp(GameResolver.DirectorResumeScene, director, "House"u8);
            nint houseScene = GetScene(director, "House"u8);
            nint houseComp = GetFirstSceneComponent(houseScene, TYPEID_HOUSE);
            nint cam = (houseComp != 0) ? *(nint*)(houseComp + 0x58) : GetFirstSceneComponent(houseScene, TYPEID_CAMERA);
            if (cam != 0 && GameResolver.CameraMakeMain != 0)
                ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.CameraMakeMain)(cam);
        }
        else if (_originSceneName == "MainMenu" && GetScene(director, "MainMenu"u8) != 0)
        {
            CallDirectorSceneOp(GameResolver.DirectorResumeScene, director, "MainMenu"u8);
            nint menuScene = GetScene(director, "MainMenu"u8);
            nint cam = GetFirstSceneComponent(menuScene, TYPEID_CAMERA);
            if (cam != 0 && GameResolver.CameraMakeMain != 0)
                ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.CameraMakeMain)(cam);
        }
        else
        {
            // Fallback: instantiate fresh MainMenu directly without intro cutscene
            nint menuScene = CallDirectorScenePtr(GameResolver.DirectorAddScene, director, "MainMenu"u8);
            if (menuScene != 0 && GameResolver.SceneCreateMainMenu != 0)
                ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateMainMenu)(menuScene);
        }

        _originSceneName = "";
    }

    // ── Internal Native Call Helpers ──────────────────────────────────

    private static void SetButtonWideLabel(nint btn, string text)
    {
        fixed (char* pWide = text)
        {
            ((delegate* unmanaged[Cdecl]<nint, char*, nuint, nint>)
                GameResolver.StdWStringAssign)(btn + 0x1B8, pWide, (nuint)text.Length);
        }
        ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.ButtonFixLabel)(btn);
    }

    private static void RegisterWithUiAutomation(nint btn, string asciiLabel)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(asciiLabel);
        SsoStdString tmp;
        InitSsoAscii(&tmp, utf8);
        UiAutomation.OnButtonSetup(btn, (nint)(&tmp));
    }

    private static nint ResolveMewDirector(nint anyComponent)
    {
        nint md = ModTheMewCore.CapturedDirector;
        if (md != 0) return md;
        if (anyComponent != 0 && GameResolver.FindMewDirectorAnywhere != 0)
            return ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.FindMewDirectorAnywhere)(anyComponent);
        return 0;
    }

    private static void UnpauseSharedPauseMenuIfOpen(nint md)
    {
        nint sharedScene = *(nint*)(md + 0x20);
        if (sharedScene == 0 || GameResolver.PauseMenuSceneUnpauseNow == 0) return;
        nint pms = GetFirstSceneComponent(sharedScene, TYPEID_PAUSE_MENU_SCENE);
        if (pms != 0 && *(byte*)(pms + 0xC0) != 0)
            ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.PauseMenuSceneUnpauseNow)(pms);
    }

    private static nint GetFirstSceneComponent(nint scene, int typeId)
    {
        if (scene == 0) return 0;
        nint lists = *(nint*)(scene + 0x18);
        if (lists == 0) return 0;
        nint slot = lists + typeId * 0x10;
        int count = *(int*)(slot + 0x04);
        nint items = *(nint*)(slot + 0x08);
        if (count <= 0 || items == 0) return 0;
        return *(nint*)items;
    }

    private static nint GetActiveScene(nint director, ReadOnlySpan<byte> name)
        => CallDirectorScenePtr(GameResolver.DirectorGetActiveScene, director, name);

    private static nint GetScene(nint director, ReadOnlySpan<byte> name)
        => CallDirectorScenePtr(GameResolver.DirectorGetScene, director, name);

    private static nint CallDirectorScenePtr(nint fnAddr, nint director, ReadOnlySpan<byte> name)
    {
        if (fnAddr == 0 || director == 0) return 0;
        SsoStdString s;
        InitSsoAscii(&s, name);
        return ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, nint>)fnAddr)(director, &s);
    }

    private static void CallDirectorSceneOp(nint fnAddr, nint director, ReadOnlySpan<byte> name)
    {
        if (fnAddr == 0 || director == 0) return;
        SsoStdString s;
        InitSsoAscii(&s, name);
        ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, void>)fnAddr)(director, &s);
    }
}
```
