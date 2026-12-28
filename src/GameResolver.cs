using System;
using System.Collections.Generic;

namespace ModTheMew;

/// <summary>One resolved game function.</summary>
public sealed class ResolvedFn
{
    public string Key = "";
    public string Method = ""; // "anchor" or "signature"
    public string Anchor = "";
    public nint Addr;      // absolute; 0 if unresolved
    public int Rva;        // image-relative
    public bool Ok;        // resolved AND prologue validated
    public string Detail = "";
}

/// <summary>
/// Self-healing function resolver. Locates combat, determinism, and VS-mode game functions
/// using two build-independent strategies verified offline by tools/verify_binary.py:
///   1. Demangled C++ name string anchoring (Scanner.ResolveByAnchor) for functions
///      carrying embedded glaiel profiler/assert strings.
///   2. Unique AOB byte signatures with multi-version fallback arrays (Scanner.ResolveBySignature)
///      for functions lacking profiler strings. Every signature below is verified unique on
///      Steam public v1.1.21239 (buildid 25143593) and cross-checked against v1.2 Butch Jobs
///      beta (Mewgenics-beta-6b1262a2.exe) prologues.
/// </summary>
public static class GameResolver
{
    // Tier 1: key -> demangled-name anchor string referenced from inside the function.
    private static readonly (string key, string anchor)[] AnchorCatalog =
    {
        // Turn system — the spine of VS turn-locking ("act only on your turn").
        ("BeginTurn",        "void __cdecl glaiel::Character::BeginTurn(enum glaiel::TurnKind)"),
        ("EndTurn",          "void __cdecl glaiel::Character::EndTurn(void)"),

        // Action execution — Ability::trigger(TurnAction) executes every triggered ability.
        ("AbilityTrigger",   "void __cdecl glaiel::Ability::trigger(struct glaiel::TurnAction)"),

        // AI control — attach_brain decides PlayerBrain vs AI; needed to hand a
        // disconnected player's cats to AI and to drive remote-controlled cats.
        ("AttachBrain",      "class glaiel::Brain *__cdecl glaiel::attach_brain(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >,class glaiel::Entity *,const class GonObject &)"),

        // Corpse/revive — VS revive rule (dead cat returns at half HP + defect).
        ("OnCorpsePop",      "void __cdecl glaiel::Character::OnCorpsePop(bool)"),

        // Spawn database — entry point for injecting/spawning entities (retired cats).
        ("SpawnDatabaseInit","void __cdecl glaiel::SpawnDatabase::init(void)"),

        // ── Lua Modding SDK Build-Independent Anchors (v0.11.0) ──
        ("AttachGlobalPassive", "class glaiel::Passive *__cdecl glaiel::attach_global_passive(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >,class glaiel::TacticsGrid *,int)"),
        ("SpawnTile",           "class glaiel::TacticsTile *__cdecl glaiel::SpawnTile(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >,class glaiel::Scene *)"),
        ("CreateCombatObject",  "class glaiel::Component *__cdecl glaiel::CreateInstantiatableInCombatObject(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >,class glaiel::Scene *,const class GonObject &)"),
        ("ToolTipInit",         "void __cdecl glaiel::ToolTip::init(void)"),
        ("ToolTipAutoscaleBg",  "void __cdecl glaiel::ToolTip::TooltipBox::autoscale_bg(void)"),
        ("StringsSetLanguage",  "void __cdecl glaiel::StringsDatabase::set_language(const class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> > &,bool)"),
        ("HouseInventoryInit",  "void __cdecl glaiel::HouseInventory::init(void)"),
        ("InventoryInsertItem", "void __cdecl glaiel::Inventory::insert_item(struct glaiel::Equipment &,enum glaiel::Inventory::Loc,__int64)"),
        ("ShopInit",            "void __cdecl glaiel::Shop::init(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >,class std::vector<struct glaiel::ShopItem,class std::allocator<struct glaiel::ShopItem> >,bool)"),
        ("MewsicInit",          "void __cdecl glaiel::MewsicController::init(void)"),
        ("MewsicNextRadioSong", "void __cdecl glaiel::MewsicController::NextRadioSong(double)"),
        ("AudioLoadSfxSet",     "void __cdecl glaiel::AudioCore::LoadSoundEffectSet(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >,bool,bool)"),
        ("CatStatsMutate",      "void __cdecl glaiel::CatStats::mutate(int,int,int,int,bool)"),
        ("FurnitureGridInit",   "void __cdecl glaiel::FurnitureGrid::init(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >)"),
        ("MapSelectEvent",      "class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> > __cdecl glaiel::MapScreen::select_event(class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >,struct glaiel::MapNode *,bool)"),
        ("MapSelectBossLevel",  "struct glaiel::MapScreen::BossLevelInfo __cdecl glaiel::MapScreen::select_boss_level(enum glaiel::MapNodeType,class std::basic_string<char,struct std::char_traits<char>,class std::allocator<char> >)"),
        ("TacticsPathfind",     "class glaiel::CustomVectorInterface<struct iVec2D,class glaiel::PodBuffer<8> > __cdecl glaiel::TacticsGrid::advanced_pathfind(class glaiel::Character *,struct iVec2D,struct iVec2D,int,bool)"),
    };

