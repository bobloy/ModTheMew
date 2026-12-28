using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Priority-ordered, cancellable prefix/postfix event bus for Lua mods and libraries.
///
/// Priority convention (matches Mewjector):
///   0-9    framework / core guards
///   10-49  core gameplay hooks
///   50-99  shared libraries / APIs
///   100+   gameplay mods and observers (default = 100)
///
/// Fault isolation: if a handler throws repeatedly (MaxConsecutiveErrors), it is
/// automatically disabled and logged without breaking other mods or crashing the game.
/// </summary>
public static class EventBus
{
    public const int DefaultPriority = 100;
    private const int MaxConsecutiveErrors = 20;

    public sealed class Subscription
    {
        public int Id;
        public string EventName = "";
        public string Phase = "prefix"; // "prefix" or "postfix"
        public int Priority;
        public string OwnerMod = "";
        public Closure Callback = null!;
        public int ErrorCount;
        public bool Disabled;
    }

    private static readonly object _lock = new();
    private static readonly Dictionary<string, List<Subscription>> _prefix = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, List<Subscription>> _postfix = new(StringComparer.Ordinal);
    private static int _nextId = 1;

    /// <summary>Clear all Lua subscriptions (called on Lua VM teardown / hot-reload).</summary>
    public static void Clear()
    {
        lock (_lock)
        {
            _prefix.Clear();
            _postfix.Clear();
            _nextId = 1;
        }
    }

    public static int Subscribe(string eventName, string phase, Closure callback, int priority, string ownerMod)
    {
        if (string.IsNullOrWhiteSpace(eventName) || callback == null) return 0;
        bool isPostfix = string.Equals(phase, "postfix", StringComparison.OrdinalIgnoreCase);
        var map = isPostfix ? _postfix : _prefix;

        lock (_lock)
        {
            if (!map.TryGetValue(eventName, out var list))
            {
                list = new List<Subscription>();
                map[eventName] = list;
            }

            var sub = new Subscription
            {
                Id = _nextId++,
                EventName = eventName,
                Phase = isPostfix ? "postfix" : "prefix",
                Priority = priority,
                OwnerMod = string.IsNullOrEmpty(ownerMod) ? "anonymous" : ownerMod,
                Callback = callback,
            };

            // Stable insertion sorted by Priority ascending
            int idx = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                if (priority < list[i].Priority)
                {
                    idx = i;
                    break;
                }
            }
            list.Insert(idx, sub);
            return sub.Id;
        }
    }

    public static bool Unsubscribe(int subscriptionId)
    {
        lock (_lock)
        {
            foreach (var map in new[] { _prefix, _postfix })
            {
                foreach (var list in map.Values)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i].Id == subscriptionId)
                        {
                            list.RemoveAt(i);
                            return true;
                        }
                    }
                }
            }
            return false;
        }
    }

    public static bool HasSubscribers(string eventName, bool postfix = false)
    {
        var map = postfix ? _postfix : _prefix;
        lock (_lock)
        {
            return map.TryGetValue(eventName, out var list) && list.Count > 0;
        }
    }

    /// <summary>
    /// Dispatch a prefix event. Handlers may mutate fields on `ctx` and/or set
    /// `ctx.canceled = true` (or call `ctx.cancel()`). Returns true if canceled.
    /// </summary>
    public static bool DispatchPrefix(string eventName, Table ctx)
    {
        ctx["event"] = eventName;
        ctx["phase"] = "prefix";
        if (ctx.Get("canceled").IsNil()) ctx["canceled"] = false;
        ctx["cancel"] = (Action)(() => ctx["canceled"] = true);

        DispatchList(_prefix, eventName, ctx, stopOnCancel: false);
        return IsCanceled(ctx);
    }

    /// <summary>Dispatch a postfix event after the original function completed.</summary>
    public static void DispatchPostfix(string eventName, Table ctx)
    {
        ctx["event"] = eventName;
        ctx["phase"] = "postfix";
        DispatchList(_postfix, eventName, ctx, stopOnCancel: false);
    }

    /// <summary>
    /// Emit a custom mod/library event (runs prefix handlers, then postfix unless canceled).
    /// Returns true if NOT canceled.
    /// </summary>
    public static bool EmitCustom(string eventName, Table ctx)
    {
        bool canceled = DispatchPrefix(eventName, ctx);
        if (!canceled)
            DispatchPostfix(eventName, ctx);
        return !canceled;
    }

    public static List<Subscription> SnapshotAll()
    {
        var result = new List<Subscription>();
        lock (_lock)
        {
            foreach (var list in _prefix.Values) result.AddRange(list);
            foreach (var list in _postfix.Values) result.AddRange(list);
        }
        return result;
    }

    private static bool IsCanceled(Table ctx)
    {
        var v = ctx.Get("canceled");
        return v.Type == DataType.Boolean && v.Boolean;
    }

    private static void DispatchList(Dictionary<string, List<Subscription>> map, string eventName, Table ctx, bool stopOnCancel)
    {
        Subscription[] snapshot;
        lock (_lock)
        {
            if (!map.TryGetValue(eventName, out var list) || list.Count == 0) return;
            snapshot = list.ToArray();
        }

        var arg = DynValue.NewTable(ctx);
        foreach (var sub in snapshot)
        {
            if (sub.Disabled) continue;
            try
            {
                var ret = sub.Callback.Call(arg);
                // Convenience: returning explicit `false` from a prefix hook also cancels
                if (sub.Phase == "prefix" && ret.Type == DataType.Boolean && !ret.Boolean)
                    ctx["canceled"] = true;
                sub.ErrorCount = 0;
            }
            catch (ScriptRuntimeException ex)
            {
                HandleError(sub, ex.DecoratedMessage);
            }
            catch (Exception ex)
            {
                HandleError(sub, ex.Message);
            }

            if (stopOnCancel && IsCanceled(ctx)) break;
        }
    }

    private static void HandleError(Subscription sub, string message)
    {
        sub.ErrorCount++;
        UiAutomation.RecordLuaError($"{sub.OwnerMod}:{sub.Phase}:{sub.EventName}", message);
        ModTheMewCore.Log($"[Hooks] ERROR in mod '{sub.OwnerMod}' ({sub.Phase}:{sub.EventName} #{sub.Id}): {message}");
        if (sub.ErrorCount >= MaxConsecutiveErrors)
        {
            sub.Disabled = true;
            ModTheMewCore.Log($"[Hooks] DISABLED handler #{sub.Id} in mod '{sub.OwnerMod}' after {MaxConsecutiveErrors} consecutive errors.");
        }
    }
}
