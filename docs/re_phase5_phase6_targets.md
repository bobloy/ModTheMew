# Verified Hook Targets, ABI & Struct Layouts

Verified on **2026-12-27** against installed Steam `Mewgenics.exe` (`v1.1.21239`, buildid `25143593`, `22,019,072` bytes, SHA256 `4127CD6A792AE528BCA6F65A8873DD61789591937D87656C2B586A5E30EB77EA`, ImageBase `0x140000000`) using [tools/ghidra_relocate.py](../tools/ghidra_relocate.py) (`pefile` + `capstone` + matching `Mewgenics.pdb` symbol index + Ghidra 12.2 headless verification).

Re-verify every AOB in this document offline at any time with:

```powershell
python tools/ghidra_relocate.py --verify-doc docs/re_phase5_phase6_targets.md
```

---

## 1. Critical MSVC x64 ABI Rules & Pre-Integration Guards

### 1.1 Key ABI Guards

1. **`CatDataPostLoad` (`0x7393E0`) `this`-pointer offset in `src/CatSpawner.cs`:**
   - `0x7393E0` is `glaiel::CatVisuals::refresh_face(CatVisuals* this)`, **not** a method on `CatData*`.
   - Inside `MewSaveFile::Load(int64, CatData&)` (`0x230172..0x23017B`), the game executes:
     `SerializeCatData(catData, bs, false)` followed by **`lea rcx, [catData + 0x60]; call CatVisuals::refresh_face`** because `CatData::appearance` (`CatVisuals`) starts at **`CatData + 0x60`**.
   - Passing `catData` instead of `catData + 0x60` shifts writes by `-0x60` bytes across `CatVisuals` part transforms. Change `postFn(catData)` to **`postFn(catData + 0x60)`**.
2. **Extend `Hooker.LooksLikeFunctionStart()` (and `tools/verify_binary.py` `looks_like_fn_start()`) for 8/32-bit shadow homing & frameless leaf functions:**
   - Three MSVC x64 targets (`AdventureBoxTryRemoveCat` `48 8B 81 ...`, `LevelUpGenerateOptions` `88 54 24 10 ...`, `FileManagerGetCombineFiles` `44 88 4C 24 20 ...`) start with valid MSVC prologues not yet listed in v0.4.0's `LooksLikeFunctionStart`:
   ```csharp
   // Add to Hooker.LooksLikeFunctionStart(nint target) and tools/verify_binary.py:
   byte b3 = p[3];
   if ((b0 == 0x88 || b0 == 0x89) && (b1 == 0x4C || b1 == 0x54) && b2 == 0x24) return true; // mov [rsp+..], cl/dl/ecx/edx
   if (b0 == 0x44 && (b1 == 0x88 || b1 == 0x89) && (b2 == 0x44 || b2 == 0x4C) && b3 == 0x24) return true; // mov [rsp+..], r8/r9
   if (b0 == 0x48 && b1 == 0x8B && ((b2 & 0xC7) == 0x41 || (b2 & 0xC7) == 0x81)) return true; // leaf mov reg, [rcx+disp]
   if ((b0 == 0x80 || b0 == 0x83) && (b1 == 0x79 || b1 == 0xB9)) return true; // leaf cmp [rcx+disp], imm
   ```

### 1.2 MSVC x64 Non-Trivial Parameter & Return Ownership

- **By-value C++ classes (`std::string`, `TurnAction`, `LevelUpOption`, `std::vector<T>`, `std::function<F>`):**
  - Passed as a **pointer** in the argument's register (`RCX`/`RDX`/`R8`/`R9`) or stack slot (`[RSP+0x28]+`).
  - **Callee-destroyed:** The callee invokes the destructor (`std::string::_Tidy_deallocate`, `std::vector::~vector`, etc.) before returning.
  - When **calling** from C#, pass a stack-allocated 32-byte SSO `GameStdString` with `Size <= 15, Cap = 15` (so `_Tidy_deallocate` does not call `operator delete`), or allocate `> 15`-byte buffers via `CatDataAlloc` (`0xD3E0A4`).
  - Contrast with `const std::string&` (e.g., `CharacterFindAbility`, `GonObjectLoadFromBuffer`): passed as a pointer, **never** destroyed by the callee.
- **By-value C++ return structs (`HouseEndDay`, `FileManagerGetCombineFiles`, `GonObjectLoadFromBuffer`):**
  - Member functions pass `this` in `RCX` and a caller-allocated **hidden return buffer pointer in `RDX`**, shifting explicit parameters right (`arg0 -> R8`, `arg1 -> R9`, `arg2 -> [RSP+0x28]`).
  - Static/free functions (`GonObjectLoadFromBuffer`) pass the **hidden return buffer pointer in `RCX`** and `arg0` in `RDX`.
- **Stolen-byte RIP-safety:**
  - `ModTheMewBoot.dll` (`MTM_InstallHookRaw` / `Hooker.Hook`) uses statically linked **MinHook**, which safely relocates RIP-relative memory operands and short/near PC-relative branches for **all 54 targets**.
  - `RIP14:SAFE` indicates the first 14+ instruction bytes contain zero RIP-relative operands or PC-relative branches (also safe for unrelocated 14-byte jump chains). `MINHOOK-ONLY` targets must use MinHook (`Hooker.Hook` / `MTM_InstallHookRaw`), never Mewjector's raw `MJ_InstallHook`.

---

## 2. Verified Hook Target Catalog (54/54 Unique on `v1.1.21239`)

### 2A. Combat Hooks (16 Targets)

