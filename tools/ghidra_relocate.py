#!/usr/bin/env python3
"""
ghidra_relocate.py -- Automated PE/PDB/Capstone (& optional Ghidra 12.2 headless)
signature generator, prologue RIP-safety analyzer, and multi-build relocator for ModTheMew.

Capabilities:
  1. Reads Mewgenics.exe via `pefile` and disassembles target functions on exact
     instruction boundaries via `capstone` (x86-64 detail mode).
  2. Optionally parses matching `game/re/Mewgenics.pdb` directly in pure Python
     (MSF 7.00 DBI + Symbol Record Stream + Windows `dbghelp.dll` demangler) in ~0.3s
     to resolve exact C++ symbols -> RVAs without requiring external SDKs.
  3. Generates minimal, instruction-aligned UNIQUE masked AOB byte patterns for every
     hook target, automatically masking RIP-relative `disp32` memory operands and
     PC-relative `call`/`jmp`/`jcc` branch displacements so signatures survive across
     game updates (`v1.1.21239` -> `v1.2 Butch Jobs` -> `DLC1`).
  4. Verifies every AOB resolves to EXACTLY 1 match across `.text`, validates function
     prologues (`Hooker.LooksLikeFunctionStart`), and reports stolen-byte RIP-safety
     for both 5-byte MinHook trampolines and 14-byte `JMP [RIP+0]` / Mewjector chains.
  5. Supports `--verify-doc` to parse and verify every AOB documented in
     `docs/re_phase5_phase6_targets.md`, and `--ghidra` to cross-check targets via
     Ghidra 12.2 `analyzeHeadless.bat` into gitignored `game/ghidra_projects/`.

Usage:
    python tools/ghidra_relocate.py [path/to/Mewgenics.exe]
    python tools/ghidra_relocate.py --verify-doc docs/re_phase5_phase6_targets.md
    python tools/ghidra_relocate.py --emit-csharp
    python tools/ghidra_relocate.py --symbol "Character::ReceiveDamage"
    python tools/ghidra_relocate.py --rva 0x110120
    python tools/ghidra_relocate.py --ghidra
"""

from __future__ import annotations

import argparse
import ctypes
import hashlib
import json
import os
import re
import struct
import subprocess
import sys
from dataclasses import dataclass
from typing import Any

import capstone
import pefile

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_PDB = os.path.join(REPO_ROOT, "game", "re", "Mewgenics.pdb")
DEFAULT_DOC = os.path.join(REPO_ROOT, "docs", "re_phase5_phase6_targets.md")
DEFAULT_RESOLVER_CS = os.path.join(REPO_ROOT, "src", "GameResolver.cs")
DEFAULT_GHIDRA_SCRIPT_DIR = os.path.join(REPO_ROOT, "tools", "ghidra")
DEFAULT_GHIDRA_PROJECT_DIR = os.path.join(REPO_ROOT, "game", "ghidra_projects")

DEFAULT_GHIDRA_BAT = os.environ.get("GHIDRA_HEADLESS") or os.path.join(os.environ.get("GHIDRA_INSTALL_DIR", os.path.join(REPO_ROOT, "tools", "ghidra")), "support", "analyzeHeadless.bat")
DEFAULT_JAVA_HOME = os.environ.get("JAVA_HOME", "")

V11_BUILD_SHA256 = "4127CD6A792AE528BCA6F65A8873DD61789591937D87656C2B586A5E30EB77EA"
V12_BUILD_SHA256 = "75FD129BD50CB7FC056530032F8846166795BAED48B3A0A745FC3E1DDB230428"

KNOWN_BUILDS = {
    V11_BUILD_SHA256: "v1.1.21239 (Steam buildid 25143593, Sep 2026)",
    V12_BUILD_SHA256: "v1.2 beta (Steam buildid 27561992, Dec 2026)",
}

DEFAULT_STEAM_PATHS = [
    r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics\Mewgenics.exe",
    r"C:\Program Files\Steam\steamapps\common\Mewgenics\Mewgenics.exe",
    r"D:\SteamLibrary\steamapps\common\Mewgenics\Mewgenics.exe",
    r"E:\SteamLibrary\steamapps\common\Mewgenics\Mewgenics.exe",
]


@dataclass(frozen=True)
class TargetSpec:
    key: str
    group: str
    mangled: str
    cpp_sig: str
    expected_rva_v11: int