    // Tier 2: key -> ordered candidate .text AOB signatures (v1.1 primary + v1.2/resilient fallbacks).
    // Keep instruction-boundary clean and wildcard rel32 displacements.
    private static readonly (string key, string[] signatures)[] SignatureCatalog =
    {
        // TurnControl::QueueAction (EnqueueAction) — primary combat action-queue sync boundary.
        ("EnqueueAction", new[] {
            "48 89 5C 24 08 48 89 6C 24 18 48 89 74 24 20 48 89 54 24 10 57 48 83 EC 20 48 8B FA 83 3A 01 76",
        }),

        // TurnControl::NextTurn — advances turn order & exposes live Character list via TurnControl+0x18.
        ("TurnControlNextTurn", new[] {
            "48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 28 EF FF FF B8 D8 11 00 00 E8 ?? ?? ?? ?? 48 2B E0 0F 29 B4 24 C0 11 00 00 48 8B F1 45 33 ED E8 ?? ?? ?? ?? 44 38 A8 A8 01 00 00",
            "48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 ?? ?? FF FF B8 ?? ?? 00 00 E8 ?? ?? ?? ?? 48 2B E0 0F 29 B4 24 ?? ?? 00 00 48 8B F1 45 33 ED E8 ?? ?? ?? ?? 44 38 A8 A8 01 00 00",
        }),

        // PlayerBrain::OnRequestAction — human player action decision hook (lock/inject opponent turns).
        ("PlayerBrainRequestAction", new[] {
            "48 89 5C 24 08 48 89 74 24 10 48 89 7C 24 18 4C 89 64 24 20 55 41 56 41 57 48 8D 6C 24 B9 48 81 EC D0 00 00 00 48 8B DA",
            "48 89 5C 24 08 48 89 74 24 10 48 89 7C 24 18 4C 89 64 24 20 55 41 56 41 57 48 8D 6C 24 ?? 48 81 EC ?? 00 00 00 48 8B DA",
        }),

        // Ability::ComputeX (SlotUpdateDynamicValue) — '?' spell-cost UI RNG offender to isolate via TLS+0x178.
        ("SlotUpdateDynamicValue", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 60 48 8B D9 4C",
        }),

        // Brain::UpdateDecision — aim-preview write to Character+0x388 (isolated for deterministic backstabs).
        ("BrainUpdateDecision", new[] {
            "48 8B C4 48 89 58 10 48 89 70 18 55 57 41 55",
        }),

        // Character::Face — facing direction update (affects backstab/flank determinism).
        ("CharacterFace", new[] {
            "48 89 5C 24 20 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 00 FD FF FF",
        }),

        // Level::update — battle level update tick.
        ("LevelUpdate", new[] {
            "48 8B C4 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A8 48 81 EC 18 01 00 00 0F 29 70 A8 0F 29 78 98 44 0F 29 40 88 44 0F 29 88 78 FF FF FF 4C 8B F1 48 8D 44 24 50 48 89 45 60 48 8D 91 B0 01 00 00",
            "48 8B C4 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 ?? 48 81 EC ?? 01 00 00 0F 29 70 ?? 0F 29 78 ?? 44 0F 29 40 ?? 44 0F 29 88 ?? FF FF FF 4C 8B F1 48 8D 44 24 50 48 89 45 60 48 8D 91 B0 01 00 00",
        }),

        // CatDatabase::get_cat — cat lookup by ID (retired-cat enumeration/spawning).
        ("CatDatabaseGetCat", new[] {
            "48 89 5C 24 08 48 89 74 24 20 48 89 54 24 10 57 48 83 EC 40 4C 8B C2 48",
        }),

        // TrollEngine::TriggerSaveScum — fires on human turn action / save-scum check.
        ("TriggerSaveScum", new[] {
            "48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 E8 FE FF FF 48 81 EC E0 01 00 00 0F 29 70 B8 0F 29 78 A8 8B F2 4C 8B E9 45 33 FF",
            "48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 ?? FE FF FF 48 81 EC ?? 01 00 00 0F 29 70 ?? 0F 29 78 ?? 8B F2 4C 8B E9 45 33 FF",
        }),

        // ── Retired-Cat Session Cloning & Arena Spawning Primitives ──

        // glaiel::SerializeCatData(CatData*, ByteStream*, bool)
        ("SerializeCatData", new[] {
            "40 55 53 56 57 41 56 48 8B EC 48 81 EC 80 00 00 00 45 0F B6 F0",
        }),

        // Game-heap operator new(size_t) for CatData / std::string allocations
        ("CatDataAlloc", new[] {
            "40 53 48 83 EC 20 48 8B D9 EB 0F 48 8B CB",
        }),

        // glaiel::CatData::CatData(CatData*)
        ("CatDataCtor", new[] {
            "48 89 4C 24 08 48 83 EC 28 4C 8B C1 45 33 C9 4C 89 49 08",
        }),

        // CatData post-load bodyparts/init
        ("CatDataPostLoad", new[] {
            "40 53 55 56 41 56 41 57 48 83 EC 60 48 8B D9 0F 57 C0 45 33 FF",
        }),

        // SpawnWithCatData: Character*(void* unused, std::string name BY VALUE, CatData*, World*)
        ("SpawnWithCatData", new[] {
            "48 89 54 24 10 48 89 4C 24 08 53 56 57 48 83 EC 30 49 8B F9 49 8B F0 48 8B DA C6 44 24 50 01 C6 44 24 68 01",
        }),

        // TacticsObject::Move(TacticsObject*, iVec2D tile, bool, bool)
        ("TacticsMove", new[] {
            "48 8B C4 48 89 58 10 44 88 40 18 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 88",
        }),

        // TurnControl::AddToTurnOrder(TurnControl*, Character*, int spawnIn, void*)
        ("TurnOrderAdd", new[] {
            "48 89 5C 24 08 48 89 74 24 10 48 89 7C 24 18 55 41 56 41 57 48 8B EC 48 83 EC 50 49 8B D9",
        }),

        // Entity::StartChildren(Entity*) — runs Start(+0x30) on child components (builds Brain)
        ("EntityStart", new[] {
            "48 89 5C 24 10 56 48 83 EC 20 48 8B 59 28 8B 41 24 48 8D 34 C3 48 3B DE",
        }),

        // Character::recompute_stats(Character*, Ability*, bool)
        ("RecomputeStats", new[] {
            "48 8B C4 44 88 40 18 48 89 50 10 55 53 56 57 41 54 41 55 41 56 41 57 48 8D A8 88 FE FF FF",
        }),

