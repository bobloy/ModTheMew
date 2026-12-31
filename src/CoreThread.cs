using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// Canonical game main-thread task queue, recurring tick registry, and safe
/// scene / MewDirector / House tracker shared by ModTheMew core and ABI v3 plugins.
/// </summary>
public static unsafe class CoreThread
{
    public sealed class CoreContextSnapshot
    {
        public nint GameBase;
        public int GameSize;
        public bool HasMainThreadTick;
        public nint DirectorPtr;
        public nint HousePtr;
        public string ActiveScene = "";
        public string ActiveTurnTaker = "";
    }

    private sealed class TickEntry
    {
        public int Handle;
        public Action<double>? ManagedCallback;
        public nint NativeCallbackPtr;
        public nint NativeUserData;
        public int ErrorCount;
        public bool Disabled;
    }

    // Verified v1.1 + v1.2 Component / Director / Scene offsets (read-only traversal)
    // House Component TypeID resolved dynamically via GameResolver.TypeIdHouse (1094 v1.1 -> 1096 v1.2).
    private const int COMP_DELETED          = 0x0F;
    private const int COMP_DIRECTOR         = 0x28;
    private const int DIRECTOR_SCENES_BEGIN = 0x00;
    private const int SCENE_COMP_LISTS      = 0x18;
    private const int SCENE_NAME            = 0x4B8;
    private const int SCENE_SUSPENDED       = 0x4DA;
    private const int SCENE_DELETED         = 0x4DB;
    private const int MaxConsecutiveErrors  = 20;

    private static readonly ConcurrentQueue<Action> _mainThreadQueue = new();
    private static readonly ConcurrentQueue<Action> _nextFrameQueue = new();
    private static readonly ConcurrentQueue<Action> _afterNextFrameQueue = new();

    private static readonly object _tickLock = new();
    private static readonly List<TickEntry> _tickCallbacks = new();
    private static int _nextTickHandle = 1;

    private static volatile bool _seenMainThreadTick;
    private static volatile int _gameThreadId;
    private static int _pumping;
    private static long _levelTickSeq;
    private static long _lastTickStamp;
    private static readonly double _tickFreqRecip = 1.0 / Stopwatch.Frequency;

    private static nint _cachedMewDirector;
    private static nint _cachedHouse;

    // ── Main-thread & Frame Status ───────────────────────────────────

    public static bool HasMainThreadTick => _seenMainThreadTick;

    public static long LevelTickSeq => Volatile.Read(ref _levelTickSeq);

    public static bool IsOnGameThread
    {
        get
        {
            int tid = _gameThreadId;
            return tid != 0 && Environment.CurrentManagedThreadId == tid;
        }
    }

    public static bool IsLikelyMainThread()
    {
        if (IsOnGameThread) return true;
        try { return Hooker.MTM_GetTlsRngStream() != 0; }
        catch { return false; }
    }

    public static void RecordGameThread()
    {
        int cur = Environment.CurrentManagedThreadId;
        if (_gameThreadId != cur)
            _gameThreadId = cur;
    }

    // ── Main-thread Queue & 2-Frame Post-Flush Queue ─────────────────

    public static void EnqueueMainThread(Action work)
    {
        if (work != null)
            _mainThreadQueue.Enqueue(work);
    }