# Complete core hook catalog (54 verified targets across Combat, VS/P2, Meta/Campaign, and Assets).
PHASE5_PHASE6_CATALOG: list[TargetSpec] = [
    # ── Group A: Combat Hooks ──
    TargetSpec(
        "CharacterReceiveDamage", "Phase5.Combat",
        "?ReceiveDamage@Character@glaiel@@QEAAXAEBUDamageInstance@2@@Z",
        "void glaiel::Character::ReceiveDamage(const glaiel::DamageInstance& dmg)",
        0x110120,
    ),
    TargetSpec(
        "CharacterReceiveDamagePassives", "Phase5.Combat",
        "?receive_damage_passives@Character@glaiel@@QEAAXAEAUDamageInstance@2@PEBV?$CustomVectorInterface@PEAVCharacter@glaiel@@V?$TemporaryPodBuffer@$07@2@@2@_N@Z",
        "void glaiel::Character::receive_damage_passives(glaiel::DamageInstance& dmg, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* chain, bool isDirect)",
        0x10F010,
    ),
    TargetSpec(
        "TacticsObjectReceiveDamage", "Phase5.Combat",
        "?ReceiveDamage@TacticsObject@glaiel@@QEAA_NAEBUDamageInstance@2@_N@Z",
        "bool glaiel::TacticsObject::ReceiveDamage(const glaiel::DamageInstance& dmg, bool flag)",
        0x832510,
    ),
    TargetSpec(
        "ApplyStatus", "Phase5.Combat",
        "?apply_status@glaiel@@YAPEAVStatus@1@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@PEAVCharacter@1@HPEBVGonObject@@1PEAUDamageInstance@1@_N4@Z",
        "glaiel::Status* glaiel::apply_status(std::string name, glaiel::Character* target, int32_t stacks, const GonObject* data, glaiel::Character* source, glaiel::DamageInstance* dmg, bool flagA, bool flagB)",
        0x483120,
    ),
    TargetSpec(
        "StatusRemoveStacks", "Phase5.Combat",
        "?RemoveStacks@Status@glaiel@@QEAAXH_N@Z",
        "void glaiel::Status::RemoveStacks(int32_t stacks, bool removeIfZero)",
        0x810980,
    ),
    TargetSpec(
        "PassiveSafeRemove", "Phase5.Combat",
        "?SafeRemove@Passive@glaiel@@QEAAXXZ",
        "void glaiel::Passive::SafeRemove()",
        0x767FA0,
    ),
    TargetSpec(
        "CharacterDie", "Phase5.Combat",
        "?Die@Character@glaiel@@QEAAX_NPEBV?$CustomVectorInterface@PEAVCharacter@glaiel@@V?$TemporaryPodBuffer@$07@2@@2@0@Z",
        "void glaiel::Character::Die(bool fromDamage, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* killers, bool flag)",
        0x115070,
    ),
    TargetSpec(
        "CharacterPopCorpse", "Phase5.Combat",
        "?PopCorpse@Character@glaiel@@QEAAX_N@Z",
        "void glaiel::Character::PopCorpse(bool playEffects)",
        0x115D90,
    ),
    TargetSpec(
        "SpawnCharacter", "Phase5.Combat",
        "?Spawn@SpawnDatabase@glaiel@@QEAAPEAVCharacter@2@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@PEAVScene@2@@Z",
        "glaiel::Character* glaiel::SpawnDatabase::Spawn(std::string defName, glaiel::Scene* scene)",
        0x7ACF70,
    ),
    TargetSpec(
        "CharacterOnSpawnCharacter", "Phase5.Combat",
        "?OnSpawnCharacter@Character@glaiel@@QEAAXPEAV12@PEAVAbility@2@@Z",
        "void glaiel::Character::OnSpawnCharacter(glaiel::Character* spawned, glaiel::Ability* sourceAbility)",
        0x11C0A0,
    ),
    TargetSpec(
        "LevelGameEndingCleanup", "Phase5.Combat",
        "?game_ending_cleanup@Level@glaiel@@QEAAXXZ",
        "void glaiel::Level::game_ending_cleanup()",
        0x363760,
    ),
    TargetSpec(
        "CharacterOnBattleEnd", "Phase5.Combat",
        "?OnBattleEnd@Character@glaiel@@QEAAX_N@Z",
        "void glaiel::Character::OnBattleEnd(bool won)",
        0x117410,
    ),
    TargetSpec(
        "LevelWaveCleared", "Phase5.Combat",
        "?wave_cleared@Level@glaiel@@QEAA_NXZ",
        "bool glaiel::Level::wave_cleared()",
        0x361020,
    ),
    TargetSpec(
        "LevelCatsDead", "Phase5.Combat",
        "?cats_dead@Level@glaiel@@QEAA_NXZ",
        "bool glaiel::Level::cats_dead()",
        0x361110,
    ),
    TargetSpec(
        "KaijuWinConOnCharacterDies", "Phase5.Combat",
        "?OnCharacterDies@KaijuWinCon@glaiel@@UEAAXPEAVCharacter@2@0PEBV?$CustomVectorInterface@PEAVCharacter@glaiel@@V?$TemporaryPodBuffer@$07@2@@2@@Z",
        "void glaiel::KaijuWinCon::OnCharacterDies(glaiel::Character* dying, glaiel::Character* killer, const CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* credit)",
        0x7E7C90,
    ),
    TargetSpec(
        "CharacterGetPassives", "Phase5.Combat",
        "?get_passives@Character@glaiel@@QEAAAEBV?$CustomVectorInterface@PEAVPassive@glaiel@@V?$PodBuffer@$07@2@@2@XZ",
        "const CustomVectorInterface<glaiel::Passive*, PodBuffer<8>>& glaiel::Character::get_passives()",
        0x117C40,
    ),

    # ── Group B: VS Arena & Human P2 Control Hooks ──
    TargetSpec(
        "TacticsObjectSafeDestroy", "Phase6.VS",
        "?SafeDestroy@TacticsObject@glaiel@@QEAAX_N@Z",
        "void glaiel::TacticsObject::SafeDestroy(bool syncTransformToOffgridPos)",
        0x832B80,
    ),
    TargetSpec(
        "TurnControlRemoveCharacter", "Phase6.VS",
        "?RemoveCharacter@TurnControl@glaiel@@QEAAXPEAVCharacter@2@@Z",
        "void glaiel::TurnControl::RemoveCharacter(glaiel::Character* chr)",
        0x8E5A60,
    ),
    TargetSpec(
        "ComponentDestroy", "Phase6.VS",
        "?Destroy@Component@glaiel@@QEAAXXZ",
        "void glaiel::Component::Destroy()",
        0x94EBA0,
    ),
    TargetSpec(
        "AttachBrain", "Phase6.VS",
        "?attach_brain@glaiel@@YAPEAVBrain@1@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@PEAVEntity@1@AEBVGonObject@@@Z",
        "glaiel::Brain* glaiel::attach_brain(std::string brainName, glaiel::Entity* entity, const GonObject& data)",
        0x3D5880,
    ),
    TargetSpec(
        "CharacterFindAbility", "Phase6.VS",
        "?FindAbility@Character@glaiel@@QEAAPEAVAbility@2@AEBV?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@_N@Z",
        "glaiel::Ability* glaiel::Character::FindAbility(const std::string& abilityName, bool includeTemporary)",
        0x118DF0,
    ),
    TargetSpec(
        "SpawnDatabaseCreateAbility", "Phase6.VS",
        "?CreateAbility@SpawnDatabase@glaiel@@QEAAPEAVAbility@2@PEAVCharacter@2@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@PEAV32@@Z",
        "glaiel::Ability* glaiel::SpawnDatabase::CreateAbility(glaiel::Character* owner, std::string abilityName, glaiel::Ability* parentAbility)",
        0x7AC8A0,
    ),
    TargetSpec(
        "CharacterCreateAbility", "Phase6.VS",
        "?CreateAbility@Character@glaiel@@QEAAPEAVAbility@2@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@H@Z",
        "glaiel::Ability* glaiel::Character::CreateAbility(std::string abilityName, int32_t slotOrLevel)",
        0x1198A0,
    ),
    TargetSpec(
        "AbilityUiBuild", "Phase6.VS",
        "?RefreshButtons@PlayerBrain@glaiel@@QEAAX_N@Z",
        "void glaiel::PlayerBrain::RefreshButtons(bool keepSelection) /* aka C_AbilityUiBuild */",
        0x77B350,
    ),
    TargetSpec(
        "CatDataPostLoad", "Phase6.VS",
        "?refresh_face@CatVisuals@glaiel@@QEAAXXZ",
        "void glaiel::CatVisuals::refresh_face() /* THIS = &catData->appearance = catData + 0x60 */",
        0x7393E0,
    ),
    TargetSpec(
        "CombatMenuShow", "Phase6.VS",
        "?show@CombatMenu@glaiel@@QEAAXV?$vector@UOption@CombatMenu@glaiel@@V?$allocator@UOption@CombatMenu@glaiel@@@std@@@std@@PEAVCharacter@2@@Z",
        "void glaiel::CombatMenu::show(std::vector<glaiel::CombatMenu::Option> options, glaiel::Character* chr)",
        0x2AEB60,
    ),
    TargetSpec(
        "CombatMenuUpdate", "Phase6.VS",
        "?update@CombatMenu@glaiel@@UEAAXXZ",
        "void glaiel::CombatMenu::update()",
        0x2B1DC0,
    ),
    TargetSpec(
        "CombatMenuHide", "Phase6.VS",
        "?hide@CombatMenu@glaiel@@QEAAXXZ",
        "void glaiel::CombatMenu::hide()",
        0x2B32C0,
    ),

    # ── Group C: Meta / Campaign & Runtime Asset Hooks ──
    TargetSpec(
        "HousePassDay", "Phase5.Meta",
        "?PassDay@House@glaiel@@QEAAXXZ",
        "void glaiel::House::PassDay()",
        0x1EF470,
    ),
    TargetSpec(
        "HouseEndDay", "Phase5.Meta",
        "?EndDay@House@glaiel@@QEAA?AV?$vector@UInterstitial@glaiel@@V?$allocator@UInterstitial@glaiel@@@std@@@std@@XZ",
        "std::vector<glaiel::Interstitial> glaiel::House::EndDay()",
        0x1E8B40,
    ),
    TargetSpec(
        "HouseBeginDay", "Phase5.Meta",
        "?BeginDay@House@glaiel@@QEAAXXZ",
        "void glaiel::House::BeginDay()",
        0x1EE8E0,
    ),
    TargetSpec(
        "AdventureBoxTryPlaceCat", "Phase5.Meta",
        "?try_place_cat@ButchBox@glaiel@@UEAA_NPEAVHouseCat@2@@Z",
        "bool glaiel::ButchBox::try_place_cat(glaiel::HouseCat* cat)",
        0x0AED00,
    ),
    TargetSpec(
        "AdventureBoxTryRemoveCat", "Phase5.Meta",
        "?try_remove_cat@ButchBox@glaiel@@UEAA_NPEAVHouseCat@2@@Z",
        "bool glaiel::ButchBox::try_remove_cat(glaiel::HouseCat* cat)",
        0x0AF960,
    ),
    TargetSpec(
        "AdventureBoxDepart", "Phase5.Meta",
        "?depart@ButchBox@glaiel@@QEAA_NXZ",
        "bool glaiel::ButchBox::depart()",
        0x0ADBF0,
    ),
    TargetSpec(
        "MapEnterNode", "Phase5.Meta",
        "?EnterNode@MapScreen@glaiel@@QEAAXPEAUMapNode@2@@Z",
        "void glaiel::MapScreen::EnterNode(glaiel::MapNode* node)",
        0x391C20,
    ),
    TargetSpec(
        "ShopBuyItem", "Phase5.Meta",
        "?BuyItem@Shop@glaiel@@QEAAXAEAUShopItem@2@@Z",
        "void glaiel::Shop::BuyItem(glaiel::ShopItem& item)",
        0x79A600,
    ),
    TargetSpec(
        "ShopObtainItem", "Phase5.Meta",
        "?ObtainItem@Shop@glaiel@@QEAAXAEAUShopItem@2@V?$function@$$A6AXXZ@std@@@Z",
        "void glaiel::Shop::ObtainItem(glaiel::ShopItem& item, std::function<void()> onDone)",
        0x79ACB0,
    ),
    TargetSpec(
        "LevelUpGenerateOptions", "Phase5.Meta",
        "?GenerateOptions@LevelUpScreen@glaiel@@QEAAX_N@Z",
        "void glaiel::LevelUpScreen::GenerateOptions(bool isReroll)",
        0x384450,
    ),
    TargetSpec(
        "LevelUpSelectOption", "Phase5.Meta",
        "?select_option@LevelUpScreen@glaiel@@QEAAXULevelUpOption@2@@Z",
        "void glaiel::LevelUpScreen::select_option(glaiel::LevelUpOption option)",
        0x3835D0,
    ),
    TargetSpec(
        "WorldEventSetupOptions", "Phase5.Meta",
        "?setupActionChoice@WorldEvent@glaiel@@QEAAXXZ",
        "void glaiel::WorldEvent::setupActionChoice()",
        0x91A7E0,
    ),
    TargetSpec(
        "WorldEventDoResult", "Phase5.Meta",
        "?do_result@WorldEvent@glaiel@@QEAAXAEBVGonObject@@@Z",
        "void glaiel::WorldEvent::do_result(const GonObject& resultNode)",
        0x9173A0,
    ),
    TargetSpec(
        "SaveOpenOrCreate", "Phase5.Meta",
        "?open_or_create@MewSaveFile@glaiel@@QEAAXV?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@@Z",
        "void glaiel::MewSaveFile::open_or_create(std::string filename)",
        0x229CD0,
    ),
    TargetSpec(
        "SaveEndSave", "Phase5.Meta",
        "?EndSave@MewSaveFile@glaiel@@QEAAXXZ",
        "void glaiel::MewSaveFile::EndSave()",
        0x22AB50,
    ),
    TargetSpec(
        "HouseSave", "Phase5.Meta",
        "?Save@House@glaiel@@QEAAXAEAVMewSaveFile@2@@Z",
        "void glaiel::House::Save(glaiel::MewSaveFile& save)",
        0x1E6810,
    ),
    TargetSpec(
        "HouseLoad", "Phase5.Meta",
        "?Load@House@glaiel@@QEAAXAEAVMewSaveFile@2@@Z",
        "void glaiel::House::Load(glaiel::MewSaveFile& save)",
        0x1E6D60,
    ),
    TargetSpec(
        "DirectorAddScene", "Phase5.Meta",
        "?AddScene@Director@glaiel@@QEAAPEAVScene@2@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@@Z",
        "glaiel::Scene* glaiel::Director::AddScene(std::string sceneName)",
        0x9D4950,
    ),
    TargetSpec(
        "YesNoPromptOpen", "Phase5.Meta",
        "?Open@YesNoPrompt@glaiel@@SAXV?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@V?$function@$$A6AXXZ@4@1PEAVScene@2@@Z",
        "void glaiel::YesNoPrompt::Open(std::string promptKey, std::function<void()> onYes, std::function<void()> onNo, glaiel::Scene* parent)",
        0x77DD30,
    ),

    # ── Runtime GON / SWF Asset Injection (AutoInjector Data Plane) ──
    TargetSpec(
        "FileManagerGetFile", "Phase5.Assets",
        "?GetFile@FileManagerClass@glaiel@@QEAAPEAVFile@2@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@_N1@Z",
        "glaiel::File* glaiel::FileManagerClass::GetFile(std::string virtualPath, bool allowCache, bool quiet)",
        0x99FF50,
    ),
    TargetSpec(
        "FileManagerGetCombineFiles", "Phase5.Assets",
        "?GetCombineFiles@FileManagerClass@glaiel@@QEAA?AV?$vector@UCombineFile@glaiel@@V?$allocator@UCombineFile@glaiel@@@std@@@std@@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@4@_N1@Z",
        "std::vector<glaiel::CombineFile> glaiel::FileManagerClass::GetCombineFiles(std::string virtualPath, bool flagA, bool flagB)",
        0x9A09F0,
    ),
    TargetSpec(
        "GonResourceCombinedDecode", "Phase5.Assets",
        "?combined_decode@GonResource@glaiel@@UEAAXV?$vector@UCombineFile@glaiel@@V?$allocator@UCombineFile@glaiel@@@std@@@std@@@Z",
        "void glaiel::GonResource::combined_decode(std::vector<glaiel::CombineFile> files)",
        0x9A64A0,
    ),
    TargetSpec(
        "GonObjectLoadFromBuffer", "Phase5.Assets",
        "?LoadFromBuffer@GonObject@@SA?AV1@AEBV?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@@Z",
        "GonObject GonObject::LoadFromBuffer(const std::string& gonText)",
        0x940840,
    ),
    TargetSpec(
        "GonObjectAppend", "Phase5.Assets",
        "?Append@GonObject@@QEAAXAEBV1@@Z",
        "void GonObject::Append(const GonObject& patch)",
        0x945410,
    ),
    TargetSpec(
        "GonObjectPatchMerge", "Phase5.Assets",
        "?PatchMerge@GonObject@@QEAAXAEBV1@@Z",
        "void GonObject::PatchMerge(const GonObject& patch)",
        0x946680,
    ),
    TargetSpec(
        "ApplicationLoadSwf", "Phase5.Assets",
        "?load_swf@ApplicationBase@glaiel@@QEAAPEAVSWF@swf@2@V?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@std@@_N1N@Z",
        "glaiel::swf::SWF* glaiel::ApplicationBase::load_swf(std::string swfPath, bool isMainSwf, bool registerTags, double curveScale)",
        0x9BB9E0,
    ),
]


