using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Combat &amp; Meta/Campaign typed, cancellable, and mutable EventBus hooks.
///
/// Every target resolves dynamically through GameResolver (zero hardcoded RVAs) and
/// installs via static-MinHook trampolines (`Hooker.Hook`) using NativeAOT-safe
/// `[UnmanagedCallersOnly]` static detours.
/// </summary>
public static unsafe class Phase5Hooks
{
    // ── Verified v1.1.21239 DamageInstance offsets (sizeof = 0x150) ──
    public const int DMG_SOURCE_TOBJ = 0x00;
    public const int DMG_ABILITY     = 0x20;
    public const int DMG_PASSIVE     = 0x28;
    public const int DMG_FLAGS0      = 0x59; // 0x02=missed, 0x04=blocked, 0x08=crit, 0x10=backstab
    public const int DMG_FLAGS1      = 0x5A; // 0x08=piercing, 0x10=cant_miss
    public const int DMG_FLAGS2      = 0x5B; // 0x01=speculative (AI preview), 0x02=non_lethal
    public const int DMG_TYPE        = 0x8C;
    public const int DMG_AMOUNT      = 0x90;
    public const int DMG_KNOCKBACK   = 0xAC;
    public const int DMG_ELEMENTS    = 0x148;
    public const int DMG_MIN_READ    = 0x150;

    public const byte DMG_F0_MISSED   = 0x02;
    public const byte DMG_F0_BLOCKED  = 0x04;
    public const byte DMG_F0_CRIT     = 0x08;
    public const byte DMG_F0_BACKSTAB = 0x10;
    public const byte DMG_F1_PIERCING = 0x08;
    public const byte DMG_F1_CANTMISS = 0x10;
    public const byte DMG_F2_PREVIEW  = 0x01;
    public const byte DMG_F2_NONLETHAL = 0x02;

    // ── Verified Meta / Campaign struct offsets (v1.1 + v1.2) ────────
    // Versioned offsets in `GameOffsets`:
    //   LevelWon (0x1A8 v1.1 -> 0x1B8 v1.2), LevelLost (0x1AA -> 0x1BA), LevelFilename (0x1B0 -> 0x1C0)
    //   MapNodeIndex (0x110 v1.1 -> 0x130 v1.2), MapNodeType (0x138 -> 0x158)
    private const int HOUSE_PASSING_DAY     = 0x0B0;
    private const int BUTCHBOX_SLOT_COUNT   = 0x0FC;
    private const int MAPSCREEN_FILENAME    = 0x058;
    private const int MAPNODE_GROUP         = 0x010;
    private const int MAPNODE_NAME          = 0x030;
    private const int SHOP_IS_HOUSE         = 0x07B;
    private const int SHOPITEM_TYPE         = 0x000;
    private const int SHOPITEM_INDEX        = 0x004;
    private const int SHOPITEM_COST         = 0x008;
    private const int SHOPITEM_DATA_STR     = 0x010;
    private const int LEVELUP_CATDATA       = 0x0A0;
    private const int LEVELUP_REROLLS       = 0x0E4;
    private const int LEVELUP_OPT_KIND      = 0x000;
    private const int LEVELUP_OPT_DATA_STR  = 0x0C8;
    private const int LEVELUP_OPT_DATA_INT  = 0x0E8;
    private const int WORLDEVENT_CHOICE_PTR = 0x100;
    private const int WORLDEVENT_ID         = 0x1A10;
    private const int SAVEFILE_FILENAME     = 0x510;
    private const int GON_OBJECT_NAME       = 0x088;
    private const int PASSIVE_CHAR_OWNER    = 0x038;
    private const int PASSIVE_STACKS        = 0x05C;
    private const int CHAR_LAST_DAMAGED_REF = 0x4E0; // TacticsObject* inside Ref<TacticsObject> at +0x4D8

    // ── Original MinHook trampolines ─────────────────────────────────
    private static nint _receiveDamagePassivesOrig;
    private static nint _applyStatusOrig;
    private static nint _statusRemoveStacksOrig;
    private static nint _characterDieOrig;
    private static nint _characterPopCorpseOrig;
    private static nint _onSpawnCharacterOrig;
    private static nint _fightEndOrig;
    private static nint _characterOnBattleEndOrig;
    private static nint _levelWaveClearedOrig;
    private static nint _levelCatsDeadOrig;

    private static nint _housePassDayOrig;
    private static nint _houseSaveOrig;
    private static nint _houseLoadOrig;
    private static nint _adventurePlaceCatOrig;
    private static nint _adventureRemoveCatOrig;
    private static nint _adventureDepartOrig;
    private static nint _mapEnterNodeOrig;
    private static nint _shopBuyItemOrig;
    private static nint _levelUpSelectOptionOrig;
    private static nint _worldEventDoResultOrig;
    private static nint _saveOpenOrCreateOrig;
    private static nint _saveEndSaveOrig;
    private static nint _directorAddSceneOrig;
    private static nint _combatMenuShowOrig;
    private static nint _combatMenuHideOrig;
    private static nint _yesNoPromptOpenOrig;

    // ── Diagnostics & Native C# Observers ────────────────────────────
    private static bool _installed;
    private static readonly List<string> _installedNames = new();

    private static int _damageCount;
    private static int _applyStatusCount;
    private static int _removeStatusCount;
    private static int _dieCount;
    private static int _corpsePopCount;
    private static int _spawnCharCount;
    private static int _fightEndCount;
    private static int _metaEventCount;
    private static int _canceledCount;

    public static int InstalledCount => _installedNames.Count;
    public static IReadOnlyList<string> InstalledHooks => _installedNames;
    public static nint LastLevelPtr { get; private set; }
    public static string LastSceneName { get; private set; } = "";
    public static nint LastScenePtr { get; private set; }

    /// <summary>Fired after `Character::Die` executes (args: `charPtr`, `faction`).</summary>
    public static event Action<nint, int>? OnCharacterDied;

    /// <summary>Fired when `Level::game_ending_cleanup` (`FightEnd`) executes (args: `levelPtr`, `won`).</summary>
    public static event Action<nint, bool>? OnFightEnded;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        _installedNames.Clear();

        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== Phase5Hooks: installing combat & campaign EventBus hooks ===");

