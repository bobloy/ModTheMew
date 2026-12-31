using System;
using System.Collections.Generic;
using System.Threading;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Core registry for custom pause-menu and in-game SWF menu actions shared by
/// Lua mods (`mew.ui.addButton`), scene menu injectors, `ModSdkExtensions`, and ABI v3
/// native plugins (`MTM_RegisterMenuAction` / `MTM_UnregisterMenuAction`).
/// </summary>
public static unsafe class CoreMenuRegistry
{
    public sealed class MenuActionEntry
    {
        public int NumericId;
        public string ActionId = "";
        public string Scene = "MainMenu"; // "MainMenu", "House", "PauseMenu", or "*"
        public string Label = "";
        public string OwnerMod = "";
        public bool IsNative;
        public Closure? LuaCallback;
        public Action? ManagedCallback;
        public nint NativeCallbackPtr;
        public nint NativeUserData;
        public nint InjectedScene;
        public nint InjectedBtn;
    }

    private static readonly object _lock = new();
    private static readonly List<MenuActionEntry> _entries = new();
    private static int _nextNumericId = 1;

    /// <summary>Raised after a menu action is registered so scene injectors can retroactively attach it.</summary>
    public static event Action? OnRegistryChanged;

    /// <summary>Raised when a previously injected SWF button is unregistered and should be hidden/disabled.</summary>
    public static event Action<nint>? OnButtonRemoved;

    public static string NormalizeScene(string? scene, string defaultScene = "MainMenu")
    {
        if (string.IsNullOrWhiteSpace(scene)) return defaultScene;
        return scene.Trim().ToLowerInvariant() switch
        {
            "house" => "House",
            "pause" or "pausemenu" => "PauseMenu",
            "main" or "mainmenu" or "title" => "MainMenu",
            "*" or "all" or "any" => "*",
            _ => defaultScene,
        };
    }

    /// <summary>Register a Lua-backed custom SWF menu button (`mew.ui.addButton`).</summary>
    public static int RegisterLuaButton(string scene, string label, Closure onClick, string? ownerMod = null)
    {
        if (string.IsNullOrWhiteSpace(label) || onClick == null) return 0;

        int id = Interlocked.Increment(ref _nextNumericId);
        var entry = new MenuActionEntry
        {
            NumericId = id,
            ActionId = $"lua:{id}",
            Scene = NormalizeScene(scene, "MainMenu"),
            Label = label.Trim(),
            OwnerMod = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!,
            IsNative = false,
            LuaCallback = onClick,
        };

        lock (_lock)
            _entries.Add(entry);

        NotifyRegistryChanged();
        return id;
    }

    /// <summary>Register a managed C# menu action under an explicit string ID.</summary>
    public static int RegisterMenuAction(
        string actionId,
        string label,
        Action callback,
        string scene = "PauseMenu",
        string ownerMod = "core")
    {
        if (string.IsNullOrWhiteSpace(actionId) || string.IsNullOrWhiteSpace(label) || callback == null)
            return -1; // MTM_ERR_INVALID_ARG

        string cleanId = actionId.Trim();
        string normScene = ParseSceneFromIdOrDefault(cleanId, scene);

        lock (_lock)
        {
            var existing = FindByActionIdLocked(cleanId);
            if (existing != null)
            {
                existing.Label = label.Trim();
                existing.Scene = normScene;
                existing.ManagedCallback = callback;
                existing.NativeCallbackPtr = 0;
                existing.NativeUserData = 0;
                existing.LuaCallback = null;
                existing.OwnerMod = ownerMod;
                NotifyRegistryChanged();
                return 0;
            }

            int numId = Interlocked.Increment(ref _nextNumericId);
            _entries.Add(new MenuActionEntry
            {
                NumericId = numId,
                ActionId = cleanId,
                Scene = normScene,
                Label = label.Trim(),
                OwnerMod = string.IsNullOrWhiteSpace(ownerMod) ? "core" : ownerMod,
                IsNative = true,
                ManagedCallback = callback,
            });
        }

        NotifyRegistryChanged();
        return 0; // MTM_OK
    }

    /// <summary>
    /// Register a native ABI v3 menu action (`MTM_RegisterMenuAction`).
    /// Supports optional scene prefixes in <paramref name="actionId"/> (`"mainmenu:..."`,
    /// `"house:..."`, `"pause:..."`, `"all:..."`); defaults to `"PauseMenu"`.
    /// Returns `0` (`MTM_OK`) on success or `-1` (`MTM_ERR_INVALID_ARG`) on invalid arguments.
    /// </summary>
    public static int RegisterMenuAction(string actionId, string label, nint nativeCallbackPtr, nint userData, string defaultScene = "PauseMenu")
    {
        if (string.IsNullOrWhiteSpace(actionId) || string.IsNullOrWhiteSpace(label) || nativeCallbackPtr == 0)
            return -1; // MTM_ERR_INVALID_ARG

        string cleanId = actionId.Trim();
        string normScene = ParseSceneFromIdOrDefault(cleanId, defaultScene);

        lock (_lock)
        {
            var existing = FindByActionIdLocked(cleanId);
            if (existing != null)
            {
                existing.Label = label.Trim();
                existing.Scene = normScene;
                existing.NativeCallbackPtr = nativeCallbackPtr;
                existing.NativeUserData = userData;
                existing.ManagedCallback = null;
                existing.LuaCallback = null;
                existing.IsNative = true;
                NotifyRegistryChanged();
                return 0;
            }

            int numId = Interlocked.Increment(ref _nextNumericId);
            _entries.Add(new MenuActionEntry
            {
                NumericId = numId,
                ActionId = cleanId,
                Scene = normScene,
                Label = label.Trim(),
                OwnerMod = "native",
                IsNative = true,
                NativeCallbackPtr = nativeCallbackPtr,
                NativeUserData = userData,
            });
        }

        ModTheMewCore.Log($"[MenuRegistry] Registered native menu action '{cleanId}' ('{label.Trim()}') on {normScene}");
        NotifyRegistryChanged();
        return 0; // MTM_OK
    }