        // std::ofstream::ofstream (embedded member at ByteStream+0x30)
        ("OfstreamCtor", new[] {
            "4C 8B DC 49 89 5B 18 49 89 6B 20 89 54 24 10 49 89 4B 08 56 57 41 56 48 83 EC 60 48 8B D9 33 F6 41 89 73 10 48 8D 05 ?? ?? ?? ?? 48 89 01 48 89 B1 B0 00 00 00",
        }),

        // ByteStream::~ByteStream
        ("ByteStreamDtor", new[] {
            "40 53 48 83 EC 20 80 79 20 00 48 8B D9 74 09",
        }),

        // ── Zero-Mouse UI Automation & Cross-Screen Main-Thread Tick ──

        // glaiel::Button::Setup(Button*, ..., callback, std::string* label) — captures debug-menu labels
        ("ButtonSetup", new[] {
            "4C 8B DC 49 89 5B 08 49 89 6B 10 4D 89 4B 20 4D 89 43 18 56 57 41 56 48 81 EC 90 00 00 00 49 8B",
        }),

        // glaiel::Button::update(Button*) — ticks every visible UI button at 60 FPS on every screen
        ("ButtonUpdate", new[] {
            "40 55 57 48 8B EC 48 83 EC 48 48 8B F9 48 8B 49",
        }),

        // glaiel::Button::Click(Button*, bool force) — invokes any button directly in-process (zero mouse)
        ("ButtonClick", new[] {
            "48 89 74 24 18 57 48 83 EC 60 33 F6 48 8B F9 40 38 71 59 74 ?? 84 D2 0F 84 ?? ?? ?? ?? 83 B9 FC 02 00 00 01",
        }),

        // ── Combat Damage, Statuses, Death, Spawning & Victory Hooks ──

        // glaiel::Character::ReceiveDamage(const DamageInstance&)
        ("CharacterReceiveDamage", new[] {
            "48 8B C4 48 89 58 10 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 28 F8 FF FF",
        }),

        // glaiel::Character::receive_damage_passives(DamageInstance&, const CustomVectorInterface<Character*>*, bool)
        ("CharacterReceiveDamagePassives", new[] {
            "48 8B C4 44 88 48 20 4C 89 40 18 55 53 56",
        }),

        // glaiel::TacticsObject::ReceiveDamage(const DamageInstance&, bool)
        ("TacticsObjectReceiveDamage", new[] {
            "48 8B C4 48 89 58 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 98",
        }),

        // glaiel::apply_status(std::string, Character*, int, const GonObject*, Character*, DamageInstance*, bool, bool)
        ("ApplyStatus", new[] {
            "48 89 5C 24 10 48 89 74 24 18 48 89 4C 24 08 55 57 41 56 48 8D 6C 24 D9",
        }),

        // glaiel::Status::RemoveStacks(int, bool)
        ("StatusRemoveStacks", new[] {
            "48 89 5C 24 08 57 48 83 EC 20 29 51 5C 41 0F B6 F8",
        }),

        // glaiel::Passive::SafeRemove()
        ("PassiveSafeRemove", new[] {
            "40 53 48 83 EC 20 80 79 75 00 48 8B D9 75 ??",
        }),

        // glaiel::Character::Die(bool, const CustomVectorInterface<Character*>*, bool)
        ("CharacterDie", new[] {
            "48 89 5C 24 10 44 88 4C 24 20 4C 89 44 24 18",
        }),

        // glaiel::Character::PopCorpse(bool)
        ("CharacterPopCorpse", new[] {
            "48 89 5C 24 08 57 48 83 EC 20 80 B9 C2 04 00 00 00",
        }),

        // glaiel::SpawnDatabase::Spawn(std::string, Scene*)
        ("SpawnCharacter", new[] {
            "48 89 5C 24 08 48 89 54 24 10 57 48 83 EC 20 49 8B F8",
        }),

        // glaiel::Character::OnSpawnCharacter(Character*, Ability*)
        ("CharacterOnSpawnCharacter", new[] {
            "48 89 5C 24 20 4C 89 44 24 18 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00",
        }),

        // glaiel::Level::game_ending_cleanup() (FightEnd)
        ("LevelGameEndingCleanup", new[] {
            "48 89 5C 24 10 48 89 74 24 18 55 57 41 54 41 56 41 57 48 8D 6C 24 C9 48 81 EC A0 00 00 00 4C 8B F1",
        }),

        // glaiel::Character::OnBattleEnd(bool)
        ("CharacterOnBattleEnd", new[] {
            "48 89 5C 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC B0 00 00 00 44 0F B6 EA",
        }),

        // glaiel::Level::wave_cleared()
        ("LevelWaveCleared", new[] {
            "48 89 5C 24 10 57 48 83 EC 20 48 8B 41 18 BA F9 01 00 00",
        }),

        // glaiel::Level::cats_dead()
        ("LevelCatsDead", new[] {
            "48 89 5C 24 18 57 48 83 EC 20 48 8B 41 18",
        }),

        // glaiel::KaijuWinCon::OnCharacterDies(Character*, Character*, const CustomVectorInterface<Character*>*)
        ("KaijuWinConOnCharacterDies", new[] {
            "48 89 5C 24 10 57 48 83 EC 60 80 B9 D0 00 00 00 00",
        }),

        // glaiel::Character::get_passives()
        ("CharacterGetPassives", new[] {
            "48 89 5C 24 10 48 89 6C 24 18 56 57 41 56 B8 60 10 00 00 E8 ?? ?? ?? ?? 48 2B E0 0F 29 B4 24 50 10 00 00 48 8B D9 45 33 F6 44 39 B1 B4 0E 00 00",
        }),

        // ── Clean VS Arena Removal, Ability Bar & Human P2 UI Hooks ──

        // glaiel::TacticsObject::SafeDestroy(bool)
        ("TacticsObjectSafeDestroy", new[] {
            "40 53 48 83 EC 40 48 89 74 24 60 48 8B D9",
        }),