        // Combat hooks
        TryInstall("CharacterReceiveDamagePassives", GameResolver.CharacterReceiveDamagePassives,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, byte, void>)&ReceiveDamagePassivesDetour,
            out _receiveDamagePassivesOrig);
        TryInstall("ApplyStatus", GameResolver.ApplyStatus,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, nint, nint, nint, byte, byte, nint>)&ApplyStatusDetour,
            out _applyStatusOrig);
        TryInstall("StatusRemoveStacks", GameResolver.StatusRemoveStacks,
            (nint)(delegate* unmanaged[Cdecl]<nint, int, byte, void>)&StatusRemoveStacksDetour,
            out _statusRemoveStacksOrig);
        TryInstall("CharacterDie", GameResolver.CharacterDie,
            (nint)(delegate* unmanaged[Cdecl]<nint, byte, nint, byte, void>)&CharacterDieDetour,
            out _characterDieOrig);
        TryInstall("CharacterPopCorpse", GameResolver.CharacterPopCorpse,
            (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&CharacterPopCorpseDetour,
            out _characterPopCorpseOrig);
        TryInstall("CharacterOnSpawnCharacter", GameResolver.CharacterOnSpawnCharacter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnSpawnCharacterDetour,
            out _onSpawnCharacterOrig);
        TryInstall("LevelGameEndingCleanup", GameResolver.LevelGameEndingCleanup,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&FightEndDetour,
            out _fightEndOrig);
        TryInstall("CharacterOnBattleEnd", GameResolver.CharacterOnBattleEnd,
            (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&CharacterOnBattleEndDetour,
            out _characterOnBattleEndOrig);
        TryInstall("LevelWaveCleared", GameResolver.LevelWaveCleared,
            (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&LevelWaveClearedDetour,
            out _levelWaveClearedOrig);
        TryInstall("LevelCatsDead", GameResolver.LevelCatsDead,
            (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&LevelCatsDeadDetour,
            out _levelCatsDeadOrig);

        // Meta / Campaign hooks (HousePassDay, ShopBuyItem, AdventureBoxTryRemoveCat have short branches/RIP-rel in <14B -> strict MinHook)
        TryInstall("HousePassDay", GameResolver.HousePassDay,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&HousePassDayDetour,
            out _housePassDayOrig, chainSafe: false);
        TryInstall("HouseSave", GameResolver.HouseSave,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&HouseSaveDetour,
            out _houseSaveOrig);
        TryInstall("HouseLoad", GameResolver.HouseLoad,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&HouseLoadDetour,
            out _houseLoadOrig);
        TryInstall("AdventureBoxTryPlaceCat", GameResolver.AdventureBoxTryPlaceCat,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AdventurePlaceCatDetour,
            out _adventurePlaceCatOrig);
        TryInstall("AdventureBoxTryRemoveCat", GameResolver.AdventureBoxTryRemoveCat,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AdventureRemoveCatDetour,
            out _adventureRemoveCatOrig, chainSafe: false);
        TryInstall("AdventureBoxDepart", GameResolver.AdventureBoxDepart,
            (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&AdventureDepartDetour,
            out _adventureDepartOrig);
        TryInstall("MapEnterNode", GameResolver.MapEnterNode,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&MapEnterNodeDetour,
            out _mapEnterNodeOrig);
        TryInstall("ShopBuyItem", GameResolver.ShopBuyItem,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&ShopBuyItemDetour,
            out _shopBuyItemOrig, chainSafe: false);
        TryInstall("LevelUpSelectOption", GameResolver.LevelUpSelectOption,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&LevelUpSelectOptionDetour,
            out _levelUpSelectOptionOrig);
        TryInstall("WorldEventDoResult", GameResolver.WorldEventDoResult,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&WorldEventDoResultDetour,
            out _worldEventDoResultOrig);
        TryInstall("SaveOpenOrCreate", GameResolver.SaveOpenOrCreate,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&SaveOpenOrCreateDetour,
            out _saveOpenOrCreateOrig);
        TryInstall("SaveEndSave", GameResolver.SaveEndSave,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&SaveEndSaveDetour,
            out _saveEndSaveOrig);
        TryInstall("DirectorAddScene", GameResolver.DirectorAddScene,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&DirectorAddSceneDetour,
            out _directorAddSceneOrig);
        TryInstall("CombatMenuShow", GameResolver.CombatMenuShow,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&CombatMenuShowDetour,
            out _combatMenuShowOrig);
        TryInstall("CombatMenuHide", GameResolver.CombatMenuHide,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&CombatMenuHideDetour,
            out _combatMenuHideOrig);
        TryInstall("YesNoPromptOpen", GameResolver.YesNoPromptOpen,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void>)&YesNoPromptOpenDetour,
            out _yesNoPromptOpenOrig);

        ModTheMewCore.Log($"=== Phase5Hooks: {_installedNames.Count}/26 installed ===");
    }

    public static string GetHookSummary()
        => $"installed={_installedNames.Count}/26 dmg={_damageCount} status+={_applyStatusCount} status-={_removeStatusCount} " +
           $"die={_dieCount} pop={_corpsePopCount} spawn={_spawnCharCount} end={_fightEndCount} meta={_metaEventCount} canceled={_canceledCount}";

    public static (int installed, int damage, int applyStatus, int removeStatus, int die, int corpsePop, int spawn, int fightEnd, int meta, int canceled) GetCounts()
        => (_installedNames.Count, _damageCount, _applyStatusCount, _removeStatusCount, _dieCount, _corpsePopCount, _spawnCharCount, _fightEndCount, _metaEventCount, _canceledCount);

    private static void TryInstall(string key, nint targetAddr, nint detour, out nint original, bool chainSafe = true)
    {
        original = 0;
        if (targetAddr == 0)
        {
            ModTheMewCore.Log($"  [P5] {key,-30} not resolved — skipped");
            return;
        }
        try
        {
            string backend = "MinHook";
            if (chainSafe)
                Hooker.HookPreferChain(targetAddr, ModTheMewCore.GameBase, detour, 50, out original, out backend);
            else
                Hooker.Hook(targetAddr, detour, out original);
            _installedNames.Add(key);
            int rva = GameResolver.GetRva(key);
            ModTheMewCore.Log($"  [P5] {key,-30} hooked @ RVA 0x{rva:X} ({backend})");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [P5] {key,-30} hook FAILED: {ex.Message}");
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  COMBAT DETOURS
    // ══════════════════════════════════════════════════════════════════

    // 1. Character::receive_damage_passives(Character* this, DamageInstance& dmg, const CustomVec<Character*>* chain, bool isDirect)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ReceiveDamagePassivesDetour(nint thisChar, nint dmgPtr, nint chainVec, byte isDirect)
    {
        _damageCount++;
        bool hasPrimary = HasAnySubscribers("combat.receiveDamage");
        bool hasAlias = HasAnySubscribers("combat.receiveDamagePassives");
        bool hasDerived = HasAnySubscribers("combat.heal") || HasAnySubscribers("combat.crit") || HasAnySubscribers("combat.miss");

        if ((hasPrimary || hasAlias || hasDerived) && dmgPtr != 0 && ModTheMewCore.IsReadablePub(dmgPtr, DMG_MIN_READ))
        {
            nint srcTobj = *(nint*)(dmgPtr + DMG_SOURCE_TOBJ);
            nint srcChar = (srcTobj != 0 && ModTheMewCore.IsReadablePub(srcTobj + CoreCombatUtil.TOBJ_OWNER, 8))
                ? *(nint*)(srcTobj + CoreCombatUtil.TOBJ_OWNER)
                : 0;
            nint abilityPtr = *(nint*)(dmgPtr + DMG_ABILITY);

            byte f0 = *(byte*)(dmgPtr + DMG_FLAGS0);
            byte f1 = *(byte*)(dmgPtr + DMG_FLAGS1);
            byte f2 = *(byte*)(dmgPtr + DMG_FLAGS2);

            bool origMissed = (f0 & DMG_F0_MISSED) != 0;
            bool origBlocked = (f0 & DMG_F0_BLOCKED) != 0;
            bool origCrit = (f0 & DMG_F0_CRIT) != 0;
            bool origBackstab = (f0 & DMG_F0_BACKSTAB) != 0;
            bool origPiercing = (f1 & DMG_F1_PIERCING) != 0;
            bool origCantMiss = (f1 & DMG_F1_CANTMISS) != 0;
            bool isPreview = (f2 & DMG_F2_PREVIEW) != 0;
            bool origNonLethal = (f2 & DMG_F2_NONLETHAL) != 0;

            int origDamage = *(int*)(dmgPtr + DMG_AMOUNT);
            int origKnockback = *(int*)(dmgPtr + DMG_KNOCKBACK);
            int dmgType = *(int*)(dmgPtr + DMG_TYPE);
            ulong origElements = *(ulong*)(dmgPtr + DMG_ELEMENTS);

            string targetName = ReadCharName(thisChar);
            string sourceName = ReadCharName(srcChar);

            void Populate(Table ctx)
            {
                ctx["targetPtr"] = $"0x{thisChar:X}";
                ctx["targetName"] = targetName;
                ctx["target"] = targetName;
                ctx["sourcePtr"] = $"0x{srcChar:X}";
                ctx["sourceName"] = sourceName;
                ctx["source"] = sourceName;
                ctx["abilityPtr"] = $"0x{abilityPtr:X}";
                ctx["damage"] = origDamage;
                ctx["knockback"] = origKnockback;
                ctx["damageType"] = dmgType;
                ctx["isDirect"] = isDirect != 0;
                ctx["missed"] = origMissed;
                ctx["blocked"] = origBlocked;
                ctx["crit"] = origCrit;
                ctx["backstab"] = origBackstab;
                ctx["piercing"] = origPiercing;
                ctx["cantMiss"] = origCantMiss;
                ctx["nonLethal"] = origNonLethal;
                ctx["isPreview"] = isPreview;
                ctx["speculative"] = isPreview;
                ctx["allowPreviewMutation"] = false;
                ctx["elements"] = (double)origElements;
                ctx["elementsHex"] = $"{origElements:X16}";
            }

            Table? hookCtx = null;
            string evName = hasPrimary ? "combat.receiveDamage" : "combat.receiveDamagePassives";
            if (hasPrimary || hasAlias)
            {
                bool canceled = LuaEngine.DispatchHookPrefix(evName, Populate, out hookCtx);
                if (!canceled && hasPrimary && hasAlias)
                    canceled = LuaEngine.DispatchHookPrefix("combat.receiveDamagePassives", Populate, out _);

                if (canceled)
                {
                    _canceledCount++;
                    // Clean native block: mark DamageInstance blocked + 0 damage so original runs destructors/cleanup safely
                    *(byte*)(dmgPtr + DMG_FLAGS0) = (byte)(f0 | DMG_F0_BLOCKED);
                    *(int*)(dmgPtr + DMG_AMOUNT) = 0;
                    ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte, void>)_receiveDamagePassivesOrig)(thisChar, dmgPtr, chainVec, isDirect);
                    return;
                }

                // Write back mutations (skipping AI speculative preview evaluations unless mod set allowPreviewMutation=true)
                if (hookCtx != null && (!isPreview || TryGetBool(hookCtx, "allowPreviewMutation", out bool allowPrev) && allowPrev))
                {
                    ApplyDamageMutations(dmgPtr, hookCtx, origDamage, origKnockback, origElements,
                        origMissed, origBlocked, origCrit, origBackstab, origPiercing, origCantMiss, origNonLethal);
                }
            }

            ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte, void>)_receiveDamagePassivesOrig)(thisChar, dmgPtr, chainVec, isDirect);

            if (hookCtx != null)
                LuaEngine.DispatchHookPostfix(evName, hookCtx);

            if (hasDerived && !isPreview && ModTheMewCore.IsReadablePub(dmgPtr, DMG_MIN_READ))
            {
                byte postF0 = *(byte*)(dmgPtr + DMG_FLAGS0);
                int postDmg = *(int*)(dmgPtr + DMG_AMOUNT);
                if (postDmg < 0 && HasAnySubscribers("combat.heal"))
                {
                    LuaEngine.DispatchHookPostfixFresh("combat.heal", ctx =>
                    {
                        Populate(ctx);
                        ctx["amount"] = -postDmg;
                        ctx["damage"] = postDmg;
                    });
                }
                if ((postF0 & DMG_F0_CRIT) != 0 && HasAnySubscribers("combat.crit"))
                {
                    LuaEngine.DispatchHookPostfixFresh("combat.crit", ctx =>
                    {
                        Populate(ctx);
                        ctx["damage"] = postDmg;
                        ctx["crit"] = true;
                    });
                }
                if ((postF0 & DMG_F0_MISSED) != 0 && HasAnySubscribers("combat.miss"))
                {
                    LuaEngine.DispatchHookPostfixFresh("combat.miss", ctx =>
                    {
                        Populate(ctx);
                        ctx["damage"] = postDmg;
                        ctx["missed"] = true;
                    });
                }
            }
            return;
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte, void>)_receiveDamagePassivesOrig)(thisChar, dmgPtr, chainVec, isDirect);
    }

    private static void ApplyDamageMutations(
        nint dmgPtr,
        Table ctx,
        int origDamage,
        int origKnockback,
        ulong origElements,
        bool origMissed,
        bool origBlocked,
        bool origCrit,
        bool origBackstab,
        bool origPiercing,
        bool origCantMiss,
        bool origNonLethal)
    {
        try
        {
            if (TryGetInt(ctx, "damage", out int newDmg) && newDmg != origDamage)
                *(int*)(dmgPtr + DMG_AMOUNT) = newDmg;
            if (TryGetInt(ctx, "knockback", out int newKb) && newKb != origKnockback)
                *(int*)(dmgPtr + DMG_KNOCKBACK) = newKb;

            byte f0 = *(byte*)(dmgPtr + DMG_FLAGS0);
            byte newF0 = f0;
            if (TryGetBool(ctx, "missed", out bool m) && m != origMissed)
                newF0 = m ? (byte)(newF0 | DMG_F0_MISSED) : (byte)(newF0 & ~DMG_F0_MISSED);
            if (TryGetBool(ctx, "blocked", out bool bl) && bl != origBlocked)
                newF0 = bl ? (byte)(newF0 | DMG_F0_BLOCKED) : (byte)(newF0 & ~DMG_F0_BLOCKED);
            if (TryGetBool(ctx, "crit", out bool cr) && cr != origCrit)
                newF0 = cr ? (byte)(newF0 | DMG_F0_CRIT) : (byte)(newF0 & ~DMG_F0_CRIT);
            if (TryGetBool(ctx, "backstab", out bool bs) && bs != origBackstab)
                newF0 = bs ? (byte)(newF0 | DMG_F0_BACKSTAB) : (byte)(newF0 & ~DMG_F0_BACKSTAB);
            if (newF0 != f0)
                *(byte*)(dmgPtr + DMG_FLAGS0) = newF0;

            byte f1 = *(byte*)(dmgPtr + DMG_FLAGS1);
            byte newF1 = f1;
            if (TryGetBool(ctx, "piercing", out bool pi) && pi != origPiercing)
                newF1 = pi ? (byte)(newF1 | DMG_F1_PIERCING) : (byte)(newF1 & ~DMG_F1_PIERCING);
            if (TryGetBool(ctx, "cantMiss", out bool cm) && cm != origCantMiss)
                newF1 = cm ? (byte)(newF1 | DMG_F1_CANTMISS) : (byte)(newF1 & ~DMG_F1_CANTMISS);
            if (newF1 != f1)
                *(byte*)(dmgPtr + DMG_FLAGS1) = newF1;

            byte f2 = *(byte*)(dmgPtr + DMG_FLAGS2);
            if (TryGetBool(ctx, "nonLethal", out bool nl) && nl != origNonLethal)
                *(byte*)(dmgPtr + DMG_FLAGS2) = nl ? (byte)(f2 | DMG_F2_NONLETHAL) : (byte)(f2 & ~DMG_F2_NONLETHAL);

            DynValue elHex = ctx.Get("elementsHex");
            if (elHex.Type == DataType.String &&
                ulong.TryParse(elHex.String.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong parsedHex) &&
                parsedHex != origElements)
            {
                *(ulong*)(dmgPtr + DMG_ELEMENTS) = parsedHex;
            }
            else if (ctx.Get("elements").Type == DataType.Number)
            {
                ulong numEl = (ulong)ctx.Get("elements").Number;
                if (numEl != origElements)
                    *(ulong*)(dmgPtr + DMG_ELEMENTS) = numEl;
            }
        }
        catch { }
    }

    // 2. glaiel::Status* glaiel::apply_status(std::string name [by-val], Character* target, int32 stacks, const GonObject* data, Character* source, DamageInstance* dmg, bool flagA, bool flagB)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint ApplyStatusDetour(
        nint nameStdStr,
        nint targetChar,
        int stacks,
        nint gonData,
        nint sourceChar,
        nint dmgInst,
        byte flagA,
        byte flagB)
    {
        _applyStatusCount++;
        if (!HasAnySubscribers("combat.applyStatus"))
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, int, nint, nint, nint, byte, byte, nint>)_applyStatusOrig)(
                nameStdStr, targetChar, stacks, gonData, sourceChar, dmgInst, flagA, flagB);
        }

        string statusName = ModTheMewCore.SafeReadGStringPub(nameStdStr);
        string targetName = ReadCharName(targetChar);
        string sourceName = ReadCharName(sourceChar);
        int origStacks = stacks;

        bool canceled = LuaEngine.DispatchHookPrefix("combat.applyStatus", ctx =>
        {
            ctx["statusName"] = statusName;
            ctx["status"] = statusName;
            ctx["targetPtr"] = $"0x{targetChar:X}";
            ctx["targetName"] = targetName;
            ctx["target"] = targetName;
            ctx["stacks"] = origStacks;
            ctx["sourcePtr"] = $"0x{sourceChar:X}";
            ctx["sourceName"] = sourceName;
            ctx["source"] = sourceName;
            ctx["gonDataPtr"] = $"0x{gonData:X}";
            ctx["damageInstancePtr"] = $"0x{dmgInst:X}";
        }, out Table? hookCtx);

        if (canceled)
        {
            _canceledCount++;
            return 0;
        }

        if (hookCtx != null && TryGetInt(hookCtx, "stacks", out int mutStacks))
            stacks = mutStacks;

        nint resultStatus = ((delegate* unmanaged[Cdecl]<nint, nint, int, nint, nint, nint, byte, byte, nint>)_applyStatusOrig)(
            nameStdStr, targetChar, stacks, gonData, sourceChar, dmgInst, flagA, flagB);

        if (hookCtx != null)
        {
            hookCtx["resultStatusPtr"] = $"0x{resultStatus:X}";
            LuaEngine.DispatchHookPostfix("combat.applyStatus", hookCtx);
        }

        return resultStatus;
    }

    // 3. void glaiel::Status::RemoveStacks(Status* this, int32 stacks, bool removeIfZero)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void StatusRemoveStacksDetour(nint thisStatus, int stacks, byte removeIfZero)
    {
        _removeStatusCount++;
        if (!HasAnySubscribers("combat.removeStatus"))
        {
            ((delegate* unmanaged[Cdecl]<nint, int, byte, void>)_statusRemoveStacksOrig)(thisStatus, stacks, removeIfZero);
            return;
        }

        nint ownerChar = (thisStatus != 0 && ModTheMewCore.IsReadablePub(thisStatus + PASSIVE_CHAR_OWNER, 8))
            ? *(nint*)(thisStatus + PASSIVE_CHAR_OWNER)
            : 0;
        int curStacks = (thisStatus != 0 && ModTheMewCore.IsReadablePub(thisStatus + PASSIVE_STACKS, 4))
            ? *(int*)(thisStatus + PASSIVE_STACKS)
            : 0;
        string statusName = ReadRttiShortName(thisStatus);
        string targetName = ReadCharName(ownerChar);
        int origStacks = stacks;
        bool origRemoveZero = removeIfZero != 0;

        bool canceled = LuaEngine.DispatchHookPrefix("combat.removeStatus", ctx =>
        {
            ctx["statusPtr"] = $"0x{thisStatus:X}";
            ctx["statusName"] = statusName;
            ctx["status"] = statusName;
            ctx["targetPtr"] = $"0x{ownerChar:X}";
            ctx["targetName"] = targetName;
            ctx["target"] = targetName;
            ctx["stacks"] = origStacks;
            ctx["currentStacks"] = curStacks;
            ctx["removeIfZero"] = origRemoveZero;
        }, out Table? hookCtx);

        if (canceled)
        {
            _canceledCount++;
            return;
        }

        if (hookCtx != null)
        {
            if (TryGetInt(hookCtx, "stacks", out int mutStacks)) stacks = mutStacks;
            if (TryGetBool(hookCtx, "removeIfZero", out bool mutRem)) removeIfZero = (byte)(mutRem ? 1 : 0);
        }

        ((delegate* unmanaged[Cdecl]<nint, int, byte, void>)_statusRemoveStacksOrig)(thisStatus, stacks, removeIfZero);
        LuaEngine.DispatchHookPostfix("combat.removeStatus", hookCtx);
    }

    // 4. void glaiel::Character::Die(Character* this, bool fromDamage, const CustomVec<Character*>* killers, bool flag)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CharacterDieDetour(nint thisChar, byte fromDamage, nint killersVec, byte flag)
    {
        _dieCount++;
        int faction = CoreCombatUtil.GetFaction(thisChar);
        nint killerPtr = ExtractPrimaryKiller(thisChar, killersVec);

        Table? hookCtx = null;
        if (HasAnySubscribers("combat.characterDie"))
        {
            string name = ReadCharName(thisChar);
            string killerName = ReadCharName(killerPtr);

            bool canceled = LuaEngine.DispatchHookPrefix("combat.characterDie", ctx =>
            {
                ctx["charPtr"] = $"0x{thisChar:X}";
                ctx["name"] = name;
                ctx["actor"] = name;
                ctx["faction"] = faction;
                ctx["fromDamage"] = fromDamage != 0;
                ctx["killerPtr"] = $"0x{killerPtr:X}";
                ctx["killerName"] = killerName;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                // Keep character state consistent when death is vetoed by a prefix hook
                if (thisChar != 0 && ModTheMewCore.IsReadablePub(thisChar + CombatHooks.CHAR_IS_DEAD, 2))
                {
                    int curHp = *(int*)(thisChar + CombatHooks.CHAR_HP);
                    int reviveHp = (hookCtx != null && TryGetInt(hookCtx, "reviveHp", out int rhp) && rhp > 0) ? rhp : Math.Max(1, curHp);
                    *(int*)(thisChar + CombatHooks.CHAR_HP) = reviveHp;
                    *(byte*)(thisChar + CombatHooks.CHAR_IS_DEAD) = 0;
                }
                return;
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, byte, nint, byte, void>)_characterDieOrig)(thisChar, fromDamage, killersVec, flag);

        try { OnCharacterDied?.Invoke(thisChar, faction); }
        catch (Exception ex) { ModTheMewCore.Log($"[Phase5Hooks] OnCharacterDied subscriber error: {ex.Message}"); }

        LuaEngine.DispatchHookPostfix("combat.characterDie", hookCtx);
    }

    // 5. void glaiel::Character::PopCorpse(Character* this, bool playEffects)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CharacterPopCorpseDetour(nint thisChar, byte playEffects)
    {
        _corpsePopCount++;
        if (!HasAnySubscribers("combat.corpsePop"))
        {
            ((delegate* unmanaged[Cdecl]<nint, byte, void>)_characterPopCorpseOrig)(thisChar, playEffects);
            return;
        }

        string name = ReadCharName(thisChar);
        int faction = CoreCombatUtil.GetFaction(thisChar);
        bool origFx = playEffects != 0;

        bool canceled = LuaEngine.DispatchHookPrefix("combat.corpsePop", ctx =>
        {
            ctx["charPtr"] = $"0x{thisChar:X}";
            ctx["name"] = name;
            ctx["actor"] = name;
            ctx["faction"] = faction;
            ctx["playEffects"] = origFx;
        }, out Table? hookCtx);

        if (canceled)
        {
            _canceledCount++;
            return;
        }

        if (hookCtx != null && TryGetBool(hookCtx, "playEffects", out bool mutFx))
            playEffects = (byte)(mutFx ? 1 : 0);

        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_characterPopCorpseOrig)(thisChar, playEffects);
        LuaEngine.DispatchHookPostfix("combat.corpsePop", hookCtx);
    }

    // 6. void glaiel::Character::OnSpawnCharacter(Character* spawner, Character* spawned, Ability* sourceAbility)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSpawnCharacterDetour(nint spawnerChar, nint spawnedChar, nint sourceAbility)
    {
        _spawnCharCount++;
        if (spawnedChar != 0)
            CombatHooks.RegisterLiveCharacter(spawnedChar);

        Table? hookCtx = null;
        if (HasAnySubscribers("combat.spawnCharacter"))
        {
            string spawnerName = ReadCharName(spawnerChar);
            string spawnedName = ReadCharName(spawnedChar);
            int faction = CoreCombatUtil.GetFaction(spawnedChar);
            string abilGon = CoreCombatUtil.ReadAbilityGonName(sourceAbility);

            bool canceled = LuaEngine.DispatchHookPrefix("combat.spawnCharacter", ctx =>
            {
                ctx["spawnerPtr"] = $"0x{spawnerChar:X}";
                ctx["spawnerName"] = spawnerName;
                ctx["spawnedPtr"] = $"0x{spawnedChar:X}";
                ctx["charPtr"] = $"0x{spawnedChar:X}";
                ctx["spawnedName"] = spawnedName;
                ctx["name"] = spawnedName;
                ctx["faction"] = faction;
                ctx["abilityPtr"] = $"0x{sourceAbility:X}";
                ctx["abilityGonName"] = abilGon;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return;
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, nint, void>)_onSpawnCharacterOrig)(spawnerChar, spawnedChar, sourceAbility);
        LuaEngine.DispatchHookPostfix("combat.spawnCharacter", hookCtx);
    }

    // 7. void glaiel::Level::game_ending_cleanup(Level* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void FightEndDetour(nint thisLevel)
    {
        _fightEndCount++;
        LastLevelPtr = thisLevel;

        int offWon = GameOffsets.LevelWon;
        int offLost = GameOffsets.LevelLost;
        int offFilename = GameOffsets.LevelFilename;
        bool won = thisLevel != 0 && ModTheMewCore.IsReadablePub(thisLevel + offWon, 4) && *(byte*)(thisLevel + offWon) != 0;
        bool lost = thisLevel != 0 && ModTheMewCore.IsReadablePub(thisLevel + offLost, 2) && *(byte*)(thisLevel + offLost) != 0;
        string levelFile = thisLevel != 0 ? ModTheMewCore.SafeReadGStringPub(thisLevel + offFilename) : "";

        Table? hookCtx = null;
        if (HasAnySubscribers("combat.fightEnd"))
        {
            LuaEngine.DispatchHookPrefix("combat.fightEnd", ctx =>
            {
                ctx["levelPtr"] = $"0x{thisLevel:X}";
                ctx["won"] = won;
                ctx["lost"] = lost;
                ctx["levelFile"] = levelFile;
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, void>)_fightEndOrig)(thisLevel);

        try { OnFightEnded?.Invoke(thisLevel, won); }
        catch (Exception ex) { ModTheMewCore.Log($"[Phase5Hooks] OnFightEnded subscriber error: {ex.Message}"); }

        LuaEngine.DispatchHookPostfix("combat.fightEnd", hookCtx);
    }

    // 7b. void glaiel::Character::OnBattleEnd(Character* this, bool won)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CharacterOnBattleEndDetour(nint thisChar, byte won)
    {
        _fightEndCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("combat.battleEnd"))
        {
            string charName = ReadCharName(thisChar);
            int faction = CoreCombatUtil.GetFaction(thisChar);
            bool origWon = won != 0;

            LuaEngine.DispatchHookPrefix("combat.battleEnd", ctx =>
            {
                ctx["character"] = $"0x{thisChar:X}";
                ctx["charPtr"] = $"0x{thisChar:X}";
                ctx["characterName"] = charName;
                ctx["name"] = charName;
                ctx["faction"] = faction;
                ctx["won"] = origWon;
            }, out hookCtx);

            if (hookCtx != null && TryGetBool(hookCtx, "won", out bool mutWon))
                won = (byte)(mutWon ? 1 : 0);
        }

        // Always execute original so per-character end-of-battle cleanup runs cleanly
        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_characterOnBattleEndOrig)(thisChar, won);
        LuaEngine.DispatchHookPostfix("combat.battleEnd", hookCtx);
    }

    // 7c. bool glaiel::Level::wave_cleared(Level* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte LevelWaveClearedDetour(nint thisLevel)
    {
        if (thisLevel != 0) LastLevelPtr = thisLevel;
        if (!HasAnySubscribers("combat.waveCleared"))
            return ((delegate* unmanaged[Cdecl]<nint, byte>)_levelWaveClearedOrig)(thisLevel);

        bool canceled = LuaEngine.DispatchHookPrefix("combat.waveCleared", ctx =>
        {
            ctx["levelPtr"] = $"0x{thisLevel:X}";
        }, out Table? hookCtx);

        byte result;
        if (canceled)
        {
            _canceledCount++;
            bool preVal = hookCtx != null && TryGetBool(hookCtx, "cleared", out bool cv) && cv;
            result = (byte)(preVal ? 1 : 0);
            if (hookCtx != null)
            {
                hookCtx["cleared"] = preVal;
                LuaEngine.DispatchHookPostfix("combat.waveCleared", hookCtx);
                if (TryGetBool(hookCtx, "cleared", out bool postCanceled))
                    result = (byte)(postCanceled ? 1 : 0);
            }
            return result;
        }

        result = ((delegate* unmanaged[Cdecl]<nint, byte>)_levelWaveClearedOrig)(thisLevel);
        if (hookCtx != null)
        {
            if (TryGetBool(hookCtx, "cleared", out bool preOverride))
                result = (byte)(preOverride ? 1 : 0);
            else
                hookCtx["cleared"] = result != 0;

            LuaEngine.DispatchHookPostfix("combat.waveCleared", hookCtx);
            if (TryGetBool(hookCtx, "cleared", out bool postOverride))
                result = (byte)(postOverride ? 1 : 0);
        }
        return result;
    }

    // 7d. bool glaiel::Level::cats_dead(Level* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte LevelCatsDeadDetour(nint thisLevel)
    {
        if (thisLevel != 0) LastLevelPtr = thisLevel;
        if (!HasAnySubscribers("combat.catsDead"))
            return ((delegate* unmanaged[Cdecl]<nint, byte>)_levelCatsDeadOrig)(thisLevel);

        bool canceled = LuaEngine.DispatchHookPrefix("combat.catsDead", ctx =>
        {
            ctx["levelPtr"] = $"0x{thisLevel:X}";
        }, out Table? hookCtx);

        byte result;
        if (canceled)
        {
            _canceledCount++;
            bool preVal = hookCtx != null && TryGetBool(hookCtx, "allDead", out bool dv) && dv;
            result = (byte)(preVal ? 1 : 0);
            if (hookCtx != null)
            {
                hookCtx["allDead"] = preVal;
                LuaEngine.DispatchHookPostfix("combat.catsDead", hookCtx);
                if (TryGetBool(hookCtx, "allDead", out bool postCanceled))
                    result = (byte)(postCanceled ? 1 : 0);
            }
            return result;
        }

        result = ((delegate* unmanaged[Cdecl]<nint, byte>)_levelCatsDeadOrig)(thisLevel);
        if (hookCtx != null)
        {
            if (TryGetBool(hookCtx, "allDead", out bool preOverride))
                result = (byte)(preOverride ? 1 : 0);
            else
                hookCtx["allDead"] = result != 0;

            LuaEngine.DispatchHookPostfix("combat.catsDead", hookCtx);
            if (TryGetBool(hookCtx, "allDead", out bool postOverride))
                result = (byte)(postOverride ? 1 : 0);
        }
        return result;
    }

    // ══════════════════════════════════════════════════════════════════
    //  META / CAMPAIGN DETOURS
    // ══════════════════════════════════════════════════════════════════

    // 8. void glaiel::House::PassDay(House* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void HousePassDayDetour(nint thisHouse)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("house.passDay"))
        {
            bool alreadyPassing = thisHouse != 0 &&
                ModTheMewCore.IsReadablePub(thisHouse + HOUSE_PASSING_DAY, 1) &&
                *(byte*)(thisHouse + HOUSE_PASSING_DAY) != 0;

            bool canceled = LuaEngine.DispatchHookPrefix("house.passDay", ctx =>
            {
                ctx["housePtr"] = $"0x{thisHouse:X}";
                ctx["currentDay"] = LiveGameState.CurrentDay;
                ctx["alreadyPassing"] = alreadyPassing;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return;
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, void>)_housePassDayOrig)(thisHouse);
        LuaEngine.DispatchHookPostfix("house.passDay", hookCtx);
    }

    // 8b. void glaiel::House::Save(House* this, MewSaveFile& save)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void HouseSaveDetour(nint thisHouse, nint saveFile)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("house.save"))
        {
            LuaEngine.DispatchHookPrefix("house.save", ctx =>
            {
                ctx["housePtr"] = $"0x{thisHouse:X}";
                ctx["savePtr"] = $"0x{saveFile:X}";
                ctx["currentDay"] = LiveGameState.CurrentDay;
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_houseSaveOrig)(thisHouse, saveFile);
        LuaEngine.DispatchHookPostfix("house.save", hookCtx);
    }

    // 8c. void glaiel::House::Load(House* this, MewSaveFile& save)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void HouseLoadDetour(nint thisHouse, nint saveFile)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("house.load"))
        {
            LuaEngine.DispatchHookPrefix("house.load", ctx =>
            {
                ctx["housePtr"] = $"0x{thisHouse:X}";
                ctx["savePtr"] = $"0x{saveFile:X}";
                ctx["currentDay"] = LiveGameState.CurrentDay;
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_houseLoadOrig)(thisHouse, saveFile);
        LuaEngine.DispatchHookPostfix("house.load", hookCtx);
    }

    // 9. bool glaiel::ButchBox::try_place_cat(ButchBox* this, HouseCat* cat)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte AdventurePlaceCatDetour(nint thisBox, nint houseCat)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("adventureBox.placeCat"))
        {
            int slots = (thisBox != 0 && ModTheMewCore.IsReadablePub(thisBox + BUTCHBOX_SLOT_COUNT, 4))
                ? *(int*)(thisBox + BUTCHBOX_SLOT_COUNT)
                : 0;

            bool canceled = LuaEngine.DispatchHookPrefix("adventureBox.placeCat", ctx =>
            {
                ctx["boxPtr"] = $"0x{thisBox:X}";
                ctx["houseCatPtr"] = $"0x{houseCat:X}";
                ctx["slotCount"] = slots;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return 0;
            }
        }

        byte ok = ((delegate* unmanaged[Cdecl]<nint, nint, byte>)_adventurePlaceCatOrig)(thisBox, houseCat);
        if (hookCtx != null)
        {
            hookCtx["placed"] = ok != 0;
            LuaEngine.DispatchHookPostfix("adventureBox.placeCat", hookCtx);
        }
        return ok;
    }

    // 9b. bool glaiel::ButchBox::try_remove_cat(ButchBox* this, HouseCat* cat)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte AdventureRemoveCatDetour(nint thisBox, nint houseCat)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("adventure.removeCat"))
        {
            int slots = (thisBox != 0 && ModTheMewCore.IsReadablePub(thisBox + BUTCHBOX_SLOT_COUNT, 4))
                ? *(int*)(thisBox + BUTCHBOX_SLOT_COUNT)
                : 0;

            bool canceled = LuaEngine.DispatchHookPrefix("adventure.removeCat", ctx =>
            {
                ctx["boxPtr"] = $"0x{thisBox:X}";
                ctx["houseCatPtr"] = $"0x{houseCat:X}";
                ctx["slotCount"] = slots;
                ctx["removed"] = false;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return 0;
            }
        }

        byte ok = ((delegate* unmanaged[Cdecl]<nint, nint, byte>)_adventureRemoveCatOrig)(thisBox, houseCat);
        if (hookCtx != null)
        {
            hookCtx["removed"] = ok != 0;
            LuaEngine.DispatchHookPostfix("adventure.removeCat", hookCtx);
        }
        return ok;
    }

    // 10. bool glaiel::ButchBox::depart(ButchBox* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte AdventureDepartDetour(nint thisBox)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("adventureBox.depart"))
        {
            int partyCount = (thisBox != 0 && ModTheMewCore.IsReadablePub(thisBox + BUTCHBOX_SLOT_COUNT, 4))
                ? *(int*)(thisBox + BUTCHBOX_SLOT_COUNT)
                : 0;

            bool canceled = LuaEngine.DispatchHookPrefix("adventureBox.depart", ctx =>
            {
                ctx["boxPtr"] = $"0x{thisBox:X}";
                ctx["partyCount"] = partyCount;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return 0;
            }
        }

        byte ok = ((delegate* unmanaged[Cdecl]<nint, byte>)_adventureDepartOrig)(thisBox);
        if (hookCtx != null)
        {
            hookCtx["departed"] = ok != 0;
            LuaEngine.DispatchHookPostfix("adventureBox.depart", hookCtx);
        }
        return ok;
    }

    // 11. void glaiel::MapScreen::EnterNode(MapScreen* this, MapNode* node)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MapEnterNodeDetour(nint thisMapScreen, nint mapNode)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("map.enterNode"))
        {
            string mapFile = thisMapScreen != 0 ? ModTheMewCore.SafeReadGStringPub(thisMapScreen + MAPSCREEN_FILENAME) : "";
            string nodeGroup = mapNode != 0 ? ModTheMewCore.SafeReadGStringPub(mapNode + MAPNODE_GROUP) : "";
            string nodeName = mapNode != 0 ? ModTheMewCore.SafeReadGStringPub(mapNode + MAPNODE_NAME) : "";
            int offIdx = GameOffsets.MapNodeIndex;
            int offType = GameOffsets.MapNodeType;
            int nodeIndex = (mapNode != 0 && ModTheMewCore.IsReadablePub(mapNode + offIdx, 4))
                ? *(int*)(mapNode + offIdx) : -1;
            int nodeType = (mapNode != 0 && ModTheMewCore.IsReadablePub(mapNode + offType, 4))
                ? *(int*)(mapNode + offType) : -1;

            bool canceled = LuaEngine.DispatchHookPrefix("map.enterNode", ctx =>
            {
                ctx["mapScreenPtr"] = $"0x{thisMapScreen:X}";
                ctx["nodePtr"] = $"0x{mapNode:X}";
                ctx["mapFile"] = mapFile;
                ctx["nodeGroup"] = nodeGroup;
                ctx["nodeName"] = nodeName;
                ctx["nodeIndex"] = nodeIndex;
                ctx["nodeType"] = nodeType;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return;
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_mapEnterNodeOrig)(thisMapScreen, mapNode);
        LuaEngine.DispatchHookPostfix("map.enterNode", hookCtx);
    }

    // 12. void glaiel::Shop::BuyItem(Shop* this, ShopItem& item)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ShopBuyItemDetour(nint thisShop, nint shopItem)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        int origCost = 0;
        bool hasCost = shopItem != 0 && ModTheMewCore.IsReadablePub(shopItem, 16);

        if (HasAnySubscribers("shop.buyItem"))
        {
            bool isHouseShop = thisShop != 0 &&
                ModTheMewCore.IsReadablePub(thisShop + SHOP_IS_HOUSE, 1) &&
                *(byte*)(thisShop + SHOP_IS_HOUSE) != 0;
            int itemType = hasCost ? *(int*)(shopItem + SHOPITEM_TYPE) : 0;
            int itemIndex = hasCost ? *(int*)(shopItem + SHOPITEM_INDEX) : -1;
            origCost = hasCost ? *(int*)(shopItem + SHOPITEM_COST) : 0;
            string itemId = shopItem != 0 ? ModTheMewCore.SafeReadGStringPub(shopItem + SHOPITEM_DATA_STR) : "";

            bool canceled = LuaEngine.DispatchHookPrefix("shop.buyItem", ctx =>
            {
                ctx["shopPtr"] = $"0x{thisShop:X}";
                ctx["shopItemPtr"] = $"0x{shopItem:X}";
                ctx["isHouseShop"] = isHouseShop;
                ctx["itemType"] = itemType;
                ctx["itemIndex"] = itemIndex;
                ctx["cost"] = origCost;
                ctx["itemId"] = itemId;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return;
            }

            if (hasCost && hookCtx != null && TryGetInt(hookCtx, "cost", out int mutCost) && mutCost != origCost)
                *(int*)(shopItem + SHOPITEM_COST) = mutCost;
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_shopBuyItemOrig)(thisShop, shopItem);
        LuaEngine.DispatchHookPostfix("shop.buyItem", hookCtx);
    }

    // 13. void glaiel::LevelUpScreen::select_option(LevelUpScreen* this, LevelUpOption option [by-val 0xF0B])
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LevelUpSelectOptionDetour(nint thisScreen, nint optionPtr)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("levelUp.selectOption"))
        {
            nint catData = (thisScreen != 0 && ModTheMewCore.IsReadablePub(thisScreen + LEVELUP_CATDATA, 8))
                ? *(nint*)(thisScreen + LEVELUP_CATDATA) : 0;
            string catName = (catData != 0 && ModTheMewCore.IsReadablePub(catData + LiveGameState.PCHAR_NAME, 32))
                ? ReadSafeWString(catData + LiveGameState.PCHAR_NAME) : "";
            int rerolls = (thisScreen != 0 && ModTheMewCore.IsReadablePub(thisScreen + LEVELUP_REROLLS, 4))
                ? *(int*)(thisScreen + LEVELUP_REROLLS) : 0;
            int optKind = (optionPtr != 0 && ModTheMewCore.IsReadablePub(optionPtr + LEVELUP_OPT_KIND, 4))
                ? *(int*)(optionPtr + LEVELUP_OPT_KIND) : -1;
            string optId = optionPtr != 0 ? ModTheMewCore.SafeReadGStringPub(optionPtr + LEVELUP_OPT_DATA_STR) : "";
            int optInt = (optionPtr != 0 && ModTheMewCore.IsReadablePub(optionPtr + LEVELUP_OPT_DATA_INT, 4))
                ? *(int*)(optionPtr + LEVELUP_OPT_DATA_INT) : 0;

            bool canceled = LuaEngine.DispatchHookPrefix("levelUp.selectOption", ctx =>
            {
                ctx["screenPtr"] = $"0x{thisScreen:X}";
                ctx["optionPtr"] = $"0x{optionPtr:X}";
                ctx["catDataPtr"] = $"0x{catData:X}";
                ctx["catName"] = catName;
                ctx["rerolls"] = rerolls;
                ctx["optionKind"] = optKind;
                ctx["optionId"] = optId;
                ctx["optionInt"] = optInt;
            }, out hookCtx);

            if (canceled)
            {
                _canceledCount++;
                return;
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_levelUpSelectOptionOrig)(thisScreen, optionPtr);
        LuaEngine.DispatchHookPostfix("levelUp.selectOption", hookCtx);
    }

    // 14. void glaiel::WorldEvent::do_result(WorldEvent* this, const GonObject& resultNode)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void WorldEventDoResultDetour(nint thisEvent, nint resultGonNode)
    {
        _metaEventCount++;
        bool hasPrimary = HasAnySubscribers("worldEvent.doResult");
        bool hasAlias = HasAnySubscribers("worldEvent.chooseOption");

        Table? hookCtx = null;
        string evName = hasPrimary ? "worldEvent.doResult" : "worldEvent.chooseOption";

        if (hasPrimary || hasAlias)
        {
            string eventId = thisEvent != 0 ? ModTheMewCore.SafeReadGStringPub(thisEvent + WORLDEVENT_ID) : "";
            string resultName = resultGonNode != 0 ? ModTheMewCore.SafeReadGStringPub(resultGonNode + GON_OBJECT_NAME) : "";
            nint choicePtr = (thisEvent != 0 && ModTheMewCore.IsReadablePub(thisEvent + WORLDEVENT_CHOICE_PTR, 8))
                ? *(nint*)(thisEvent + WORLDEVENT_CHOICE_PTR) : 0;
            string choiceKey = choicePtr != 0 ? ModTheMewCore.SafeReadGStringPub(choicePtr) : "";

            void Populate(Table ctx)
            {
                ctx["worldEventPtr"] = $"0x{thisEvent:X}";
                ctx["resultGonPtr"] = $"0x{resultGonNode:X}";
                ctx["eventId"] = eventId;
                ctx["resultName"] = resultName;
                ctx["choiceKey"] = choiceKey;
            }

            bool canceled = LuaEngine.DispatchHookPrefix(evName, Populate, out hookCtx);
            if (!canceled && hasPrimary && hasAlias)
                canceled = LuaEngine.DispatchHookPrefix("worldEvent.chooseOption", Populate, out _);

            if (canceled)
            {
                _canceledCount++;
                return;
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_worldEventDoResultOrig)(thisEvent, resultGonNode);
        LuaEngine.DispatchHookPostfix(evName, hookCtx);
    }

    // 15. void glaiel::MewSaveFile::EndSave(MewSaveFile* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void SaveEndSaveDetour(nint thisSaveFile)
    {
        _metaEventCount++;
        string filename = thisSaveFile != 0 ? ModTheMewCore.SafeReadGStringPub(thisSaveFile + SAVEFILE_FILENAME) : "";

        if (HasAnySubscribers("save.beforeSave"))
        {
            LuaEngine.DispatchHookPrefix("save.beforeSave", ctx =>
            {
                ctx["saveFilePtr"] = $"0x{thisSaveFile:X}";
                ctx["filename"] = filename;
                ctx["currentDay"] = LiveGameState.CurrentDay;
            }, out Table? beforeCtx);
            LuaEngine.DispatchHookPostfix("save.beforeSave", beforeCtx);
        }

        Table? afterCtx = null;
        if (HasAnySubscribers("save.afterSave"))
        {
            LuaEngine.DispatchHookPrefix("save.afterSave", ctx =>
            {
                ctx["saveFilePtr"] = $"0x{thisSaveFile:X}";
                ctx["filename"] = filename;
                ctx["currentDay"] = LiveGameState.CurrentDay;
            }, out afterCtx);
        }

        // Always execute original EndSave so SQLite transactions commit cleanly
        ((delegate* unmanaged[Cdecl]<nint, void>)_saveEndSaveOrig)(thisSaveFile);
        LuaEngine.DispatchHookPostfix("save.afterSave", afterCtx);
    }

    // 16. glaiel::Scene* glaiel::Director::AddScene(Director* this, std::string sceneName [by-val])
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint DirectorAddSceneDetour(nint thisDirector, nint sceneNameStdStr)
    {
        _metaEventCount++;
        // Must read by-value std::string BEFORE original() destroys it
        string sceneName = ModTheMewCore.SafeReadGStringPub(sceneNameStdStr);
        if (!string.IsNullOrEmpty(sceneName))
            LastSceneName = sceneName;

        Table? hookCtx = null;
        if (HasAnySubscribers("ui.sceneChanged"))
        {
            LuaEngine.DispatchHookPrefix("ui.sceneChanged", ctx =>
            {
                ctx["directorPtr"] = $"0x{thisDirector:X}";
                ctx["sceneName"] = sceneName;
                ctx["scenePtr"] = "0x0";
            }, out hookCtx);
        }

        // Always execute original AddScene so callers receive a valid non-null Scene*
        nint scenePtr = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_directorAddSceneOrig)(thisDirector, sceneNameStdStr);
        LastScenePtr = scenePtr;

        if (hookCtx != null)
        {
            hookCtx["scenePtr"] = $"0x{scenePtr:X}";
            LuaEngine.DispatchHookPostfix("ui.sceneChanged", hookCtx);
        }

        return scenePtr;
    }

    // 17. void glaiel::MewSaveFile::open_or_create(MewSaveFile* this, std::string filename [by-val, callee-destroyed])
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void SaveOpenOrCreateDetour(nint thisSaveFile, nint filenameStdStr)
    {
        _metaEventCount++;
        // CRITICAL MSVC x64 ABI: read by-val std::string BEFORE original destroys it, and ALWAYS call original.
        string filename = ReadSafeUtf8StdString(filenameStdStr);

        Table? hookCtx = null;
        if (HasAnySubscribers("save.open"))
        {
            LuaEngine.DispatchHookPrefix("save.open", ctx =>
            {
                ctx["savePtr"] = $"0x{thisSaveFile:X}";
                ctx["filename"] = filename;
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_saveOpenOrCreateOrig)(thisSaveFile, filenameStdStr);
        LuaEngine.DispatchHookPostfix("save.open", hookCtx);
    }

    // 18. void glaiel::CombatMenu::show(CombatMenu* this, std::vector<Option> opts [by-val], Character* chr)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CombatMenuShowDetour(nint thisMenu, nint optsVec, nint charPtr)
    {
        _metaEventCount++;
        // CRITICAL MSVC x64 ABI: read fields BEFORE original destroys by-val std::vector<Option>, and ALWAYS call original.
        Table? hookCtx = null;
        if (HasAnySubscribers("ui.combatMenuShow"))
        {
            string charName = ReadCharName(charPtr);
            LuaEngine.DispatchHookPrefix("ui.combatMenuShow", ctx =>
            {
                ctx["menuPtr"] = $"0x{thisMenu:X}";
                ctx["character"] = $"0x{charPtr:X}";
                ctx["charPtr"] = $"0x{charPtr:X}";
                ctx["characterName"] = charName;
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, nint, void>)_combatMenuShowOrig)(thisMenu, optsVec, charPtr);
        LuaEngine.DispatchHookPostfix("ui.combatMenuShow", hookCtx);
    }

    // 19. void glaiel::CombatMenu::hide(CombatMenu* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CombatMenuHideDetour(nint thisMenu)
    {
        _metaEventCount++;
        Table? hookCtx = null;
        if (HasAnySubscribers("ui.combatMenuHide"))
        {
            LuaEngine.DispatchHookPrefix("ui.combatMenuHide", ctx =>
            {
                ctx["menuPtr"] = $"0x{thisMenu:X}";
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, void>)_combatMenuHideOrig)(thisMenu);
        LuaEngine.DispatchHookPostfix("ui.combatMenuHide", hookCtx);
    }

    // 20. void glaiel::YesNoPrompt::Open(std::string promptKey [by-val], std::function onYes [by-val], std::function onNo [by-val], Scene* parent)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void YesNoPromptOpenDetour(nint promptKeyStdStr, nint onYesFn, nint onNoFn, nint parentScene)
    {
        _metaEventCount++;
        // CRITICAL MSVC x64 ABI: read by-val std::string BEFORE original destroys it, and ALWAYS call original
        // so the callee cleanly destroys promptKey, onYes, and onNo.
        string promptKey = ReadSafeUtf8StdString(promptKeyStdStr);

        Table? hookCtx = null;
        if (HasAnySubscribers("ui.yesNoPrompt"))
        {
            LuaEngine.DispatchHookPrefix("ui.yesNoPrompt", ctx =>
            {
                ctx["promptKey"] = promptKey;
                ctx["scenePtr"] = $"0x{parentScene:X}";
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void>)_yesNoPromptOpenOrig)(promptKeyStdStr, onYesFn, onNoFn, parentScene);
        LuaEngine.DispatchHookPostfix("ui.yesNoPrompt", hookCtx);
    }

    // ══════════════════════════════════════════════════════════════════
    //  SAFE MEMORY & LUA CONTEXT HELPERS
    // ══════════════════════════════════════════════════════════════════

    private static bool HasAnySubscribers(string eventName)
        => EventBus.HasSubscribers(eventName, postfix: false) || EventBus.HasSubscribers(eventName, postfix: true);

    private static string ReadCharName(nint charPtr)
    {
        if (charPtr == 0) return "";
        if (ModTheMewCore.IsReadablePub(charPtr + CombatHooks.CHAR_NAME, 32))
        {
            string w = ReadSafeWString(charPtr + CombatHooks.CHAR_NAME);
            if (!string.IsNullOrEmpty(w)) return w;
        }
        return ModTheMewCore.SafeReadGStringPub(charPtr + CombatHooks.CHAR_INTERNAL_NAME);
    }

    private static string ReadSafeWString(nint addr)
    {
        if (!ModTheMewCore.IsReadablePub(addr, 32)) return "";
        long len = *(long*)(addr + 16);
        long cap = *(long*)(addr + 24);
        if (len <= 0 || len > 128 || cap < len) return "";

        char* data;
        if (cap <= 7)
        {
            data = (char*)addr;
        }
        else
        {
            nint heapPtr = *(nint*)addr;
            if (!ModTheMewCore.IsReadablePub(heapPtr, (int)len * 2)) return "";
            data = (char*)heapPtr;
        }
        return new string(data, 0, (int)len);
    }

    private static string ReadSafeUtf8StdString(nint addr, int maxLen = 512)
    {
        if (addr == 0 || !ModTheMewCore.IsReadablePub(addr, 32)) return "";
        long len = *(long*)(addr + 16);
        long cap = *(long*)(addr + 24);
        if (len <= 0 || len > maxLen || cap < len) return "";

        byte* data;
        if (cap <= 15)
        {
            data = (byte*)addr;
        }
        else
        {
            nint heapPtr = *(nint*)addr;
            if (heapPtr == 0 || !ModTheMewCore.IsReadablePub(heapPtr, (int)len)) return "";
            data = (byte*)heapPtr;
        }
        return Encoding.UTF8.GetString(data, (int)len);
    }

    private static nint ExtractPrimaryKiller(nint dyingChar, nint killersVec)
    {
        // 1. Primary: killers CustomVectorInterface<Character*, TemporaryPodBuffer<8>>* (+0x04 count, +0x08 Character**)
        if (killersVec != 0 && ModTheMewCore.IsReadablePub(killersVec, 16))
        {
            int count = *(int*)(killersVec + 4);
            nint data = *(nint*)(killersVec + 8);
            if (count > 0 && count <= 64 && data != 0 && ModTheMewCore.IsReadablePub(data, 8))
            {
                nint first = *(nint*)data;
                if (first != 0) return first;
            }
        }

        // 2. Fallback: Character.last_damaged_by Ref<TacticsObject> (+0x4E0 TacticsObject* -> +0x98 Character*)
        if (dyingChar != 0 && ModTheMewCore.IsReadablePub(dyingChar + CHAR_LAST_DAMAGED_REF, 8))
        {
            nint tobj = *(nint*)(dyingChar + CHAR_LAST_DAMAGED_REF);
            if (tobj != 0 && ModTheMewCore.IsReadablePub(tobj + CoreCombatUtil.TOBJ_OWNER, 8))
                return *(nint*)(tobj + CoreCombatUtil.TOBJ_OWNER);
        }

        return 0;
    }

    private static string ReadRttiShortName(nint objPtr)
    {
        if (objPtr == 0 || !ModTheMewCore.IsReadablePub(objPtr, 8)) return "";
        nint vtable = *(nint*)objPtr;
        if (vtable == 0 || !ModTheMewCore.IsReadablePub(vtable - 8, 16)) return "";
        nint col = *(nint*)(vtable - 8);
        if (col == 0 || !ModTheMewCore.IsReadablePub(col, 24)) return "";
        if (*(uint*)col != 1) return "";

        int tdRva = *(int*)(col + 12);
        int selfRva = *(int*)(col + 20);
        if (tdRva <= 0 || selfRva <= 0) return "";

        nint modBase = col - selfRva;
        if (((long)modBase & 0xFFFFL) != 0) return "";

        nint namePtr = modBase + tdRva + 0x10;
        if (!ModTheMewCore.IsReadablePub(namePtr, 16)) return "";

        byte* p = (byte*)namePtr;
        int maxLen = ModTheMewCore.IsReadablePub(namePtr, 128) ? 127 : 15;
        int len = 0;
        while (len < maxLen && p[len] >= 0x20 && p[len] <= 0x7E) len++;
        if (len < 4 || p[len] != 0) return "";

        string raw = Encoding.ASCII.GetString(p, len);
        if (raw.StartsWith(".?AV", StringComparison.Ordinal) || raw.StartsWith(".?AU", StringComparison.Ordinal))
            raw = raw.Substring(4);
        int at = raw.IndexOf('@');
        return at > 0 ? raw.Substring(0, at) : raw;
    }

    private static bool TryGetInt(Table t, string key, out int value)
    {
        DynValue v = t.Get(key);
        if (v.Type == DataType.Number) { value = (int)v.Number; return true; }
        value = 0;
        return false;
    }

    private static bool TryGetBool(Table t, string key, out bool value)
    {
        DynValue v = t.Get(key);
        if (v.Type == DataType.Boolean) { value = v.Boolean; return true; }
        value = false;
        return false;
    }
}