| Key | RVA (`v1.1.21239`) | C++ Prototype & MSVC x64 Register ABI | Stolen / RIP-Safety | Verified Unique Masked AOB |
|---|---|---|---|---|
| `CharacterReceiveDamage` | `0x110120` | `void glaiel::Character::ReceiveDamage(const glaiel::DamageInstance& dmg)`<br>`RCX`=Character* this, `RDX`=const DamageInstance* -> `void` (copies dmg to stack, rolls miss/crit/backstab, calls `receive_damage_passives`) | 5B:`7B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 48 89 58 10 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 28 F8 FF FF` |
| `CharacterReceiveDamagePassives` | `0x10F010` | `void glaiel::Character::receive_damage_passives(glaiel::DamageInstance& dmg, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* chain, bool isDirect)`<br>`RCX`=Character* this, `RDX`=DamageInstance* (mutable!), `R8`=const CustomVec<Character*>* chain, `R9B`=bool isDirect -> `void` | 5B:`7B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 44 88 48 20 4C 89 40 18 55 53 56` |
| `TacticsObjectReceiveDamage` | `0x832510` | `bool glaiel::TacticsObject::ReceiveDamage(const glaiel::DamageInstance& dmg, bool flag)`<br>`RCX`=TacticsObject* this, `RDX`=const DamageInstance*, `R8B`=bool -> `AL`=bool | 5B:`7B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 48 89 58 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 98` |
| `ApplyStatus` | `0x483120` | `glaiel::Status* glaiel::apply_status(std::string name, glaiel::Character* target, int32_t stacks, const GonObject* data, glaiel::Character* source, glaiel::DamageInstance* dmg, bool flagA, bool flagB)`<br>`RCX`=std::string* name (**by-val, callee-destroyed**), `RDX`=Character* target, `R8D`=int32 stacks, `R9`=const GonObject* data, `[RSP+28]`=Character* src, `[RSP+30]`=DamageInstance*, `[RSP+38]`=bool, `[RSP+40]`=bool -> `RAX`=Status* | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 74 24 18 48 89 4C 24 08 55 57 41 56 48 8D 6C 24 D9` |
| `StatusRemoveStacks` | `0x810980` | `void glaiel::Status::RemoveStacks(int32_t stacks, bool removeIfZero)`<br>`RCX`=Status* this, `EDX`=int32 stacks, `R8B`=bool removeIfZero -> `void` (calls `Passive::SafeRemove` when `removeIfZero && stacks == 0`) | 5B:`5B`, 14B:`17B` / `RIP14:SAFE` | `48 89 5C 24 08 57 48 83 EC 20 29 51 5C 41 0F B6 F8` |
| `PassiveSafeRemove` | `0x767FA0` | `void glaiel::Passive::SafeRemove()`<br>`RCX`=Passive* this (works for both `Status` and `Passive`) -> `void` (sets `pending_removal=1` at `+0x75`, fires `OnRemove`) | 5B:`6B`, 14B:`15B` / `MINHOOK-ONLY` (PC/RIP-rel in <14B) | `40 53 48 83 EC 20 80 79 75 00 48 8B D9 75 ??` |
| `CharacterDie` | `0x115070` | `void glaiel::Character::Die(bool fromDamage, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* killers, bool flag)`<br>`RCX`=Character* this, `DL`=bool fromDamage, `R8`=const CustomVec<Character*>* killers, `R9B`=bool -> `void` | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 10 44 88 4C 24 20 4C 89 44 24 18` |
| `CharacterPopCorpse` | `0x115D90` | `void glaiel::Character::PopCorpse(bool playEffects)`<br>`RCX`=Character* this, `DL`=bool playEffects -> `void` (outer entry; calls `Character::OnCorpsePop` @ `0x115E10`) | 5B:`5B`, 14B:`17B` / `RIP14:SAFE` | `48 89 5C 24 08 57 48 83 EC 20 80 B9 C2 04 00 00 00` |
| `SpawnCharacter` | `0x7ACF70` | `glaiel::Character* glaiel::SpawnDatabase::Spawn(std::string defName, glaiel::Scene* scene)`<br>`RCX`=SpawnDatabase* this, `RDX`=std::string* defName (**by-val, callee-destroyed**), `R8`=Scene* -> `RAX`=Character* | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 54 24 10 57 48 83 EC 20 49 8B F8` |
| `CharacterOnSpawnCharacter` | `0x11C0A0` | `void glaiel::Character::OnSpawnCharacter(glaiel::Character* spawned, glaiel::Ability* sourceAbility)`<br>`RCX`=Character* spawner, `RDX`=Character* spawned, `R8`=Ability* sourceAbility -> `void` | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 20 4C 89 44 24 18 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00` |
| `LevelGameEndingCleanup` | `0x363760` | `void glaiel::Level::game_ending_cleanup()`<br>`RCX`=Level* this -> `void` (`FightEnd`: sets `did_combatendstuff` at `+0x1AE`, calls `Character::OnBattleEnd` on fighters) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 74 24 18 55 57 41 54 41 56 41 57 48 8D 6C 24 C9 48 81 EC A0 00 00 00 4C 8B F1` |
| `CharacterOnBattleEnd` | `0x117410` | `void glaiel::Character::OnBattleEnd(bool won)`<br>`RCX`=Character* this, `DL`=bool won -> `void` | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC B0 00 00 00 44 0F B6 EA` |
| `LevelWaveCleared` | `0x361020` | `bool glaiel::Level::wave_cleared()`<br>`RCX`=Level* this -> `AL`=bool (checks living `kill_required` `+0x365` units unallied to faction 1) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 10 57 48 83 EC 20 48 8B 41 18 BA F9 01 00 00` |
| `LevelCatsDead` | `0x361110` | `bool glaiel::Level::cats_dead()`<br>`RCX`=Level* this -> `AL`=bool (checks living `kill_required` `+0x365` player cats via `IsPlayerAndStillInTheFight`) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 18 57 48 83 EC 20 48 8B 41 18` |
| `KaijuWinConOnCharacterDies` | `0x7E7C90` | `void glaiel::KaijuWinCon::OnCharacterDies(glaiel::Character* dying, glaiel::Character* killer, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* credit)`<br>`RCX`=KaijuWinCon* this, `RDX`=Character* dying, `R8`=Character* killer, `R9`=const CustomVec<Character*>* -> `void` (reference: queues `Level+0x1A9 signal_win=1`) | 5B:`5B`, 14B:`17B` / `RIP14:SAFE` | `48 89 5C 24 10 57 48 83 EC 60 80 B9 D0 00 00 00 00` |
| `CharacterGetPassives` | `0x117C40` | `const CustomVectorInterface<glaiel::Passive*, PodBuffer<8>>& glaiel::Character::get_passives()`<br>`RCX`=Character* this -> `RAX`=const CustomVec<Passive*>* (`this + 0xE70`, refreshes cache from `Entity` if dirty) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 6C 24 18 56 57 41 56 B8 60 10 00 00 E8 ?? ?? ?? ?? 48 2B E0 0F 29 B4 24 50 10 00 00 48 8B D9 45 33 F6 44 39 B1 B4 0E 00 00` |

### 2B. VS Arena & Human P2 Control Hooks (12 Targets)

| Key | RVA (`v1.1.21239`) | C++ Prototype & MSVC x64 Register ABI | Stolen / RIP-Safety | Verified Unique Masked AOB |
|---|---|---|---|---|
| `TacticsObjectSafeDestroy` | `0x832B80` | `void glaiel::TacticsObject::SafeDestroy(bool syncTransformToOffgridPos)`<br>`RCX`=TacticsObject* this, `DL`=bool syncTransformToOffgridPos -> `void` (removes from `TacticsGrid`, `StatusMenu`, `TurnControl`) | 5B:`6B`, 14B:`14B` / `RIP14:SAFE` | `40 53 48 83 EC 40 48 89 74 24 60 48 8B D9` |
| `TurnControlRemoveCharacter` | `0x8E5A60` | `void glaiel::TurnControl::RemoveCharacter(glaiel::Character* chr)`<br>`RCX`=TurnControl* this, `RDX`=Character* chr -> `void` (ends turn if active, purges from `current_round` turn list) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 60 48 8B DA` |
| `ComponentDestroy` | `0x94EBA0` | `void glaiel::Component::Destroy()`<br>`RCX`=Component* this -> `void` (marks `this->entity->deleted=1`, `scene->any_deleted_entities=1`, unregisters all Entity components) | 5B:`6B`, 14B:`19B` / `MINHOOK-ONLY` (PC/RIP-rel in <14B) | `40 56 48 83 EC 20 48 8B 71 18 48 85 F6 0F 84 ?? ?? ?? ??` |
| `AttachBrain` | `0x3D5880` | `glaiel::Brain* glaiel::attach_brain(std::string brainName, glaiel::Entity* entity, const GonObject& data)`<br>`RCX`=std::string* brainName (**by-val, callee-destroyed**), `RDX`=Entity*, `R8`=const GonObject* -> `RAX`=Brain* (also in `AnchorCatalog`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 74 24 18 48 89 4C 24 08 55 57 41 54 41 56 41 57 48 8D 6C 24 C9 48 81 EC C0 00 00 00 4D 8B F8` |
| `CharacterFindAbility` | `0x118DF0` | `glaiel::Ability* glaiel::Character::FindAbility(const std::string& abilityName, bool includeTemporary)`<br>`RCX`=Character* this, `RDX`=const std::string* name (**const-ref, NOT destroyed**), `R8B`=bool includeTemp -> `RAX`=Ability* | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D 6C 24 C9 48 81 EC C0 00 00 00` |
| `SpawnDatabaseCreateAbility` | `0x7AC8A0` | `glaiel::Ability* glaiel::SpawnDatabase::CreateAbility(glaiel::Character* owner, std::string abilityName, glaiel::Ability* parentAbility)`<br>`RCX`=SpawnDatabase* this, `RDX`=Character* owner, `R8`=std::string* name (**by-val, callee-destroyed**), `R9`=Ability* parent -> `RAX`=Ability* | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 4C 89 48 20 4C 89 40 18 48 89 50 10 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC B8 00 00 00` |
| `CharacterCreateAbility` | `0x1198A0` | `glaiel::Ability* glaiel::Character::CreateAbility(std::string abilityName, int32_t slotOrLevel)`<br>`RCX`=Character* this, `RDX`=std::string* name (**by-val, callee-destroyed**), `R8D`=int32 levelOrSlot -> `RAX`=Ability* | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 20 44 89 44 24 18 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 83 EC 70` |
| `AbilityUiBuild` | `0x77B350` | `void glaiel::PlayerBrain::RefreshButtons(bool keepSelection) /* aka C_AbilityUiBuild */`<br>`RCX`=PlayerBrain* this, `DL`=bool keepSelection -> `void` (`C_AbilityUiBuild`: rebuilds `CombatMenu::Option` list and calls `CombatMenu::show`) | 5B:`6B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 88 50 10 48 89 48 08 55 53 56 57` |
| `CatDataPostLoad` | `0x7393E0` | `void glaiel::CatVisuals::refresh_face() /* THIS = &catData->appearance = catData + 0x60 */`<br>`RCX`=CatVisuals* (`catData + 0x60` = `&catData->appearance`!) -> `void` (already in `SignatureCatalog`; **fix `RCX` offset in `CatSpawner.cs`!**) | 5B:`6B`, 14B:`15B` / `RIP14:SAFE` | `40 53 55 56 41 56 41 57 48 83 EC 60 48 8B D9` |
| `CombatMenuShow` | `0x2AEB60` | `void glaiel::CombatMenu::show(std::vector<glaiel::CombatMenu::Option> options, glaiel::Character* chr)`<br>`RCX`=CombatMenu* this, `RDX`=std::vector<Option>* (**by-val, callee-destroyed**), `R8`=Character* -> `void` | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 48 89 58 18 48 89 50 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 C8 FD FF FF` |
| `CombatMenuUpdate` | `0x2B1DC0` | `void glaiel::CombatMenu::update()`<br>`RCX`=CombatMenu* this -> `void` (60 FPS combat ability bar tick) | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D A8 18 FC FF FF` |
| `CombatMenuHide` | `0x2B32C0` | `void glaiel::CombatMenu::hide()`<br>`RCX`=CombatMenu* this -> `void` | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 18 48 89 6C 24 20 57 41 56 41 57 48 83 EC 50` |

### 2C. Meta / Campaign Hooks (19 Targets)

| Key | RVA (`v1.1.21239`) | C++ Prototype & MSVC x64 Register ABI | Stolen / RIP-Safety | Verified Unique Masked AOB |
|---|---|---|---|---|
| `HousePassDay` | `0x1EF470` | `void glaiel::House::PassDay()`<br>`RCX`=House* this -> `void` (checks/sets `passing_day` at `House+0xB0`) | 5B:`11B`, 14B:`20B` / `MINHOOK-ONLY` (PC/RIP-rel in <14B) | `48 83 EC 28 80 B9 B0 00 00 00 00 75 ?? C6 81 B0 00 00 00 01` |
| `HouseEndDay` | `0x1E8B40` | `std::vector<glaiel::Interstitial> glaiel::House::EndDay()`<br>`RCX`=House* this, `RDX`=std::vector<Interstitial>* **retBuf** -> `RAX`=retBuf | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 54 24 10 48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 58 D4 FF FF` |
| `HouseBeginDay` | `0x1EE8E0` | `void glaiel::House::BeginDay()`<br>`RCX`=House* this -> `void` | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC D8 00 00 00` |
| `AdventureBoxTryPlaceCat` | `0x0AED00` | `bool glaiel::ButchBox::try_place_cat(glaiel::HouseCat* cat)`<br>`RCX`=ButchBox* this, `RDX`=HouseCat* cat -> `AL`=bool (`this->slots` at `+0xF8`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8B EC 48 81 EC 80 00 00 00 4C 8B FA` |
| `AdventureBoxTryRemoveCat` | `0x0AF960` | `bool glaiel::ButchBox::try_remove_cat(glaiel::HouseCat* cat)`<br>`RCX`=ButchBox* this, `RDX`=HouseCat* cat -> `AL`=bool (**Note:** leaf prologue `48 8B 81`; extend `Hooker.LooksLikeFunctionStart`) | 5B:`7B`, 14B:`15B` / `MINHOOK-ONLY` (PC/RIP-rel in <14B) **[Extend `LooksLikeFunctionStart`]** | `48 8B 81 00 01 00 00 45 33 C9 48 39 10 75 ?? 4C 89 08 48 8B 81 00 01 00 00` |
| `AdventureBoxDepart` | `0x0ADBF0` | `bool glaiel::ButchBox::depart()`<br>`RCX`=ButchBox* this -> `AL`=bool (embarks party placed in `ButchBox`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 E8 48 81 EC 18 01 00 00 4C 8B F9` |
| `MapEnterNode` | `0x391C20` | `void glaiel::MapScreen::EnterNode(glaiel::MapNode* node)`<br>`RCX`=MapScreen* this, `RDX`=MapNode* node -> `void` (`node->type` at `+0x138`, `node->name` at `+0x30`) | 5B:`7B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 E8 FE FF FF 48 81 EC E0 01 00 00 0F 29 70 B8 0F 29 78 A8 48 8B FA` |
| `ShopBuyItem` | `0x79A600` | `void glaiel::Shop::BuyItem(glaiel::ShopItem& item)`<br>`RCX`=Shop* this, `RDX`=ShopItem* item -> `void` (`item->type` `+0x00`, `item->cost` `+0x08`, `item->data_str` `+0x10`) | 5B:`8B`, 14B:`17B` / `MINHOOK-ONLY` (PC/RIP-rel in <14B) | `48 83 EC 68 80 79 7B 00 74 ?? 48 8B 05 ?? ?? ?? ??` |
| `ShopObtainItem` | `0x79ACB0` | `void glaiel::Shop::ObtainItem(glaiel::ShopItem& item, std::function<void()> onDone)`<br>`RCX`=Shop* this, `RDX`=ShopItem* item, `R8`=std::function<void()>* (**by-val, 64B, callee-destroyed**) -> `void` | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 4C 89 44 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00` |
| `LevelUpGenerateOptions` | `0x384450` | `void glaiel::LevelUpScreen::GenerateOptions(bool isReroll)`<br>`RCX`=LevelUpScreen* this, `DL`=bool isReroll -> `void` (**Note:** prologue `88 54 24 10`; extend `Hooker.LooksLikeFunctionStart`) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` **[Extend `LooksLikeFunctionStart`]** | `88 54 24 10 55 53 56 57 41 54 41 56 41 57` |
| `LevelUpSelectOption` | `0x3835D0` | `void glaiel::LevelUpScreen::select_option(glaiel::LevelUpOption option)`<br>`RCX`=LevelUpScreen* this, `RDX`=LevelUpOption* (**by-val 0xF0B, callee-destroyed**) -> `void` | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 20 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 70 FF FF FF` |
| `WorldEventSetupOptions` | `0x91A7E0` | `void glaiel::WorldEvent::setupActionChoice()`<br>`RCX`=WorldEvent* this -> `void` (populates `action_pane.options` `std::vector<WorldEventOption>` at `+0xE0`) | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D A8 C8 FD FF FF 48 81 EC F8 02 00 00 0F 29 70 A8 0F 29 78 98 4C 8B F1` |
| `WorldEventDoResult` | `0x9173A0` | `void glaiel::WorldEvent::do_result(const GonObject& resultNode)`<br>`RCX`=WorldEvent* this, `RDX`=const GonObject* resultNode -> `void` (executes chosen event outcome) | 5B:`7B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC 00 01 00 00` |
| `SaveOpenOrCreate` | `0x229CD0` | `void glaiel::MewSaveFile::open_or_create(std::string filename)`<br>`RCX`=MewSaveFile* this, `RDX`=std::string* filename (**by-val, callee-destroyed**) -> `void` | 5B:`7B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 48 89 58 08 48 89 50 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A8` |
| `SaveEndSave` | `0x22AB50` | `void glaiel::MewSaveFile::EndSave()`<br>`RCX`=MewSaveFile* this -> `void` (flushes pending properties & SQLite transaction) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC A0 00 00 00 0F 29 B4 24 90 00 00 00 4C 8B E1` |
| `HouseSave` | `0x1E6810` | `void glaiel::House::Save(glaiel::MewSaveFile& save)`<br>`RCX`=House* this, `RDX`=MewSaveFile* save -> `void` | 5B:`5B`, 14B:`21B` / `RIP14:SAFE` | `40 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 D8 FE FF FF` |
| `HouseLoad` | `0x1E6D60` | `void glaiel::House::Load(glaiel::MewSaveFile& save)`<br>`RCX`=House* this, `RDX`=MewSaveFile* save -> `void` | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 00 FF FF FF 48 81 EC 00 02 00 00 0F 29 B4 24 F0 01 00 00 48 8B DA` |
| `DirectorAddScene` | `0x9D4950` | `glaiel::Scene* glaiel::Director::AddScene(std::string sceneName)`<br>`RCX`=Director* this, `RDX`=std::string* sceneName (**by-val, callee-destroyed**) -> `RAX`=Scene* (`ui.sceneChanged`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 18 48 89 74 24 20 48 89 54 24 10 57 48 83 EC 20` |
| `YesNoPromptOpen` | `0x77DD30` | `void glaiel::YesNoPrompt::Open(std::string promptKey, std::function<void()> onYes, std::function<void()> onNo, glaiel::Scene* parent)`<br>`RCX`=std::string* prompt (**by-val**), `RDX`=std::function<void()>* onYes (**by-val**), `R8`=std::function<void()>* onNo (**by-val**), `R9`=Scene* -> `void` (static) | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 4C 89 40 18 48 89 50 10 48 89 48 08 53 55 56 57 48 83 EC 68` |

### 2D. Runtime GON / SWF Asset Injection Data Plane (7 Targets)

| Key | RVA (`v1.1.21239`) | C++ Prototype & MSVC x64 Register ABI | Stolen / RIP-Safety | Verified Unique Masked AOB |
|---|---|---|---|---|
| `FileManagerGetFile` | `0x99FF50` | `glaiel::File* glaiel::FileManagerClass::GetFile(std::string virtualPath, bool allowCache, bool quiet)`<br>`RCX`=FileManagerClass* this, `RDX`=std::string* path (**by-val, callee-destroyed**), `R8B`=bool allowCache, `R9B`=bool quiet -> `RAX`=File* | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 18 44 88 4C 24 20 48 89 54 24 10 48 89 4C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC A0 00 00 00 41 0F B6 D8` |
| `FileManagerGetCombineFiles` | `0x9A09F0` | `std::vector<glaiel::CombineFile> glaiel::FileManagerClass::GetCombineFiles(std::string virtualPath, bool flagA, bool flagB)`<br>`RCX`=FileManagerClass* this, `RDX`=std::vector<CombineFile>* **retBuf**, `R8`=std::string* path (**by-val**), `R9B`=bool, `[RSP+28]`=bool -> `RAX`=retBuf (**Note:** prologue `44 88 4C 24 20`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` **[Extend `LooksLikeFunctionStart`]** | `44 88 4C 24 20 4C 89 44 24 18 48 89 54 24 10 48 89 4C 24 08 55` |
| `GonResourceCombinedDecode` | `0x9A64A0` | `void glaiel::GonResource::combined_decode(std::vector<glaiel::CombineFile> files)`<br>`RCX`=GonResource* this (`&this->data` at `+0x28`), `RDX`=std::vector<CombineFile>* (**by-val, callee-destroyed**) -> `void` | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 54 24 10 48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 E8 FE FF FF` |
| `GonObjectLoadFromBuffer` | `0x940840` | `GonObject GonObject::LoadFromBuffer(const std::string& gonText)`<br>`RCX`=GonObject* **retBuf** (`0xB0`B), `RDX`=const std::string* buffer (**const-ref, NOT destroyed**) -> `RAX`=retBuf (static) | 5B:`7B`, 14B:`14B` / `RIP14:SAFE` | `48 8B C4 48 89 58 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC 00 01 00 00` |
| `GonObjectAppend` | `0x945410` | `void GonObject::Append(const GonObject& patch)`<br>`RCX`=GonObject* this, `RDX`=const GonObject* patch -> `void` (implements `.gon.append`) | 5B:`5B`, 14B:`15B` / `RIP14:SAFE` | `48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 50 48 8B DA` |
| `GonObjectPatchMerge` | `0x946680` | `void GonObject::PatchMerge(const GonObject& patch)`<br>`RCX`=GonObject* this, `RDX`=const GonObject* patch -> `void` (implements `.gon.patch`) | 5B:`5B`, 14B:`14B` / `RIP14:SAFE` | `48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 E0 FE FF FF 48 81 EC 20 02 00 00 48 8B F2` |
| `ApplicationLoadSwf` | `0x9BB9E0` | `glaiel::swf::SWF* glaiel::ApplicationBase::load_swf(std::string swfPath, bool isMainSwf, bool registerTags, double curveScale)`<br>`RCX`=ApplicationBase* this, `RDX`=std::string* swfPath (**by-val, callee-destroyed**), `R8B`=bool isMain, `R9B`=bool regTags, `[RSP+28]`=double scale -> `RAX`=SWF* | 5B:`7B`, 14B:`15B` / `RIP14:SAFE` | `48 8B C4 44 88 48 20 48 89 50 10 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A9` |

---

## 3. Verified Struct Layouts & Bitfield Masks

All offsets below are verified against `v1.1.21239` debug layout metadata and cross-checked against `Mewgenics.exe` machine instructions.

### 3.1 `glaiel::DamageInstance` (`sizeof = 0x150`) & `glaiel::DamageReport` (`sizeof = 0x30`)

| Offset | Type | Field / Bitmask | Notes |
|---|---|---|---|
| `+0x00` | `TacticsObject*` | `source` | Attacker's `TacticsObject*` (`source != 0 ? *(Character**)(source + 0x98) : 0` gets attacker `Character*`) |
| `+0x08` | `Character*` | `additional_kill_credit` | Secondary kill attribution |
| `+0x10` | `Character*` | `additional_status_callback_credit` | Status callback attribution |
| `+0x18` | `TacticsObject*` | `chain_knockback_source` | Knockback collision source |
| `+0x20` | `Ability*` | `source_ability` | Originating ability (nullable) |
| `+0x28` | `Passive*` | `source_passive` | Originating passive/status (nullable) |
| `+0x30` | `int64` | `cast_id` | Cast sequence UID |
| `+0x38` | `int64` | `aux` | Auxiliary payload |
| `+0x40` | `double` | `accuracy` | Hit probability (`1.0` = 100%) |
| `+0x48` | `double` | `crit_chance` | Crit probability |
| `+0x50` | `double` | `crit_multiplier` | Crit damage multiplier |
| `+0x58` | `uint8` | `layer_filter` | `TacticsLayer` byte |
| `+0x59` | `uint8` | **Flags byte 0** | `0x01` `sunken_only`, **`0x02` `missed`**, **`0x04` `blocked`**, **`0x08` `crit`**, **`0x10` `backstab`**, `0x20` `can_backstab`, `0x40` `exists`, `0x80` `killed` |
| `+0x5A` | `uint8` | **Flags byte 1** | `0x01` `force_play_hit_anim`, `0x02` `force_no_hit_anim`, `0x04` `can_revive`, **`0x08` `piercing`**, **`0x10` `cant_miss`**, `0x20` `lock_adding_statuses`, `0x40` `force_no_knockback`, `0x80` `contact_requires_adjacency` |
| `+0x5B` | `uint8` | **Flags byte 2** | `0x01` `speculative` (AI preview!), **`0x02` `non_lethal`**, **`0x04` `ignore_immunity`**, `0x08` `force_no_contact`, `0x10` `force_contact`, `0x80` `damage_shield_only` |
| `+0x5C` | `uint8` | **Flags byte 3** | `0x02` `show_damage_on_0`, `0x20` `ranged`, `0x80` `applied_to_positional_weakpoint` |
| `+0x5D` | `uint8` | **Flags byte 4** | `0x01` `do_not_reduce_damage`, `0x02` `last_hit_of_multihit_combo`, `0x08` `statuses_locked`, `0x40` `can_instapop`, `0x80` `is_specified_as_damage` |
| `+0x5E` | `uint8` | **Flags byte 5** | `0x01` `is_specified_as_heal`, `0x02` `is_specified_as_zero`, `0x08` `blocked_by_finalboss_shield`, `0x10` `nullified_by_immunity` |
| `+0x60` | `int32` | `abs_min_damage` | Floor after reductions |
| `+0x88` | `int32` | `backstab_mode` | `0=NORMAL, 1=FLIP, 2=NONE` |
| `+0x8C` | `int32` | `damage_type` | `0=NONE, 1=PHYSICAL, 2=SPELL, 3=STATUS_SPELL, 4=PHYSICAL_SPELL, 5=STATUS, 6=UTILITY, 7=HEALTH_REGEN, 8=TILE, 9=TRAP, 10=KNOCK_BLOCK, 11=GENERIC_PHYSICAL, 12=TRAMPLE, 13=SPELL_COST, 14=SPAWN, 15=REVENGE` |
| `+0x90` | `int32` | **`damage`** | Primary integer damage (negative = heal when `is_specified_as_heal`) |
| `+0x94` | `iVec2D` (`int32[2]`) | `knockback_direction` | `(x, y)` knockback vector |
| `+0x9C` | `iVec2D` (`int32[2]`) | `tile` | Target board tile `(x, y)` |
| `+0xAC` | `int32` | **`knockback`** | Knockback distance in tiles |
| `+0xC0` | `CustomVec` (`0x88`B) | `statuses` | Preallocated `StatusApplication` vector (`+0xC4` `int32 count`, `+0xC8` `StatusApplication* data`) |
| `+0x148` | `uint64` (`ElementList`) | **`elements`** | 64-bit bitmask of `Element` bits `0..37` (`(elements & (1ULL << elem)) != 0`). Key IDs: `1=Electric, 2=Fire, 3=Water, 4=Grass, 5=Ice, 6=Earth, 7=Wind, 8=Holy, 9=Rock, 10=Metal, 11=Poison, 12=Dust, 13=Shadow, 14=Blood, 15=Mutate, 16=Explosion, 17=Gravity, 22=Napalm, 32=Spikes, 33=Heat, 37=LesserWater` |

> **AI Speculative Simulation Filter:** Always check `(*(byte*)(dmg + 0x5B) & 0x01) != 0` (`speculative == true`). AI brains evaluate candidate actions via `SpeculativeReceiveDamage`; Lua/C-ABI combat damage loggers or mutators should either expose `ev.speculative` or skip speculative previews by default.

**`DamageReport` (`sizeof = 0x30`):** `+0x00` `Character* damaged`, `+0x08` `const DamageInstance* instance`, `+0x10` `bool speculative`, `+0x14` `int32 health_damage`, `+0x18` `int32 shield_damage`, `+0x1C` `int32 divine_damage`, `+0x20` `int32 heal`, `+0x24` `int32 over_damage`, `+0x28` `int32 over_heal`, `+0x2C` `bool crit`, `+0x2D` `bool backstab`, `+0x2E` `bool will_kill`.

### 3.2 ECS `Entity`, `Component`, `Passive`, and `Status` Enumeration (`mew.combat.inspect`)

- **`CustomVectorInterface<T*, PodBuffer<N>>` (`0x10` bytes everywhere in Glaiel Engine):**
  - `+0x00`: `int32 capacity`
  - `+0x04`: `int32 count`
  - `+0x08`: `T** data` (8-byte pointer array `data[0..count-1]`)
- **`Entity` (`sizeof = 0x40`, reached via `*(nint*)(charPtr + 0x18)`):**
  - `+0x08`: `Scene* scene`
  - `+0x18`: `bool deleted`, `+0x19`: `bool enabled`
  - `+0x20`: `CustomVectorInterface<Component*, PodBuffer<8>> components` (`count` at `entity + 0x24`, `Component**` at `entity + 0x28`)
  - `+0x30`: `CustomVectorInterface<Component*, PodBuffer<8>> hibernated_components`
- **`Component` (`sizeof = 0x38`, base of `Character`, `TacticsObject`, `Brain`, `Passive`, `Status`, `Button`, `Level`, `House`, etc.):**
  - `+0x00`: `nint* vtable`
    - `vtable[0]` (`+0x00`): `std::string* GetObjectTypeSTR(Component* this, std::string* retBuf)` -> returns exact C++ class name (e.g., `"Poison"`, `"Thorns"`, `"Burn"`, `"PlayerBrain"`)!
    - `vtable[1]` (`+0x08`): `int32 GetObjectType(Component* this)` -> numeric component type ID (`Character = 505`, `Passive = 1414`, `Status = 1838`, `HitEffect = 1086`, `PlayerBrain = 1491`, `TacticsObject = 1990`, `TurnControl = 2133`).
    - `vtable[3]` (`+0x18`): `const int32* GetObjectHierarchy(Component* this)` -> pointer to static `int32[16]` ancestor type-ID array (`-1`/0 terminated). Contains `1838` iff the component is a **`Status`**, and `1414` iff it is a **`Passive`** (or `Status`, since `Status : Passive`)!
  - `+0x08`: `uint32 _objid`
  - `+0x0E`: `bool entity_enabled`, `+0x0F`: `bool deleted`, `+0x10`: `bool enabled`, `+0x11`: `bool started`
  - `+0x18`: `Entity* entity`, `+0x20`: `Scene* scene`, `+0x28`: `Director* director`
- **`Passive` (`sizeof = 0xC8`, extends `Component`, type ID `1414`):**
  - `+0x38`: `Character* character`
  - `+0x40`: `int64 equipment_id` (`-1` if not from equipment)
  - `+0x48`: `CatPassive* cat_passive_def` (`+0x00` `std::string name`, `+0x20` `int32 level`)
  - `+0x50`: `Ability* associated_ability`
  - `+0x58`: `int32 priority`
  - **`+0x5C`: `int32 stacks`** (live status/passive stack count!)
  - `+0x68`: `const GonObject* data` (if non-null, `data + 0x88` is `std::string name`)
  - `+0x74`: `bool active_when_dead`, **`+0x75`: `bool pending_removal`** (skip if `!= 0`)
- **`Status` (`sizeof = 0xF0`, extends `Passive`, type ID `1838`):**
  - `+0xC8`: `Ref<Character> last_applied_by` (`+0xD0` raw `Character*` inside 16B `Ref<T>` — validate `[ptr - 8] == token` or check live fighters)
  - `+0xE8`: `bool clear_on_death`

**Zero-crash `mew.combat.inspect(charPtr)` enumeration recipe:**
1. Read `entity = *(nint*)(charPtr + 0x18)`, `count = *(int*)(entity + 0x24)`, `arr = *(nint**)(entity + 0x28)`.
2. For each `comp = arr[i]` (`0 <= i < count`, non-null):
   - Skip if `*(byte*)(comp + 0x0F) != 0` (`deleted`) or `*(byte*)(comp + 0x10) == 0` (`!enabled`).
   - Call `vtable[3]` (`GetObjectHierarchy(comp)`) -> scan up to 16 `int32`s for `1838` (`isStatus = true`) or `1414` (`isPassive = true`).
   - If `isPassive || isStatus`: skip if `*(byte*)(comp + 0x75) != 0` (`pending_removal`); read `stacks = *(int*)(comp + 0x5C)`; call `vtable[0]` (`GetObjectTypeSTR(comp, &ssoOut)`) to get the exact status/passive class name (and destroy `ssoOut` if `Cap > 15`).

### 3.3 Key Combat, VS UI & Campaign Struct Offsets

- **`Character` (`sizeof = 0xED8`):**
  - `+0x18` `Entity*`, `+0x20` `Scene*`, `+0x58` `Animator*`, `+0x60` `TacticsObject* obj`, `+0x68` `Brain* brain`, `+0x80` `TacticsGrid* grid`, `+0x88` `CatData* pcat_data`
  - `+0xC8` `Ability* current_ability`, `+0xD0` `Ability* move`, `+0xD8` `Ability* attack`, `+0xE0` `Ability* bonus_ability`, `+0xE8` `CustomVec<Ability*> abilities` (`+0xEC` count, `+0xF0` `Ability**`), `+0xF8` `CustomVec<Ability*> temporary_abilities`
  - `+0x240` `const GonObject* data`, `+0x248` `std::string name`, `+0x290` `std::wstring display_name`, `+0x2B0` `std::string classname`
  - **`+0x350` `int32 faction`**, **`+0x354` `int32 brain_faction`**, **`+0x358` `int32 displayed_faction`**, **`+0x35C` `int32 disguised_faction`** (`-1` = none), **`+0x365` `bool kill_required`**
  - `+0x388` `iVec2D orientation` (aim preview hazard), `+0x488` `bool is_summon`, `+0x489` `bool is_player_cat`
  - `+0x4B0` `int32 health`, `+0x4B4` `int32 shield`, `+0x4B8` `int32 divine_shield`, `+0x4BC` `int32 max_health`, `+0x4C2` `bool dead`, `+0x4C8` `bool popped`
  - `+0x5A0..+0x5B8` `int32 base_stats[7]`, `+0x5BC..+0x5D4` `int32 buffed_stats[7]` (`str, dex, con, int, spd, cha, lck`)
  - `+0x950` `int32 movement`, `+0x954` `int32 initiative`, `+0xD10` `int32 move_points`, `+0xD14` `int32 act_points`, `+0xD18` `int32 mana`, `+0xD1C` `int32 max_mana`
  - `+0xE70` `CustomVec<Passive*> cached_passives`, `+0xEC0` `int32 abilities_locked`
- **`TacticsObject` (`sizeof = 0x160`):** `+0x18` `Entity*`, `+0x38` `TacticsGrid*`, `+0x48` `iVec2D position`, `+0x60` `bool pending_removal`, `+0x98` `Character* character`.
- **`PlayerBrain` (`sizeof = 0x428`, extends `Brain` `0x2C0`):** `+0x38` `Character*`, `+0x220` `TurnAction choice`, `+0x2C0` `TurnAction user_choice`, `+0x348` `TurnAction pending_choice`, `+0x3D0` `bool requested_choice`, `+0x3D3` `bool submitted_end_turn`, `+0x3D4` `bool taking_turn`, `+0x3D8` `Ability* pending_ability`, `+0x418` `int32 targeting_state`.
- **`CombatMenu` (`sizeof = 0x148`):** `+0xA8` `Ability* current_ability`, `+0xB0` `Ability* currently_casting`, **`+0xF0` `std::vector<Button*> buttons`** (`[+0xF0]` begin, `[+0xF8]` end), `+0x108` `std::map<std::string, Button*> btnmap`, `+0x118` `Ref<Character> current_character`, **`+0x140` `bool showing`**, **`+0x143` `bool end_turn_disabled`**. (`Button + 0x1F8` `std::string roleName`, **`Button + 0x2F0` `int32 state`** where `4 = Disabled`).
- **`Level` (`sizeof = 0x5E0`):** `+0x40` `SpawnDatabase*`, `+0x58` `TacticsGrid*`, `+0x190` `int32 max_wave`, `+0x194` `int32 current_wave`, **`+0x1A8` `bool won`**, **`+0x1A9` `bool signal_win`**, **`+0x1AA` `bool lost`**, **`+0x1AB` `bool prevent_loss`**, **`+0x1AC` `bool permanent_prevent_loss`**, `+0x1AE` `bool did_combatendstuff`, `+0x1B0` `std::string levelfilename`.
- **`House` (`sizeof = 0x130`):** `+0x88` `CatPlacementArea* focus`, `+0xB0` `bool passing_day`, `+0xB3` `bool button_shows_depart`, `+0xB4` `bool butch_box_focused`, `+0xB8` `Button* end_day_button`, `+0x128` `int32 coin_display`, `+0x12C` `int32 food_display`.
- **`ButchBox` (`sizeof = 0x118`):** `+0xF0` `bool unlocked`, `+0xF8` `CustomVec<HouseCat*> slots` (`+0xFC` `int32 count`, `+0x100` `HouseCat**`). (`HouseCat` embeds/points to cat UID / `CatData*`).
- **`MapScreen` (`sizeof = 0x268`) & `MapNode` (`sizeof = 0x180`):** `MapScreen+0x58` `std::string map_filename`, `+0x78` `CustomVec<MapNode*> nodes`. `MapNode+0x10` `std::string group`, `+0x30` `std::string name`, `+0x50` `std::string override_level`, `+0x110` `int32 index`, `+0x138` `int32 type` (`MapNodeType`), `+0x168` `bool cleared`, `+0x169` `bool locked`, `+0x16C` `bool traversable`.
- **`Shop` (`sizeof = 0xC0`) & `ShopItem` (`sizeof = 0xC0`):** `Shop+0x58` `MewDirector*`, `+0x60` `std::vector<ShopItem> items`, `+0x7B` `bool house_shop`. `ShopItem+0x00` `int32 type` (`1=ITEM, 2=ABILITY, 3=PASSIVE, 4=UPGRADE, ...`), `+0x04` `int32 index`, `+0x08` `int32 cost`, `+0x0C` `int32 stock`, `+0x10` `std::string data_str`, `+0x30` `int32 data_int`, `+0x38` `Equipment item` (`0x60`B), `+0x98` `std::wstring title`.
- **`LevelUpScreen` (`sizeof = 0x378`) & `LevelUpOption` (`sizeof = 0xF0`):** `LevelUpScreen+0xA0` `CatData* cat`, `+0xE4` `int32 rerolls`, `+0x318` `bool chosen`, `+0x360` `std::vector<LevelUpOption> options`. `LevelUpOption+0x00` `int32 kind`, `+0x08` `std::wstring title`, `+0x28` `std::wstring label`, `+0x48` `std::wstring desc`, `+0x68` `Equipment item`, `+0xC8` `std::string data`, `+0xE8` `int32 int_data`.
- **`WorldEvent` (`sizeof = 0x1C30`) & `WorldEventOption` (`sizeof = 0xF0`):** `WorldEvent+0x68` `const GonObject* data`, `+0xB8` `ActionChoicePane action_pane` (`+0xE0` `std::vector<WorldEventOption> options`), `+0x100` `WorldEventOption* choice`, `+0x128` `CatData* cat_choice`, `+0x1A10` `std::string event_id`. `WorldEventOption+0x00` `std::string key`, `+0x20` `std::wstring label`, `+0x40` `std::string stat`, `+0xE8` `const GonObject* data`.
- **`MewSaveFile` (`sizeof = 0x548`, embedded at `MewDirector + 0x38`):** `+0x470` `SQLSaveFile db`, `+0x510` `std::string filename`.
- **`GonObject` (`sizeof = 0xB0`):** `+0x00` `flat_hash_map children_map` (`0x38`B), `+0x38` `std::vector<GonObject> children_array`, `+0x50` `int32 int_data`, `+0x58` `double float_data`, `+0x60` `bool bool_data`, `+0x68` `std::string string_data`, `+0x88` `std::string name`, `+0xA8` `int32 type` (`0=NULLGON, 1=STRING, 2=NUMBER, 3=OBJECT, 4=ARRAY, 5=BOOL`).
- **`FileManagerClass` (`sizeof = 0x2C0`, global `glaiel::FileManager` @ RVA `0x13C5650`, resolve via RIP inside `FileManagerGetFile`):** `+0x00` `unordered_map<string, File*> filecache`, `+0x40` `gpak2 pak`, **`+0x268` `std::vector<std::string> resource_paths`** (`-modpaths` directories!), `+0x280` `std::string working_directory`.

---

## 4. Disassembly-Verified Implementation Recipes

### 4.1 Crash-Free Silent Unit Removal (`unit_remove_silent` for VS Arena Setup)
Never delete `Character*` or `NpcMapEntity*` raw memory directly. Disassembly of `TacticsObject::SafeDestroy` (`0x832B80`) and `Component::Destroy` (`0x94EBA0`) proves the exact two-step engine sequence:
1. Read `tobj = *(nint*)(charPtr + 0x60)`. If `tobj != 0`:
   - Call **`TacticsObjectSafeDestroy(tobj, 0)`** (`0x832B80`): unregisters `tobj` from `TacticsGrid`, notifies `StatusMenu::report_character_imminent_deletion`, sets `tobj->pending_removal = 1`, and tail-calls `TurnControl::RemoveCharacter(tc, charPtr)`.
   - Call **`ComponentDestroy(tobj)`** (`0x94EBA0`): sets `entity->deleted = 1, entity->enabled = 0`, sets `scene->any_deleted_entities = 1`, and unregisters all renderers/colliders/components on the unit's `Entity` so `Scene` garbage-collects it cleanly at end of frame.

### 4.2 True Human P1 vs Human P2 Control (`faction = 1` vs `faction = 2`)
1. **Why setting `+0x350` alone failed previously:** Disassembly of `Character::IsEnemy(Character* other, bool useRealFaction)` (`0x11A090`) shows that when `useRealFaction == false` (the default used by UI & ability targeting!), it compares **`this->brain_faction` (`+0x354`)** against **`other->displayed_faction` (`+0x358`)** via `FactionRelationships::IsEnemy(short, short)` (`0x2E6D50`).
   - When spawning or assigning a P2 unit (`faction = 2`, standard `ENEMIES` faction opposing `1 = CATS`), write **all three fields** (before and after `RecomputeStats` / `EntityStart`):
     ```csharp
     *(int*)(charPtr + 0x350) = faction; // faction
     *(int*)(charPtr + 0x354) = faction; // brain_faction
     *(int*)(charPtr + 0x358) = faction; // displayed_faction
     *(int*)(charPtr + 0x35C) = -1;      // disguised_faction = none
     *(byte*)(charPtr + 0x365) = 1;      // kill_required = true
     ```
2. **Assigning `PlayerBrain` to P2 (`AttachBrain` @ `0x3D5880`):**
   - `glaiel::attach_brain` (`0x3D5880`) does **not** check `character->faction`; it purely `memcmp`s `RCX` (`std::string* brainName`) against `"PlayerBrain"` (len `11` -> `Scene::CreateComponent<PlayerBrain>(entity)` @ `0x705BD0`).
   - Spawned `"PlayerCat"` clones already request `"PlayerBrain"`. Hooking `AttachBrain` lets ModTheMew force `"PlayerBrain"` onto any VS human-controlled squad (faction 1 or faction 2) or force `"GenericBrain"` for AI/4v4 Spectator Tournament squads!
   - After spawning or mutating abilities on a `PlayerBrain`-controlled cat, call `AbilityUiBuild(brainPtr, 0)` (`PlayerBrain::RefreshButtons(false)` @ `0x77B350`) when its turn begins so `CombatMenu` builds all collar/spell/equipment buttons.
3. **Turn-Ownership UI Lock (`CombatMenu`):**
   - In Online VS (where the local peer only owns P1 or P2), hook `CombatMenuShow` (`0x2AEB60`) / `CombatMenuUpdate` (`0x2B1DC0`) alongside `PlayerBrainRequestAction` (`0x7789C0`). When `current_turn` belongs to the remote player, set `*(byte*)(combatMenu + 0x143) = 1` (`end_turn_disabled`) and set `*(int*)(btn + 0x2F0) = 4` (`ButtonState::Disabled`) across `combatMenu->buttons` (`+0xF0..+0xF8`) for crisp turn-locked UI feedback.

### 4.3 Clean VS Victory & Campaign-Loss Isolation (`KaijuWinCon` Reference)
- Disassembly of `Level::cats_dead` (`0x361110`) and `Level::wave_cleared` (`0x361020`) shows `Level::update` polls both every frame:
  - Set **`*(byte*)(levelPtr + 0x1AC) = 1`** (`permanent_prevent_loss = true`) before clearing default `Combat Debug` units so `cats_dead()` never triggers campaign death/save settlement.
  - Perform default-unit removal and P1+P2 VS squad spawning in the **same main-thread callback** so at least one living `faction = 2, kill_required = 1` unit exists before the next `Level::update` tick.
  - Disassembly of `KaijuWinCon::OnCharacterDies`'s queued callback (`0x7FBE09`) proves the clean native win trigger is **`*(byte*)(levelPtr + 0x1A9) = 1`** (`level->signal_win = true`), or ModTheMew can intercept victory on `CharacterDie` (`0x115070`) to display winner stats and hot-reset the arena for rematches without exiting the battle scene.

### 4.4 Runtime GON & SWF Injection (`AutoInjector` Pattern)
1. **Pre-SpawnDatabase / Reloadable File-Layer Injection:**
   - Hook **`FileManagerGetCombineFiles`** (`0x9A09F0`) to append virtual/mod `CombineFile` entries (`.gon.append`, `.gon.patch`, `.gon.merge`) for any requested `data/*.gon` virtual path without requiring `-modpaths` CLI flags, and hook **`FileManagerGetFile`** (`0x99FF50`) to serve loose mod files from `lua_mods/<id>/assets/`.
2. **Immediate In-Memory GON Patching (`mew.gon.*`):**
   - Locate `SpawnDatabase::instance` (captured via `SpawnDatabaseInit` or `Level+0x40`), parse mod GON snippets via **`GonObjectLoadFromBuffer(&tempGon, &gonTextStdStr)`** (`0x940840`), and apply directly to live `SpawnDatabase` `GonObject` tables (`characters` `+0x38`, `abilities` `+0x198`, `items` `+0x5B8`, `setbonuses` `+0x668`, `events` `+0x718`, `cat_passives` `+0x878`, `shops` `+0x928`, `mutations` `+0x9D8`, `weather` `+0xB38`) via **`GonObjectAppend`** (`0x945410`) or **`GonObjectPatchMerge`** (`0x946680`).
3. **Runtime SWF MovieClip Registration (`mew.assets.*`):**
   - Call **`ApplicationLoadSwf(appBase, &swfVirtualPath, isMainSwf: 1, registerTags: 1, curveScale: 1.0)`** (`0x9BB9E0`), which decodes the SWF, registers symbols into `ApplicationBase::swfTagCache` (`+0x2B8`), and runs `process_animation_merges` (`0x9BC070`) to support both `_Append_<Symbol>` and v1.2 `"file.swf|ID"` movieclip extensions.

---

## 5. Copy-Paste `src/GameResolver.cs` `SignatureCatalog` Additions

> `AttachBrain` (Tier 1 anchor, RVA `0x3D5880`) and `CatDataPostLoad` (Tier 2 signature, RVA `0x7393E0`) are already present in `src/GameResolver.cs`. Paste the 52 new entries below directly into `GameResolver.SignatureCatalog`:

```csharp
        // void glaiel::Character::ReceiveDamage(const glaiel::DamageInstance& dmg) (v1.1.21239 RVA 0x110120)
        ("CharacterReceiveDamage", new[] {
            "48 8B C4 48 89 58 10 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 28 F8 FF FF",
        }),

        // void glaiel::Character::receive_damage_passives(glaiel::DamageInstance& dmg, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* chain, bool isDirect) (v1.1.21239 RVA 0x10F010)
        ("CharacterReceiveDamagePassives", new[] {
            "48 8B C4 44 88 48 20 4C 89 40 18 55 53 56",
        }),

        // bool glaiel::TacticsObject::ReceiveDamage(const glaiel::DamageInstance& dmg, bool flag) (v1.1.21239 RVA 0x832510)
        ("TacticsObjectReceiveDamage", new[] {
            "48 8B C4 48 89 58 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 98",
        }),

        // glaiel::Status* glaiel::apply_status(std::string name, glaiel::Character* target, int32_t stacks, const GonObject* data, glaiel::Character* source, glaiel::DamageInstance* dmg, bool flagA, bool flagB) (v1.1.21239 RVA 0x483120)
        ("ApplyStatus", new[] {
            "48 89 5C 24 10 48 89 74 24 18 48 89 4C 24 08 55 57 41 56 48 8D 6C 24 D9",
        }),

        // void glaiel::Status::RemoveStacks(int32_t stacks, bool removeIfZero) (v1.1.21239 RVA 0x810980)
        ("StatusRemoveStacks", new[] {
            "48 89 5C 24 08 57 48 83 EC 20 29 51 5C 41 0F B6 F8",
        }),

        // void glaiel::Passive::SafeRemove() (v1.1.21239 RVA 0x767FA0)
        ("PassiveSafeRemove", new[] {
            "40 53 48 83 EC 20 80 79 75 00 48 8B D9 75 ??",
        }),

        // void glaiel::Character::Die(bool fromDamage, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* killers, bool flag) (v1.1.21239 RVA 0x115070)
        ("CharacterDie", new[] {
            "48 89 5C 24 10 44 88 4C 24 20 4C 89 44 24 18",
        }),

        // void glaiel::Character::PopCorpse(bool playEffects) (v1.1.21239 RVA 0x115D90)
        ("CharacterPopCorpse", new[] {
            "48 89 5C 24 08 57 48 83 EC 20 80 B9 C2 04 00 00 00",
        }),

        // glaiel::Character* glaiel::SpawnDatabase::Spawn(std::string defName, glaiel::Scene* scene) (v1.1.21239 RVA 0x7ACF70)
        ("SpawnCharacter", new[] {
            "48 89 5C 24 08 48 89 54 24 10 57 48 83 EC 20 49 8B F8",
        }),

        // void glaiel::Character::OnSpawnCharacter(glaiel::Character* spawned, glaiel::Ability* sourceAbility) (v1.1.21239 RVA 0x11C0A0)
        ("CharacterOnSpawnCharacter", new[] {
            "48 89 5C 24 20 4C 89 44 24 18 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00",
        }),

        // void glaiel::Level::game_ending_cleanup() (v1.1.21239 RVA 0x363760)
        ("LevelGameEndingCleanup", new[] {
            "48 89 5C 24 10 48 89 74 24 18 55 57 41 54 41 56 41 57 48 8D 6C 24 C9 48 81 EC A0 00 00 00 4C 8B F1",
        }),

        // void glaiel::Character::OnBattleEnd(bool won) (v1.1.21239 RVA 0x117410)
        ("CharacterOnBattleEnd", new[] {
            "48 89 5C 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC B0 00 00 00 44 0F B6 EA",
        }),

        // bool glaiel::Level::wave_cleared() (v1.1.21239 RVA 0x361020)
        ("LevelWaveCleared", new[] {
            "48 89 5C 24 10 57 48 83 EC 20 48 8B 41 18 BA F9 01 00 00",
        }),

        // bool glaiel::Level::cats_dead() (v1.1.21239 RVA 0x361110)
        ("LevelCatsDead", new[] {
            "48 89 5C 24 18 57 48 83 EC 20 48 8B 41 18",
        }),

        // void glaiel::KaijuWinCon::OnCharacterDies(glaiel::Character* dying, glaiel::Character* killer, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* credit) (v1.1.21239 RVA 0x7E7C90)
        ("KaijuWinConOnCharacterDies", new[] {
            "48 89 5C 24 10 57 48 83 EC 60 80 B9 D0 00 00 00 00",
        }),

        // const CustomVectorInterface<glaiel::Passive*, PodBuffer<8>>& glaiel::Character::get_passives() (v1.1.21239 RVA 0x117C40)
        ("CharacterGetPassives", new[] {
            "48 89 5C 24 10 48 89 6C 24 18 56 57 41 56 B8 60 10 00 00 E8 ?? ?? ?? ?? 48 2B E0 0F 29 B4 24 50 10 00 00 48 8B D9 45 33 F6 44 39 B1 B4 0E 00 00",
        }),

        // void glaiel::TacticsObject::SafeDestroy(bool syncTransformToOffgridPos) (v1.1.21239 RVA 0x832B80)
        ("TacticsObjectSafeDestroy", new[] {
            "40 53 48 83 EC 40 48 89 74 24 60 48 8B D9",
        }),

        // void glaiel::TurnControl::RemoveCharacter(glaiel::Character* chr) (v1.1.21239 RVA 0x8E5A60)
        ("TurnControlRemoveCharacter", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 60 48 8B DA",
        }),

        // void glaiel::Component::Destroy() (v1.1.21239 RVA 0x94EBA0)
        ("ComponentDestroy", new[] {
            "40 56 48 83 EC 20 48 8B 71 18 48 85 F6 0F 84 ?? ?? ?? ??",
        }),

        // glaiel::Ability* glaiel::Character::FindAbility(const std::string& abilityName, bool includeTemporary) (v1.1.21239 RVA 0x118DF0)
        ("CharacterFindAbility", new[] {
            "48 89 5C 24 08 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D 6C 24 C9 48 81 EC C0 00 00 00",
        }),

        // glaiel::Ability* glaiel::SpawnDatabase::CreateAbility(glaiel::Character* owner, std::string abilityName, glaiel::Ability* parentAbility) (v1.1.21239 RVA 0x7AC8A0)
        ("SpawnDatabaseCreateAbility", new[] {
            "48 8B C4 4C 89 48 20 4C 89 40 18 48 89 50 10 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC B8 00 00 00",
        }),

        // glaiel::Ability* glaiel::Character::CreateAbility(std::string abilityName, int32_t slotOrLevel) (v1.1.21239 RVA 0x1198A0)
        ("CharacterCreateAbility", new[] {
            "48 89 5C 24 20 44 89 44 24 18 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 83 EC 70",
        }),

        // void glaiel::PlayerBrain::RefreshButtons(bool keepSelection) /* aka C_AbilityUiBuild */ (v1.1.21239 RVA 0x77B350)
        ("AbilityUiBuild", new[] {
            "48 8B C4 88 50 10 48 89 48 08 55 53 56 57",
        }),

        // void glaiel::CombatMenu::show(std::vector<glaiel::CombatMenu::Option> options, glaiel::Character* chr) (v1.1.21239 RVA 0x2AEB60)
        ("CombatMenuShow", new[] {
            "48 8B C4 48 89 58 18 48 89 50 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 C8 FD FF FF",
        }),

        // void glaiel::CombatMenu::update() (v1.1.21239 RVA 0x2B1DC0)
        ("CombatMenuUpdate", new[] {
            "48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D A8 18 FC FF FF",
        }),

        // void glaiel::CombatMenu::hide() (v1.1.21239 RVA 0x2B32C0)
        ("CombatMenuHide", new[] {
            "48 89 5C 24 18 48 89 6C 24 20 57 41 56 41 57 48 83 EC 50",
        }),

        // void glaiel::House::PassDay() (v1.1.21239 RVA 0x1EF470)
        ("HousePassDay", new[] {
            "48 83 EC 28 80 B9 B0 00 00 00 00 75 ?? C6 81 B0 00 00 00 01",
        }),

        // std::vector<glaiel::Interstitial> glaiel::House::EndDay() (v1.1.21239 RVA 0x1E8B40)
        ("HouseEndDay", new[] {
            "48 89 54 24 10 48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 58 D4 FF FF",
        }),

        // void glaiel::House::BeginDay() (v1.1.21239 RVA 0x1EE8E0)
        ("HouseBeginDay", new[] {
            "48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC D8 00 00 00",
        }),

        // bool glaiel::ButchBox::try_place_cat(glaiel::HouseCat* cat) (v1.1.21239 RVA 0x0AED00)
        ("AdventureBoxTryPlaceCat", new[] {
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8B EC 48 81 EC 80 00 00 00 4C 8B FA",
        }),

        // bool glaiel::ButchBox::try_remove_cat(glaiel::HouseCat* cat) (v1.1.21239 RVA 0x0AF960)
        ("AdventureBoxTryRemoveCat", new[] {
            "48 8B 81 00 01 00 00 45 33 C9 48 39 10 75 ?? 4C 89 08 48 8B 81 00 01 00 00",
        }),

        // bool glaiel::ButchBox::depart() (v1.1.21239 RVA 0x0ADBF0)
        ("AdventureBoxDepart", new[] {
            "48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 E8 48 81 EC 18 01 00 00 4C 8B F9",
        }),

        // void glaiel::MapScreen::EnterNode(glaiel::MapNode* node) (v1.1.21239 RVA 0x391C20)
        ("MapEnterNode", new[] {
            "48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 E8 FE FF FF 48 81 EC E0 01 00 00 0F 29 70 B8 0F 29 78 A8 48 8B FA",
        }),

        // void glaiel::Shop::BuyItem(glaiel::ShopItem& item) (v1.1.21239 RVA 0x79A600)
        ("ShopBuyItem", new[] {
            "48 83 EC 68 80 79 7B 00 74 ?? 48 8B 05 ?? ?? ?? ??",
        }),

        // void glaiel::Shop::ObtainItem(glaiel::ShopItem& item, std::function<void()> onDone) (v1.1.21239 RVA 0x79ACB0)
        ("ShopObtainItem", new[] {
            "48 89 5C 24 08 4C 89 44 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00",
        }),

        // void glaiel::LevelUpScreen::GenerateOptions(bool isReroll) (v1.1.21239 RVA 0x384450)
        ("LevelUpGenerateOptions", new[] {
            "88 54 24 10 55 53 56 57 41 54 41 56 41 57",
        }),

        // void glaiel::LevelUpScreen::select_option(glaiel::LevelUpOption option) (v1.1.21239 RVA 0x3835D0)
        ("LevelUpSelectOption", new[] {
            "48 89 5C 24 20 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 70 FF FF FF",
        }),

        // void glaiel::WorldEvent::setupActionChoice() (v1.1.21239 RVA 0x91A7E0)
        ("WorldEventSetupOptions", new[] {
            "48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D A8 C8 FD FF FF 48 81 EC F8 02 00 00 0F 29 70 A8 0F 29 78 98 4C 8B F1",
        }),

        // void glaiel::WorldEvent::do_result(const GonObject& resultNode) (v1.1.21239 RVA 0x9173A0)
        ("WorldEventDoResult", new[] {
            "48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC 00 01 00 00",
        }),

        // void glaiel::MewSaveFile::open_or_create(std::string filename) (v1.1.21239 RVA 0x229CD0)
        ("SaveOpenOrCreate", new[] {
            "48 8B C4 48 89 58 08 48 89 50 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A8",
        }),

        // void glaiel::MewSaveFile::EndSave() (v1.1.21239 RVA 0x22AB50)
        ("SaveEndSave", new[] {
            "48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC A0 00 00 00 0F 29 B4 24 90 00 00 00 4C 8B E1",
        }),

        // void glaiel::House::Save(glaiel::MewSaveFile& save) (v1.1.21239 RVA 0x1E6810)
        ("HouseSave", new[] {
            "40 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 D8 FE FF FF",
        }),

        // void glaiel::House::Load(glaiel::MewSaveFile& save) (v1.1.21239 RVA 0x1E6D60)
        ("HouseLoad", new[] {
            "48 89 5C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 00 FF FF FF 48 81 EC 00 02 00 00 0F 29 B4 24 F0 01 00 00 48 8B DA",
        }),

        // glaiel::Scene* glaiel::Director::AddScene(std::string sceneName) (v1.1.21239 RVA 0x9D4950)
        ("DirectorAddScene", new[] {
            "48 89 5C 24 18 48 89 74 24 20 48 89 54 24 10 57 48 83 EC 20",
        }),

        // void glaiel::YesNoPrompt::Open(std::string promptKey, std::function<void()> onYes, std::function<void()> onNo, glaiel::Scene* parent) (v1.1.21239 RVA 0x77DD30)
        ("YesNoPromptOpen", new[] {
            "48 8B C4 4C 89 40 18 48 89 50 10 48 89 48 08 53 55 56 57 48 83 EC 68",
        }),

        // glaiel::File* glaiel::FileManagerClass::GetFile(std::string virtualPath, bool allowCache, bool quiet) (v1.1.21239 RVA 0x99FF50)
        ("FileManagerGetFile", new[] {
            "48 89 5C 24 18 44 88 4C 24 20 48 89 54 24 10 48 89 4C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC A0 00 00 00 41 0F B6 D8",
        }),

        // std::vector<glaiel::CombineFile> glaiel::FileManagerClass::GetCombineFiles(std::string virtualPath, bool flagA, bool flagB) (v1.1.21239 RVA 0x9A09F0)
        ("FileManagerGetCombineFiles", new[] {
            "44 88 4C 24 20 4C 89 44 24 18 48 89 54 24 10 48 89 4C 24 08 55",
        }),

        // void glaiel::GonResource::combined_decode(std::vector<glaiel::CombineFile> files) (v1.1.21239 RVA 0x9A64A0)
        ("GonResourceCombinedDecode", new[] {
            "48 89 54 24 10 48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 E8 FE FF FF",
        }),

        // GonObject GonObject::LoadFromBuffer(const std::string& gonText) (v1.1.21239 RVA 0x940840)
        ("GonObjectLoadFromBuffer", new[] {
            "48 8B C4 48 89 58 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC 00 01 00 00",
        }),

        // void GonObject::Append(const GonObject& patch) (v1.1.21239 RVA 0x945410)
        ("GonObjectAppend", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 50 48 8B DA",
        }),

        // void GonObject::PatchMerge(const GonObject& patch) (v1.1.21239 RVA 0x946680)
        ("GonObjectPatchMerge", new[] {
            "48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 E0 FE FF FF 48 81 EC 20 02 00 00 48 8B F2",
        }),

        // glaiel::swf::SWF* glaiel::ApplicationBase::load_swf(std::string swfPath, bool isMainSwf, bool registerTags, double curveScale) (v1.1.21239 RVA 0x9BB9E0)
        ("ApplicationLoadSwf", new[] {
            "48 8B C4 44 88 48 20 48 89 50 10 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A9",
        }),
```
