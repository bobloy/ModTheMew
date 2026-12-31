# Core, Hooks, Mod Lifecycle, Storage & Resolver API

Core platform APIs available to every Lua mod: per-mod isolated context (`mod.*`), persistent JSON config and storage, EventBus management, hot-reload, cross-mod shared APIs, JSON encoding, engine symbol lookup, and debug utilities. See [Your First Lua Mod](../getting_started/first_mod.md) and [Mod Lifecycle & Storage](../modding_api.md).

## `mod`: Per-Mod Isolated Context (`mod.config`, `mod.storage`, `mod.include`) {: #mod }

Every packaged mod executes inside an isolated `_ENV` with its own `mod` table exposing metadata fields ([`MewModContext`](#struct-mewmodcontext)) and the scoped helpers below.

<div class="api-jump-list"><a href="#mod-log">log</a><a href="#mod-include">include</a><a href="#mod-prefix">prefix</a><a href="#mod-postfix">postfix</a><a href="#mod-registerapi">registerApi</a></div>

### log {: .api-func-heading #mod-log }
<div class="api-sig"><span class="sig-ns">mod.</span><span class="sig-name">log</span><span class="sig-punct">(</span><span class="sig-param">msg</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Write a log entry prefixed with `[Mod:<mod.id>]` to `modthemew.log` and the F8 HUD.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">msg</span> <span class="api-type">string</span>: Message text to log

</div>

</div>

### include {: .api-func-heading #mod-include }
<div class="api-sig"><span class="sig-ns">mod.</span><span class="sig-name">include</span><span class="sig-punct">(</span><span class="sig-param">relPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">any</span></div>
<div class="api-body" markdown="1">

Execute another Lua file relative to `mod.dir` inside this mod's isolated `_ENV` (sandboxed against `..` traversal).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">relPath</span> <span class="api-type">string</span>: Relative path such as `"rules/scoring.lua"` or `"helpers"`

</div>

</div>

### prefix {: .api-func-heading #mod-prefix }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mod.</span><span class="sig-name">prefix</span><span class="sig-punct">(</span><br>    <span class="sig-param">eventName</span><span class="sig-punct">:</span> <span class="sig-type">MewEventName | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table): boolean | nil</span><span class="sig-punct">,</span><br>    <span class="sig-param">priority?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Subscribe a cancellable prefix hook automatically tagged with `mod.id`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">eventName</span> <span class="api-type">MewEventName | string</span>: EventBus hook name to subscribe to
- <span class="api-param-name">fn</span> <span class="api-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table): boolean | nil</span>: Prefix callback; return `false` or call `ctx.cancel()` to cancel
- <span class="api-param-name">priority</span> <span class="api-type">integer</span> *(optional)*: Priority order (0-9 framework, 10-49 core, 50-99 libraries, 100+ mods; default 100)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `subscriptionId`: Handle accepted by `mew.hooks.off`
</div>

```lua
mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end
    if ctx.backstab then
        ctx.damage = ctx.damage + 2
    end
end, 80)
```

</div>

### postfix {: .api-func-heading #mod-postfix }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mod.</span><span class="sig-name">postfix</span><span class="sig-punct">(</span><br>    <span class="sig-param">eventName</span><span class="sig-punct">:</span> <span class="sig-type">MewEventName | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table)</span><span class="sig-punct">,</span><br>    <span class="sig-param">priority?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Subscribe a postfix hook automatically tagged with `mod.id`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">eventName</span> <span class="api-type">MewEventName | string</span>: EventBus hook name to subscribe to
- <span class="api-param-name">fn</span> <span class="api-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table)</span>: Postfix callback executed after the engine operation completes
- <span class="api-param-name">priority</span> <span class="api-type">integer</span> *(optional)*: Execution priority order (default `100`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `subscriptionId`: Handle accepted by `mew.hooks.off`
</div>

</div>

### registerApi {: .api-func-heading #mod-registerapi }
<div class="api-sig"><span class="sig-ns">mod.</span><span class="sig-name">registerApi</span><span class="sig-punct">(</span><span class="sig-param">apiName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">tbl</span><span class="sig-punct">:</span> <span class="sig-type">table</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Publish a shared cross-mod Lua API table owned by `mod.id` (retrievable via `mew.api.get(apiName)`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">apiName</span> <span class="api-type">string</span>: Unique shared API identifier
- <span class="api-param-name">tbl</span> <span class="api-type">table</span>: Lua table of exported functions and data

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when registered cleanly
</div>

</div>

## `mod.config` / `mod.storage`: Persistent JSON Store {: #mod-store }

Both `mod.config` (`lua_mods/<id>/config.json`) and `mod.storage` (`mod_storage/<id>.json`) are `MewModStore` instances supporting direct table indexing (`mod.config.enabled = true`) as well as explicit methods. Neither touches Mewgenics `.sav` files.

```lua
mod.config.defaults({ tier = 1, announce = true })
local tier = mod.config.get("tier", 1)
mod.storage.set("wins", (mod.storage.get("wins", 0)) + 1)
```

<div class="api-jump-list"><a href="#mod-store-get">get</a><a href="#mod-store-set">set</a><a href="#mod-store-has">has</a><a href="#mod-store-delete">delete</a><a href="#mod-store-defaults">defaults</a><a href="#mod-store-clear">clear</a><a href="#mod-store-save">save</a><a href="#mod-store-reload">reload</a><a href="#mod-store-all">all</a><a href="#mod-store-path">path</a></div>

### get {: .api-func-heading #mod-store-get }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">defaultValue?</span><span class="sig-punct">:</span> <span class="sig-type">any</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">any</span></div>
<div class="api-body" markdown="1">

Read a key from persistent JSON config/storage, returning `defaultValue` when absent.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Key name to read
- <span class="api-param-name">defaultValue</span> <span class="api-type">any</span> *(optional)*: Fallback value returned when `key` is absent

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">any</span> `value`: Stored value or `defaultValue`
</div>

</div>

### set {: .api-func-heading #mod-store-set }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">set</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">any</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a JSON-serializable value (boolean, number, string, list, or nested table) and persist atomically.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Key name to write
- <span class="api-param-name">value</span> <span class="api-type">any</span>: JSON-serializable value to persist

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written atomically to disk
</div>

</div>

### has {: .api-func-heading #mod-store-has }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">has</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `key` exists in this store.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Key name to check

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `exists`: True if `key` is present
</div>

</div>

### delete {: .api-func-heading #mod-store-delete }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">delete</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Remove a key from the store.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Key name to delete

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True if `key` existed and was removed
</div>

</div>

### defaults {: .api-func-heading #mod-store-defaults }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">defaults</span><span class="sig-punct">(</span><span class="sig-param">defaultsTbl</span><span class="sig-punct">:</span> <span class="sig-type">table&lt;string, any&gt;</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Populate missing keys from `defaultsTbl` without overwriting user-configured keys.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">defaultsTbl</span> <span class="api-type">table&lt;string, any&gt;</span>: Default key-value pairs to merge when absent

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `addedCount`: Number of newly populated keys
</div>

</div>

### clear {: .api-func-heading #mod-store-clear }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">clear</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Clear all keys in this mod's store.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when cleared and persisted
</div>

</div>

### save {: .api-func-heading #mod-store-save }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">save</span><span class="sig-punct">(</span><span class="sig-param">newTable?</span><span class="sig-punct">:</span> <span class="sig-type">table&lt;string, any&gt;</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Flush current values (or replace all values with `newTable`) atomically to disk.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">newTable</span> <span class="api-type">table&lt;string, any&gt;</span> *(optional)*: Optional full replacement table to save

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when flushed cleanly
</div>

</div>

### reload {: .api-func-heading #mod-store-reload }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">reload</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, any&gt;</span></div>
<div class="api-body" markdown="1">

Force-reload values from disk (`lua_mods/<id>/config.json` or `mod_storage/<id>.json`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, any&gt;</span> `data`: Reloaded key-value table
</div>

</div>

### all {: .api-func-heading #mod-store-all }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">all</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, any&gt;</span></div>
<div class="api-body" markdown="1">

Return a snapshot copy of all stored key-value pairs.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, any&gt;</span> `data`: Shallow snapshot of all stored entries
</div>

</div>

### path {: .api-func-heading #mod-store-path }
<div class="api-sig"><span class="sig-ns">mod.config.</span><span class="sig-name">path</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the resolved absolute JSON file path on disk.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `filePath`: Absolute path to the backing JSON file
</div>

</div>

## `mew.hooks`: EventBus Subscription & Hook Inspection {: #mew-hooks }

Subscribe or unsubscribe EventBus listeners globally, emit custom cross-mod events, and inspect active Lua and native hooks.

<div class="api-jump-list"><a href="#mew-hooks-prefix">prefix</a><a href="#mew-hooks-postfix">postfix</a><a href="#mew-hooks-on">on</a><a href="#mew-hooks-off">off</a><a href="#mew-hooks-emit">emit</a><a href="#mew-hooks-list">list</a><a href="#mew-hooks-nativecount">nativeCount</a><a href="#mew-hooks-nativelist">nativeList</a></div>

### prefix {: .api-func-heading #mew-hooks-prefix }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.hooks.</span><span class="sig-name">prefix</span><span class="sig-punct">(</span><br>    <span class="sig-param">eventName</span><span class="sig-punct">:</span> <span class="sig-type">MewEventName | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table): boolean | nil</span><span class="sig-punct">,</span><br>    <span class="sig-param">priority?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Subscribe a cancellable prefix handler on the EventBus.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">eventName</span> <span class="api-type">MewEventName | string</span>: EventBus hook name to subscribe to
- <span class="api-param-name">fn</span> <span class="api-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table): boolean | nil</span>: Prefix callback; return `false` or call `ctx.cancel()` to cancel
- <span class="api-param-name">priority</span> <span class="api-type">integer</span> *(optional)*: Execution priority order (default `100`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `subscriptionId`: Handle accepted by `mew.hooks.off`
</div>

</div>

### postfix {: .api-func-heading #mew-hooks-postfix }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.hooks.</span><span class="sig-name">postfix</span><span class="sig-punct">(</span><br>    <span class="sig-param">eventName</span><span class="sig-punct">:</span> <span class="sig-type">MewEventName | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table)</span><span class="sig-punct">,</span><br>    <span class="sig-param">priority?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Subscribe a postfix handler on the EventBus.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">eventName</span> <span class="api-type">MewEventName | string</span>: EventBus hook name to subscribe to
- <span class="api-param-name">fn</span> <span class="api-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table)</span>: Postfix callback executed after the engine operation completes
- <span class="api-param-name">priority</span> <span class="api-type">integer</span> *(optional)*: Execution priority order (default `100`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `subscriptionId`: Handle accepted by `mew.hooks.off`
</div>

</div>

### on {: .api-func-heading #mew-hooks-on }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.hooks.</span><span class="sig-name">on</span><span class="sig-punct">(</span><br>    <span class="sig-param">eventName</span><span class="sig-punct">:</span> <span class="sig-type">MewEventName | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table): boolean | nil</span><span class="sig-punct">,</span><br>    <span class="sig-param">priority?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Alias for `mew.hooks.prefix` subscribing a priority-ordered handler on the EventBus.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">eventName</span> <span class="api-type">MewEventName | string</span>: EventBus hook name to subscribe to
- <span class="api-param-name">fn</span> <span class="api-type">fun(ctx: <a href="../events/#struct-hookeventbase">HookEventBase</a> | table): boolean | nil</span>: Prefix callback; return `false` or call `ctx.cancel()` to cancel
- <span class="api-param-name">priority</span> <span class="api-type">integer</span> *(optional)*: Execution priority order (default `100`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `subscriptionId`: Handle accepted by `mew.hooks.off`
</div>

</div>

### off {: .api-func-heading #mew-hooks-off }
<div class="api-sig"><span class="sig-ns">mew.hooks.</span><span class="sig-name">off</span><span class="sig-punct">(</span><span class="sig-param">subscriptionId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Remove an active hook subscription by ID.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">subscriptionId</span> <span class="api-type">integer</span>: Subscription handle returned by `prefix`, `postfix`, or `on`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True if the subscription existed and was removed
</div>

</div>

### emit {: .api-func-heading #mew-hooks-emit }
<div class="api-sig"><span class="sig-ns">mew.hooks.</span><span class="sig-name">emit</span><span class="sig-punct">(</span><span class="sig-param">eventName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">ctx?</span><span class="sig-punct">:</span> <span class="sig-type">table</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Emit a custom cross-mod event (runs prefix handlers, then postfix unless canceled).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">eventName</span> <span class="api-type">string</span>: Custom event identifier (for example `"my_mod.waveStarted"`)
- <span class="api-param-name">ctx</span> <span class="api-type">table</span> *(optional)*: Mutable context table passed to subscribers

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `allowed`: True if NOT canceled by any prefix handler
</div>

</div>

### list {: .api-func-heading #mew-hooks-list }
<div class="api-sig"><span class="sig-ns">mew.hooks.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewhooksubscriptioninfo">MewHookSubscriptionInfo</a>[]</span></div>
<div class="api-body" markdown="1">

Return a snapshot of all active prefix and postfix Lua hook subscriptions.

</div>

### nativeCount {: .api-func-heading #mew-hooks-nativecount }
<div class="api-sig"><span class="sig-ns">mew.hooks.</span><span class="sig-name">nativeCount</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return count of native C-ABI inline hooks registered through `ModTheMewBoot.dll`.

</div>

### nativeList {: .api-func-heading #mew-hooks-nativelist }
<div class="api-sig"><span class="sig-ns">mew.hooks.</span><span class="sig-name">nativeList</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewnativehookinfo">MewNativeHookInfo</a>[]</span></div>
<div class="api-body" markdown="1">

Return metadata for all native C-ABI inline hooks registered through `ModTheMewBoot.dll`.

</div>

## `mew.mods`: Package Discovery & Hot-Reload {: #mew-mods }

Inspect discovered Lua mod packages and loose scripts, check loaded dependencies, count native DLL plugins, and trigger safe main-thread hot-reloads.

<div class="api-jump-list"><a href="#mew-mods-list">list</a><a href="#mew-mods-isloaded">isLoaded</a><a href="#mew-mods-plugins">plugins</a><a href="#mew-mods-reload">reload</a></div>

### list {: .api-func-heading #mew-mods-list }
<div class="api-sig"><span class="sig-ns">mew.mods.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewmodinfo">MewModInfo</a>[]</span></div>
<div class="api-body" markdown="1">

Return metadata and load status for every discovered packaged folder mod and loose Lua script in `lua_mods/`.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewmodinfo">MewModInfo</a>[]</span> `mods`: Array of discovered mod descriptors
</div>

</div>

### isLoaded {: .api-func-heading #mew-mods-isloaded }
<div class="api-sig"><span class="sig-ns">mew.mods.</span><span class="sig-name">isLoaded</span><span class="sig-punct">(</span><span class="sig-param">id</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the mod with identifier `id` (case-insensitive) is currently loaded.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">id</span> <span class="api-type">string</span>: Mod ID from `mod.json`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `loaded`: True if loaded cleanly
</div>

</div>

### plugins {: .api-func-heading #mew-mods-plugins }
<div class="api-sig"><span class="sig-ns">mew.mods.</span><span class="sig-name">plugins</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return count of loaded native C/C++/C# plugins in `<boot_dir>\plugins\*.dll`.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Number of active native plugins
</div>

</div>

### reload {: .api-func-heading #mew-mods-reload }
<div class="api-sig"><span class="sig-ns">mew.mods.</span><span class="sig-name">reload</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Schedule a safe main-thread teardown and hot-reload of all Lua mods.

</div>

## `mew.api`: Cross-Mod Shared Lua API Registry {: #mew-api }

Publish and consume shared Lua libraries across mods (such as `difficulty_rework` or `chronomancer_class`). Declare dependencies in `mod.json` so providers load before consumers.

```lua
local rework = mew.api.get("difficulty_rework")
if rework then
    mod.log("Loaded shared difficulty_rework API")
end
```

### register {: .api-func-heading #mew-api-register }
<div class="api-sig"><span class="sig-ns">mew.api.</span><span class="sig-name">register</span><span class="sig-punct">(</span><span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">tbl</span><span class="sig-punct">:</span> <span class="sig-type">table</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Register a shared cross-mod Lua API table under `name` so dependent mods can retrieve it via `mew.api.get(name)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">name</span> <span class="api-type">string</span>: Unique shared API identifier (for example `"difficulty_rework"`, `"chronomancer_class"`)
- <span class="api-param-name">tbl</span> <span class="api-type">table</span>: Lua table of exported functions and state

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when registered successfully
</div>

</div>

### get {: .api-func-heading #mew-api-get }
<div class="api-sig"><span class="sig-ns">mew.api.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil</span></div>
<div class="api-body" markdown="1">

Retrieve a shared Lua API table registered by another mod, or `nil` if unavailable.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">name</span> <span class="api-type">string</span>: Registered shared API identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table | nil</span> `api`: Exported API table, or `nil` if not registered
</div>

</div>

### list {: .api-func-heading #mew-api-list }
<div class="api-sig"><span class="sig-ns">mew.api.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, string&gt;</span></div>
<div class="api-body" markdown="1">

Return a table mapping every registered shared API name to its owning mod ID.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, string&gt;</span> `owners`: Map of `apiName -> ownerModId`
</div>

</div>

## `mew.json`: JSON Encoding & Decoding {: #mew-json }

Encode Lua values to JSON strings and decode JSON strings back into Lua values.

### encode {: .api-func-heading #mew-json-encode }
<div class="api-sig"><span class="sig-ns">mew.json.</span><span class="sig-name">encode</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">any</span><span class="sig-punct">, </span><span class="sig-param">indented?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Serialize a Lua primitive, array, or nested table to a JSON string.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">any</span>: Lua value to encode
- <span class="api-param-name">indented</span> <span class="api-type">boolean</span> *(optional)*: Pretty-print with indentation when true (default `false`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `jsonText`: Encoded JSON string
</div>

</div>

### decode {: .api-func-heading #mew-json-decode }
<div class="api-sig"><span class="sig-ns">mew.json.</span><span class="sig-name">decode</span><span class="sig-punct">(</span><span class="sig-param">jsonText</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">any</span></div>
<div class="api-body" markdown="1">

Parse a JSON string into a Lua primitive, array, or table (returns `nil` on parse error).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">jsonText</span> <span class="api-type">string</span>: Raw JSON string to decode

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">any</span> `value`: Decoded Lua value, or `nil` on syntax error
</div>

</div>

## `mew.resolver`: Engine Symbol Resolver, Version Detection & RTTI TypeIDs {: #mew-resolver }

Look up self-healing game function addresses (143 targets across Mewgenics `v1.1` and `v1.2+`), detect whether the running binary is `v1.2` beta or newer, and query runtime MSVC RTTI Component TypeIDs.

```lua
if mew.resolver.isV12() then
    mod.log("Running on Mewgenics v1.2+ (House TypeID=" .. tostring(mew.resolver.typeId("House")) .. ")")
end
```

<div class="api-jump-list"><a href="#mew-resolver-status">status</a><a href="#mew-resolver-get">get</a><a href="#mew-resolver-isv12">isV12</a><a href="#mew-resolver-typeid">typeId</a><a href="#mew-resolver-typeids">typeIds</a></div>

### status {: .api-func-heading #mew-resolver-status }
<div class="api-sig"><span class="sig-ns">mew.resolver.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, <a href="#struct-mewresolvedtarget">MewResolvedTarget</a>&gt;</span></div>
<div class="api-body" markdown="1">

Return the full self-healing `GameResolver` status map keyed by canonical target name (all 143 engine targets across Mewgenics `v1.1` and `v1.2+`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, <a href="#struct-mewresolvedtarget">MewResolvedTarget</a>&gt;</span> `targets`: Map of `targetKey -> MewResolvedTarget`
</div>

</div>

### get {: .api-func-heading #mew-resolver-get }
<div class="api-sig"><span class="sig-ns">mew.resolver.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewresolvedtarget">MewResolvedTarget</a> | nil</span></div>
<div class="api-body" markdown="1">

Look up resolution status and hex RVA for a single canonical target key or C++ symbol alias, returning `nil` if unknown.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Canonical target key or C++ symbol alias

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewresolvedtarget">MewResolvedTarget</a> | nil</span> `target`: Resolved target entry, or `nil`
</div>

</div>

### isV12 {: .api-func-heading #mew-resolver-isv12 }
<div class="api-sig"><span class="sig-ns">mew.resolver.</span><span class="sig-name">isV12</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when running on Mewgenics `v1.2` beta ("Butch Jobs") or newer (detected automatically via runtime MSVC RTTI Component TypeIDs).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `isV12`: True on Mewgenics `v1.2+`, false on `v1.0`/`v1.1`
</div>

</div>

### typeId {: .api-func-heading #mew-resolver-typeid }
<div class="api-sig"><span class="sig-ns">mew.resolver.</span><span class="sig-name">typeId</span><span class="sig-punct">(</span><span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer | nil</span></div>
<div class="api-body" markdown="1">

Resolve a runtime ECS Component TypeID by short class name (for example `"House"`, `"MainMenu"`, `"TurnControl"`, `"Passive"`, `"Status"`, `"PlayerBrain"`) or full MSVC RTTI descriptor string (`".?AVHouse@glaiel@@"`). Returns `nil` if the class is not found in the loaded binary.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">name</span> <span class="api-type">string</span>: Short class name or full MSVC RTTI descriptor string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer | nil</span> `typeId`: Resolved runtime Component TypeID, or `nil` if unresolved
</div>

</div>

### typeIds {: .api-func-heading #mew-resolver-typeids }
<div class="api-sig"><span class="sig-ns">mew.resolver.</span><span class="sig-name">typeIds</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewresolvertypeids">MewResolverTypeIds</a></span></div>
<div class="api-body" markdown="1">

Return a snapshot of all cached runtime Component TypeIDs keyed by short class name alongside `isV12OrNewer` and `sceneCreateMainMenuTakesEntity` capability flags.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewresolvertypeids">MewResolverTypeIds</a></span> `typeIds`: Cached Component TypeID map and `v1.2+` ABI flags
</div>

</div>

## `mew.ctrl`: Console & Debug Helpers {: #mew-ctrl }

Convenience wrappers over engine debug console commands, progression unlocks, and replay macros. For production gameplay mods, prefer high-level APIs (`mew.combat`, `mew.house`, `mew.world`) over console injection.

<div class="api-jump-list"><a href="#mew-ctrl-console">console</a><a href="#mew-ctrl-consolewait">consoleWait</a><a href="#mew-ctrl-hp1">hp1</a><a href="#mew-ctrl-hp999">hp999</a><a href="#mew-ctrl-givecoins">giveCoins</a><a href="#mew-ctrl-givefood">giveFood</a><a href="#mew-ctrl-giveitem">giveItem</a><a href="#mew-ctrl-giveitemset">giveItemSet</a><a href="#mew-ctrl-giverandomitems">giveRandomItems</a><a href="#mew-ctrl-setday">setDay</a><a href="#mew-ctrl-skiptutorial">skipTutorial</a><a href="#mew-ctrl-softreset">softReset</a><a href="#mew-ctrl-showdebug">showDebug</a><a href="#mew-ctrl-hidedebug">hideDebug</a><a href="#mew-ctrl-unlockall">unlockAll</a><a href="#mew-ctrl-unlockadventure">unlockAdventure</a><a href="#mew-ctrl-unlockclass">unlockClass</a><a href="#mew-ctrl-bind">bind</a><a href="#mew-ctrl-bindpassive">bindPassive</a><a href="#mew-ctrl-killall">killAll</a><a href="#mew-ctrl-win">win</a><a href="#mew-ctrl-refreshturn">refreshTurn</a><a href="#mew-ctrl-setspeed">setSpeed</a><a href="#mew-ctrl-aitakeover">aiTakeover</a><a href="#mew-ctrl-spawnenemy">spawnEnemy</a><a href="#mew-ctrl-kill">kill</a><a href="#mew-ctrl-macrorecord">macroRecord</a><a href="#mew-ctrl-macrostop">macroStop</a><a href="#mew-ctrl-macrorun">macroRun</a><a href="#mew-ctrl-macropause">macroPause</a><a href="#mew-ctrl-replaytest">replayTest</a><a href="#mew-ctrl-replaytestfast">replayTestFast</a><a href="#mew-ctrl-cleareffects">clearEffects</a><a href="#mew-ctrl-refreshcombat">refreshCombat</a><a href="#mew-ctrl-currentday">currentDay</a></div>

### Console & Game State

Execute raw console commands and adjust campaign state or debug overlays.

#### console {: .api-func-heading #mew-ctrl-console }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">console</span><span class="sig-punct">(</span><span class="sig-param">cmd</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Execute a raw engine debug console command string via keystroke injection.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">cmd</span> <span class="api-type">string</span>: Console command line to execute

</div>

</div>

#### consoleWait {: .api-func-heading #mew-ctrl-consolewait }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">consoleWait</span><span class="sig-punct">(</span><span class="sig-param">cmd</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">ms</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Execute a raw engine debug console command and sleep `ms` milliseconds for processing.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">cmd</span> <span class="api-type">string</span>: Console command line to execute
- <span class="api-param-name">ms</span> <span class="api-type">integer</span>: Delay in milliseconds after sending the command

</div>

</div>

#### setDay {: .api-func-heading #mew-ctrl-setday }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">setDay</span><span class="sig-punct">(</span><span class="sig-param">day</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Set the campaign day counter via debug console (`set_day`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">day</span> <span class="api-type">integer</span>: Target campaign day number

</div>

</div>

#### currentDay {: .api-func-heading #mew-ctrl-currentday }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">currentDay</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the current campaign day counter directly (`-1` if unavailable).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `day`: Current campaign day
</div>

</div>

#### skipTutorial {: .api-func-heading #mew-ctrl-skiptutorial }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">skipTutorial</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Skip the onboarding tutorial via debug console (`skip_tutorial`).

</div>

#### softReset {: .api-func-heading #mew-ctrl-softreset }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">softReset</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Trigger an engine soft reset via debug console (`soft_reset`).

</div>

#### showDebug {: .api-func-heading #mew-ctrl-showdebug }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">showDebug</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Display the engine debug overlay (`showdebug`).

</div>

#### hideDebug {: .api-func-heading #mew-ctrl-hidedebug }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">hideDebug</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Hide the engine debug overlay (`hidedebug`).

</div>

### Combat & Spawning

Debug combat shortcuts, ability binding, speed control, and enemy spawning.

#### hp1 {: .api-func-heading #mew-ctrl-hp1 }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">hp1</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Set all player cats in combat to 1 HP (wraps console command `1hp`).

</div>

#### hp999 {: .api-func-heading #mew-ctrl-hp999 }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">hp999</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Set all player cats in combat to 999 HP (wraps console command `999`).

</div>

#### killAll {: .api-func-heading #mew-ctrl-killall }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">killAll</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Kill all enemies in the active combat encounter (`killall`).

</div>

#### win {: .api-func-heading #mew-ctrl-win }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">win</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Win the active combat encounter immediately (`win`).

</div>

#### refreshTurn {: .api-func-heading #mew-ctrl-refreshturn }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">refreshTurn</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Refresh the current combat turn (`refresh_turn`).

</div>

#### setSpeed {: .api-func-heading #mew-ctrl-setspeed }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">setSpeed</span><span class="sig-punct">(</span><span class="sig-param">mult</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Set combat animation speed via debug console (`set_speed`). Prefer `mew.combat.setCombatSpeed` for direct memory writes without console injection.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">mult</span> <span class="api-type">integer</span>: Integer speed multiplier

</div>

</div>

#### aiTakeover {: .api-func-heading #mew-ctrl-aitakeover }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">aiTakeover</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Toggle AI takeover of player units in combat (`niftakeover`).

</div>

#### spawnEnemy {: .api-func-heading #mew-ctrl-spawnenemy }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">spawnEnemy</span><span class="sig-punct">(</span><span class="sig-param">enemyId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Spawn an enemy unit by GON ID via debug console (`spawn_enemy`). Prefer `mew.combat.spawnUnit` for coordinate-targeted spawning.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enemyId</span> <span class="api-type">string</span>: Enemy GON definition ID

</div>

</div>

#### kill {: .api-func-heading #mew-ctrl-kill }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">kill</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Kill the currently targeted unit via debug console (`kill`).

</div>

#### bind {: .api-func-heading #mew-ctrl-bind }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">bind</span><span class="sig-punct">(</span><span class="sig-param">abilityId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Bind an ability or item onto the selected cat via debug console (`bind`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">abilityId</span> <span class="api-type">string</span>: Ability or item GON identifier

</div>

</div>

#### bindPassive {: .api-func-heading #mew-ctrl-bindpassive }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">bindPassive</span><span class="sig-punct">(</span><span class="sig-param">passiveId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Bind a passive onto the selected cat via debug console (`bind_passive`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">passiveId</span> <span class="api-type">string</span>: Passive GON identifier

</div>

</div>

#### clearEffects {: .api-func-heading #mew-ctrl-cleareffects }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">clearEffects</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Clear temporary visual status effects on cats (`DebugClearCatTempEffects`).

</div>

#### refreshCombat {: .api-func-heading #mew-ctrl-refreshcombat }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">refreshCombat</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Trigger a background heap stat-pattern scan to refresh the combat fighter cache.

</div>

### Economy & Progression

Grant test resources, items, and progression unlocks.

#### giveCoins {: .api-func-heading #mew-ctrl-givecoins }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">giveCoins</span><span class="sig-punct">(</span><span class="sig-param">amount</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Grant `amount` coins to the player via debug console (`ObtainCoins`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">amount</span> <span class="api-type">integer</span>: Coin quantity to grant

</div>

</div>

#### giveFood {: .api-func-heading #mew-ctrl-givefood }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">giveFood</span><span class="sig-punct">(</span><span class="sig-param">amount</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Grant `amount` food to the player via debug console (`ObtainFood`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">amount</span> <span class="api-type">integer</span>: Food quantity to grant

</div>

</div>

#### giveItem {: .api-func-heading #mew-ctrl-giveitem }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">giveItem</span><span class="sig-punct">(</span><span class="sig-param">itemId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Grant a specific item by GON identifier via debug console (`ObtainItem`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">itemId</span> <span class="api-type">string</span>: Item GON identifier

</div>

</div>

#### giveItemSet {: .api-func-heading #mew-ctrl-giveitemset }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">giveItemSet</span><span class="sig-punct">(</span><span class="sig-param">setName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Grant an entire item set by name via debug console (`ObtainItemSet`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">setName</span> <span class="api-type">string</span>: Item set identifier

</div>

</div>

#### giveRandomItems {: .api-func-heading #mew-ctrl-giverandomitems }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">giveRandomItems</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Grant random items via debug console (`ObtainRandomItems`).

</div>

#### unlockAll {: .api-func-heading #mew-ctrl-unlockall }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">unlockAll</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Trigger all campaign progression unlocks via debug console (`TriggerAllProgressionUnlocks`).

</div>

#### unlockAdventure {: .api-func-heading #mew-ctrl-unlockadventure }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">unlockAdventure</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Unlock all adventure areas and content via debug console (`UnlockAllAdventureContent`).

</div>

#### unlockClass {: .api-func-heading #mew-ctrl-unlockclass }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">unlockClass</span><span class="sig-punct">(</span><span class="sig-param">className</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Unlock a specific class collar via debug console (`UnlockClass`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">className</span> <span class="api-type">string</span>: Class collar GON name (for example `"Mage"`, `"Hunter"`)

</div>

</div>

### Macros & Replay Tests

Record, play back, and verify engine input macros.

#### macroRecord {: .api-func-heading #mew-ctrl-macrorecord }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">macroRecord</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Start recording an engine input macro (`macro_record`).

</div>

#### macroStop {: .api-func-heading #mew-ctrl-macrostop }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">macroStop</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Stop recording an engine input macro (`macro_stop`).

</div>

#### macroRun {: .api-func-heading #mew-ctrl-macrorun }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">macroRun</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Play back a recorded engine input macro (`macro_run`).

</div>

#### macroPause {: .api-func-heading #mew-ctrl-macropause }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">macroPause</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Pause playback of an engine input macro (`macro_pause`).

</div>

#### replayTest {: .api-func-heading #mew-ctrl-replaytest }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">replayTest</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Run the built-in engine replay test (`replay_test`).

</div>

#### replayTestFast {: .api-func-heading #mew-ctrl-replaytestfast }
<div class="api-sig"><span class="sig-ns">mew.ctrl.</span><span class="sig-name">replayTestFast</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Run the built-in fast engine replay test (`replay_test_fast`).

</div>

## `mew.scanner`: Read-Only `.rdata` String Lookup {: #mew-scanner }

Locate exact ASCII string constants inside `Mewgenics.exe`'s `.rdata` section for diagnostics and research.

### findString {: .api-func-heading #mew-scanner-findstring }
<div class="api-sig"><span class="sig-ns">mew.scanner.</span><span class="sig-name">findString</span><span class="sig-punct">(</span><span class="sig-param">target</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer | nil</span></div>
<div class="api-body" markdown="1">

Search `Mewgenics.exe`'s `.rdata` section for the first exact ASCII string match and return its virtual address, or `nil` if not found.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">target</span> <span class="api-type">string</span>: Exact ASCII string to locate in `.rdata`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer | nil</span> `address`: Virtual memory address of the first match, or `nil`
</div>

</div>

## `mew.events`: Legacy Event Callback Registry {: #mew-events }

Legacy untyped event listener table retained for backward compatibility.

!!! note "Prefer EventBus Hooks"
    New mods should subscribe via [`mod.prefix`](#mod-prefix) / [`mod.postfix`](#mod-postfix) or [`mew.hooks.prefix`](#mew-hooks-prefix) for priority ordering, cancellation, and fault isolation.

### on {: .api-func-heading #mew-events-on }
<div class="api-sig"><span class="sig-ns">mew.events.</span><span class="sig-name">on</span><span class="sig-punct">(</span><span class="sig-param">eventName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">callback</span><span class="sig-punct">:</span> <span class="sig-type">fun(...: any)</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Register a legacy event callback by name. Prefer `mod.prefix` / `mod.postfix` or `mew.hooks.prefix` / `mew.hooks.postfix` for priority-ordered EventBus hooks.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">eventName</span> <span class="api-type">string</span>: Legacy event identifier
- <span class="api-param-name">callback</span> <span class="api-type">fun(...: any)</span>: Callback function invoked when the event fires

</div>

</div>

## `mew.*`: Root Utility & Memory Helpers {: #mew }

Top-level logging, direct command execution, and low-level memory inspection helpers on the global `mew` table (alongside scalar fields `mew.version`, `mew.gameBase`, and `mew.gameSize`).

<div class="api-jump-list"><a href="#mew-log">log</a><a href="#mew-readint">readInt</a><a href="#mew-readfloat">readFloat</a><a href="#mew-readlong">readLong</a><a href="#mew-readstring">readString</a><a href="#mew-readgstring">readGString</a><a href="#mew-readwstring">readWString</a><a href="#mew-writeint">writeInt</a><a href="#mew-writefloat">writeFloat</a><a href="#mew-dumpmem">dumpMem</a><a href="#mew-cmd">cmd</a><a href="#mew-cmdready">cmdReady</a><a href="#mew-delaycmd">delayCmd</a><a href="#mew-console">console</a><a href="#mew-probecats">probeCats</a><a href="#mew-findcats">findCats</a><a href="#mew-scancombat">scanCombat</a></div>

### Logging & Console Execution

Write to `modthemew.log` / F8 HUD and run engine console commands.

#### log {: .api-func-heading #mew-log }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">log</span><span class="sig-punct">(</span><span class="sig-param">message</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Write a message prefixed with `[Lua]` to `modthemew.log` and the F8 HUD log pane.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">message</span> <span class="api-type">string</span>: Log message text

</div>

</div>

#### cmd {: .api-func-heading #mew-cmd }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">cmd</span><span class="sig-punct">(</span><span class="sig-param">command</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Execute an engine console command directly through the captured command context (without opening the console UI). Check `mew.cmdReady()` first.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">command</span> <span class="api-type">string</span>: Console command line to execute

</div>

</div>

#### cmdReady {: .api-func-heading #mew-cmdready }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">cmdReady</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true once an engine console command context has been captured so `mew.cmd` can execute directly.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ready`: True when direct command execution is armed
</div>

</div>

#### delayCmd {: .api-func-heading #mew-delaycmd }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">delayCmd</span><span class="sig-punct">(</span><span class="sig-param">command</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">seconds</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Execute an engine console command asynchronously after sleeping `seconds` seconds on a background thread.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">command</span> <span class="api-type">string</span>: Console command line to execute
- <span class="api-param-name">seconds</span> <span class="api-type">integer</span>: Delay in seconds before execution

</div>

</div>

#### console {: .api-func-heading #mew-console }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">console</span><span class="sig-punct">(</span><span class="sig-param">command</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Execute an engine debug console command by injecting keystrokes into the game window.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">command</span> <span class="api-type">string</span>: Console command line to inject

</div>

</div>

### Low-Level Memory & Diagnostic Scans

Direct process memory read/write/dump primitives and heap diagnostic probes.

#### readInt {: .api-func-heading #mew-readint }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">readInt</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a raw 32-bit signed integer from process memory at `address` (returns `0` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address (integer or `"0x..."` hex string)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `value`: 32-bit signed integer value
</div>

!!! warning "Raw Memory Access"
    Low-level memory read and write helpers dereference raw addresses directly. Validate pointers carefully and prefer high-level `mew.combat`, `mew.house`, and `mew.world` APIs for gameplay mods.

</div>

#### readFloat {: .api-func-heading #mew-readfloat }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">readFloat</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">number</span></div>
<div class="api-body" markdown="1">

Read a raw 32-bit IEEE 754 float from process memory at `address` (returns `0` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address (integer or `"0x..."` hex string)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">number</span> `value`: 32-bit floating-point value
</div>

</div>

#### readLong {: .api-func-heading #mew-readlong }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">readLong</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a raw 64-bit signed integer from process memory at `address` (returns `0` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address (integer or `"0x..."` hex string)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `value`: 64-bit signed integer value
</div>

</div>

#### readString {: .api-func-heading #mew-readstring }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">readString</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">, </span><span class="sig-param">maxLen?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Read a null-terminated ASCII string from process memory at `address` up to `maxLen` bytes (returns `""` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address (integer or `"0x..."` hex string)
- <span class="api-param-name">maxLen</span> <span class="api-type">integer</span> *(optional)*: Maximum bytes to scan (default `256`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `text`: Decoded ASCII string
</div>

</div>

#### readGString {: .api-func-heading #mew-readgstring }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">readGString</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Read a native engine narrow string struct at `address` into a Lua string (returns `""` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address of the native narrow string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `text`: Decoded UTF-8/ASCII string
</div>

</div>

#### readWString {: .api-func-heading #mew-readwstring }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">readWString</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Read a native engine wide (UTF-16) string struct at `address` into a Lua string (returns `""` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address of the native wide string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `text`: Decoded UTF-16 string
</div>

</div>

#### writeInt {: .api-func-heading #mew-writeint }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">writeInt</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Write a raw 32-bit signed integer to process memory at `address` (returns `false` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address (integer or `"0x..."` hex string)
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: 32-bit signed integer value to write

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the write succeeded
</div>

</div>

#### writeFloat {: .api-func-heading #mew-writefloat }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">writeFloat</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Write a raw 32-bit IEEE 754 float to process memory at `address` (returns `false` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Virtual memory address (integer or `"0x..."` hex string)
- <span class="api-param-name">value</span> <span class="api-type">number</span>: 32-bit float value to write

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the write succeeded
</div>

</div>

#### dumpMem {: .api-func-heading #mew-dumpmem }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">dumpMem</span><span class="sig-punct">(</span><span class="sig-param">address</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">, </span><span class="sig-param">size?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Log and return a formatted hex and ASCII dump of `size` bytes starting at `address` (returns `""` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">address</span> <span class="api-type">integer | string</span>: Starting virtual memory address (integer or `"0x..."` hex string)
- <span class="api-param-name">size</span> <span class="api-type">integer</span> *(optional)*: Number of bytes to dump (default `64`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `dump`: Formatted hex and ASCII dump
</div>

</div>

#### probeCats {: .api-func-heading #mew-probecats }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">probeCats</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Diagnostic helper: probe memory candidates for `MewDirector` and log discovered cat records.

</div>

#### findCats {: .api-func-heading #mew-findcats }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">findCats</span><span class="sig-punct">(</span><span class="sig-param">commaSeparatedNames</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Diagnostic helper: scan live memory for one or more comma-separated cat display names and log matching pointers.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">commaSeparatedNames</span> <span class="api-type">string</span>: Comma-separated cat names (for example `"Mittens,Whiskers"`)

</div>

</div>

#### scanCombat {: .api-func-heading #mew-scancombat }
<div class="api-sig"><span class="sig-ns">mew.</span><span class="sig-name">scanCombat</span><span class="sig-punct">(</span><span class="sig-param">commaSeparatedNames</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Diagnostic helper: asynchronously scan the heap for combat `Character` structs matching comma-separated names.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">commaSeparatedNames</span> <span class="api-type">string</span>: Comma-separated combatant names to scan for

</div>

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewmodcontext">MewModContext</a><a href="#struct-mewmodinfo">MewModInfo</a><a href="#struct-mewhooksubscriptioninfo">MewHookSubscriptionInfo</a><a href="#struct-mewnativehookinfo">MewNativeHookInfo</a><a href="#struct-mewresolvedtarget">MewResolvedTarget</a><a href="#struct-mewresolvertypeids">MewResolverTypeIds</a></div>

### MewModContext {: .api-struct-heading #struct-mewmodcontext }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">string</span> | Unique mod ID from mod.json (or folder name) |
| `title` | <span class="api-type">string</span> | Human-readable mod title |
| `version` | <span class="api-type">string</span> | SemVer string (for example, "0.3.0") |
| `author` | <span class="api-type">string</span> | Mod author name |
| `dir` | <span class="api-type">string</span> | Absolute path to this mod's directory |
| `config` | <span class="api-type">MewModStore</span> | Persistent mod settings (`lua_mods/<mod.id>/config.json`) |
| `storage` | <span class="api-type">MewModStore</span> | Save-isolated persistent mod data (`mod_storage/<mod.id>.json`, never mutates `.sav`) |

</div>

### MewModInfo {: .api-struct-heading #struct-mewmodinfo }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">string</span> | Unique mod identifier from `mod.json` or filename stem |
| `title` | <span class="api-type">string</span> | Human-readable mod title |
| `version` | <span class="api-type">string</span> | Mod SemVer string |
| `author` | <span class="api-type">string</span> | Mod author name |
| `isPackage` | <span class="api-type">boolean</span> | True for packaged folder mods, false for loose scripts |
| `status` | <span class="api-type">"loaded" &#124; "skipped" &#124; "error" &#124; "disabled" &#124; "pending" &#124; string</span> | Current loader status |
| `detail` | <span class="api-type">string</span> | Chunk path or skip/error explanation |

</div>

### MewHookSubscriptionInfo {: .api-struct-heading #struct-mewhooksubscriptioninfo }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">integer</span> | Subscription handle accepted by mew.hooks.off(id) |
| `event` | <span class="api-type">string</span> | Event name |
| `phase` | <span class="api-type">"prefix" &#124; "postfix"</span> | Hook execution phase (`"prefix"` or `"postfix"`) |
| `priority` | <span class="api-type">integer</span> | Lower runs first (default 100) |
| `owner` | <span class="api-type">string</span> | Owning mod ID |
| `disabled` | <span class="api-type">boolean</span> | True if auto-disabled after 20 consecutive errors |
| `errors` | <span class="api-type">integer</span> | Consecutive error count |

</div>

### MewNativeHookInfo {: .api-struct-heading #struct-mewnativehookinfo }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `target` | <span class="api-type">string</span> | Hex target function address |
| `detour` | <span class="api-type">string</span> | Hex detour function address |
| `trampoline` | <span class="api-type">string</span> | Hex trampoline address |
| `priority` | <span class="api-type">integer</span> | Lower runs earlier in native hook chain |
| `modId` | <span class="api-type">string</span> | Native plugin or host owner ID |
| `targetName` | <span class="api-type">string</span> | Resolved GameResolver symbol key (if named) |

</div>

### MewResolvedTarget {: .api-struct-heading #struct-mewresolvedtarget }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `key` | <span class="api-type">string</span> | Canonical `GameResolver` target key |
| `method` | <span class="api-type">"anchor" &#124; "signature" &#124; string</span> | Resolution strategy used (`"anchor"` or `"signature"`) |
| `ok` | <span class="api-type">boolean</span> | True when target resolved cleanly in the current binary |
| `rva` | <span class="api-type">string</span> | Hex relative virtual address string |
| `detail` | <span class="api-type">string</span> | Diagnostic detail describing how the target was located or why it failed |

</div>

### MewResolverTypeIds {: .api-struct-heading #struct-mewresolvertypeids }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `House` | <span class="api-type">integer</span> | Runtime Component TypeID for `House` |
| `MainMenu` | <span class="api-type">integer</span> | Runtime Component TypeID for `MainMenu` |
| `MewDirector` | <span class="api-type">integer</span> | Runtime Component TypeID for `MewDirector` |
| `TacticsObject` | <span class="api-type">integer</span> | Runtime Component TypeID for `TacticsObject` |
| `TurnControl` | <span class="api-type">integer</span> | Runtime Component TypeID for `TurnControl` |
| `Passive` | <span class="api-type">integer</span> | Runtime Component TypeID for `Passive` |
| `Status` | <span class="api-type">integer</span> | Runtime Component TypeID for `Status` |
| `Level` | <span class="api-type">integer</span> | Runtime Component TypeID for `Level` |
| `PauseMenu` | <span class="api-type">integer</span> | Runtime Component TypeID for `PauseMenu` |
| `Character` | <span class="api-type">integer</span> | Runtime Component TypeID for `Character` |
| `PlayerBrain` | <span class="api-type">integer</span> | Runtime Component TypeID for `PlayerBrain` |
| `isV12OrNewer` | <span class="api-type">boolean</span> | True when running on Mewgenics `v1.2` beta or newer |
| `sceneCreateMainMenuTakesEntity` | <span class="api-type">boolean</span> | True when `SceneCreateMainMenu` takes 2 arguments on `v1.2+` |
| `[string]` | <span class="api-type">integer &#124; boolean</span> | Additional dynamically resolved Component TypeIDs keyed by short class name |

</div>