    public static int EnqueueNativeMainThread(nint callbackPtr, nint userData)
    {
        if (callbackPtr == 0)
            return -1; // MTM_ERR_INVALID_ARG

        _mainThreadQueue.Enqueue(() =>
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)callbackPtr)(userData);
        });
        return 0; // MTM_OK
    }

    /// <summary>
    /// Schedule <paramref name="work"/> to execute after 2 full `Level::update` ticks so
    /// Mewgenics's own end-of-frame `Scene::FlushDeletedComponents()` finishes freeing and
    /// unlinking destroyed entities first.
    /// </summary>
    public static void EnqueueAfterFlush(Action work)
    {
        if (work != null)
            _nextFrameQueue.Enqueue(work);
    }

    public static bool RunOnMainThreadSync(Action work, int timeoutMs = 4000)
    {
        if (work == null) return false;
        if (IsOnGameThread)
        {
            work();
            return true;
        }

        using var done = new ManualResetEventSlim(false);
        Exception? caught = null;
        _mainThreadQueue.Enqueue(() =>
        {
            try { work(); }
            catch (Exception ex) { caught = ex; }
            finally { done.Set(); }
        });

        if (!done.Wait(timeoutMs)) return false;
        if (caught != null) throw caught;
        return true;
    }

    // ── Recurring Main-Thread Tick Registry ──────────────────────────

    public static int RegisterTick(Action<double> callback)
    {
        if (callback == null) return -1;
        int handle = Interlocked.Increment(ref _nextTickHandle);
        var entry = new TickEntry
        {
            Handle = handle,
            ManagedCallback = callback,
        };
        lock (_tickLock)
            _tickCallbacks.Add(entry);
        return handle;
    }

    public static int RegisterTick(nint nativeCallbackPtr, nint userData)
    {
        if (nativeCallbackPtr == 0) return -1; // MTM_ERR_INVALID_ARG
        int handle = Interlocked.Increment(ref _nextTickHandle);
        var entry = new TickEntry
        {
            Handle = handle,
            NativeCallbackPtr = nativeCallbackPtr,
            NativeUserData = userData,
        };
        lock (_tickLock)
            _tickCallbacks.Add(entry);
        return handle;
    }

    public static bool UnregisterTick(int handle)
    {
        if (handle <= 0) return false;
        lock (_tickLock)
        {
            for (int i = 0; i < _tickCallbacks.Count; i++)
            {
                if (_tickCallbacks[i].Handle == handle)
                {
                    _tickCallbacks.RemoveAt(i);
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Called once per `Level::update` frame. Advances the 2-frame post-flush queue and pumps
    /// pending main-thread work + recurring tick callbacks.
    /// </summary>
    public static void OnLevelUpdateTick()
    {
        Interlocked.Increment(ref _levelTickSeq);

        // Promote 2-frame post-flush callbacks: _afterNextFrameQueue -> _mainThreadQueue, then _nextFrameQueue -> _afterNextFrameQueue
        while (_afterNextFrameQueue.TryDequeue(out var ready))
            _mainThreadQueue.Enqueue(ready);
        while (_nextFrameQueue.TryDequeue(out var staged))
            _afterNextFrameQueue.Enqueue(staged);

        PumpMainThread(fromLevelUpdate: true);
    }

    /// <summary>
    /// Drain queued main-thread actions and drive recurring tick callbacks safely on the game thread.
    /// Re-entrancy guarded; safe to call from `Level::update` and `Button::update`.
    /// </summary>
    public static void PumpMainThread(bool fromLevelUpdate = false)
    {
        RecordGameThread();

        if (Interlocked.CompareExchange(ref _pumping, 1, 0) != 0)
            return;

        try
        {
            _seenMainThreadTick = true;

            // Drive 60 FPS Lua timers, hotkeys, and toast expiration cleanly on the main thread
            ModSdkExtensions.PumpMainThreadTick();

            int ran = 0;
            while (ran < 16 && _mainThreadQueue.TryDequeue(out var work))
            {
                ran++;
                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    ModTheMewCore.Log($"[CoreThread] Task error: {ex.Message}");
                }
            }

            // Throttle recurring tick dispatch when invoked per-button inside Button::update
            // so a multi-button screen does not invoke tick subscribers 10x per frame.
            long nowStamp = Stopwatch.GetTimestamp();
            long prevStamp = Volatile.Read(ref _lastTickStamp);
            double deltaSec;
            bool shouldFireTicks;
            if (prevStamp == 0)
            {
                deltaSec = 1.0 / 60.0;
                shouldFireTicks = true;
            }
            else
            {
                double elapsed = (nowStamp - prevStamp) * _tickFreqRecip;
                double minInterval = fromLevelUpdate ? 0.004 : 0.012;
                shouldFireTicks = elapsed >= minInterval;
                deltaSec = Math.Clamp(elapsed, 0.0, 0.25);
            }

            if (shouldFireTicks)
            {
                Volatile.Write(ref _lastTickStamp, nowStamp);
                DispatchTickCallbacks(deltaSec);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _pumping, 0);
        }
    }

    private static void DispatchTickCallbacks(double deltaSec)
    {
        TickEntry[] snapshot;
        lock (_tickLock)
        {
            if (_tickCallbacks.Count == 0) return;
            snapshot = _tickCallbacks.ToArray();
        }

        for (int i = 0; i < snapshot.Length; i++)
        {
            var entry = snapshot[i];
            if (entry.Disabled) continue;
            try
            {
                if (entry.ManagedCallback != null)
                {
                    entry.ManagedCallback(deltaSec);
                }
                else if (entry.NativeCallbackPtr != 0)
                {
                    ((delegate* unmanaged[Cdecl]<double, nint, void>)entry.NativeCallbackPtr)(deltaSec, entry.NativeUserData);
                }
                entry.ErrorCount = 0;
            }
            catch (Exception ex)
            {
                entry.ErrorCount++;
                ModTheMewCore.Log($"[CoreThread] Tick callback #{entry.Handle} error: {ex.Message}");
                if (entry.ErrorCount >= MaxConsecutiveErrors)
                {
                    entry.Disabled = true;
                    ModTheMewCore.Log($"[CoreThread] Disabled tick callback #{entry.Handle} after {MaxConsecutiveErrors} consecutive errors");
                }
            }
        }
    }

    // ── Core Scene, MewDirector & House Tracking ─────────────────────

    public static nint CachedHousePtr
    {
        get => _cachedHouse;
        set { if (value != 0) _cachedHouse = value; }
    }

    public static void SetCachedHousePtr(nint housePtr)
    {
        if (housePtr != 0)
            _cachedHouse = housePtr;
    }

    public static void SetActiveMewDirector(nint md)
    {
        if (!IsReadable(md, 0x790) || *(byte*)(md + COMP_DELETED) != 0)
            return;

        if (_cachedMewDirector != md)
        {
            _cachedMewDirector = md;
            _cachedHouse = 0;
            ModSdkExtensions.InvalidateDirectorCaches();
        }
        ModTheMewCore.NotifyDirectorCaptured(md);
    }

    public static bool HasDirector => IsReadable(ResolveMewDirectorReadOnly(), 0x790);

    public static nint ResolveMewDirectorReadOnly()
    {
        nint md = ModTheMewCore.CapturedDirector;
        if (IsReadable(md, 0x790) && *(byte*)(md + COMP_DELETED) == 0)
        {
            if (_cachedMewDirector != md)
            {
                _cachedMewDirector = md;
                _cachedHouse = 0;
                ModSdkExtensions.InvalidateDirectorCaches();
            }
            return md;
        }

        if (IsReadable(_cachedMewDirector, 0x790) && *(byte*)(_cachedMewDirector + COMP_DELETED) == 0)
            return _cachedMewDirector;

        return 0;
    }

    /// <summary>
    /// Unconditionally query the live `MewDirector*` via `GameResolver.FindMewDirectorAnywhere`
    /// and promote it as active across `CoreThread` and `ModTheMewCore` (used on scene/campaign transitions).
    /// </summary>
    public static nint RefreshMewDirector(nint anyComponent)
    {
        if (IsReadable(anyComponent, 0x38) && GameResolver.FindMewDirectorAnywhere != 0)
        {
            nint found = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.FindMewDirectorAnywhere)(anyComponent);
            if (IsReadable(found, 0x790) && *(byte*)(found + COMP_DELETED) == 0)
            {
                SetActiveMewDirector(found);
                return found;
            }
        }
        return ResolveMewDirectorReadOnly();
    }

    /// <summary>
    /// Capture `MewDirector*` from any ECS Component via `GameResolver.FindMewDirectorAnywhere`
    /// fallback if `MewDirector::init` executed prior to hook installation.
    /// </summary>
    public static nint ResolveMewDirector(nint anyComponent)
    {
        nint md = ResolveMewDirectorReadOnly();
        if (md != 0) return md;

        return RefreshMewDirector(anyComponent);
    }

    public static void TryCaptureDirectorFromComponent(nint anyComponent)
    {
        if (anyComponent == 0) return;
        if (ResolveMewDirectorReadOnly() != 0) return;
        ResolveMewDirector(anyComponent);
    }

    public static string ActiveScene
        => InspectSceneStateSafe(out _, out _, out _);

    /// <summary>
    /// Thread-safe, purely read-only `VirtualQuery`-guarded inspection of active scenes on
    /// `Director`'s scene vector. Returns `"Battle"`, `"House"`, `"MainMenu"`, another active
    /// scene name, `"Shared"`, or `""`.
    /// </summary>
    public static string InspectSceneStateSafe(out bool hasDirector, out bool battleActive, out nint mewDirectorPtr)
    {
        hasDirector = false;
        battleActive = false;
        mewDirectorPtr = 0;

        nint md = ResolveMewDirectorReadOnly();
        if (!IsReadable(md, 0x790))
            return "";

        hasDirector = true;
        mewDirectorPtr = md;
        nint director = *(nint*)(md + COMP_DIRECTOR);
        if (!IsReadable(director, 0x30))
            return "";

        bool houseActive = false;
        bool menuActive = false;
        string otherActive = "";
        bool sharedActive = false;
        nint foundHouseScene = 0;

        ScanSceneVectorSafe(
            director + DIRECTOR_SCENES_BEGIN,
            ref battleActive,
            ref houseActive,
            ref menuActive,
            ref otherActive,
            ref sharedActive,
            ref foundHouseScene);

        if (houseActive && foundHouseScene != 0)
        {
            if (_cachedHouse == 0 || !IsReadable(_cachedHouse, 0x40) || *(byte*)(_cachedHouse + COMP_DELETED) != 0)
            {
                nint houseComp = GetFirstSceneComponent(foundHouseScene, GameResolver.TypeIdHouse);
                if (houseComp != 0) _cachedHouse = houseComp;
            }
        }

        if (battleActive) return "Battle";
        if (houseActive) return "House";
        if (menuActive) return "MainMenu";
        if (!string.IsNullOrEmpty(otherActive)) return otherActive;
        return sharedActive ? "Shared" : "";
    }

    /// <summary>Build a thread-safe core runtime snapshot for ABI v3 `MTM_GetCoreContext`.</summary>
    public static CoreContextSnapshot GetCoreContextSnapshot()
    {
        string scene = InspectSceneStateSafe(out _, out _, out nint md);
        return new CoreContextSnapshot
        {
            GameBase = ModTheMewCore.GameBase,
            GameSize = ModTheMewCore.GameSize,
            HasMainThreadTick = _seenMainThreadTick,
            DirectorPtr = md,
            HousePtr = _cachedHouse,
            ActiveScene = scene,
            ActiveTurnTaker = CoreCombatUtil.ActiveTurnTaker,
        };
    }

    private static void ScanSceneVectorSafe(
        nint vecAddr,
        ref bool battleActive,
        ref bool houseActive,
        ref bool menuActive,
        ref string otherActive,
        ref bool sharedActive,
        ref nint foundHouseScene)
    {
        if (!IsReadable(vecAddr, 16)) return;
        nint begin = *(nint*)(vecAddr + 0);
        nint end = *(nint*)(vecAddr + 8);
        if (begin == 0 || end <= begin) return;

        long byteLen = (long)(end - begin);
        if ((byteLen & 7) != 0) return;
        long count = byteLen / 8;
        if (count <= 0 || count > 32 || !IsReadable(begin, (int)byteLen))
            return;

        for (int i = 0; i < (int)count; i++)
        {
            nint scene = *(nint*)(begin + i * 8);
            if (!IsReadable(scene, 0x4E0)) continue;
            if (*(byte*)(scene + SCENE_DELETED) != 0) continue;
            if (*(byte*)(scene + SCENE_SUSPENDED) != 0) continue;

            string name = ModTheMewCore.SafeReadGStringPub(scene + SCENE_NAME);
            if (string.IsNullOrEmpty(name)) continue;

            if (string.Equals(name, "Battle", StringComparison.Ordinal))
                battleActive = true;
            else if (string.Equals(name, "House", StringComparison.Ordinal))
            {
                houseActive = true;
                foundHouseScene = scene;
            }
            else if (string.Equals(name, "MainMenu", StringComparison.Ordinal))
                menuActive = true;
            else if (string.Equals(name, "Shared", StringComparison.Ordinal))
                sharedActive = true;
            else if (string.IsNullOrEmpty(otherActive))
                otherActive = name;
        }
    }

    /// <summary>
    /// Thread-safe, purely read-only lookup of a non-deleted, non-suspended `Scene*` by name
    /// (e.g. `"Battle"`, `"House"`, `"MainMenu"`) from `MewDirector`'s active scene vector.
    /// </summary>
    internal static nint FindActiveScenePtr(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return 0;

        nint md = ResolveMewDirectorReadOnly();
        if (!IsReadable(md, 0x790))
            return 0;

        nint director = *(nint*)(md + COMP_DIRECTOR);
        if (!IsReadable(director, 0x30))
            return 0;

        nint vecAddr = director + DIRECTOR_SCENES_BEGIN;
        if (!IsReadable(vecAddr, 16)) return 0;
        nint begin = *(nint*)(vecAddr + 0);
        nint end = *(nint*)(vecAddr + 8);
        if (begin == 0 || end <= begin) return 0;

        long byteLen = (long)(end - begin);
        if ((byteLen & 7) != 0) return 0;
        long count = byteLen / 8;
        if (count <= 0 || count > 32 || !IsReadable(begin, (int)byteLen))
            return 0;

        for (int i = 0; i < (int)count; i++)
        {
            nint scene = *(nint*)(begin + i * 8);
            if (!IsReadable(scene, 0x4E0)) continue;
            if (*(byte*)(scene + SCENE_DELETED) != 0) continue;
            if (*(byte*)(scene + SCENE_SUSPENDED) != 0) continue;

            string name = ModTheMewCore.SafeReadGStringPub(scene + SCENE_NAME);
            if (string.Equals(name, sceneName, StringComparison.Ordinal))
                return scene;
        }
        return 0;
    }

    internal static nint GetFirstSceneComponent(nint scene, int typeId)
    {
        if (!IsReadable(scene, SCENE_COMP_LISTS + 8) || typeId < 0)
            return 0;

        nint lists = *(nint*)(scene + SCENE_COMP_LISTS);
        if (lists == 0)
            return 0;

        nint slot = lists + typeId * 0x10;
        if (!IsReadable(slot, 0x10))
            return 0;

        int count = *(int*)(slot + 0x04);
        nint items = *(nint*)(slot + 0x08);
        if (count <= 0 || items == 0 || !IsReadable(items, 8))
            return 0;

        return *(nint*)items;
    }

    private static bool IsReadable(nint addr, int size)
        => addr != 0 && ModTheMewCore.IsReadablePub(addr, size);
}
