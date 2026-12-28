using System;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// High-level game control API — drive the game programmatically.
/// Uses console commands, memory writes, and hooks to control game flow.
/// </summary>
public static class GameControl
{
    // ── Console Command Wrappers ──────────────────────────────────
    // These wrap the PostMessage keystroke injection for clean API usage.

    /// <summary>Execute a raw console command string.</summary>
    public static void Console(string command)
    {
        GameInput.ExecuteConsoleCommand(command);
    }

    /// <summary>Execute a command and wait for it to process.</summary>
    public static void ConsoleWait(string command, int delayMs = 500)
    {
        GameInput.ExecuteConsoleCommand(command);
        Thread.Sleep(delayMs);
    }

    // ── Combat Commands ───────────────────────────────────────────

    /// <summary>Set all player cats to 1 HP (combat command).</summary>
    public static void CombatSetHp1() => Console("1hp");

    /// <summary>Set all player cats to 999 HP (combat command).</summary>
    public static void CombatSetHp999() => Console("999");

    /// <summary>Kill all enemies in combat.</summary>
    public static void KillAll() => Console("killall");

    /// <summary>Win the current combat.</summary>
    public static void Win() => Console("win");

    /// <summary>Refresh the current turn.</summary>
    public static void RefreshTurn() => Console("refresh_turn");

    /// <summary>Set combat animation speed.</summary>
    public static void SetSpeed(int speed) => Console($"set_speed {speed}");

    /// <summary>Enable AI takeover (NIF = Neural Interface?).</summary>
    public static void AITakeover() => Console("niftakeover");

    /// <summary>Spawn an enemy.</summary>
    public static void SpawnEnemy(string type = "") =>
        Console(string.IsNullOrEmpty(type) ? "spawn_enemy" : $"spawn_enemy {type}");

    /// <summary>Start recording a macro.</summary>
    public static void MacroRecord() => Console("macro_record");

    /// <summary>Stop recording a macro.</summary>
    public static void MacroStop() => Console("macro_stop");

    /// <summary>Run a recorded macro.</summary>
    public static void MacroRun() => Console("macro_run");

    /// <summary>Pause macro playback.</summary>
    public static void MacroPause() => Console("macro_pause");

    /// <summary>Kill a specific target.</summary>
    public static void Kill() => Console("kill");

    /// <summary>Run replay test.</summary>
    public static void ReplayTest() => Console("replay_test");

    /// <summary>Run fast replay test.</summary>
    public static void ReplayTestFast() => Console("replay_test_fast");

    // ── Economy Commands ──────────────────────────────────────────

    /// <summary>Give coins to the player.</summary>
    public static void GiveCoins(int amount) => Console($"ObtainCoins {amount}");

    /// <summary>Give food to the player.</summary>
    public static void GiveFood(int amount) => Console($"ObtainFood {amount}");

    /// <summary>Give a specific item.</summary>
    public static void GiveItem(string itemName) => Console($"ObtainItem {itemName}");

    /// <summary>Give a set of items.</summary>
    public static void GiveItemSet(string setName) => Console($"ObtainItemSet {setName}");

    /// <summary>Give random items.</summary>
    public static void GiveRandomItems() => Console("ObtainRandomItems");

    // ── Game State Commands ───────────────────────────────────────

    /// <summary>Set the current day.</summary>
    public static void SetDay(int day) => Console($"set_day {day}");

    /// <summary>Skip the tutorial.</summary>
    public static void SkipTutorial() => Console("skip_tutorial");

    /// <summary>Soft reset the game.</summary>
    public static void SoftReset() => Console("soft_reset");

    /// <summary>Show the debug overlay.</summary>
    public static void ShowDebug() => Console("showdebug");

    /// <summary>Hide the debug overlay.</summary>
    public static void HideDebug() => Console("hidedebug");

    /// <summary>Clear the console.</summary>
    public static void ClearConsole() => Console("clear");

    // ── Progression Commands ──────────────────────────────────────

    /// <summary>Trigger a specific progression unlock.</summary>
    public static void TriggerUnlock(string unlock) => Console($"TriggerProgressionUnlock {unlock}");

    /// <summary>Trigger all progression unlocks.</summary>
    public static void UnlockAll() => Console("TriggerAllProgressionUnlocks");

    /// <summary>Unlock all adventure content.</summary>
    public static void UnlockAdventure() => Console("UnlockAllAdventureContent");

    /// <summary>Unlock a class.</summary>
    public static void UnlockClass(string className) => Console($"UnlockClass {className}");

    // ── Binding Commands ──────────────────────────────────────────

    /// <summary>Bind a passive ability to a cat.</summary>
    public static void BindPassive(string passive) => Console($"bind_passive {passive}");

    /// <summary>Bind an item/ability.</summary>
    public static void Bind(string thing) => Console($"bind {thing}");

    // ── Weather/Environment ───────────────────────────────────────

    /// <summary>Add a chapter weather effect.</summary>
    public static void AddWeather(string weather) => Console($"AddChapterWeather {weather}");

    // ── Debug Commands ────────────────────────────────────────────

    /// <summary>Clear temporary cat effects.</summary>
    public static void ClearCatEffects() => Console("DebugClearCatTempEffects");

    /// <summary>Run a benchmark.</summary>
    public static void Benchmark() => Console("benchmark");

    // ── Direct Memory Control ─────────────────────────────────────

    /// <summary>Read MewDirector current day.</summary>
    public static unsafe long GetCurrentDay()
    {
        nint dir = ModTheMewCore.CapturedDirector;
        if (dir == 0 || !ModTheMewCore.IsReadablePub(dir + 1408, 8)) return -1;
        return *(long*)(dir + 1408);
    }

    /// <summary>Read a snapshot of all combat fighters.</summary>
    public static System.Collections.Generic.List<CombatHooks.FighterInfo> GetFighters()
        => CombatHooks.GetActiveFighters();

    /// <summary>Refresh the combat fighter cache by re-scanning.</summary>
    public static void RefreshCombat()
    {
        // Re-run the stat scan to find fighters
        // This requires known stats — use the cached patterns
        ModTheMewCore.Log("[GameControl] Refreshing combat fighter cache...");
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { CombatHooks.ScanForStatPatterns(); }
            catch (Exception ex) { ModTheMewCore.Log($"[GameControl] Refresh failed: {ex.Message}"); }
        });
    }

    /// <summary>Take a screenshot of the game window.</summary>
    public static string? TakeScreenshot()
    {
        // Delegate to Python tool — can't do this from C# easily without dependencies
        ModTheMewCore.Log("[GameControl] Screenshot requested — use tools/combat_state.py");
        return null;
    }
}