        // glaiel::TurnControl::RemoveCharacter(Character*)
        ("TurnControlRemoveCharacter", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 60 48 8B DA",
        }),

        // glaiel::Component::Destroy()
        ("ComponentDestroy", new[] {
            "40 56 48 83 EC 20 48 8B 71 18 48 85 F6 0F 84 ?? ?? ?? ??",
        }),

        // glaiel::Character::FindAbility(const std::string&, bool)
        ("CharacterFindAbility", new[] {
            "48 89 5C 24 08 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D 6C 24 C9 48 81 EC C0 00 00 00",
        }),

        // glaiel::SpawnDatabase::CreateAbility(Character*, std::string, Ability*)
        ("SpawnDatabaseCreateAbility", new[] {
            "48 8B C4 4C 89 48 20 4C 89 40 18 48 89 50 10 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC B8 00 00 00",
        }),

        // glaiel::Character::CreateAbility(std::string, int)
        ("CharacterCreateAbility", new[] {
            "48 89 5C 24 20 44 89 44 24 18 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 83 EC 70",
        }),

        // glaiel::PlayerBrain::RefreshButtons(bool) (aka C_AbilityUiBuild)
        ("AbilityUiBuild", new[] {
            "48 8B C4 88 50 10 48 89 48 08 55 53 56 57",
        }),

        // glaiel::CombatMenu::show(std::vector<CombatMenu::Option>, Character*)
        ("CombatMenuShow", new[] {
            "48 8B C4 48 89 58 18 48 89 50 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 C8 FD FF FF",
        }),

        // glaiel::CombatMenu::update()
        ("CombatMenuUpdate", new[] {
            "48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D A8 18 FC FF FF",
        }),

        // glaiel::CombatMenu::hide()
        ("CombatMenuHide", new[] {
            "48 89 5C 24 18 48 89 6C 24 20 57 41 56 41 57 48 83 EC 50",
        }),

        // ── Meta / Campaign Hooks (House, AdventureBox, Map, Shop, LevelUp, WorldEvent, Save, UI) ──

        // glaiel::House::PassDay()
        ("HousePassDay", new[] {
            "48 83 EC 28 80 B9 B0 00 00 00 00 75 ?? C6 81 B0 00 00 00 01",
        }),

        // glaiel::House::EndDay()
        ("HouseEndDay", new[] {
            "48 89 54 24 10 48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 58 D4 FF FF",
        }),

        // glaiel::House::BeginDay()
        ("HouseBeginDay", new[] {
            "48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC D8 00 00 00",
        }),

        // glaiel::ButchBox::try_place_cat(HouseCat*)
        ("AdventureBoxTryPlaceCat", new[] {
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8B EC 48 81 EC 80 00 00 00 4C 8B FA",
        }),

        // glaiel::ButchBox::try_remove_cat(HouseCat*)
        ("AdventureBoxTryRemoveCat", new[] {
            "48 8B 81 00 01 00 00 45 33 C9 48 39 10 75 ?? 4C 89 08 48 8B 81 00 01 00 00",
        }),

        // glaiel::ButchBox::depart()
        ("AdventureBoxDepart", new[] {
            "48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 E8 48 81 EC 18 01 00 00 4C 8B F9",
        }),

        // glaiel::MapScreen::EnterNode(MapNode*)
        ("MapEnterNode", new[] {
            "48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 E8 FE FF FF 48 81 EC E0 01 00 00 0F 29 70 B8 0F 29 78 A8 48 8B FA",
        }),

        // glaiel::Shop::BuyItem(ShopItem&)
        ("ShopBuyItem", new[] {
            "48 83 EC 68 80 79 7B 00 74 ?? 48 8B 05 ?? ?? ?? ??",
        }),

        // glaiel::Shop::ObtainItem(ShopItem&, std::function<void()>)
        ("ShopObtainItem", new[] {
            "48 89 5C 24 08 4C 89 44 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC E0 00 00 00",
        }),

        // glaiel::LevelUpScreen::GenerateOptions(bool)
        ("LevelUpGenerateOptions", new[] {
            "88 54 24 10 55 53 56 57 41 54 41 56 41 57",
        }),

        // glaiel::LevelUpScreen::select_option(LevelUpOption)
        ("LevelUpSelectOption", new[] {
            "48 89 5C 24 20 48 89 54 24 10 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 70 FF FF FF",
        }),

        // glaiel::WorldEvent::setupActionChoice()
        ("WorldEventSetupOptions", new[] {
            "48 8B C4 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D A8 C8 FD FF FF 48 81 EC F8 02 00 00 0F 29 70 A8 0F 29 78 98 4C 8B F1",
        }),

        // glaiel::WorldEvent::do_result(const GonObject&)
        ("WorldEventDoResult", new[] {
            "48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC 00 01 00 00",
        }),

        // glaiel::MewSaveFile::open_or_create(std::string)
        ("SaveOpenOrCreate", new[] {
            "48 8B C4 48 89 58 08 48 89 50 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A8",
        }),

        // glaiel::MewSaveFile::EndSave()
        ("SaveEndSave", new[] {
            "48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC A0 00 00 00 0F 29 B4 24 90 00 00 00 4C 8B E1",
        }),

        // glaiel::House::Save(MewSaveFile&)
        ("HouseSave", new[] {
            "40 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 D8 FE FF FF",
        }),

        // glaiel::House::Load(MewSaveFile&)
        ("HouseLoad", new[] {
            "48 89 5C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 00 FF FF FF 48 81 EC 00 02 00 00 0F 29 B4 24 F0 01 00 00 48 8B DA",
        }),

        // glaiel::Director::AddScene(std::string)
        ("DirectorAddScene", new[] {
            "48 89 5C 24 18 48 89 74 24 20 48 89 54 24 10 57 48 83 EC 20",
        }),

        // glaiel::YesNoPrompt::Open(std::string, std::function<void()>, std::function<void()>, Scene*)
        ("YesNoPromptOpen", new[] {
            "48 8B C4 4C 89 40 18 48 89 50 10 48 89 48 08 53 55 56 57 48 83 EC 68",
        }),

        // ── Runtime GON & SWF Asset Injection Data Plane (AutoInjector) ──

        // glaiel::FileManagerClass::GetFile(std::string, bool, bool)
        ("FileManagerGetFile", new[] {
            "48 89 5C 24 18 44 88 4C 24 20 48 89 54 24 10 48 89 4C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 D9 48 81 EC A0 00 00 00 41 0F B6 D8",
        }),

        // glaiel::FileManagerClass::GetCombineFiles(std::string, bool, bool)
        ("FileManagerGetCombineFiles", new[] {
            "44 88 4C 24 20 4C 89 44 24 18 48 89 54 24 10 48 89 4C 24 08 55",
        }),

        // glaiel::GonResource::combined_decode(std::vector<CombineFile>)
        ("GonResourceCombinedDecode", new[] {
            "48 89 54 24 10 48 89 4C 24 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 E8 FE FF FF",
        }),

        // GonObject::LoadFromBuffer(const std::string&)
        ("GonObjectLoadFromBuffer", new[] {
            "48 8B C4 48 89 58 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 A1 48 81 EC 00 01 00 00",
        }),

        // GonObject::Append(const GonObject&)
        ("GonObjectAppend", new[] {
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 50 48 8B DA",
        }),

        // GonObject::PatchMerge(const GonObject&)
        ("GonObjectPatchMerge", new[] {
            "48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 E0 FE FF FF 48 81 EC 20 02 00 00 48 8B F2",
        }),

        // glaiel::ApplicationBase::load_swf(std::string, bool, bool, double)
        ("ApplicationLoadSwf", new[] {
            "48 8B C4 44 88 48 20 48 89 50 10 48 89 48 08 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 68 A9",
        }),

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

        // ── Direct Passive Attachment (231 KB function -> unique prologue AOB) ──

        // glaiel::Passive* glaiel::attach_passive(std::string name, Character* target, int level)
        ("AttachPassive", new[] {
            "44 89 44 24 18 48 89 54 24 10 48 89 4C 24 08 56 57 B8 D8 5D 00 00 E8 ?? ?? ?? ??",
            "44 89 44 24 18 48 89 54 24 10 48 89 4C 24 08 56 57 B8 ?? ?? 00 00 E8 ?? ?? ?? ?? 48 2B E0",
        }),
    };

    private static readonly Dictionary<string, ResolvedFn> _resolved = new(StringComparer.OrdinalIgnoreCase);

    // Non-duplicating lookup aliases so CoreBridge / MTM_ResolveTarget(name) resolves both canonical keys and C++/community names.
    private static readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Character::BeginTurn"] = "BeginTurn",
        ["Character::EndTurn"] = "EndTurn",
        ["Ability::trigger"] = "AbilityTrigger",
        ["glaiel::attach_brain"] = "AttachBrain",
        ["Character::OnCorpsePop"] = "OnCorpsePop",
        ["SpawnDatabase::init"] = "SpawnDatabaseInit",
        ["TurnControl::QueueAction"] = "EnqueueAction",
        ["TurnControl::NextTurn"] = "TurnControlNextTurn",
        ["PlayerBrain::OnRequestAction"] = "PlayerBrainRequestAction",
        ["Ability::ComputeX"] = "SlotUpdateDynamicValue",
        ["Brain::RequestAction"] = "BrainUpdateDecision",
        ["Character::Face"] = "CharacterFace",
        ["Level::update"] = "LevelUpdate",
        ["CatDatabase::get_cat"] = "CatDatabaseGetCat",
        ["TrollEngine::TriggerSaveScum"] = "TriggerSaveScum",
        ["CatVisuals::refresh_face"] = "CatDataPostLoad",
        ["SpawnDatabase::SpawnWithCatData"] = "SpawnWithCatData",
        ["TacticsObject::Move"] = "TacticsMove",
        ["TurnControl::RegisterNewCharacter"] = "TurnOrderAdd",
        ["Entity::start_all"] = "EntityStart",
        ["Character::recompute_stats"] = "RecomputeStats",
        ["Button::Setup"] = "ButtonSetup",
        ["Button::update"] = "ButtonUpdate",
        ["Button::Click"] = "ButtonClick",

        ["Character::ReceiveDamage"] = "CharacterReceiveDamage",
        ["ReceiveDamage"] = "CharacterReceiveDamage",
        ["Character::receive_damage_passives"] = "CharacterReceiveDamagePassives",
        ["ReceiveDamagePassives"] = "CharacterReceiveDamagePassives",
        ["TacticsObject::ReceiveDamage"] = "TacticsObjectReceiveDamage",
        ["apply_status"] = "ApplyStatus",
        ["apply_status_effect"] = "ApplyStatus",
        ["Status::RemoveStacks"] = "StatusRemoveStacks",
        ["RemoveStatus"] = "PassiveSafeRemove",
        ["Passive::SafeRemove"] = "PassiveSafeRemove",
        ["Character::Die"] = "CharacterDie",
        ["Character::PopCorpse"] = "CharacterPopCorpse",
        ["PopCorpse"] = "CharacterPopCorpse",
        ["SpawnDatabase::Spawn"] = "SpawnCharacter",
        ["Character::OnSpawnCharacter"] = "CharacterOnSpawnCharacter",
        ["OnSpawnCharacter"] = "CharacterOnSpawnCharacter",
        ["FightEnd"] = "LevelGameEndingCleanup",
        ["Level::game_ending_cleanup"] = "LevelGameEndingCleanup",
        ["Character::OnBattleEnd"] = "CharacterOnBattleEnd",
        ["Level::wave_cleared"] = "LevelWaveCleared",
        ["Level::cats_dead"] = "LevelCatsDead",
        ["KaijuWinCon::OnCharacterDies"] = "KaijuWinConOnCharacterDies",
        ["Character::get_passives"] = "CharacterGetPassives",

        ["TacticsObject::Remove"] = "TacticsObjectSafeDestroy",
        ["TacticsObjectRemove"] = "TacticsObjectSafeDestroy",
        ["TacticsObject::SafeDestroy"] = "TacticsObjectSafeDestroy",
        ["unit_remove_silent"] = "TacticsObjectSafeDestroy",
        ["TurnControl::RemoveCharacter"] = "TurnControlRemoveCharacter",
        ["Component::Destroy"] = "ComponentDestroy",
        ["Character::FindAbility"] = "CharacterFindAbility",
        ["FindAbility"] = "CharacterFindAbility",
        ["SpawnDatabase::CreateAbility"] = "SpawnDatabaseCreateAbility",
        ["Character::CreateAbility"] = "CharacterCreateAbility",
        ["C_AbilityUiBuild"] = "AbilityUiBuild",
        ["PlayerBrain::RefreshButtons"] = "AbilityUiBuild",
        ["CombatMenu::show"] = "CombatMenuShow",
        ["CombatMenu::update"] = "CombatMenuUpdate",
        ["CombatMenu::hide"] = "CombatMenuHide",

        ["House::PassDay"] = "HousePassDay",
        ["PassDay"] = "HousePassDay",
        ["House::EndDay"] = "HouseEndDay",
        ["House::BeginDay"] = "HouseBeginDay",
        ["ButchBox::try_place_cat"] = "AdventureBoxTryPlaceCat",
        ["ButchBox::try_remove_cat"] = "AdventureBoxTryRemoveCat",
        ["ButchBox::depart"] = "AdventureBoxDepart",
        ["MapScreen::EnterNode"] = "MapEnterNode",
        ["Shop::BuyItem"] = "ShopBuyItem",
        ["Shop::ObtainItem"] = "ShopObtainItem",
        ["LevelUpScreen::GenerateOptions"] = "LevelUpGenerateOptions",
        ["LevelUpScreen::select_option"] = "LevelUpSelectOption",
        ["WorldEvent::setupActionChoice"] = "WorldEventSetupOptions",
        ["WorldEvent::do_result"] = "WorldEventDoResult",
        ["MewSaveFile::open_or_create"] = "SaveOpenOrCreate",
        ["MewSaveFile::EndSave"] = "SaveEndSave",
        ["House::Save"] = "HouseSave",
        ["House::Load"] = "HouseLoad",
        ["Director::AddScene"] = "DirectorAddScene",
        ["YesNoPrompt::Open"] = "YesNoPromptOpen",

        ["FileManagerClass::GetFile"] = "FileManagerGetFile",
        ["FileManagerClass::GetCombineFiles"] = "FileManagerGetCombineFiles",
        ["GonResource::combined_decode"] = "GonResourceCombinedDecode",
        ["GonObject::LoadFromBuffer"] = "GonObjectLoadFromBuffer",
        ["GonObject::Append"] = "GonObjectAppend",
        ["GonObject::PatchMerge"] = "GonObjectPatchMerge",
        ["ApplicationBase::load_swf"] = "ApplicationLoadSwf",

        ["MewDirector::init"] = "MewDirectorInit",
        ["Component::FindObjectOfTypeAnywhere<MewDirector>"] = "FindMewDirectorAnywhere",
        ["Director::GetScene"] = "DirectorGetScene",
        ["Director::GetActiveScene"] = "DirectorGetActiveScene",
        ["Director::SuspendScene"] = "DirectorSuspendScene",
        ["Director::ResumeScene"] = "DirectorResumeScene",
        ["Director::DestroyScene"] = "DirectorDestroyScene",
        ["Scene::CreateEntity"] = "SceneCreateEntity",
        ["Scene::CreateComponent<TacticsTest>"] = "SceneCreateTacticsTest",
        ["Scene::Create<MainMenu>"] = "SceneCreateMainMenu",
        ["Camera::make_main"] = "CameraMakeMain",
        ["RandomState::reseed"] = "RandomStateReseed",
        ["MainMenu::init"] = "MainMenuInit",
        ["PauseMenu::SetupMainSidebar"] = "PauseMenuSetupMainSidebar",
        ["PauseMenuScene::unpause_now"] = "PauseMenuSceneUnpauseNow",
        ["House::init"] = "HouseInit",
        ["MenuPanel::get_button"] = "MenuPanelGetButton",
        ["DefineSprite::createDisplayObject"] = "DefineSpriteCreateDisplayObject",
        ["DisplayObjectContainer::addChild"] = "DisplayObjectContainerAddChild",
        ["Scene::CreateComponent<Button>"] = "SceneCreateButtonBare",
        ["Button::init"] = "ButtonInitClipW",
        ["Button::fix_label"] = "ButtonFixLabel",
        ["ButtonManager::generate_buttonnav"] = "ButtonManagerGenerateNav",
        ["std::string::assign"] = "StdStringAssign",
        ["std::wstring::assign"] = "StdWStringAssign",

        ["glaiel::attach_passive"] = "AttachPassive",
        ["glaiel::attach_global_passive"] = "AttachGlobalPassive",
        ["glaiel::SpawnTile"] = "SpawnTile",
        ["glaiel::CreateInstantiatableInCombatObject"] = "CreateCombatObject",
        ["ToolTip::init"] = "ToolTipInit",
        ["ToolTip::TooltipBox::autoscale_bg"] = "ToolTipAutoscaleBg",
        ["StringsDatabase::set_language"] = "StringsSetLanguage",
        ["HouseInventory::init"] = "HouseInventoryInit",
        ["Inventory::insert_item"] = "InventoryInsertItem",
        ["Shop::init"] = "ShopInit",
        ["MewsicController::init"] = "MewsicInit",
        ["MewsicController::NextRadioSong"] = "MewsicNextRadioSong",
        ["AudioCore::LoadSoundEffectSet"] = "AudioLoadSfxSet",
        ["CatStats::mutate"] = "CatStatsMutate",
        ["FurnitureGrid::init"] = "FurnitureGridInit",
        ["MapScreen::select_event"] = "MapSelectEvent",
        ["MapScreen::select_boss_level"] = "MapSelectBossLevel",
        ["TacticsGrid::advanced_pathfind"] = "TacticsPathfind",
    };

    public static IReadOnlyDictionary<string, ResolvedFn> Resolved => _resolved;

    public static ResolvedFn? Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (_resolved.TryGetValue(key, out var f)) return f;
        if (_aliases.TryGetValue(key, out var canonical) && _resolved.TryGetValue(canonical, out f)) return f;
        return null;
    }

    public static nint GetAddr(string key)
        => Get(key) is { Ok: true } fn ? fn.Addr : 0;

    public static int GetRva(string key)
        => Get(key) is { Ok: true } fn ? fn.Rva : 0;

    // ── Public Typed Address Properties ──

    // Core Turn & Determinism (v0.4.0)
    public static nint BeginTurn => GetAddr("BeginTurn");
    public static nint EndTurn => GetAddr("EndTurn");
    public static nint AbilityTrigger => GetAddr("AbilityTrigger");
    public static nint AttachBrain => GetAddr("AttachBrain");
    public static nint OnCorpsePop => GetAddr("OnCorpsePop");
    public static nint SpawnDatabaseInit => GetAddr("SpawnDatabaseInit");
    public static nint EnqueueAction => GetAddr("EnqueueAction");
    public static nint TurnControlNextTurn => GetAddr("TurnControlNextTurn");
    public static nint PlayerBrainRequestAction => GetAddr("PlayerBrainRequestAction");
    public static nint SlotUpdateDynamicValue => GetAddr("SlotUpdateDynamicValue");
    public static nint BrainUpdateDecision => GetAddr("BrainUpdateDecision");
    public static nint CharacterFace => GetAddr("CharacterFace");
    public static nint LevelUpdate => GetAddr("LevelUpdate");
    public static nint CatDatabaseGetCat => GetAddr("CatDatabaseGetCat");
    public static nint TriggerSaveScum => GetAddr("TriggerSaveScum");

    // Retired-Cat Cloning & Spawning
    public static nint SerializeCatData => GetAddr("SerializeCatData");
    public static nint CatDataAlloc => GetAddr("CatDataAlloc");
    public static nint CatDataCtor => GetAddr("CatDataCtor");
    public static nint CatDataPostLoad => GetAddr("CatDataPostLoad");
    public static nint SpawnWithCatData => GetAddr("SpawnWithCatData");
    public static nint TacticsMove => GetAddr("TacticsMove");
    public static nint TurnOrderAdd => GetAddr("TurnOrderAdd");
    public static nint EntityStart => GetAddr("EntityStart");
    public static nint RecomputeStats => GetAddr("RecomputeStats");
    public static nint OfstreamCtor => GetAddr("OfstreamCtor");
    public static nint ByteStreamDtor => GetAddr("ByteStreamDtor");

    // Zero-Mouse UI Automation
    public static nint ButtonSetup => GetAddr("ButtonSetup");
    public static nint ButtonUpdate => GetAddr("ButtonUpdate");
    public static nint ButtonClick => GetAddr("ButtonClick");

    // Combat Hooks
    public static nint CharacterReceiveDamage => GetAddr("CharacterReceiveDamage");
    public static nint CharacterReceiveDamagePassives => GetAddr("CharacterReceiveDamagePassives");
    public static nint TacticsObjectReceiveDamage => GetAddr("TacticsObjectReceiveDamage");
    public static nint ApplyStatus => GetAddr("ApplyStatus");
    public static nint StatusRemoveStacks => GetAddr("StatusRemoveStacks");
    public static nint PassiveSafeRemove => GetAddr("PassiveSafeRemove");
    public static nint CharacterDie => GetAddr("CharacterDie");
    public static nint CharacterPopCorpse => GetAddr("CharacterPopCorpse");
    public static nint SpawnCharacter => GetAddr("SpawnCharacter");
    public static nint CharacterOnSpawnCharacter => GetAddr("CharacterOnSpawnCharacter");
    public static nint LevelGameEndingCleanup => GetAddr("LevelGameEndingCleanup");
    public static nint FightEnd => LevelGameEndingCleanup;
    public static nint CharacterOnBattleEnd => GetAddr("CharacterOnBattleEnd");
    public static nint LevelWaveCleared => GetAddr("LevelWaveCleared");
    public static nint LevelCatsDead => GetAddr("LevelCatsDead");
    public static nint KaijuWinConOnCharacterDies => GetAddr("KaijuWinConOnCharacterDies");
    public static nint CharacterGetPassives => GetAddr("CharacterGetPassives");

    // VS Arena & Human P2 Control Hooks
    public static nint TacticsObjectSafeDestroy => GetAddr("TacticsObjectSafeDestroy");
    public static nint TacticsObjectRemove => TacticsObjectSafeDestroy;
    public static nint TurnControlRemoveCharacter => GetAddr("TurnControlRemoveCharacter");
    public static nint ComponentDestroy => GetAddr("ComponentDestroy");
    public static nint CharacterFindAbility => GetAddr("CharacterFindAbility");
    public static nint SpawnDatabaseCreateAbility => GetAddr("SpawnDatabaseCreateAbility");
    public static nint CharacterCreateAbility => GetAddr("CharacterCreateAbility");
    public static nint AbilityUiBuild => GetAddr("AbilityUiBuild");
    public static nint C_AbilityUiBuild => AbilityUiBuild;
    public static nint CombatMenuShow => GetAddr("CombatMenuShow");
    public static nint CombatMenuUpdate => GetAddr("CombatMenuUpdate");
    public static nint CombatMenuHide => GetAddr("CombatMenuHide");

    // Meta / Campaign Hooks
    public static nint HousePassDay => GetAddr("HousePassDay");
    public static nint HouseEndDay => GetAddr("HouseEndDay");
    public static nint HouseBeginDay => GetAddr("HouseBeginDay");
    public static nint AdventureBoxTryPlaceCat => GetAddr("AdventureBoxTryPlaceCat");
    public static nint AdventureBoxTryRemoveCat => GetAddr("AdventureBoxTryRemoveCat");
    public static nint AdventureBoxDepart => GetAddr("AdventureBoxDepart");
    public static nint MapEnterNode => GetAddr("MapEnterNode");
    public static nint ShopBuyItem => GetAddr("ShopBuyItem");
    public static nint ShopObtainItem => GetAddr("ShopObtainItem");
    public static nint LevelUpGenerateOptions => GetAddr("LevelUpGenerateOptions");
    public static nint LevelUpSelectOption => GetAddr("LevelUpSelectOption");
    public static nint WorldEventSetupOptions => GetAddr("WorldEventSetupOptions");
    public static nint WorldEventDoResult => GetAddr("WorldEventDoResult");
    public static nint SaveOpenOrCreate => GetAddr("SaveOpenOrCreate");
    public static nint SaveEndSave => GetAddr("SaveEndSave");
    public static nint HouseSave => GetAddr("HouseSave");
    public static nint HouseLoad => GetAddr("HouseLoad");
    public static nint DirectorAddScene => GetAddr("DirectorAddScene");
    public static nint YesNoPromptOpen => GetAddr("YesNoPromptOpen");

    // Runtime GON & SWF Asset Injection Data Plane
    public static nint FileManagerGetFile => GetAddr("FileManagerGetFile");
    public static nint FileManagerGetCombineFiles => GetAddr("FileManagerGetCombineFiles");
    public static nint GonResourceCombinedDecode => GetAddr("GonResourceCombinedDecode");
    public static nint GonObjectLoadFromBuffer => GetAddr("GonObjectLoadFromBuffer");
    public static nint GonObjectAppend => GetAddr("GonObjectAppend");
    public static nint GonObjectPatchMerge => GetAddr("GonObjectPatchMerge");
    public static nint ApplicationLoadSwf => GetAddr("ApplicationLoadSwf");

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

    // Lua SDK Targets (v0.11.0)
    public static nint AttachPassive => GetAddr("AttachPassive");
    public static nint AttachGlobalPassive => GetAddr("AttachGlobalPassive");
    public static nint SpawnTile => GetAddr("SpawnTile");
    public static nint CreateCombatObject => GetAddr("CreateCombatObject");
    public static nint ToolTipInit => GetAddr("ToolTipInit");
    public static nint ToolTipAutoscaleBg => GetAddr("ToolTipAutoscaleBg");
    public static nint StringsSetLanguage => GetAddr("StringsSetLanguage");
    public static nint HouseInventoryInit => GetAddr("HouseInventoryInit");
    public static nint InventoryInsertItem => GetAddr("InventoryInsertItem");
    public static nint ShopInit => GetAddr("ShopInit");
    public static nint MewsicInit => GetAddr("MewsicInit");
    public static nint MewsicNextRadioSong => GetAddr("MewsicNextRadioSong");
    public static nint AudioLoadSfxSet => GetAddr("AudioLoadSfxSet");
    public static nint CatStatsMutate => GetAddr("CatStatsMutate");
    public static nint FurnitureGridInit => GetAddr("FurnitureGridInit");
    public static nint MapSelectEvent => GetAddr("MapSelectEvent");
    public static nint MapSelectBossLevel => GetAddr("MapSelectBossLevel");
    public static nint TacticsPathfind => GetAddr("TacticsPathfind");

    /// <summary>Resolve the whole catalog against the loaded module and log a table.</summary>
    public static void Resolve(nint gameBase)
    {
        _resolved.Clear();
        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== GameResolver: resolving combat/VS functions (anchors + multi-ver signatures) ===");

        int ok = 0;
        int total = AnchorCatalog.Length + SignatureCatalog.Length;

        foreach (var (key, anchor) in AnchorCatalog)
        {
            nint addr = Scanner.ResolveByAnchor(gameBase, anchor, out string detail);
            ok += Record(gameBase, key, "anchor", anchor, addr, detail);
        }

        foreach (var (key, sigs) in SignatureCatalog)
        {
            nint addr = 0;
            string usedSig = sigs.Length > 0 ? sigs[0] : "";
            string detail = "no signatures";
            for (int i = 0; i < sigs.Length; i++)
            {
                addr = Scanner.ResolveBySignature(gameBase, sigs[i], out detail);
                if (addr != 0)
                {
                    usedSig = sigs[i];
                    if (i > 0) detail += $" [fallback #{i}]";
                    break;
                }
            }
            ok += Record(gameBase, key, "signature", usedSig, addr, detail);
        }

        ModTheMewCore.Log($"=== GameResolver: {ok}/{total} validated ===");
    }

    private static int Record(nint gameBase, string key, string method, string spec, nint addr, string detail)
    {
        var fn = new ResolvedFn { Key = key, Method = method, Anchor = spec, Detail = detail };
        if (addr != 0)
        {
            fn.Addr = addr;
            fn.Rva = Scanner.ToRva(addr, gameBase);
            fn.Ok = Hooker.LooksLikeFunctionStart(addr);
        }
        _resolved[key] = fn;

        if (fn.Ok)
        {
            ModTheMewCore.Log($"  [OK]   {key,-26} [{method,-9}] RVA 0x{fn.Rva:X}  ({detail})");
            return 1;
        }
        if (addr != 0)
            ModTheMewCore.Log($"  [WARN] {key,-26} [{method,-9}] RVA 0x{fn.Rva:X} resolved but prologue rejected ({detail})");
        else
            ModTheMewCore.Log($"  [MISS] {key,-26} [{method,-9}] unresolved ({detail})");
        return 0;
    }
}