def find_default_exe() -> str | None:
    env_dir = os.environ.get("MEWGENICS_DIR")
    if env_dir:
        cand = env_dir if env_dir.lower().endswith(".exe") else os.path.join(env_dir, "Mewgenics.exe")
        if os.path.isfile(cand):
            return cand
    for p in DEFAULT_STEAM_PATHS:
        if os.path.isfile(p):
            return p
    return None


def make_demangler():
    if os.name != "nt":
        return lambda s: s
    try:
        dbghelp = ctypes.windll.dbghelp
        dbghelp.UnDecorateSymbolName.argtypes = [
            ctypes.c_char_p,
            ctypes.c_char_p,
            ctypes.c_uint32,
            ctypes.c_uint32,
        ]
        dbghelp.UnDecorateSymbolName.restype = ctypes.c_uint32

        def demangle(sym: str) -> str:
            if not sym.startswith("?"):
                return sym
            buf = ctypes.create_string_buffer(2048)
            n = dbghelp.UnDecorateSymbolName(sym.encode("ascii", "ignore"), buf, 2048, 0)
            return buf.value.decode("utf-8", "replace") if n else sym

        return demangle
    except Exception:
        return lambda s: s


class PdbSymbolIndex:
    """Fast pure-Python MSF 7.00 PDB public-symbol parser."""

    MSF7_MAGIC = b"Microsoft C/C++ MSF 7.00\r\n\x1aDS\x00\x00\x00"

    def __init__(self, pdb_path: str):
        self.pdb_path = pdb_path
        self.by_mangled: dict[str, int] = {}
        self.by_rva: dict[int, list[str]] = {}
        self.demangle = make_demangler()
        self._load()

    def _load(self) -> None:
        with open(self.pdb_path, "rb") as f:
            hdr = f.read(56)
            if len(hdr) < 56 or hdr[:32] != self.MSF7_MAGIC:
                raise ValueError(f"Unsupported PDB format (expected MSF 7.00): {self.pdb_path}")
            bs, _fbm, _nb, ndb, _unk, bma = struct.unpack_from("<6I", hdr, 32)
            n_dir_blocks = (ndb + bs - 1) // bs
            f.seek(bma * bs)
            dir_block_idxs = struct.unpack(f"<{n_dir_blocks}I", f.read(n_dir_blocks * 4))
            dir_data = bytearray()
            for blk in dir_block_idxs:
                f.seek(blk * bs)
                dir_data.extend(f.read(bs))
            dir_data = bytes(dir_data[:ndb])

            num_streams = struct.unpack_from("<I", dir_data, 0)[0]
            sizes = struct.unpack_from(f"<{num_streams}I", dir_data, 4)
            pos = 4 + num_streams * 4
            streams: list[tuple[int, tuple[int, ...]]] = []
            for s in sizes:
                if s in (0xFFFFFFFF, 0):
                    streams.append((s, ()))
                else:
                    cnt = (s + bs - 1) // bs
                    streams.append((s, struct.unpack_from(f"<{cnt}I", dir_data, pos)))
                    pos += cnt * 4

            def read_stream(idx: int) -> bytes:
                sz, blks = streams[idx]
                out = bytearray()
                for blk in blks:
                    f.seek(blk * bs)
                    out.extend(f.read(bs))
                return bytes(out[:sz])

            dbi = read_stream(3)
            fields = struct.unpack_from("<iIIHHHHHHiiiiiiiiHHH", dbi, 0)
            sym_record_stream = fields[7]
            mis, scs, sms, sis, tsms, _mfc, odhs, ecs = fields[9:17]
            odh_off = 64 + mis + scs + sms + sis + tsms + ecs
            odh = struct.unpack_from(f"<{odhs // 2}H", dbi, odh_off)
            sec_data = read_stream(odh[5])
            sec_vas: list[int] = []
            for i in range(len(sec_data) // 40):
                _vsz, va = struct.unpack_from("<II", sec_data, i * 40 + 8)
                sec_vas.append(va)

            sym = read_stream(sym_record_stream)
            p = 0
            n_sym = len(sym)
            while p + 4 <= n_sym:
                reclen, rectyp = struct.unpack_from("<HH", sym, p)
                if reclen < 2:
                    break
                if rectyp == 0x110E:  # S_PUB32
                    _flags, off, seg = struct.unpack_from("<IIH", sym, p + 4)
                    if 1 <= seg <= len(sec_vas):
                        end = sym.find(b"\0", p + 14, p + 2 + reclen)
                        name = sym[p + 14 : end].decode("utf-8", "replace")
                        rva = sec_vas[seg - 1] + off
                        self.by_mangled[name] = rva
                        self.by_rva.setdefault(rva, []).append(name)
                p += 2 + reclen

    def search(self, query: str) -> list[tuple[int, str, str]]:
        rx = re.compile(query, re.I)
        hits = []
        for mangled, rva in self.by_mangled.items():
            dm = self.demangle(mangled)
            if rx.search(mangled) or rx.search(dm):
                hits.append((rva, dm, mangled))
        return sorted(hits)


class BinaryAnalyzer:
    """PE + Capstone x86-64 signature generator, scanner, and RIP-safety checker."""

    def __init__(self, exe_path: str):
        self.exe_path = exe_path
        self.raw = open(exe_path, "rb").read()
        self.sha256 = hashlib.sha256(self.raw).hexdigest().upper()
        self.pe = pefile.PE(data=self.raw, fast_load=True)
        self.image_base = int(self.pe.OPTIONAL_HEADER.ImageBase)
        self.size_of_image = int(self.pe.OPTIONAL_HEADER.SizeOfImage)
        self.timestamp = int(self.pe.FILE_HEADER.TimeDateStamp)

        self.sections: dict[str, tuple[int, int, int, int]] = {}
        for sec in self.pe.sections:
            name = sec.Name.rstrip(b"\0").decode("ascii", errors="replace")
            self.sections[name] = (
                int(sec.VirtualAddress),
                int(sec.Misc_VirtualSize),
                int(sec.PointerToRawData),
                int(sec.SizeOfRawData),
            )
        if ".text" not in self.sections:
            raise ValueError(f"PE missing .text section: {exe_path}")

        t_va, _t_vs, t_rp, t_rs = self.sections[".text"]
        self.text_va = t_va
        self.text = self.raw[t_rp : t_rp + t_rs]
        if ".rdata" in self.sections:
            r_va, _r_vs, r_rp, r_rs = self.sections[".rdata"]
            self.rdata_va = r_va
            self.rdata = self.raw[r_rp : r_rp + r_rs]
        else:
            self.rdata_va = 0
            self.rdata = b""

        self.md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
        self.md.detail = True

    @staticmethod
    def looks_like_hooker_v04_fn_start(buf: bytes, off: int) -> bool:
        """Exact mirror of v0.4.0 Hooker.LooksLikeFunctionStart() in src/Hooker.cs."""
        if off < 0 or off + 4 > len(buf):
            return False
        b0, b1, b2 = buf[off], buf[off + 1], buf[off + 2]
        if 0x50 <= b0 <= 0x57:
            return True
        if b0 == 0x40 and 0x50 <= b1 <= 0x57:
            return True
        if b0 == 0x41 and 0x50 <= b1 <= 0x57:
            return True
        if b0 == 0x48 and b1 in (0x81, 0x83):
            return True
        if b0 == 0x48 and b1 == 0x89:
            return True
        if b0 == 0x48 and b1 == 0x8B and b2 == 0xC4:
            return True
        if b0 == 0x4C and b1 == 0x89:
            return True
        if b0 == 0x4C and b1 == 0x8B and b2 == 0xDC:
            return True
        if b0 == 0x33 and (b1 & 0xC0) == 0xC0:
            return True
        if b0 in (0xB8, 0xB0, 0xE9):
            return True
        return False

    @classmethod
    def looks_like_fn_start(cls, buf: bytes, off: int) -> bool:
        """
        Validate MSVC x64 function entry prologues, extending Hooker.LooksLikeFunctionStart()
        with 8/32-bit shadow-space homing (`mov [rsp+..], dl/edx/r8b/r9b/r8d/r9d`) and
        frameless leaf member loads (`mov rax/rcx, [rcx+disp]`).
        """
        if cls.looks_like_hooker_v04_fn_start(buf, off):
            return True
        if off < 0 or off + 4 > len(buf):
            return False
        b0, b1, b2, b3 = buf[off], buf[off + 1], buf[off + 2], buf[off + 3]
        # mov [rsp+disp8], cl/dl/ecx/edx (88/89 4C/54 24 xx)
        if b0 in (0x88, 0x89) and b1 in (0x4C, 0x54) and b2 == 0x24:
            return True
        # mov [rsp+disp8], r8b/r9b/r8d/r9d (44 88/89 44/4C 24 xx)
        if b0 == 0x44 and b1 in (0x88, 0x89) and b2 in (0x44, 0x4C) and b3 == 0x24:
            return True
        # frameless leaf member read: mov reg, [rcx+disp] / cmp [rcx+disp], imm (48 8B 41/81, 80 79/B9, 83 79/B9)
        if b0 == 0x48 and b1 == 0x8B and (b2 & 0xC7) in (0x41, 0x81):
            return True
        if b0 in (0x80, 0x83) and b1 in (0x79, 0xB9):
            return True
        # shrink-wrapped test r64, r64; jz/jnz (e.g. Brain::DrawAbilityAOE: 48 85 D2 0F 84)
        if (
            off + 5 <= len(buf)
            and b0 == 0x48
            and b1 == 0x85
            and (b2 & 0xC0) == 0xC0
            and (b3 in (0x74, 0x75) or (b3 == 0x0F and buf[off + 4] in (0x84, 0x85)))
        ):
            return True
        # movss xmm, [rip+disp] (leaf float funcs)
        if b0 == 0xF3 and b1 == 0x0F and b2 == 0x10:
            return True
        return False

    @staticmethod
    def is_mewjector_chain_safe(buf: bytes, off: int) -> bool:
        """Exact mirror of Hooker.IsMewjectorChainSafe() in src/Hooker.cs."""
        if off < 0 or off + 14 > len(buf):
            return False
        p = buf[off : off + 14]
        for i in range(14):
            b = p[i]
            if b in (0xE8, 0xE9, 0xEB) or (0x70 <= b <= 0x7F):
                return False
            if b == 0x0F and i + 1 < 14 and (p[i + 1] & 0xF0) == 0x80:
                return False
            if b in (0x8D, 0x8B, 0x89, 0xFF) and i + 1 < 14 and (p[i + 1] & 0xC7) == 0x05:
                return False
        return True

    def scan_signature(self, pattern: str, max_hits: int = 6) -> list[int]:
        tokens = pattern.split()
        bs = [0 if t in ("?", "??") else int(t, 16) for t in tokens]
        mask = [t not in ("?", "??") for t in tokens]
        if not bs or not mask[0]:
            raise ValueError(f"Signature must start with a concrete byte: {pattern!r}")
        n = len(bs)

        # Find the longest contiguous run of concrete bytes for fast C-level bytes.find() anchoring.
        best_start, best_len = 0, 1
        cur_start, cur_len = 0, 0
        for i, m in enumerate(mask):
            if m:
                if cur_len == 0:
                    cur_start = i
                cur_len += 1
                if cur_len > best_len:
                    best_start, best_len = cur_start, cur_len
            else:
                cur_len = 0
        anchor = bytes(bs[best_start : best_start + best_len])

        hits: list[int] = []
        limit = len(self.text) - n
        search_pos = best_start
        search_end = len(self.text) - (n - best_start) + best_len
        while True:
            a_idx = self.text.find(anchor, search_pos, search_end)
            if a_idx < 0:
                break
            idx = a_idx - best_start
            if 0 <= idx <= limit:
                ok = True
                for j in range(n):
                    if (j < best_start or j >= best_start + best_len) and mask[j] and self.text[idx + j] != bs[j]:
                        ok = False
                        break
                if ok:
                    hits.append(self.text_va + idx)
                    if len(hits) >= max_hits:
                        break
            search_pos = a_idx + 1
        return hits

    def resolve_anchor(self, anchor: str) -> int | None:
        """Resolve a function RVA via demangled-name string xref in .rdata -> .text."""
        if not self.rdata:
            return None
        needle = anchor.encode("ascii") + b"\0"
        idx = self.rdata.find(needle)
        if idx < 0:
            return None
        target_rva = self.rdata_va + idx
        xrefs: list[int] = []
        n = len(self.text) - 7
        for prefix in (b"\x48\x8d", b"\x4c\x8d"):
            start = 0
            while True:
                p = self.text.find(prefix, start, n)
                if p < 0:
                    break
                if (self.text[p + 2] & 0xC7) == 0x05:
                    disp = struct.unpack_from("<i", self.text, p + 3)[0]
                    instr_rva = self.text_va + p
                    if instr_rva + 7 + disp == target_rva:
                        xrefs.append(instr_rva)
                start = p + 1
        starts: set[int] = set()
        for xr in xrefs:
            off = xr - self.text_va
            for back in range(1, min(0x2000, off)):
                pos = off - back
                if self.text[pos - 1] in (0xCC, 0x90):
                    if self.text[pos] not in (0xCC, 0x90) and self.looks_like_fn_start(self.text, pos):
                        if pos >= 2 and self.text[pos - 2] in (0xCC, 0x90, 0xC3):
                            starts.add(self.text_va + pos)
                            break
        return next(iter(starts)) if len(starts) == 1 else None

    def resolve_from_game_resolver(self, resolver_cs: str = DEFAULT_RESOLVER_CS) -> dict[str, int]:
        """Resolve live build-independent RVAs for every target in src/GameResolver.cs."""
        if not os.path.isfile(resolver_cs):
            return {}
        with open(resolver_cs, encoding="utf-8") as f:
            src = f.read()
        resolved: dict[str, int] = {}

        m_anc = re.search(r"AnchorCatalog\s*=\s*\{(.*?)\n\s*\};", src, re.S)
        if m_anc:
            for key, anchor in re.findall(r'\(\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\)', m_anc.group(1)):
                rva = self.resolve_anchor(anchor)
                if rva is not None:
                    resolved[key] = rva

        m_sig = re.search(r"SignatureCatalog\s*=\s*\{(.*?)\n\s*\};", src, re.S)
        if m_sig:
            for km in re.finditer(
                r'\(\s*"([^"]+)"\s*,\s*(?:new\[\]\s*\{(.*?)\}|"([^"]+)")\s*\)',
                m_sig.group(1),
                re.S,
            ):
                key = km.group(1)
                pats = re.findall(r'"([^"]+)"', km.group(2)) if km.group(2) is not None else [km.group(3)]
                for sig in pats:
                    hits = self.scan_signature(sig, max_hits=3)
                    if len(hits) == 1:
                        resolved[key] = hits[0]
                        break
        return resolved

    def analyze_prologue_and_generate_aob(
        self, rva: int, min_bytes: int = 14, max_bytes: int = 160
    ) -> dict[str, Any]:
        off = rva - self.text_va
        if off < 0 or off + 16 > len(self.text):
            raise ValueError(f"RVA 0x{rva:X} outside .text section")

        window = self.text[off : min(len(self.text), off + max_bytes)]
        insns = list(self.md.disasm(window, rva))
        if not insns:
            raise ValueError(f"Capstone failed to disassemble at RVA 0x{rva:X}")

        fn_start_ok = self.looks_like_fn_start(self.text, off)
        hooker_v04_ok = self.looks_like_hooker_v04_fn_start(self.text, off)
        mj_byte_safe = self.is_mewjector_chain_safe(self.text, off)

        # Compute 5-byte (MinHook) and 14-byte (JMP [RIP+0] / Mewjector) stolen instruction spans & RIP-safety.
        stolen_5b = 0
        stolen_14b = 0
        rip_hazards_14b: list[str] = []

        for ins in insns:
            rel_off = ins.address - rva
            if stolen_5b < 5:
                stolen_5b = rel_off + ins.size
            if stolen_14b < 14:
                stolen_14b = rel_off + ins.size
                has_rip_mem = any(
                    op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP
                    for op in ins.operands
                )
                is_rel_branch = (
                    capstone.x86.X86_GRP_CALL in ins.groups
                    or capstone.x86.X86_GRP_JUMP in ins.groups
                    or capstone.x86.X86_GRP_BRANCH_RELATIVE in ins.groups
                ) and any(op.type == capstone.x86.X86_OP_IMM for op in ins.operands)
                if has_rip_mem:
                    rip_hazards_14b.append(f"+0x{rel_off:02X}: {ins.mnemonic} {ins.op_str} [RIP-mem]")
                elif is_rel_branch:
                    rip_hazards_14b.append(f"+0x{rel_off:02X}: {ins.mnemonic} {ins.op_str} [PC-rel]")

        rip_safe_14b = len(rip_hazards_14b) == 0

        # Build masked token stream instruction-by-instruction, growing until unique in .text.
        tokens: list[str] = []
        chosen_aob: str | None = None
        chosen_hits: list[int] = []
        chosen_ins_count = 0

        for idx, ins in enumerate(insns):
            raw_b = bytearray(ins.bytes)
            masked = [False] * len(raw_b)

            # 1. Mask RIP-relative memory displacements (disp32), preserving trailing immediates.
            has_rip_mem = any(
                op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP
                for op in ins.operands
            )
            if has_rip_mem and ins.disp_size > 0:
                for k in range(ins.disp_offset, min(len(raw_b), ins.disp_offset + ins.disp_size)):
                    if idx > 0 or k > 0:
                        masked[k] = True

            # 2. Mask PC-relative call/jmp/jcc immediate displacements (rel8 / rel32).
            is_rel_flow = (
                capstone.x86.X86_GRP_CALL in ins.groups
                or capstone.x86.X86_GRP_JUMP in ins.groups
                or capstone.x86.X86_GRP_BRANCH_RELATIVE in ins.groups
            )
            if is_rel_flow and ins.imm_size > 0 and ins.imm_offset > 0:
                for k in range(ins.imm_offset, min(len(raw_b), ins.imm_offset + ins.imm_size)):
                    masked[k] = True

            for k, b in enumerate(raw_b):
                tokens.append("??" if masked[k] else f"{b:02X}")

            if len(tokens) >= min_bytes:
                cand = " ".join(tokens)
                hits = self.scan_signature(cand, max_hits=4)
                chosen_hits = hits
                if len(hits) == 1 and hits[0] == rva:
                    chosen_aob = cand
                    chosen_ins_count = idx + 1
                    break

            # Stop at function padding if we hit int3 alignment after a return/jmp
            if ins.mnemonic == "int3":
                break

        if chosen_aob is None:
            cand = " ".join(tokens)
            chosen_hits = self.scan_signature(cand, max_hits=6)
            chosen_aob = cand
            chosen_ins_count = len(insns)

        prologue_hex = " ".join(f"{b:02X}" for b in self.text[off : off + 16])
        return {
            "rva": rva,
            "va": self.image_base + rva,
            "fn_start_ok": fn_start_ok,
            "hooker_v04_ok": hooker_v04_ok,
            "prologue_16b": prologue_hex,
            "stolen_5b": stolen_5b,
            "stolen_14b": stolen_14b,
            "rip_safe_14b": rip_safe_14b,
            "mj_chain_safe": rip_safe_14b and mj_byte_safe,
            "rip_hazards_14b": rip_hazards_14b,
            "aob": chosen_aob,
            "aob_len": len(chosen_aob.split()),
            "aob_insns": chosen_ins_count,
            "matches": chosen_hits,
            "unique": len(chosen_hits) == 1 and chosen_hits[0] == rva,
        }


def parse_markdown_targets(md_path: str) -> list[tuple[str, int, str]]:
    """
    Extract (key, expected_rva, aob_pattern) rows from docs/re_phase5_phase6_targets.md.
    Supports markdown tables formatted as:
      | `Key` | `0x110120` | ... | `48 89 5C ...` |
    """
    text = open(md_path, encoding="utf-8").read()
    entries: list[tuple[str, int, str]] = []
    # Match table lines containing Key, 0xRVA, and an AOB code span (>= 8 space-separated hex/?? tokens).
    row_rx = re.compile(
        r"^\|\s*`([A-Za-z0-9_]+)`\s*\|\s*`(0x[0-9A-Fa-f]+)`\s*\|.*?`((?:[0-9A-Fa-f]{2}|\?\?)(?:\s+(?:[0-9A-Fa-f]{2}|\?\?)){7,})`\s*\|",
        re.M,
    )
    for m in row_rx.finditer(text):
        key = m.group(1)
        rva = int(m.group(2), 16)
        aob = " ".join(m.group(3).split())
        entries.append((key, rva, aob))
    return entries


def win_short_path(path: str) -> str:
    """Convert paths containing parentheses like `Program Files (x86)` to 8.3 short paths so Ghidra's .bat wrapper never trips cmd.exe."""
    if os.name != "nt":
        return path
    try:
        buf = ctypes.create_unicode_buffer(1024)
        n = ctypes.windll.kernel32.GetShortPathNameW(path, buf, 1024)
        return buf.value if n > 0 else path
    except Exception:
        return path


def run_ghidra_headless(
    exe_path: str, targets: list[tuple[str, int]], ghidra_bat: str, java_home: str
) -> dict[str, Any]:
    if not os.path.isfile(ghidra_bat):
        raise FileNotFoundError(f"Ghidra analyzeHeadless.bat not found: {ghidra_bat}")
    os.makedirs(DEFAULT_GHIDRA_PROJECT_DIR, exist_ok=True)
    in_txt = os.path.join(DEFAULT_GHIDRA_PROJECT_DIR, "ghidra_targets_in.txt")
    out_json = os.path.join(DEFAULT_GHIDRA_PROJECT_DIR, "ghidra_relocate_out.json")
    if os.path.isfile(out_json):
        os.remove(out_json)

    with open(in_txt, "w", encoding="utf-8") as f:
        for k, rva in targets:
            f.write(f"{k}:0x{rva:X}\n")

    env = os.environ.copy()
    if java_home and os.path.isdir(java_home):
        env["JAVA_HOME"] = win_short_path(java_home)

    safe_exe = win_short_path(exe_path)
    cmd = [
        win_short_path(ghidra_bat),
        win_short_path(DEFAULT_GHIDRA_PROJECT_DIR),
        "ModTheMewHeadless",
        "-import",
        safe_exe,
        "-overwrite",
        "-noanalysis",
        "-scriptPath",
        win_short_path(DEFAULT_GHIDRA_SCRIPT_DIR),
        "-postScript",
        "ModTheMewRelocate.java",
        win_short_path(in_txt),
        win_short_path(out_json),
    ]
    proc = subprocess.run(cmd, env=env, capture_output=True, text=True)
    if proc.returncode != 0 or not os.path.isfile(out_json):
        raise RuntimeError(
            f"Ghidra headless failed (exit={proc.returncode}):\n{proc.stdout[-1500:]}\n{proc.stderr[-1500:]}"
        )
    return json.load(open(out_json, encoding="utf-8"))


def main() -> int:
    ap = argparse.ArgumentParser(
        description="ModTheMew PE/PDB/Capstone (& Ghidra 12.2 headless) signature generator & verifier"
    )
    ap.add_argument("exe", nargs="?", help="Path to Mewgenics.exe (auto-detects Steam install if omitted)")
    ap.add_argument("--pdb", default=DEFAULT_PDB, help="Path to matching Mewgenics.pdb (optional)")
    ap.add_argument("--no-pdb", action="store_true", help="Skip PDB lookup and use catalog/AOB resolution only")
    ap.add_argument(
        "--verify-doc",
        nargs="?",
        const=DEFAULT_DOC,
        metavar="MD_PATH",
        help="Verify every AOB signature table row in docs/re_phase5_phase6_targets.md against Mewgenics.exe",
    )
    ap.add_argument("--symbol", help="Search PDB symbols by regex and generate unique masked AOBs for matches")
    ap.add_argument("--rva", help="Generate and verify a unique masked AOB for a single hex RVA (e.g. 0x110120)")
    ap.add_argument("--emit-csharp", action="store_true", help="Emit C# GameResolver SignatureCatalog entries")
    ap.add_argument("--ghidra", action="store_true", help="Cross-verify targets via Ghidra 12.2 analyzeHeadless.bat")
    ap.add_argument("--ghidra-bat", default=os.environ.get("GHIDRA_HEADLESS", DEFAULT_GHIDRA_BAT))
    ap.add_argument("--java-home", default=os.environ.get("JAVA_HOME", DEFAULT_JAVA_HOME))
    ap.add_argument("--json", action="store_true", dest="as_json", help="Emit JSON output")
    args = ap.parse_args()

    exe_path = args.exe or find_default_exe()
    if not exe_path or not os.path.isfile(exe_path):
        print("ERROR: Mewgenics.exe not found (pass path or set MEWGENICS_DIR).", file=sys.stderr)
        return 2

    analyzer = BinaryAnalyzer(exe_path)
    build_label = KNOWN_BUILDS.get(analyzer.sha256, "unknown/newer build")

    # Mode 1: Verify documented AOBs directly from docs/re_phase5_phase6_targets.md
    if args.verify_doc:
        if not os.path.isfile(args.verify_doc):
            print(f"ERROR: Documentation file not found: {args.verify_doc}", file=sys.stderr)
            return 2
        entries = parse_markdown_targets(args.verify_doc)
        if not entries:
            print(f"ERROR: Zero AOB rows parsed from {args.verify_doc}", file=sys.stderr)
            return 1

        failed = 0
        rows = []
        for key, expected_rva, aob in entries:
            hits = analyzer.scan_signature(aob, max_hits=5)
            unique = len(hits) == 1
            rva_ok = unique and (hits[0] == expected_rva if analyzer.sha256 == V11_BUILD_SHA256 else True)
            resolved_rva = hits[0] if unique else None
            fn_ok = analyzer.looks_like_fn_start(analyzer.text, resolved_rva - analyzer.text_va) if resolved_rva else False
            ok = unique and rva_ok and fn_ok
            if not ok:
                failed += 1
            rows.append(
                {
                    "key": key,
                    "expected_rva": f"0x{expected_rva:06X}",
                    "resolved_rva": f"0x{resolved_rva:06X}" if resolved_rva is not None else None,
                    "matches": [f"0x{h:06X}" for h in hits],
                    "aob_bytes": len(aob.split()),
                    "fn_start_ok": fn_ok,
                    "ok": ok,
                }
            )

        if args.as_json:
            print(
                json.dumps(
                    {
                        "binary": exe_path,
                        "sha256": analyzer.sha256,
                        "build": build_label,
                        "doc": args.verify_doc,
                        "total": len(rows),
                        "passed": len(rows) - failed,
                        "results": rows,
                    },
                    indent=2,
                )
            )
        else:
            print(f"Binary: {exe_path} ({build_label})")
            print(f"SHA256: {analyzer.sha256}")
            print(f"Doc:    {args.verify_doc} ({len(rows)} AOB signatures parsed)\n")
            for r in rows:
                tag = "OK  " if r["ok"] else "FAIL"
                res = r["resolved_rva"] or "--------"
                print(
                    f"  [{tag}] {r['key']:32} RVA={res} (expected {r['expected_rva']}, "
                    f"{r['aob_bytes']:2d}B sig, matches={len(r['matches'])})"
                )
            print(f"\nVerified: {len(rows) - failed}/{len(rows)} documented AOB signatures resolved uniquely.")
        return 0 if failed == 0 else 1

    # Mode 2: Single ad-hoc RVA
    if args.rva:
        rva = int(args.rva, 16) if args.rva.lower().startswith("0x") else int(args.rva)
        info = analyzer.analyze_prologue_and_generate_aob(rva)
        print(json.dumps(info, indent=2))
        return 0 if info["unique"] and info["fn_start_ok"] else 1

    pdb: PdbSymbolIndex | None = None
    if not args.no_pdb and args.pdb and os.path.isfile(args.pdb):
        pdb = PdbSymbolIndex(args.pdb)

    # Mode 3: Ad-hoc PDB symbol search
    if args.symbol:
        if pdb is None:
            print("ERROR: --symbol requires a valid --pdb file.", file=sys.stderr)
            return 2
        hits = pdb.search(args.symbol)
        print(f"Found {len(hits)} symbol match(es) for {args.symbol!r}:")
        for rva, dm, mangled in hits[:30]:
            off = rva - analyzer.text_va
            if 0 <= off < len(analyzer.text) - 16:
                info = analyzer.analyze_prologue_and_generate_aob(rva)
                print(f"  0x{rva:06X} [{info['aob_len']}B unique={info['unique']} rip14={info['rip_safe_14b']}] {dm}")
                print(f"      Mangled: {mangled}")
                print(f"      AOB:     {info['aob']}")
            else:
                print(f"  0x{rva:06X} [non-.text] {dm} ({mangled})")
        return 0

    # Mode 4: Full core hook catalog relocation & verification
    catalog_rvas: dict[str, int] = {}
    if pdb is None:
        catalog_rvas = analyzer.resolve_from_game_resolver(DEFAULT_RESOLVER_CS)

    results: list[dict[str, Any]] = []
    failed = 0

    for spec in PHASE5_PHASE6_CATALOG:
        pdb_rva = pdb.by_mangled.get(spec.mangled) if pdb else None
        if pdb_rva is not None:
            target_rva: int | None = pdb_rva
            pdb_match: bool | None = (pdb_rva == spec.expected_rva_v11) if analyzer.sha256 == V11_BUILD_SHA256 else True
        else:
            target_rva = catalog_rvas.get(spec.key)
            if target_rva is None and analyzer.sha256 == V11_BUILD_SHA256:
                target_rva = spec.expected_rva_v11
            pdb_match = None

        if target_rva is None:
            failed += 1
            results.append(
                {
                    "key": spec.key,
                    "group": spec.group,
                    "cpp_sig": spec.cpp_sig,
                    "mangled": spec.mangled,
                    "rva": "--------",
                    "rva_int": 0,
                    "va": "--------",
                    "pdb_verified": pdb_match,
                    "fn_start_ok": False,
                    "hooker_v04_ok": False,
                    "stolen_5b": 0,
                    "stolen_14b": 0,
                    "rip_safe_14b": False,
                    "mj_chain_safe": False,
                    "rip_hazards_14b": ["unresolved in stripped binary"],
                    "aob": "",
                    "aob_len": 0,
                    "aob_insns": 0,
                    "unique": False,
                    "ok": False,
                }
            )
            continue

        info = analyzer.analyze_prologue_and_generate_aob(target_rva)
        ok = bool(info["unique"] and info["fn_start_ok"] and (pdb_match is not False))
        if not ok:
            failed += 1

        results.append(
            {
                "key": spec.key,
                "group": spec.group,
                "cpp_sig": spec.cpp_sig,
                "mangled": spec.mangled,
                "rva": f"0x{target_rva:06X}",
                "rva_int": target_rva,
                "va": f"0x{info['va']:X}",
                "pdb_verified": pdb_match,
                "fn_start_ok": info["fn_start_ok"],
                "hooker_v04_ok": info["hooker_v04_ok"],
                "stolen_5b": info["stolen_5b"],
                "stolen_14b": info["stolen_14b"],
                "rip_safe_14b": info["rip_safe_14b"],
                "mj_chain_safe": info["mj_chain_safe"],
                "rip_hazards_14b": info["rip_hazards_14b"],
                "aob": info["aob"],
                "aob_len": info["aob_len"],
                "aob_insns": info["aob_insns"],
                "unique": info["unique"],
                "ok": ok,
            }
        )

    ghidra_report = None
    if args.ghidra:
        ghidra_report = run_ghidra_headless(
            exe_path,
            [(r["key"], r["rva_int"]) for r in results],
            args.ghidra_bat,
            args.java_home,
        )
        for r in results:
            gt = ghidra_report.get("targets", {}).get(r["key"])
            r["ghidra_has_insn"] = gt.get("has_instruction") if gt else False
            if not r["ghidra_has_insn"]:
                r["ok"] = False
                failed += 1

    if args.emit_csharp:
        print("        // ── Auto-Generated Signatures (tools/ghidra_relocate.py) ──")
        for r in results:
            print(f"        // {r['cpp_sig']} (v1.1.21239 RVA {r['rva']})")
            print(f'        ("{r["key"]}", new[] {{')
            print(f'            "{r["aob"]}",')
            print("        }),\n")
        return 0 if failed == 0 else 1

    summary = {
        "binary": exe_path,
        "sha256": analyzer.sha256,
        "build": build_label,
        "image_base": f"0x{analyzer.image_base:X}",
        "pdb_loaded": pdb is not None,
        "pdb_symbols": len(pdb.by_mangled) if pdb else 0,
        "ghidra_verified": ghidra_report is not None,
        "total": len(results),
        "passed": len(results) - failed,
        "targets": results,
    }

    if args.as_json:
        print(json.dumps(summary, indent=2))
    else:
        print(f"Binary:     {exe_path}")
        print(f"Build:      {build_label} | SHA256: {analyzer.sha256}")
        if pdb:
            print(f"PDB:        {args.pdb} ({len(pdb.by_mangled):,} S_PUB32 symbols indexed)")
        else:
            print("PDB:        none (binary AOB mode)")
        if ghidra_report:
            print(f"Ghidra 12.2: headless cross-check complete ({len(ghidra_report.get('targets', {}))} targets)")
        print(f"Targets:    {len(results)} core hook targets\n")
        for r in results:
            tag = "OK  " if r["ok"] else "FAIL"
            rip_tag = "RIP14:SAFE  " if r["rip_safe_14b"] else "RIP14:MINHK "
            pdb_tag = "PDB=OK" if r["pdb_verified"] else ("PDB=--" if r["pdb_verified"] is None else "PDB!=!")
            print(
                f"  [{tag}] {r['key']:32} {r['group']:13} RVA={r['rva']}  "
                f"{pdb_tag}  {rip_tag} ({r['aob_len']:2d}B / {r['aob_insns']:2d} insns)"
            )
        print(f"\nResult: {summary['passed']}/{summary['total']} unique masked AOBs generated & verified.")

    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