    /// <summary>Unregister a menu action by string ID (`MTM_UnregisterMenuAction`).</summary>
    public static int UnregisterMenuAction(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            return -1; // MTM_ERR_INVALID_ARG

        string cleanId = actionId.Trim();
        MenuActionEntry? removed = null;
        lock (_lock)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].ActionId, cleanId, StringComparison.OrdinalIgnoreCase))
                {
                    removed = _entries[i];
                    _entries.RemoveAt(i);
                    break;
                }
            }
        }

        if (removed == null)
            return -7; // MTM_ERR_NOT_FOUND

        if (removed.InjectedBtn != 0)
            NotifyButtonRemoved(removed.InjectedBtn);
        return 0; // MTM_OK
    }

    /// <summary>Remove a custom button by numeric ID (used by `mew.ui.removeButton`).</summary>
    public static bool RemoveByNumericId(int numericId)
    {
        MenuActionEntry? removed = null;
        lock (_lock)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].NumericId == numericId)
                {
                    removed = _entries[i];
                    _entries.RemoveAt(i);
                    break;
                }
            }
        }

        if (removed == null) return false;
        if (removed.InjectedBtn != 0)
            NotifyButtonRemoved(removed.InjectedBtn);
        return true;
    }

    /// <summary>
    /// Clear Lua custom buttons (called during Lua VM hot-reload). Native ABI v3 menu actions
    /// persist across Lua hot-reloads unless <paramref name="includeNative"/> is true.
    /// </summary>
    public static void ClearCustomButtons(bool includeNative = false)
    {
        List<nint>? removedBtns = null;
        lock (_lock)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (includeNative || !_entries[i].IsNative)
                {
                    if (_entries[i].InjectedBtn != 0)
                    {
                        removedBtns ??= new List<nint>();
                        removedBtns.Add(_entries[i].InjectedBtn);
                    }
                    _entries.RemoveAt(i);
                }
            }
        }

        if (removedBtns != null)
        {
            for (int i = 0; i < removedBtns.Count; i++)
                NotifyButtonRemoved(removedBtns[i]);
        }
    }

    public static List<MenuActionEntry> GetActionsForScene(string sceneName)
    {
        var result = new List<MenuActionEntry>();
        if (string.IsNullOrWhiteSpace(sceneName)) return result;

        lock (_lock)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Scene == "*" || string.Equals(e.Scene, sceneName, StringComparison.OrdinalIgnoreCase))
                    result.Add(e);
            }
        }
        return result;
    }

    public static List<(int id, string scene, string label, string owner, bool injected)> ListCustomButtons()
    {
        lock (_lock)
        {
            var list = new List<(int, string, string, string, bool)>(_entries.Count);
            for (int i = 0; i < _entries.Count; i++)
            {
                var b = _entries[i];
                list.Add((b.NumericId, b.Scene, b.Label, b.OwnerMod, b.InjectedBtn != 0));
            }
            return list;
        }
    }

    public static int Count
    {
        get { lock (_lock) return _entries.Count; }
    }

    public static bool TryInvokeByNumericId(int numericId)
    {
        MenuActionEntry? hit = null;
        lock (_lock)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].NumericId == numericId)
                {
                    hit = _entries[i];
                    break;
                }
            }
        }

        return hit != null && InvokeEntry(hit);
    }

    public static bool TryInvokeByActionId(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return false;
        MenuActionEntry? hit;
        lock (_lock)
            hit = FindByActionIdLocked(actionId.Trim());
        return hit != null && InvokeEntry(hit);
    }

    private static bool InvokeEntry(MenuActionEntry entry)
    {
        try
        {
            if (entry.LuaCallback != null)
            {
                LuaEngine.InvokeClosureSafe(
                    entry.LuaCallback,
                    entry.OwnerMod,
                    DynValue.NewNumber(entry.NumericId),
                    DynValue.NewString(entry.Label));
                return true;
            }
            if (entry.ManagedCallback != null)
            {
                entry.ManagedCallback();
                return true;
            }
            if (entry.NativeCallbackPtr != 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, void>)entry.NativeCallbackPtr)(entry.NativeUserData);
                return true;
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[MenuRegistry] Action '{entry.ActionId}' callback error: {ex.Message}");
        }
        return false;
    }

    private static MenuActionEntry? FindByActionIdLocked(string cleanId)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].ActionId, cleanId, StringComparison.OrdinalIgnoreCase))
                return _entries[i];
        }
        return null;
    }

    private static string ParseSceneFromIdOrDefault(string cleanId, string defaultScene)
    {
        int colon = cleanId.IndexOf(':');
        if (colon > 0)
        {
            string prefix = cleanId.Substring(0, colon).Trim().ToLowerInvariant();
            if (prefix is "mainmenu" or "main" or "title") return "MainMenu";
            if (prefix is "house") return "House";
            if (prefix is "pause" or "pausemenu") return "PauseMenu";
            if (prefix is "*" or "all" or "any") return "*";
        }
        return NormalizeScene(defaultScene, "PauseMenu");
    }

    private static void NotifyRegistryChanged()
    {
        try { OnRegistryChanged?.Invoke(); } catch { }
    }

    private static void NotifyButtonRemoved(nint btnPtr)
    {
        try { OnButtonRemoved?.Invoke(btnPtr); } catch { }
    }
}
