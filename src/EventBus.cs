using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Priority-ordered, cancellable prefix/postfix event bus for Lua mods, libraries,
/// and ABI v3 native plugins (`MTM_SubscribeEvent` / `MTM_UnsubscribeEvent`).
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
public static unsafe class EventBus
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

    public sealed class NativeSubscription
    {
        public int Handle;
        public string EventName = ""; // exact event name or "*" wildcard
        public nint CallbackPtr;      // int (__cdecl *)(const char* eventName, const char* payload, void* userData)
        public nint UserData;
        public int ErrorCount;
        public bool Disabled;
    }

    private static readonly object _lock = new();
    private static readonly Dictionary<string, List<Subscription>> _prefix = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, List<Subscription>> _postfix = new(StringComparer.Ordinal);
    private static readonly List<NativeSubscription> _nativeSubscribers = new();
    private static int _nextId = 1;
    private static int _nextNativeHandle = 1;
    private static long _nativeDispatchCount;

    public static long NativeDispatchCount => Interlocked.Read(ref _nativeDispatchCount);

    /// <summary>Clear all Lua subscriptions (called on Lua VM teardown / hot-reload). Native plugin subscriptions persist.</summary>
    public static void Clear()
    {
        lock (_lock)
        {
            _prefix.Clear();
            _postfix.Clear();
            _nextId = 1;
        }
    }

    /// <summary>
    /// Register an ABI v3 native event subscriber (`int (__cdecl *cb)(const char* ev, const char* payload, void* userData)`).
    /// Supports exact event names and `"*"` wildcard. Returning `0` cancels cancelable events.
    /// Returns a positive handle (&gt; 0) on success, or `-1` (`MTM_ERR_INVALID_ARG`) on invalid arguments.
    /// </summary>
    public static int SubscribeNative(string eventName, nint callbackPtr, nint userData)
    {
        if (string.IsNullOrWhiteSpace(eventName) || callbackPtr == 0)
            return -1; // MTM_ERR_INVALID_ARG

        int handle = Interlocked.Increment(ref _nextNativeHandle);
        var sub = new NativeSubscription
        {
            Handle = handle,
            EventName = eventName.Trim(),
            CallbackPtr = callbackPtr,
            UserData = userData,
        };
        lock (_lock)
            _nativeSubscribers.Add(sub);
        return handle;
    }

    /// <summary>Remove a native subscriber by handle returned from <see cref="SubscribeNative"/>.</summary>
    public static bool UnsubscribeNative(int handle)
    {
        if (handle <= 0) return false;
        lock (_lock)
        {
            for (int i = 0; i < _nativeSubscribers.Count; i++)
            {
                if (_nativeSubscribers[i].Handle == handle)
                {
                    _nativeSubscribers.RemoveAt(i);
                    return true;
                }
            }
        }
        return false;
    }

    public static bool HasNativeSubscribers(string eventName)
    {
        if (string.IsNullOrEmpty(eventName)) return false;
        lock (_lock)
        {
            for (int i = 0; i < _nativeSubscribers.Count; i++)
            {
                var sub = _nativeSubscribers[i];
                if (sub.Disabled) continue;
                if (sub.EventName == "*" || string.Equals(sub.EventName, eventName, StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Dispatch directly to native subscribers when Lua VM is absent or bypassed. Returns true if NOT canceled.</summary>
    public static bool DispatchNativeOnly(string eventName, string payload)
    {
        if (string.IsNullOrEmpty(eventName)) return true;
        return DispatchNativeSubscribers(eventName, payload ?? "");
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
            if (map.TryGetValue(eventName, out var list) && list.Count > 0)
                return true;
            for (int i = 0; i < _nativeSubscribers.Count; i++)
            {
                var sub = _nativeSubscribers[i];
                if (sub.Disabled) continue;
                if (sub.EventName == "*" || string.Equals(sub.EventName, eventName, StringComparison.Ordinal))
                    return true;
            }
            return false;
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

        if (HasNativeSubscribers(eventName))
        {
            string payload = SerializeCtxPayload(ctx);
            if (!DispatchNativeSubscribers(eventName, payload))
                ctx["canceled"] = true;
        }

        return IsCanceled(ctx);
    }

    /// <summary>Dispatch a postfix event after the original function completed.</summary>
    public static void DispatchPostfix(string eventName, Table ctx)
    {
        bool wasFreshPostfix = ctx.Get("phase").IsNil();
        ctx["event"] = eventName;
        ctx["phase"] = "postfix";
        DispatchList(_postfix, eventName, ctx, stopOnCancel: false);

        if (wasFreshPostfix && HasNativeSubscribers(eventName))
        {
            string payload = SerializeCtxPayload(ctx);
            DispatchNativeSubscribers(eventName, payload);
        }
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
                // Run each handler on an isolated MoonSharp coroutine stack so an error thrown
                // inside a re-entrant `mew.hooks.emit(...)` call cannot corrupt the caller's stack.
                DynValue ret;
                if (sub.Callback.OwnerScript != null)
                {
                    var co = sub.Callback.OwnerScript.CreateCoroutine(sub.Callback);
                    ret = co.Coroutine.Resume(arg);
                }
                else
                {
                    ret = sub.Callback.Call(arg);
                }
                var first = (ret.Type == DataType.Tuple && ret.Tuple.Length > 0) ? ret.Tuple[0] : ret;
                // Convenience: returning explicit `false` from a prefix hook also cancels
                if (sub.Phase == "prefix" && first.Type == DataType.Boolean && !first.Boolean)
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

    private static bool DispatchNativeSubscribers(string eventName, string payload)
    {
        NativeSubscription[]? matched = null;
        lock (_lock)
        {
            if (_nativeSubscribers.Count == 0) return true;
            List<NativeSubscription>? list = null;
            for (int i = 0; i < _nativeSubscribers.Count; i++)
            {
                var sub = _nativeSubscribers[i];
                if (sub.Disabled) continue;
                if (sub.EventName == "*" || string.Equals(sub.EventName, eventName, StringComparison.Ordinal))
                {
                    list ??= new List<NativeSubscription>();
                    list.Add(sub);
                }
            }
            if (list != null) matched = list.ToArray();
        }
        if (matched == null || matched.Length == 0) return true;

        Interlocked.Increment(ref _nativeDispatchCount);
        byte[] evUtf8 = Encoding.UTF8.GetBytes(eventName + "\0");
        byte[] payloadUtf8 = Encoding.UTF8.GetBytes((payload ?? "") + "\0");
        bool shouldContinue = true;

        fixed (byte* pEv = evUtf8)
        fixed (byte* pPayload = payloadUtf8)
        {
            for (int i = 0; i < matched.Length; i++)
            {
                var sub = matched[i];
                if (sub.Disabled) continue;
                try
                {
                    int rc = ((delegate* unmanaged[Cdecl]<byte*, byte*, nint, int>)sub.CallbackPtr)(pEv, pPayload, sub.UserData);
                    sub.ErrorCount = 0;
                    if (rc == 0)
                        shouldContinue = false;
                }
                catch (Exception ex)
                {
                    sub.ErrorCount++;
                    ModTheMewCore.Log($"[Hooks] ERROR in native subscriber #{sub.Handle} ({sub.EventName}): {ex.Message}");
                    if (sub.ErrorCount >= MaxConsecutiveErrors)
                    {
                        sub.Disabled = true;
                        ModTheMewCore.Log($"[Hooks] DISABLED native subscriber #{sub.Handle} ({sub.EventName}) after {MaxConsecutiveErrors} consecutive errors.");
                    }
                }
            }
        }

        return shouldContinue;
    }

    private static string SerializeCtxPayload(Table ctx)
    {
        try
        {
            // Fast path for native-emitted events carrying a raw string `payload` field only
            var payloadVal = ctx.Get("payload");
            if (payloadVal.Type == DataType.String)
            {
                bool onlyMetaAndPayload = true;
                foreach (TablePair pair in ctx.Pairs)
                {
                    if (pair.Key.Type != DataType.String) { onlyMetaAndPayload = false; break; }
                    string k = pair.Key.String;
                    if (k != "event" && k != "phase" && k != "canceled" && k != "cancel" && k != "payload")
                    {
                        onlyMetaAndPayload = false;
                        break;
                    }
                }
                if (onlyMetaAndPayload)
                    return payloadVal.String;
            }

            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (TablePair pair in ctx.Pairs)
            {
                string key = pair.Key.Type == DataType.String ? pair.Key.String : pair.Key.ToPrintString();
                if (key == "cancel") continue;
                if (TryConvertSafe(pair.Value, 0, out object? clr))
                    dict[key] = clr;
            }
            return ModStorage.ToJson(dict, indented: false);
        }
        catch
        {
            return "{}";
        }
    }

    private static bool TryConvertSafe(DynValue dv, int depth, out object? result)
    {
        result = null;
        if (depth > 8) return false;
        switch (dv.Type)
        {
            case DataType.Nil:
            case DataType.Void:
                return true;
            case DataType.Boolean:
                result = dv.Boolean;
                return true;
            case DataType.String:
                result = dv.String;
                return true;
            case DataType.Number:
                double n = dv.Number;
                if (double.IsNaN(n) || double.IsInfinity(n)) return true;
                double t = Math.Truncate(n);
                result = (n == t && t >= int.MinValue && t <= int.MaxValue) ? (object)(int)t : n;
                return true;
            case DataType.Table:
            {
                var sub = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (TablePair p in dv.Table.Pairs)
                {
                    string k = p.Key.Type == DataType.String ? p.Key.String : p.Key.ToPrintString();
                    if (TryConvertSafe(p.Value, depth + 1, out object? v))
                        sub[k] = v;
                }
                result = sub;
                return true;
            }
            default:
                return false;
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
