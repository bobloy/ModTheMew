#!/usr/bin/env python3
"""
generate_api_docs.py -- Generate the MkDocs API Reference under `docs/api/`
directly from `docs/lua_types/mew.lua` (single source of truth).

Usage:
    python tools/generate_api_docs.py           # regenerate docs/api/*.md
    python tools/generate_api_docs.py --check   # exit 1 if docs/api/*.md is stale or fails hygiene checks
"""

from __future__ import annotations

import argparse
import html
import os
import re
import sys
from dataclasses import dataclass, field

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MEW_LUA_PATH = os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua")
API_DOCS_DIR = os.path.join(REPO_ROOT, "docs", "api")

# Internal diagnostic APIs kept in mew.lua for backward compatibility but omitted from public docs
INTERNAL_FUNCTIONS: frozenset[tuple[str, str]] = frozenset({
    ("MewHooksApi", "phase5"),
    ("MewHooksApi", "sdk"),
})
INTERNAL_STRUCTS: frozenset[str] = frozenset({
    "MewPhase5HookStatus",
    "MewSdkHookStatus",
})

# Editorial hygiene denylist enforced on every generated docs/api/*.md page
HYGIENE_DENYLIST: tuple[tuple[str, re.Pattern[str]], ...] = (
    ("internal phase label", re.compile(r"\bPhase\s+\d+", re.IGNORECASE)),
    ("internal decision ID", re.compile(r"\bDEC-\d+")),
    ("marketing coverage claim", re.compile("8" + r"0%\+")),
    ("raw TLS offset", re.compile(r"TLS\+0x", re.IGNORECASE)),
    ("runtime implementation jargon", re.compile(r"\b(?:NativeAOT|reflection-free)\b", re.IGNORECASE)),
    ("raw struct hex offset", re.compile(r"\+0x[0-9A-Fa-f]{2,}")),
    ("raw hex address/constant", re.compile(r"\b0x[0-9A-Fa-f]{3,}\b")),
    ("C++ engine symbol", re.compile(r"::[A-Z][A-Za-z0-9_]*")),
    ("conversational Q&A heading", re.compile(r"Are ModTheMew", re.IGNORECASE)),
)


# ── Data Model ───────────────────────────────────────────────────────────────


@dataclass
class LuaField:
    name: str
    optional: bool
    type_expr: str
    desc: str = ""


@dataclass
class LuaParam:
    name: str
    optional: bool
    type_expr: str
    desc: str = ""


@dataclass
class LuaReturn:
    type_expr: str
    name: str = ""
    desc: str = ""


@dataclass
class LuaFunction:
    owner: str
    name: str
    params_raw: str
    doc_lines: list[str] = field(default_factory=list)
    params: list[LuaParam] = field(default_factory=list)
    returns: list[LuaReturn] = field(default_factory=list)
    is_internal: bool = False


@dataclass
class LuaClass:
    name: str
    parent: str = ""
    fields: list[LuaField] = field(default_factory=list)
    methods: list[LuaFunction] = field(default_factory=list)
    is_internal: bool = False


# ── EmmyLua Parser (Bracket- & Quote-Aware) ──────────────────────────────────


def split_emmylua_type(rest: str) -> tuple[str, str]:
    """Split `<type_expr> [remainder]` respecting `<...>`, `(...)`, `[...]`, `{...}`, and quotes."""
    s = rest.lstrip()
    if not s:
        return "", ""
    depth = 0
    in_quote: str | None = None
    i = 0
    n = len(s)
    while i < n:
        c = s[i]
        if in_quote:
            if c == "\\" and i + 1 < n:
                i += 2
                continue
            if c == in_quote:
                in_quote = None
            i += 1
            continue
        if c in ('"', "'"):
            in_quote = c
            i += 1
            continue
        if c in ("(", "<", "[", "{"):
            depth += 1
            i += 1
            continue
        if c in (")", ">", "]", "}"):
            depth = max(0, depth - 1)
            i += 1
            continue
        if depth == 0 and c in (" ", "\t"):
            j = i
            while j < n and s[j] in (" ", "\t"):
                j += 1
            if i > 0 and s[i - 1] in ("|", ":", ","):
                i = j
                continue
            if j < n and s[j] in ("|", ":"):
                i = j
                continue
            break
        i += 1
    return s[:i].strip(), s[i:].strip()


def parse_return_line(rest: str) -> list[LuaReturn]:
    """Parse single or comma-separated multi-return `---@return` clauses."""
    results: list[LuaReturn] = []
    cur = rest.strip()
    while cur:
        type_expr, tail = split_emmylua_type(cur)
        if not type_expr:
            break
        m_multi = re.match(r"^([A-Za-z_][A-Za-z0-9_]*)\s*,\s*(.+)$", tail)
        if m_multi:
            results.append(LuaReturn(type_expr=type_expr, name=m_multi.group(1), desc=""))
            cur = m_multi.group(2).strip()
            continue
        m_named = re.match(r"^([a-z][A-Za-z0-9_]*)(?:\s+(.*))?$", tail)
        if m_named:
            results.append(
                LuaReturn(
                    type_expr=type_expr,
                    name=m_named.group(1),
                    desc=(m_named.group(2) or "").strip(),
                )
            )
        else:
            results.append(LuaReturn(type_expr=type_expr, name="", desc=tail))
        break
    return results


def parse_mew_lua(path: str) -> tuple[dict[str, LuaClass], list[LuaFunction], list[str]]:
    with open(path, "r", encoding="utf-8") as f:
        lines = f.read().splitlines()

    classes: dict[str, LuaClass] = {}
    root_functions: list[LuaFunction] = []
    events: list[str] = []

    current_class: LuaClass | None = None
    in_event_alias = False
    pending_docs: list[str] = []
    pending_params: list[LuaParam] = []
    pending_returns: list[LuaReturn] = []
    pending_internal = False

    class_re = re.compile(r"^---@class\s+([A-Za-z0-9_]+)(?:\s*:\s*([A-Za-z0-9_]+))?")
    field_re = re.compile(r"^---@field\s+([^\s]+)\s+(.+)$")
    param_re = re.compile(r"^---@param\s+([^\s]+)\s+(.+)$")
    return_re = re.compile(r"^---@return\s+(.+)$")
    fn_re = re.compile(r"^function\s+([A-Za-z0-9_]+)\.([A-Za-z0-9_]+)\s*\(([^)]*)\)")

    for raw in lines:
        line = raw.strip()

        if line.startswith("---@alias MewEventName"):
            in_event_alias = True
            pending_docs.clear()
            pending_params.clear()
            pending_returns.clear()
            pending_internal = False
            continue
        if in_event_alias:
            m_ev = re.match(r'^---\|\s*"([^"]+)"', line)
            if m_ev:
                events.append(m_ev.group(1))
                continue
            in_event_alias = False

        m_cls = class_re.match(line)
        if m_cls:
            cname = m_cls.group(1)
            parent = m_cls.group(2) or ""
            current_class = classes.setdefault(
                cname,
                LuaClass(
                    name=cname,
                    parent=parent,
                    is_internal=(cname in INTERNAL_STRUCTS or pending_internal),
                ),
            )
            if parent and not current_class.parent:
                current_class.parent = parent
            pending_docs.clear()
            pending_params.clear()
            pending_returns.clear()
            pending_internal = False
            continue

        m_fld = field_re.match(line)
        if m_fld and current_class is not None:
            raw_name = m_fld.group(1)
            optional = raw_name.endswith("?")
            clean_name = raw_name[:-1] if optional else raw_name
            type_expr, desc = split_emmylua_type(m_fld.group(2))
            current_class.fields.append(
                LuaField(name=clean_name, optional=optional, type_expr=type_expr, desc=desc)
            )
            continue

        m_par = param_re.match(line)
        if m_par:
            raw_name = m_par.group(1)
            optional = raw_name.endswith("?")
            clean_name = raw_name[:-1] if optional else raw_name
            type_expr, desc = split_emmylua_type(m_par.group(2))
            pending_params.append(
                LuaParam(name=clean_name, optional=optional, type_expr=type_expr, desc=desc)
            )
            continue

        m_ret = return_re.match(line)
        if m_ret:
            pending_returns.extend(parse_return_line(m_ret.group(1)))
            continue

        if line.startswith("---@"):
            continue

        if line.startswith("---") and not line.startswith("----"):
            txt = line[3:].strip()
            if txt.startswith("[internal]"):
                pending_internal = True
                if current_class is not None and not current_class.fields and not current_class.methods:
                    current_class.is_internal = True
                txt = txt[len("[internal]"):].strip()
            if txt:
                pending_docs.append(txt)
            continue

        m_fn = fn_re.match(line)
        if m_fn:
            owner, fname, pr = m_fn.group(1), m_fn.group(2), m_fn.group(3).strip()
            fn = LuaFunction(
                owner=owner,
                name=fname,
                params_raw=pr,
                doc_lines=list(pending_docs),
                params=list(pending_params),
                returns=list(pending_returns),
                is_internal=(pending_internal or (owner, fname) in INTERNAL_FUNCTIONS),
            )
            pending_docs.clear()
            pending_params.clear()
            pending_returns.clear()
            pending_internal = False
            if owner in classes:
                classes[owner].methods.append(fn)
            else:
                root_functions.append(fn)
            continue

        if not line:
            if not pending_params and not pending_returns:
                pending_docs.clear()
                pending_internal = False

    return classes, root_functions, events


# ── Slug, Escaping & Cross-Link Helpers ──────────────────────────────────────


def make_anchor(prefix: str, name: str) -> str:
    raw = f"{prefix}-{name}" if prefix else name
    return re.sub(r"[^a-z0-9]+", "-", raw.lower()).strip("-")


def struct_anchor(struct_name: str) -> str:
    return f"struct-{struct_name.lower()}"


def event_anchor(event_name: str) -> str:
    return f"event-{re.sub(r'[^a-z0-9]+', '-', event_name.lower()).strip('-')}"


def md_table_cell(text: str) -> str:
    """Escape pipes safely for Markdown table cells without emitting raw `\\|` or literal `&#124;` inside backticks."""
    def repl_code(m: re.Match[str]) -> str:
        inner = m.group(1)
        if "|" in inner:
            return f"<code>{html.escape(inner, quote=False).replace('|', '&#124;')}</code>"
        return m.group(0)

    s = re.sub(r"`([^`]+)`", repl_code, text.strip())
    parts = re.split(r"(<code[^>]*>.*?</code>|`[^`]+`)", s)
    for idx in range(0, len(parts), 2):
        parts[idx] = parts[idx].replace("|", "&#124;")
    return "".join(parts)


def format_type_html(
    type_expr: str,
    current_page: str,
    struct_pages: dict[str, str],
    for_table: bool = False,
) -> str:
    """Format an EmmyLua type expression as clean HTML with cross-links to known structs."""
    spaced = re.sub(r"\s*\|\s*", " | ", type_expr.strip())
    escaped = html.escape(spaced, quote=False)

    parts = re.split(r'("[^"]*"|\'[^\']*\')', escaped)
    ident_re = re.compile(r"\b([A-Z][A-Za-z0-9_]*)\b")

    def repl_ident(m: re.Match[str]) -> str:
        name = m.group(1)
        if name in struct_pages:
            target_page = struct_pages[name]
            if target_page == current_page:
                href = f"#{struct_anchor(name)}"
            else:
                target_slug = target_page[:-3] if target_page.endswith(".md") else target_page
                prefix = "" if current_page == "index.md" else "../"
                href = f"{prefix}{target_slug}/#{struct_anchor(name)}"
            return f'<a href="{href}">{name}</a>'
        return name

    for idx in range(0, len(parts), 2):
        parts[idx] = ident_re.sub(repl_ident, parts[idx])

    result = "".join(parts)
    if for_table:
        result = result.replace("|", "&#124;")
    return result


def build_sig_html(
    ns_display: str,
    fn: LuaFunction,
    current_page: str,
    struct_pages: dict[str, str],
) -> str:
    ns_html = f'<span class="sig-ns">{html.escape(ns_display)}.</span>' if ns_display else ""
    name_html = f'<span class="sig-name">{html.escape(fn.name)}</span>'

    param_chunks: list[str] = []
    plain_params: list[str] = []
    if fn.params:
        for p in fn.params:
            opt = "?" if p.optional else ""
            t_spaced = re.sub(r"\s*\|\s*", " | ", p.type_expr.strip())
            plain_params.append(f"{p.name}{opt}: {t_spaced}")
            t_html = format_type_html(p.type_expr, current_page, struct_pages, for_table=False)
            param_chunks.append(
                f'<span class="sig-param">{html.escape(p.name)}{opt}</span>'
                f'<span class="sig-punct">:</span> '
                f'<span class="sig-type">{t_html}</span>'
            )
    elif fn.params_raw:
        for raw_p in [x.strip() for x in fn.params_raw.split(",") if x.strip()]:
            plain_params.append(raw_p)
            param_chunks.append(f'<span class="sig-param">{html.escape(raw_p)}</span>')

    if fn.returns:
        ret_plain = ", ".join(re.sub(r"\s*\|\s*", " | ", r.type_expr.strip()) for r in fn.returns)
        ret_parts = [
            format_type_html(r.type_expr, current_page, struct_pages, for_table=False)
            for r in fn.returns
        ]
        ret_html = (
            ' <span class="sig-punct">-&gt;</span> '
            f'<span class="sig-ret">{", ".join(ret_parts)}</span>'
        )
    else:
        ret_plain = "nil"
        ret_html = ' <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span>'

    full_prefix_plain = f"{ns_display}.{fn.name}" if ns_display else fn.name
    plain_sig = f"{full_prefix_plain}({', '.join(plain_params)}) -> {ret_plain}"

    if len(plain_sig) > 90 and len(param_chunks) >= 2:
        multiline_body = '<span class="sig-punct">,</span><br>    '.join(param_chunks)
        return (
            f'<div class="api-sig api-sig--multiline">{ns_html}{name_html}'
            f'<span class="sig-punct">(</span><br>    {multiline_body}<br>'
            f'<span class="sig-punct">)</span>{ret_html}</div>'
        )

    params_joined = '<span class="sig-punct">, </span>'.join(param_chunks)
    return (
        f'<div class="api-sig">{ns_html}{name_html}'
        f'<span class="sig-punct">(</span>{params_joined}<span class="sig-punct">)</span>'
        f"{ret_html}</div>"
    )


# ── Curated Flagship Admonitions & Examples ──────────────────────────────────


FUNCTION_EXTRAS: dict[str, str] = {
    "mew.combat.inspect": """```lua
local info = mew.combat.inspect() -- defaults to active turn-taker
if info then
    mod.log(info.name .. " (" .. (info.className or "?") .. ") HP " .. info.hp .. "/" .. info.maxHp)
    for _, st in ipairs(info.statuses) do
        mod.log("  status: " .. st.typeName .. " x" .. tostring(st.stacks))
    end
end
```""",
    "mew.combat.applyStatus": """```lua
mod.postfix("combat.spawnCharacter", function(ctx)
    if not ctx.spawnedPtr or ctx.spawnedPtr == "0x0" then return end
    local f = mew.combat.get(ctx.spawnedPtr)
    if f and f.isEnemy then
        mew.combat.applyStatus(ctx.spawnedPtr, "Thorns", 2)
    end
end)
```""",
    "mew.combat.spawnRetiredCat": """!!! warning "Main-Thread Execution"
    Leave `immediate` unset (or `false`) when calling from hotkeys, timers, or network handlers so the spawn queues safely on the battle main thread and emits [`combat.catSpawned`](events.md#event-combat-catspawned). Pass `immediate = true` only when already inside a synchronous combat hook.""",
    "mew.combat.spawnUnit": """```lua
local ok, ptrOrErr = mew.combat.spawnUnit("BigRat", 5, 4, 2)
if not ok then
    mod.log("Spawn failed: " .. ptrOrErr)
end
```""",
    "mew.vs.startMatch": """```lua
local retired = mew.cats.retired()
if #retired >= 2 then
    local ok, total = mew.vs.startMatch({ retired[1].id }, { retired[2].id }, "hotseat", "four_pillars")
    mod.log("VS match started: " .. tostring(ok) .. " (" .. tostring(total) .. " cats)")
end
```""",
    "mew.sync.injectPortableAction": """!!! note "Cross-Machine Determinism"
    `MTMA` v1 packets carry zero raw pointers and verify payloads with CRC32. Prefer `injectPortableAction` over low-level `injectAction` for online VS and Co-op sync.""",
    "mew.sync.applyHostSnapshot": """!!! warning "Authoritative Host State Only"
    Call `applyHostSnapshot` only with an `MTMB` v1 snapshot captured on the host; it overwrites local unit HP, shields, tiles, facings, and combat RNG words on the main thread.""",
    "mew.classes.register": """```lua
local ok, entry = mew.classes.register({
    id = "Chronomancer",
    displayName = "Chronomancer",
    gon = [[
        Chronomancer {
            meta { name "Chronomancer" description "Controls turn tempo." }
            attack_pool [ BasicMelee_Fighter ]
            ability_pool [ ChronoPulse ]
        }
    ]],
    hooks = {
        onBeginTurn = function(ctx)
            if not ctx.charPtr or ctx.charPtr == "0x0" then return end
            mew.combat.setMana(ctx.charPtr, (mew.combat.mana(ctx.charPtr) or 0) + 1)
        end,
    },
})
```""",
    "mew.classes.attachHooks": """!!! tip "Hook Existing Community Classes"
    `attachHooks` works on vanilla classes, Lua custom classes, and external NexusMods `.gon` classes without modifying their GON files.""",
    "mew.gon.append": """!!! note "Live Reload vs Resource Load"
    Appends registered during mod startup apply automatically as GON files load. If you register an append after the game has loaded `SpawnDatabase`, call [`mew.gon.applyLive`](#mew-gon-applylive) to merge pending entries immediately.""",
    "mew.house.setNoBreed": """```lua
mod.postfix("house.beginDay", function()
    for _, cat in ipairs(mew.house.cats()) do
        if (cat.inbreeding or 0) > 0.25 and not cat.noBreed then
            mew.house.setNoBreed(cat.catId, true)
        end
    end
end)
```""",
    "mew.liveCats.applyPrestigeBoost": """!!! warning "House-Only & Auto-Backed Up"
    This function refuses to run outside the `"House"` scene, only accepts living retired cats with `delta` in `{-1, +1}`, and automatically creates a `.sav` backup in `mod_storage/backups/` before modifying memory.""",
    "mew.ui.addButton": """```lua
local btnId = mew.ui.addButton("House", "NEXT TRACK", function()
    mew.audio.nextSong(0.5)
    mew.ui.toast("Skipped to next radio track!", 2500)
end)
```""",
    "mew.ui.confirm": """```lua
mew.ui.confirm("Reset Tier", "Reset difficulty tier back to 1?", function()
    mod.config.tier = 1
    mew.ui.toast("Tier reset to 1")
end)
```""",
    "mew.input.onKey": """```lua
mew.input.onKey("Ctrl+Shift+S", function()
    local nextSpeed = (mew.combat.combatSpeed() or 1.0) > 1.5 and 1.0 or 2.5
    mew.combat.setCombatSpeed(nextSpeed)
    mew.ui.toast("Combat speed: " .. tostring(nextSpeed) .. "x", 2000)
end)
```""",
    "mew.timers.after": """```lua
mew.timers.after(1500, function()
    mew.ui.toast("1.5 seconds elapsed on frame #" .. tostring(mew.timers.frameCount()))
end)
```""",
    "mew.net.matchmaker.createRoom": """```lua
local code = mew.net.matchmaker.createRoom("vs_1v1", "open_pit", "HostCat", 2, true)
if code ~= "" then
    mew.ui.lobbySetRoomCode(code)
    mew.ui.toast("Share Room Code: " .. code)
end
```""",
    "mew.net.gauntlet.startRun": """```lua
local run, raw = mew.net.gauntlet.startRun({
    challengerName = "Mittens",
    tier = "standard",
    stageCount = 5,
})
if run and run.runId then
    mod.log("Started Prestige Gauntlet run " .. run.runId)
end
```""",
    "mod.prefix": """```lua
mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end
    if ctx.backstab then
        ctx.damage = ctx.damage + 2
    end
end, 80)
```""",
    "mew.readInt": """!!! warning "Raw Memory Access"
    Low-level memory read and write helpers dereference raw addresses directly. Validate pointers carefully and prefer high-level `mew.combat`, `mew.house`, and `mew.world` APIs for gameplay mods.""",
}


# ── Sphinx-Style Function & Struct Rendering ─────────────────────────────────


def render_function_block(
    ns_display: str,
    anchor_prefix: str,
    fn: LuaFunction,
    heading_level: int,
    current_page: str,
    struct_pages: dict[str, str],
    seen_anchors: set[str],
) -> str:
    anchor = make_anchor(anchor_prefix, fn.name)
    if anchor in seen_anchors:
        raise ValueError(f"Duplicate anchor '#{anchor}' on {current_page}")
    seen_anchors.add(anchor)

    # Short function name in heading avoids duplicating the qualified name shown in .api-sig
    hashes = "#" * heading_level
    out: list[str] = [
        f"{hashes} {fn.name} {{: .api-func-heading #{anchor} }}",
        build_sig_html(ns_display, fn, current_page, struct_pages),
        '<div class="api-body" markdown="1">',
        "",
    ]

    desc = " ".join(fn.doc_lines).strip()
    if not desc:
        raise ValueError(f"Undocumented function in mew.lua: {fn.owner}.{fn.name}")
    out.append(desc)
    out.append("")

    if fn.params:
        out.append('<div class="api-field-label">Parameters</div>')
        out.append('<div class="api-params" markdown="1">')
        out.append("")
        for p in fn.params:
            t_html = format_type_html(p.type_expr, current_page, struct_pages, for_table=False)
            opt_text = " *(optional)*" if p.optional else ""
            p_desc = f": {p.desc}" if p.desc else ""
            out.append(
                f'- <span class="api-param-name">{html.escape(p.name)}</span> '
                f'<span class="api-type">{t_html}</span>{opt_text}{p_desc}'
            )
        out.append("")
        out.append("</div>")
        out.append("")

    # Show Returns block when multiple values are returned or a meaningful description exists
    show_returns = len(fn.returns) > 1 or (
        len(fn.returns) == 1 and bool(fn.returns[0].desc)
    )
    if show_returns:
        out.append('<div class="api-field-label">Returns</div>')
        out.append('<div class="api-returns" markdown="1">')
        if len(fn.returns) == 1:
            r = fn.returns[0]
            t_html = format_type_html(r.type_expr, current_page, struct_pages, for_table=False)
            name_part = f" `{r.name}`" if r.name else ""
            desc_part = f": {r.desc}" if r.desc else ""
            out.append(f'<span class="api-type">{t_html}</span>{name_part}{desc_part}')
        else:
            out.append("")
            for idx, r in enumerate(fn.returns, 1):
                t_html = format_type_html(r.type_expr, current_page, struct_pages, for_table=False)
                name_part = f" `{r.name}`" if r.name else ""
                desc_part = f": {r.desc}" if r.desc else ""
                out.append(f'{idx}. <span class="api-type">{t_html}</span>{name_part}{desc_part}')
            out.append("")
        out.append("</div>")
        out.append("")

    extra_key = f"{ns_display}.{fn.name}" if ns_display else fn.name
    if extra_key in FUNCTION_EXTRAS:
        out.append(FUNCTION_EXTRAS[extra_key])
        out.append("")

    out.append("</div>")
    out.append("")
    return "\n".join(out)


def render_jump_list(items: list[tuple[str, str]]) -> str:
    links = "".join(
        f'<a href="#{anchor}">{html.escape(label)}</a>' for label, anchor in items
    )
    return f'<div class="api-jump-list">{links}</div>\n'


def render_namespace(
    ns_display: str,
    cls: LuaClass | None,
    heading: str,
    current_page: str,
    struct_pages: dict[str, str],
    seen_anchors: set[str],
    intro: str = "",
    example_lua: str = "",
    admonition: str = "",
    groups: list[tuple[str, str, list[str]]] | None = None,
    extra_funcs: list[LuaFunction] | None = None,
    anchor_prefix: str | None = None,
) -> str:
    a_prefix = anchor_prefix if anchor_prefix is not None else ns_display
    ns_anchor = make_anchor("", a_prefix)
    if ns_anchor in seen_anchors:
        raise ValueError(f"Duplicate namespace anchor '#{ns_anchor}' on {current_page}")
    seen_anchors.add(ns_anchor)

    out: list[str] = [f"## {heading} {{: #{ns_anchor} }}\n"]
    if intro:
        out.append(f"{intro}\n")
    if admonition:
        out.append(f"{admonition}\n")
    if example_lua:
        out.append(f"```lua\n{example_lua.strip()}\n```\n")

    methods: list[LuaFunction] = []
    if cls:
        methods.extend(fn for fn in cls.methods if not fn.is_internal)
    if extra_funcs:
        methods.extend(fn for fn in extra_funcs if not fn.is_internal)

    if not methods:
        return "\n".join(out)

    if groups:
        by_name = {fn.name: fn for fn in methods}
        assigned: set[str] = set()

        jump_items = [(fn.name, make_anchor(a_prefix, fn.name)) for fn in methods]
        out.append(render_jump_list(jump_items))

        for group_title, group_desc, fn_names in groups:
            group_fns = [by_name[n] for n in fn_names if n in by_name]
            if not group_fns:
                continue
            for fn in group_fns:
                assigned.add(fn.name)
            out.append(f"### {group_title}\n")
            if group_desc:
                out.append(f"{group_desc}\n")
            for fn in group_fns:
                out.append(
                    render_function_block(
                        ns_display, a_prefix, fn, 4, current_page, struct_pages, seen_anchors
                    )
                )

        remaining = [fn for fn in methods if fn.name not in assigned]
        if remaining:
            out.append("### Additional Methods\n")
            for fn in remaining:
                out.append(
                    render_function_block(
                        ns_display, a_prefix, fn, 4, current_page, struct_pages, seen_anchors
                    )
                )
    else:
        if len(methods) >= 4:
            jump_items = [(fn.name, make_anchor(a_prefix, fn.name)) for fn in methods]
            out.append(render_jump_list(jump_items))
        for fn in methods:
            out.append(
                render_function_block(
                    ns_display, a_prefix, fn, 3, current_page, struct_pages, seen_anchors
                )
            )

    return "\n".join(out)


def render_field_table_lines(
    cls: LuaClass,
    current_page: str,
    struct_pages: dict[str, str],
) -> list[str]:
    lines: list[str] = [
        "| Field | Type | Description |",
        "|---|---|---|",
    ]
    for fl in cls.fields:
        t_html = format_type_html(fl.type_expr, current_page, struct_pages, for_table=True)
        opt_text = " *(optional)*" if fl.optional else ""
        desc = md_table_cell(fl.desc)
        if not desc:
            raise ValueError(f"Undocumented field in mew.lua: {cls.name}.{fl.name}")
        lines.append(f'| `{fl.name}`{opt_text} | <span class="api-type">{t_html}</span> | {desc} |')
    return lines


def render_structs(
    classes: dict[str, LuaClass],
    struct_names: list[str],
    current_page: str,
    struct_pages: dict[str, str],
    seen_anchors: set[str],
    title: str = "Data Structures",
) -> str:
    present = [
        classes[n]
        for n in struct_names
        if n in classes and classes[n].fields and not classes[n].is_internal
    ]
    if not present:
        return ""
    out: list[str] = [f"## {title}\n"]
    out.append(render_jump_list([(c.name, struct_anchor(c.name)) for c in present]))

    for cls in present:
        anc = struct_anchor(cls.name)
        if anc in seen_anchors:
            raise ValueError(f"Duplicate struct anchor '#{anc}' on {current_page}")
        seen_anchors.add(anc)

        out.append(f"### {cls.name} {{: .api-struct-heading #{anc} }}")
        out.append('<div class="api-body" markdown="1">')
        out.append("")
        if cls.parent:
            parent_html = format_type_html(cls.parent, current_page, struct_pages, for_table=False)
            out.append(f'Extends <span class="api-type">{parent_html}</span>.\n')

        out.extend(render_field_table_lines(cls, current_page, struct_pages))
        out.append("")
        out.append("</div>")
        out.append("")

    return "\n".join(out)


# ── Struct Ownership Map (Cross-Page Type Links) ─────────────────────────────


PAGE_STRUCTS: dict[str, list[str]] = {
    "combat.md": [
        "MewVec2i",
        "MewBoardSize",
        "MewCombatFighter",
        "MewCharacterInspection",
        "MewComponentInspection",
        "MewCatDataInspection",
        "MewImmediateSpawnResult",
        "MewCombatHookCounts",
        "MewVsHookCounts",
        "MewVsMatchState",
        "MewArenaLayoutResult",
        "MewBoardUnitSyncState",
        "MewBoardSnapshot",
        "MewBoardDiff",
        "MewBoardCorrectionResult",
        "MewPortableAction",
    ],
    "classes_and_gon.md": [
        "MewClassScanResult",
        "MewClassEntry",
        "MewCatCompatReport",
        "MewCustomClassSpec",
        "MewCustomClassHooks",
    ],
    "house_and_campaign.md": [
        "MewHouseState",
        "MewHouseCatInfo",
        "MewSaveCat",
        "MewLiveCat",
    ],
    "ui_audio_input.md": [
        "MewCustomButtonInfo",
        "MewHotkeyInfo",
        "MewUiButton",
        "MewMenuState",
        "MewAudioStatus",
        "MewCapturedError",
    ],
    "multiplayer.md": [
        "MewParsedCatBlob",
    ],
    "core_and_mods.md": [
        "MewModContext",
        "MewModInfo",
        "MewHookSubscriptionInfo",
        "MewNativeHookInfo",
        "MewResolvedTarget",
    ],
}


def build_struct_page_map(classes: dict[str, LuaClass]) -> dict[str, str]:
    mapping: dict[str, str] = {}
    for page, names in PAGE_STRUCTS.items():
        for name in names:
            if name in classes and classes[name].fields and not classes[name].is_internal:
                mapping[name] = page
    for name, cls in classes.items():
        if (name.endswith("Event") or name == "HookEventBase") and cls.fields and not cls.is_internal:
            mapping[name] = "events.md"
    return mapping


# ── API Overview Page (`docs/api/index.md`) ──────────────────────────────────


def build_api_index_page(events: list[str]) -> str:
    return f"""# Lua API Reference

<div class="doc-hero" markdown="1">
Complete Lua API reference for ModTheMew, generated directly from `docs/lua_types/mew.lua` so function signatures, event payloads, and VS Code autocomplete stay in sync.
</div>

!!! tip "Enable IDE Autocomplete in VS Code"
    Install the **Lua (sumneko.lua)** extension and add `docs/lua_types` to your workspace `.luarc.json`:

    ```json
    {{
      "workspace.library": ["path/to/ModTheMew/docs/lua_types"]
    }}
    ```

## Reference Modules

<div class="doc-grid" markdown="1">
<div class="doc-card" markdown="1">

<div class="doc-card-title">EventBus Hooks</div>

Priority-ordered `prefix` and `postfix` hooks across combat, spawning, shops, level-ups, house days, UI, and networking.

[Browse {len(events)} Events →](events.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Combat, VS, Sync &amp; RNG</div>

Live unit queries, HP, mana, and shield mutators, statuses, passives, abilities, board spawning, VS arenas, sync snapshots, and combat RNG.

[Browse Combat API →](combat.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Custom Classes, GON &amp; SWF</div>

Declarative custom classes, class-scoped hooks for vanilla or external `.gon` classes, runtime GON patches, and `v1.2` SWF extensions.

[Browse Classes &amp; GON API →](classes_and_gon.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">House, Cattery &amp; Campaign</div>

Live House gold, food, collars, breeding flags (`setNoBreed`), read-only `.sav` cat queries, House-guarded Prestige boosts, and campaign clocks.

[Browse House &amp; Campaign API →](house_and_campaign.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">UI, Audio, VFX, Timers &amp; Input</div>

Native menu buttons, timed toasts, Yes/No prompts, F8 HUD, F9 VS Lobby, main-thread timers, hotkeys, localization, radio, and SFX.

[Browse UI &amp; Input API →](ui_audio_input.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Multiplayer &amp; Matchmaker</div>

Framed TCP transport, Steamworks P2P fallback, HTTPS/WSS matchmaker rooms, spectators, shared-HP raids, tournaments, and Prestige Gauntlet.

[Browse Multiplayer API →](multiplayer.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Core, Mods, Storage &amp; Resolver</div>

Per-mod isolated `mod.*` context, persistent JSON `mod.config` and `mod.storage`, cross-mod APIs, hot-reload, JSON encoding, and symbol lookup.

[Browse Core &amp; Mods API →](core_and_mods.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Copy-Paste Lua Recipes</div>

Ready-to-run Lua patterns for difficulty reworks, custom classes, shop discounts, breeding filters, hotkeys, and cheat-death passives.

[Browse Recipes →](recipes.md)

</div>
</div>

## Namespace Quick Index

<div class="api-summary" markdown="1">

| Namespace | Summary |
|---|---|
| [`mew.combat`](combat.md#mew-combat) | Query live combatants and modify HP, stats, shields, mana, statuses, passives, abilities, and spawns. |
| [`mew.vs`](combat.md#mew-vs) | Run retired-cat VS matches, arena presets, Human P2 or AI control, and clean victory handling. |
| [`mew.sync`](combat.md#mew-sync) | Compute deterministic board hashes, manage turn locks, and sync portable actions or host snapshots. |
| [`mew.rng`](combat.md#mew-rng) | Read, seed, hash, and isolate the combat random number generator. |
| [`mew.classes`](classes_and_gon.md#mew-classes) | Scan loaded classes, validate remote cats, register Lua classes, and attach class-scoped hooks. |
| [`mew.gon`](classes_and_gon.md#mew-gon) | Append or patch GON data at runtime and inspect live decoded GON trees. |
| [`mew.assets`](classes_and_gon.md#mew-assets) | Register runtime SWF overrides and `v1.2` <code>"file.swf&#124;ID"</code> asset extensions. |
| [`mew.house`](house_and_campaign.md#mew-house) | Read and edit House gold, food, collars, cattery breeding flags, and day progression. |
| [`mew.cats`](house_and_campaign.md#mew-cats) | Query cats and raw cat blobs from the active `.sav` file without modifying it. |
| [`mew.liveCats`](house_and_campaign.md#mew-livecats) | Inspect live in-memory cats and apply House-only Prestige boosts with automatic save backups. |
| [`mew.world`](house_and_campaign.md#mew-world) | Read campaign day, act, chapter, difficulty, encounter type, and uptime clocks. |
| [`mew.game`](house_and_campaign.md#mew-game) | Read save-level key-value campaign properties. |
| [`mew.ui`](ui_audio_input.md#mew-ui) | Add menu buttons, show toasts and prompts, and control the F8 HUD and F9 VS Lobby. |
| [`mew.ui.mewui`](ui_audio_input.md#mew-ui-mewui) | Optional bridge for Flash widgets when `mew_ui_api.dll` is installed. |
| [`mew.menu`](ui_audio_input.md#mew-menu) | Enter and exit save-isolated VS Battle Arenas from Title Screen, House, and Pause Menu. |
| [`mew.timers`](ui_audio_input.md#mew-timers) | Schedule one-shot, repeating, or next-frame callbacks on the main game thread. |
| [`mew.input`](ui_audio_input.md#mew-input) | Bind global hotkeys, poll held keys, and send synthetic window clicks or keystrokes. |
| [`mew.text`](ui_audio_input.md#mew-text) | Query the active language and register runtime localization string overrides. |
| [`mew.audio`](ui_audio_input.md#mew-audio) | Skip in-game radio songs, load SFX sets, and trigger sound effects. |
| [`mew.vfx`](ui_audio_input.md#mew-vfx) | Adjust combat animation speed, show banners, and clear temporary visual effects. |
| [`mew.net`](multiplayer.md#mew-net) | Host or join framed TCP sessions, send typed messages, and exchange cat blobs. |
| [`mew.net.p2p`](multiplayer.md#mew-net-p2p) | Create and join Steamworks P2P lobbies with automatic TCP fallback. |
| [`mew.net.matchmaker`](multiplayer.md#mew-net-matchmaker) | Queue for Quick Match, share 4-character room codes, spectate rooms, and relay messages over HTTPS/WSS. |
| [`mew.net.raids`](multiplayer.md#mew-net-raids) | Create, join, and report damage to shared-HP raid boss events. |
| [`mew.net.tournaments`](multiplayer.md#mew-net-tournaments) | Create seeded tournament brackets, open spectator rooms, and report match results. |
| [`mew.net.gauntlet`](multiplayer.md#mew-net-gauntlet) | Upload retired-cat defender squads and play 5-stage Prestige Gauntlet runs. |
| [`mod`](core_and_mods.md#mod) | Per-mod isolated context: `mod.log`, `mod.include`, `mod.prefix`, `mod.postfix`, and `mod.registerApi`. |
| [`mod.config` / `mod.storage`](core_and_mods.md#mod-store) | Persistent per-mod JSON configuration and isolated save storage. |
| [`mew.hooks`](core_and_mods.md#mew-hooks) | Subscribe to events globally, emit custom events, and inspect registered hooks. |
| [`mew.mods`](core_and_mods.md#mew-mods) | Inspect loaded Lua mods, count native plugins, and trigger hot-reload. |
| [`mew.api`](core_and_mods.md#mew-api) | Register and look up shared cross-mod Lua APIs. |
| [`mew.json`](core_and_mods.md#mew-json) | Encode and decode JSON. |
| [`mew.resolver`](core_and_mods.md#mew-resolver) | Look up game function addresses for native plugins and diagnostics. |
| [`mew.ctrl`](core_and_mods.md#mew-ctrl) | Run debug console commands, progression shortcuts, and replay macros. |
| [`mew.scanner`](core_and_mods.md#mew-scanner) | Locate exact ASCII string addresses in the game binary. |
| [`mew.events`](core_and_mods.md#mew-events) | Legacy untyped callback registry kept for backward compatibility. |
| [`mew.*`](core_and_mods.md#mew) | Root logging, direct console execution, and low-level memory helpers. |

</div>

## Developer Guides

Looking for end-to-end walkthroughs before diving into individual symbols?

- [Your First Lua Mod](../getting_started/first_mod.md): Folder layout, `mod.json`, hot-reload, and `mod.config` / `mod.storage`.
- [Events & Hooks](../guides/event_bus.md): Priority bands, canceling actions, mutating payloads, and `ctx.isPreview` safety.
- [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md): Enemy swapping, stat scaling, shop pricing, BreedControl, and menu buttons.
- [Custom Classes & GON Data](../guides/custom_classes.md): Declarative classes, hooking external `.gon` classes, and matchmaking validation.
- [Multiplayer, Raids, Tournaments & Gauntlet](../guides/multiplayer_dev.md): Transports, deterministic sync, and third-party Co-op mod sync.
"""


# ── EventBus Reference Page (`docs/api/events.md`) ───────────────────────────


@dataclass
class EventSpec:
    phases: tuple[str, ...]
    cancellable: bool
    mutable_fields: tuple[str, ...]
    struct_name: str | None
    description: str
    example_lua: str = ""


EVENT_CATEGORIES: list[tuple[str, str, str, str, list[str]]] = [
    (
        "Combat Turn & Action Lifecycle",
        "cat-combat-turns",
        "Hooks firing around turn transitions, player or AI action decisions, ability triggers, and dynamic tooltip evaluation.",
        """mod.prefix("combat.abilityTrigger", function(ctx)
    if ctx.actor == "Mittens" and ctx.kind == 2 then
        ctx.noCost = true -- waive mana/move cost for this trigger
    end
end)""",
        [
            "combat.nextTurn",
            "combat.beginTurn",
            "combat.endTurn",
            "combat.abilityTrigger",
            "combat.enqueueAction",
            "combat.requestAction",
            "combat.slotDynamicValue",
            "combat.fightEnd",
        ],
    ),
    (
        "Damage, Healing, Statuses & Death",
        "cat-combat-damage",
        "Hooks controlling incoming damage, crits, misses, healing, status stack mutation, corpse cleanup, and lethal damage prevention.",
        """mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end
    if ctx.backstab then
        ctx.damage = math.floor(ctx.damage * 1.25)
    end
end)""",
        [
            "combat.receiveDamage",
            "combat.receiveDamagePassives",
            "combat.heal",
            "combat.crit",
            "combat.miss",
            "combat.applyStatus",
            "combat.removeStatus",
            "combat.characterDie",
            "combat.corpsePop",
        ],
    ),
    (
        "Spawning, Movement & Board Positioning",
        "cat-combat-board",
        "Hooks for swapping enemy GON definitions before spawn, reacting to newly spawned units, and intercepting tile movement or facing changes.",
        """mod.prefix("combat.spawnDef", function(ctx)
    if ctx.defName == "Rat" then
        ctx.defName = "BigRat"
    end
end)""",
        [
            "combat.spawnDef",
            "combat.spawnCharacter",
            "combat.catSpawned",
            "combat.move",
            "combat.facingChanged",
        ],
    ),
    (
        "Campaign, Shops, Level-Ups, Events & Saves",
        "cat-campaign",
        "Hooks spanning the overworld map, adventure departure, shops, level-up drafting, world event choices, inventory inserts, and `.sav` commits.",
        """mod.postfix("shop.open", function(ctx)
    if not ctx.isHouseShop or type(ctx.items) ~= "table" then return end
    for _, item in ipairs(ctx.items) do
        item.cost = math.max(1, math.floor(item.cost * 0.75))
    end
end)""",
        [
            "adventureBox.placeCat",
            "adventureBox.depart",
            "map.enterNode",
            "shop.open",
            "shop.buyItem",
            "shop.obtainItem",
            "levelUp.generateOptions",
            "levelUp.presentOptions",
            "levelUp.selectOption",
            "worldEvent.setupOptions",
            "worldEvent.doResult",
            "worldEvent.chooseOption",
            "inventory.itemAdded",
            "save.beforeSave",
            "save.afterSave",
            "save.afterLoad",
        ],
    ),
    (
        "House, Cattery & Breeding",
        "cat-house",
        "Hooks fired at the start and end of House days, when advancing days, when clicking the House Gauntlet button, and during cat mutations.",
        """mod.postfix("house.beginDay", function(ctx)
    mod.log("Started House Day " .. tostring(ctx.day))
end)""",
        [
            "house.beginDay",
            "house.endDay",
            "house.passDay",
            "house.gauntletButtonClicked",
            "cat.mutate",
        ],
    ),
    (
        "UI, Localization, Audio & Popups",
        "cat-ui-audio",
        "Hooks fired on scene transitions, tooltip layout, toast notifications, language switches, radio track skips, SFX playback, and native popups.",
        """mod.postfix("ui.sceneChanged", function(ctx)
    mod.log("Scene changed: " .. tostring(ctx.prevSceneName) .. " -> " .. tostring(ctx.sceneName))
end)""",
        [
            "ui.sceneChanged",
            "ui.tooltip",
            "ui.toast",
            "text.languageChanged",
            "audio.nextSong",
            "audio.playSfx",
            "popup.show",
        ],
    ),
    (
        "Custom Classes & Compatibility",
        "cat-classes",
        "Custom events emitted by `mew.classes` when Lua custom classes register or when a remote cat requires an uninstalled class.",
        """mod.postfix("classes.missingModDetected", function(ctx)
    mew.ui.toast("Missing custom class for remote cat: " .. tostring(ctx.collar or "unknown"))
end)""",
        [
            "classes.registered",
            "classes.missingModDetected",
        ],
    ),
    (
        "Multiplayer, VS Arena & Network",
        "cat-multiplayer",
        "Hooks covering VS Arena match lifecycles, F9 VS Lobby launches, framed TCP/WebSocket messages, and Steam P2P packets.",
        """mod.postfix("net.message", function(ctx)
    if ctx.type == "MY_MOD_PING" then
        mod.log("Ping from " .. tostring(ctx.remote) .. ": " .. tostring(ctx.payload))
    end
end)""",
        [
            "vs.matchStarted",
            "vs.matchEnded",
            "vs.lobby_launch",
            "net.connected",
            "net.disconnected",
            "net.message",
            "net.p2p",
        ],
    ),
]


EVENT_SPECS: dict[str, EventSpec] = {
    "combat.nextTurn": EventSpec(("prefix", "postfix"), True, (), "NextTurnEvent", "Fires when turn control advances to the next turn, providing fresh pointer-free board and combat RNG hashes."),
    "combat.beginTurn": EventSpec(("prefix", "postfix"), True, (), "BeginTurnEvent", "Fires when a combatant starts its turn."),
    "combat.endTurn": EventSpec(("prefix", "postfix"), True, (), "EndTurnEvent", "Fires when a combatant finishes its turn."),
    "combat.abilityTrigger": EventSpec(("prefix", "postfix"), True, ("tileX", "tileY", "orientX", "orientY", "noCost"), "AbilityTriggerEvent", "Fires when an ability triggers. Prefix handlers can redirect target tiles or orientation, waive costs via `ctx.noCost`, or cancel execution."),
    "combat.enqueueAction": EventSpec(("prefix", "postfix"), True, ("tileX", "tileY", "orientX", "orientY", "noCost"), "EnqueueActionEvent", "Fires when a real combat action (`kind > 1`) is queued. Canceling in prefix replaces the queued action with a no-op."),
    "combat.requestAction": EventSpec(("prefix", "postfix"), True, (), "RequestActionEvent", "Fires when a player-controlled cat requests its next action. Postfix exposes the decided target tiles, ability GON name, and post-decision RNG hash."),
    "combat.slotDynamicValue": EventSpec(("prefix", "postfix"), False, (), "SlotDynamicValueEvent", "Wraps dynamic ability tooltip evaluation with automatic combat RNG isolation."),
    "combat.catSpawned": EventSpec(("postfix",), False, (), "CatSpawnedEvent", "Emitted asynchronously after `mew.combat.spawnRetiredCat` completes on the battle main thread."),
    "combat.receiveDamage": EventSpec(
        ("prefix", "postfix"),
        True,
        ("damage", "knockback", "missed", "blocked", "crit", "backstab", "piercing", "cantMiss", "nonLethal", "elements"),
        "ReceiveDamageEvent",
        "Fires whenever a combatant receives incoming damage. Check `ctx.isPreview` before mutating or triggering side effects, because AI lookahead invokes this hook speculatively.",
        """mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end
    if ctx.crit then ctx.damage = ctx.damage + 3 end
end)""",
    ),
    "combat.receiveDamagePassives": EventSpec(("prefix", "postfix"), True, ("damage", "knockback", "missed", "blocked", "crit", "backstab", "piercing", "cantMiss", "nonLethal", "elements"), "ReceiveDamageEvent", "Alias of `combat.receiveDamage` sharing the same mutable `ReceiveDamageEvent` payload."),
    "combat.heal": EventSpec(("postfix",), False, (), "CombatHealEvent", "Derived convenience event emitted on non-preview healing (`damage < 0`) with positive `ctx.amount`."),
    "combat.crit": EventSpec(("postfix",), False, (), "ReceiveDamageEvent", "Derived convenience event emitted on non-preview critical hits."),
    "combat.miss": EventSpec(("postfix",), False, (), "ReceiveDamageEvent", "Derived convenience event emitted on non-preview missed attacks."),
    "combat.move": EventSpec(("prefix", "postfix"), True, ("toX", "toY"), "CombatMoveEvent", "Fires when a tactical unit moves across tiles. Prefix handlers can redirect `(ctx.toX, ctx.toY)` or cancel movement."),
    "combat.facingChanged": EventSpec(("prefix", "postfix"), True, ("dirX", "dirY"), "CombatFacingChangedEvent", "Fires when a combatant changes facing direction. Prefix handlers can override `(ctx.dirX, ctx.dirY)` or cancel facing changes."),
    "combat.spawnDef": EventSpec(
        ("prefix", "postfix"),
        True,
        ("defName",),
        "SpawnDefEvent",
        "Fires right before an enemy or unit spawns from its GON definition. Mutate `ctx.defName` in prefix to swap enemy variants in pure Lua.",
        """mod.prefix("combat.spawnDef", function(ctx)
    if ctx.defName == "Rat" then ctx.defName = "BigRat" end
end)""",
    ),
    "combat.applyStatus": EventSpec(("prefix", "postfix"), True, ("stacks",), "ApplyStatusEvent", "Fires when a status effect is applied to a combatant. Prefix handlers can scale `ctx.stacks` or cancel the status."),
    "combat.removeStatus": EventSpec(("prefix", "postfix"), True, ("stacks", "removeIfZero"), "RemoveStatusEvent", "Fires when stacks are removed from a status effect. Prefix handlers can adjust `ctx.stacks`, toggle `ctx.removeIfZero`, or prevent removal."),
    "combat.characterDie": EventSpec(
        ("prefix", "postfix"),
        True,
        ("reviveHp",),
        "CharacterDieEvent",
        "Fires when a combatant is about to die. Set `ctx.reviveHp` (`>= 1`) and call `ctx.cancel()` in prefix to implement cheat-death passives.",
        """mod.prefix("combat.characterDie", function(ctx)
    if ctx.isPlayer then
        ctx.reviveHp = 5
        ctx.cancel()
    end
end)""",
    ),
    "combat.corpsePop": EventSpec(("prefix", "postfix"), True, ("playEffects",), "CorpsePopEvent", "Fires when a corpse clears from the battle board."),
    "combat.spawnCharacter": EventSpec(("prefix", "postfix"), True, (), "SpawnCharacterEvent", "Fires whenever a combatant or summon enters the battle board."),
    "combat.fightEnd": EventSpec(("prefix", "postfix"), False, (), "FightEndEvent", "Fires at the conclusion of combat with victory status and final board/RNG hashes."),
    "vs.matchStarted": EventSpec(("postfix",), False, (), "VsMatchLifecycleEvent", "Emitted after `mew.vs.startMatch` finishes spawning both retired-cat squads."),
    "vs.matchEnded": EventSpec(("postfix",), False, (), "VsMatchLifecycleEvent", "Emitted when one VS team reaches 0 alive cats and a winner (or draw) is determined."),
    "vs.lobby_launch": EventSpec(("prefix", "postfix"), True, (), "VsLobbyLaunchEvent", "Emitted when the player clicks Launch inside the F9 VS Lobby window."),
    "net.connected": EventSpec(("custom",), False, (), "NetConnectionEvent", "Emitted when a TCP peer or WebSocket relay room connects."),
    "net.disconnected": EventSpec(("custom",), False, (), "NetConnectionEvent", "Emitted when a TCP peer or WebSocket relay room disconnects."),
    "net.message": EventSpec(("prefix", "postfix"), True, (), "NetMessageEvent", "Emitted for every incoming framed TCP or WebSocket relay application message."),
    "net.p2p": EventSpec(("custom",), False, (), "NetP2pPacketEvent", "Emitted when a Steamworks P2P or TCP fallback packet arrives via `mew.net.p2p`."),
    "house.passDay": EventSpec(("prefix", "postfix"), True, (), "HousePassDayEvent", "Fires when advancing to the next campaign day from the House."),
    "house.beginDay": EventSpec(("prefix", "postfix"), True, (), "HouseDayEvent", "Fires at the start of each House morning."),
    "house.endDay": EventSpec(("prefix", "postfix"), False, (), "HouseDayEvent", "Fires as the House day concludes."),
    "house.gauntletButtonClicked": EventSpec(("postfix",), False, (), None, "Emitted when the player clicks the `GAUNTLET / MP` button in the House screen (`ctx.scene == \"House\"`)."),
    "cat.mutate": EventSpec(("prefix", "postfix"), True, (), "CatMutateEvent", "Fires before and after a cat mutation is applied."),
    "inventory.itemAdded": EventSpec(("prefix", "postfix"), True, (), "InventoryItemAddedEvent", "Fires when an item enters inventory or equips onto a cat."),
    "classes.registered": EventSpec(("custom",), False, (), None, "Emitted after `mew.classes.register` updates the registry (`ctx = { id, contentHash }`)."),
    "classes.missingModDetected": EventSpec(("custom",), False, (), None, "Emitted when `mew.classes.validateCat` or pre-spawn checks detect a remote cat using an uninstalled custom class."),
    "adventureBox.placeCat": EventSpec(("prefix", "postfix"), True, (), "AdventureBoxEvent", "Fires when staging a cat into the adventure departure box."),
    "adventureBox.depart": EventSpec(("prefix", "postfix"), True, (), "AdventureBoxEvent", "Fires when the adventure party departs the House."),
    "map.enterNode": EventSpec(("prefix", "postfix"), True, (), "MapEnterNodeEvent", "Fires when the party enters an overworld map node."),
    "shop.open": EventSpec(
        ("prefix", "postfix"),
        False,
        ("items[i].cost", "items[i].stock"),
        "ShopOpenEvent",
        "Fires when a shop opens. In postfix, mutating `ctx.items[i].cost` or `ctx.items[i].stock` writes back directly to the live shop.",
        """mod.postfix("shop.open", function(ctx)
    if not ctx.isHouseShop or type(ctx.items) ~= "table" then return end
    for _, item in ipairs(ctx.items) do item.cost = math.max(1, item.cost - 5) end
end)""",
    ),
    "shop.buyItem": EventSpec(("prefix", "postfix"), True, ("cost",), "ShopBuyItemEvent", "Fires when buying an item from a shop. Prefix handlers can override `ctx.cost` or cancel the purchase."),
    "shop.obtainItem": EventSpec(("prefix", "postfix"), False, (), "ShopObtainItemEvent", "Fires after a shop item is granted to the player."),
    "levelUp.generateOptions": EventSpec(("prefix", "postfix"), True, ("rerolls",), "LevelUpGenerateOptionsEvent", "Fires when generating level-up choices. Mutate `ctx.rerolls` in prefix; inspect generated `ctx.options[]` in postfix."),
    "levelUp.presentOptions": EventSpec(("postfix",), False, (), "LevelUpGenerateOptionsEvent", "Emitted alongside level-up option presentation with the generated `options[]` table."),
    "levelUp.selectOption": EventSpec(("prefix", "postfix"), True, (), "LevelUpOptionEvent", "Fires when the player picks a level-up upgrade."),
    "worldEvent.setupOptions": EventSpec(("prefix", "postfix"), True, (), "WorldEventSetupOptionsEvent", "Fires when a world event builds its choice list; postfix exposes populated `ctx.options[]`."),
    "worldEvent.doResult": EventSpec(("prefix", "postfix"), True, (), "WorldEventChoiceEvent", "Fires when executing a world event outcome."),
    "worldEvent.chooseOption": EventSpec(("prefix", "postfix"), True, (), "WorldEventChoiceEvent", "Alias hook for world event option selection."),
    "save.beforeSave": EventSpec(("prefix",), True, (), "SaveLifecycleEvent", "Fires before campaign data commits to the `.sav` file."),
    "save.afterSave": EventSpec(("postfix",), False, (), "SaveLifecycleEvent", "Fires immediately after campaign data commits cleanly."),
    "save.afterLoad": EventSpec(("postfix",), False, (), "SaveLifecycleEvent", "Fires after a campaign `.sav` file finishes loading."),
    "ui.sceneChanged": EventSpec(("prefix", "postfix"), True, (), "UiSceneChangedEvent", "Fires whenever the active foreground scene changes (`House`, `Battle`, `Map`, etc.)."),
    "ui.tooltip": EventSpec(("prefix", "postfix"), False, (), "UiTooltipEvent", "Fires when a native tooltip box lays out."),
    "ui.toast": EventSpec(("custom",), False, (), None, "Emitted whenever `mew.ui.toast` displays a timed notification banner."),
    "text.languageChanged": EventSpec(("prefix", "postfix"), False, (), "TextLanguageChangedEvent", "Fires when the active localization language changes."),
    "audio.nextSong": EventSpec(("prefix", "postfix"), True, (), "AudioNextSongEvent", "Fires when the in-game radio advances to the next track."),
    "audio.playSfx": EventSpec(("custom",), False, (), None, "Emitted when `mew.audio.playSfx` is invoked (`ctx = { name }`)."),
    "popup.show": EventSpec(("prefix", "postfix"), True, (), "PopupShowEvent", "Fires when a native modal popup dialog displays."),
}


def build_events_page(
    classes: dict[str, LuaClass],
    events: list[str],
    struct_pages: dict[str, str],
) -> str:
    seen_anchors: set[str] = set()
    categorized: set[str] = set()

    out: list[str] = [
        "# EventBus Hook Reference\n",
        (
            "Subscribe to engine and cross-mod events with "
            "[`mod.prefix`](core_and_mods.md#mod-prefix) / [`mod.postfix`](core_and_mods.md#mod-postfix) "
            "(auto-tagged with your `mod.id`) or global "
            "[`mew.hooks.prefix`](core_and_mods.md#mew-hooks-prefix) / [`mew.hooks.postfix`](core_and_mods.md#mew-hooks-postfix). "
            "For a narrative walkthrough, see [Events & Hooks](../guides/event_bus.md).\n"
        ),
        "## Execution Rules & Priority Bands\n",
        "- **Priority order:** Lower integer values run first (`0-9` framework, `10-49` core, `50-99` libraries, `100+` mods; default `100`).",
        "- **Cancellation:** In a cancellable `prefix` hook, return `false` or call `ctx.cancel()` to suppress the underlying engine operation.",
        "- **Fault isolation:** Any handler throwing 20 consecutive runtime errors is automatically disabled so gameplay stays uninterrupted.\n",
        (
            '**Badge legend:** '
            '<span class="badge badge-prefix">prefix</span> runs before the game action, '
            '<span class="badge badge-postfix">postfix</span> runs after, '
            '<span class="badge badge-custom">custom</span> is emitted by ModTheMew or mods, '
            '<span class="badge badge-cancel">cancellable</span> supports `ctx.cancel()`, and '
            '<span class="badge badge-mutable">mutable</span> writes edited `ctx` fields back to the game.\n'
        ),
        '!!! warning "Guard Against AI Speculative Previews"',
        "    Mewgenics evaluates prospective attacks during AI turn planning. Inside [`combat.receiveDamage`](#event-combat-receivedamage), always guard side effects and mutations with `if ctx.isPreview then return end` unless you explicitly set `ctx.allowPreviewMutation = true`.\n",
        f"## Categories ({len(events)} Built-In Events)\n",
        render_jump_list([(title, cid) for title, cid, _, _, _ in EVENT_CATEGORIES]),
    ]

    for title, cid, intro, example_lua, ev_names in EVENT_CATEGORIES:
        out.append(f"## {title} {{: #{cid} }}\n")
        out.append(f"{intro}\n")
        out.append(render_jump_list([(ev, event_anchor(ev)) for ev in ev_names]))
        out.append(f"```lua\n{example_lua.strip()}\n```\n")

        for ev in ev_names:
            categorized.add(ev)
            spec = EVENT_SPECS.get(
                ev,
                EventSpec(("prefix", "postfix"), False, (), None, "Structured EventBus hook."),
            )
            anc = event_anchor(ev)
            if anc in seen_anchors:
                raise ValueError(f"Duplicate event anchor '#{anc}'")
            seen_anchors.add(anc)

            out.append(f"### {ev} {{: .api-event-heading #{anc} }}")
            badges: list[str] = []
            for ph in spec.phases:
                badges.append(f'<span class="badge badge-{ph}">{ph}</span>')
            if spec.cancellable:
                badges.append('<span class="badge badge-cancel">cancellable</span>')
            if spec.mutable_fields:
                badges.append('<span class="badge badge-mutable">mutable</span>')

            payload_cls = (
                classes.get(spec.struct_name)
                if spec.struct_name and spec.struct_name in classes
                else None
            )
            if payload_cls is not None:
                s_anc = struct_anchor(payload_cls.name)
                payload_bar = (
                    f'<div class="api-sig-payload">Payload: '
                    f'<span class="api-type"><a href="#{s_anc}">{payload_cls.name}</a></span></div>'
                )
            else:
                payload_bar = ""

            out.append(
                f'<div class="api-sig api-sig--event">'
                f'<div class="api-badges" style="margin:0">{"".join(badges)}</div>'
                f"{payload_bar}</div>"
            )
            out.append('<div class="api-body" markdown="1">')
            out.append("")
            out.append(spec.description)
            out.append("")

            if spec.mutable_fields:
                mut_list = ", ".join(f"`{f}`" for f in spec.mutable_fields)
                out.append(f"**Mutable fields:** {mut_list}\n")

            if spec.example_lua:
                out.append(f"```lua\n{spec.example_lua.strip()}\n```\n")

            if payload_cls is not None and payload_cls.fields:
                out.append(f"<details markdown=\"1\">")
                out.append(f"<summary>Payload fields ({payload_cls.name})</summary>")
                out.append("")
                if payload_cls.parent:
                    p_html = format_type_html(payload_cls.parent, "events.md", struct_pages, for_table=False)
                    out.append(f'Extends <span class="api-type">{p_html}</span>.\n')
                out.extend(render_field_table_lines(payload_cls, "events.md", struct_pages))
                out.append("")
                out.append("</details>")
                out.append("")

            out.append("</div>")
            out.append("")

    uncategorized = [ev for ev in events if ev not in categorized]
    if uncategorized:
        raise ValueError(f"Uncategorized events in docs/lua_types/mew.lua: {uncategorized}")

    event_structs = [n for n in classes if n.endswith("Event") or n == "HookEventBase"]
    out.append(
        render_structs(
            classes,
            event_structs,
            "events.md",
            struct_pages,
            seen_anchors,
            title="Payload Structs",
        )
    )
    return "\n".join(out)


# ── Recipes Page (`docs/api/recipes.md`) ─────────────────────────────────────


def build_recipes_page() -> str:
    return """# Copy-Paste Lua Mod Recipes

This cookbook collects ready-to-paste examples for common Mewgenics mods. Drop any snippet into `lua_mods/<your_mod>/init.lua` and save to hot-reload immediately. If you have not created a `mod.json` folder yet, start with [Your First Lua Mod](../getting_started/first_mod.md).

<div class="api-jump-list"><a href="#1-difficulty-ng-rework">1. Difficulty / NG+ Rework</a><a href="#2-custom-class-with-gon-and-class-hooks">2. Custom Class</a><a href="#3-discount-house-shop-items">3. Shop Discounts</a><a href="#4-breedcontrol-cattery-filter">4. BreedControl Filter</a><a href="#5-menu-button-hotkey-timer-and-combat-speed">5. Menu Button, Hotkey &amp; Speed</a><a href="#6-cheat-death-passive">6. Cheat-Death Passive</a></div>

## 1. Difficulty / NG+ Rework

Swap weak enemies into tougher variants, scale spawned enemy HP and shields, apply statuses, and grant bonus level-up rerolls in pure Lua (see [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md) for the full walkthrough):

- Hooks used: [`combat.spawnDef`](events.md#event-combat-spawndef), [`combat.spawnCharacter`](events.md#event-combat-spawncharacter), [`levelUp.generateOptions`](events.md#event-levelup-generateoptions)
- Functions used: [`mew.combat.get`](combat.md#mew-combat-get), [`mew.combat.setMaxHp`](combat.md#mew-combat-setmaxhp), [`mew.combat.setHp`](combat.md#mew-combat-sethp), [`mew.combat.setShield`](combat.md#mew-combat-setshield), [`mew.combat.applyStatus`](combat.md#mew-combat-applystatus)

```lua
local TIER = 2

-- Swap enemy GON definitions before the unit is created
mod.prefix("combat.spawnDef", function(ctx)
    if ctx.defName == "Rat" then
        ctx.defName = "BigRat"
    elseif ctx.defName == "Kitten" and TIER >= 3 then
        ctx.defName = "AlleyCat"
    end
end)

-- Scale spawned enemies and add Shields / Thorns
mod.postfix("combat.spawnCharacter", function(ctx)
    if not ctx.spawnedPtr or ctx.spawnedPtr == "0x0" then return end
    local f = mew.combat.get(ctx.spawnedPtr)
    if not f or f.isPlayer or not f.isEnemy then return end

    local newMax = math.floor(f.maxHp * (1 + 0.25 * TIER))
    mew.combat.setMaxHp(ctx.spawnedPtr, newMax)
    mew.combat.setHp(ctx.spawnedPtr, newMax)
    mew.combat.setShield(ctx.spawnedPtr, (mew.combat.shield(ctx.spawnedPtr) or 0) + 2 * TIER)
    mew.combat.applyStatus(ctx.spawnedPtr, "Thorns", TIER)
end)

-- Grant +1 bonus level-up reroll on initial level-up roll
mod.prefix("levelUp.generateOptions", function(ctx)
    if not ctx.isReroll then
        ctx.rerolls = (ctx.rerolls or 0) + 1
    end
end)
```

!!! tip "Persist Player Settings"
    Store `TIER` inside [`mod.config`](core_and_mods.md#mod-store) with `mod.config.defaults({ tier = 2 })` so players can edit `config.json` without modifying your script.

## 2. Custom Class with GON and Class Hooks

Declare custom GON data and class-scoped combat hooks in a single [`mew.classes.register`](classes_and_gon.md#mew-classes-register) call (see [Custom Classes & GON Data](../guides/custom_classes.md)):

- Functions used: [`mew.classes.register`](classes_and_gon.md#mew-classes-register), [`mew.combat.mana`](combat.md#mew-combat-mana), [`mew.combat.setMana`](combat.md#mew-combat-setmana), [`mew.combat.applyStatus`](combat.md#mew-combat-applystatus)

```lua
mew.classes.register({
    id = "Chronomancer",
    displayName = "Chronomancer",
    gon = [[
        Chronomancer {
            meta { name "Chronomancer" description "Bends turn tempo." }
            graphics { palette 54 }
            attack_pool [ BasicMelee_Fighter ]
            ability_pool [ ChronoPulse ]
        }
    ]],
    hooks = {
        onBeginTurn = function(ctx)
            if not ctx.charPtr or ctx.charPtr == "0x0" then return end
            mew.combat.setMana(ctx.charPtr, (mew.combat.mana(ctx.charPtr) or 0) + 1)
        end,
        onCrit = function(ctx)
            if not ctx.targetPtr or ctx.targetPtr == "0x0" then return end
            mew.combat.applyStatus(ctx.targetPtr, "Slow", 1, ctx.sourcePtr)
        end,
    },
})
```

!!! tip "Augment Existing NexusMods Classes"
    You can attach the same `hooks` table onto any vanilla or third-party `.gon` class without overriding its GON definition by calling [`mew.classes.attachHooks`](classes_and_gon.md#mew-classes-attachhooks).

## 3. Discount House Shop Items

Modify live shop prices inside a [`shop.open`](events.md#event-shop-open) postfix handler:

```lua
mod.postfix("shop.open", function(ctx)
    if not ctx.isHouseShop or type(ctx.items) ~= "table" then return end
    for _, item in ipairs(ctx.items) do
        item.cost = math.max(1, math.floor(item.cost * 0.75))
    end
end)
```

!!! note "Direct Writeback"
    Writing `item.cost` or `item.stock` on any entry in `ctx.items` updates the live shop automatically after the postfix returns.

## 4. BreedControl Cattery Filter

Automatically protect inbred cats from breeding every House morning using [`house.beginDay`](events.md#event-house-beginday), [`mew.house.cats`](house_and_campaign.md#mew-house-cats), and [`mew.house.setNoBreed`](house_and_campaign.md#mew-house-setnobreed):

```lua
mod.postfix("house.beginDay", function()
    for _, cat in ipairs(mew.house.cats()) do
        if (cat.inbreeding or 0) > 0.25 and not cat.noBreed then
            mew.house.setNoBreed(cat.catId, true)
            mod.log("Protected inbred cat from breeding: " .. cat.name)
        end
    end
end)
```

## 5. Menu Button, Hotkey, Timer, and Combat Speed

Combine [`mew.ui.addButton`](ui_audio_input.md#mew-ui-addbutton), [`mew.audio.nextSong`](ui_audio_input.md#mew-audio-nextsong), [`mew.input.onKey`](ui_audio_input.md#mew-input-onkey), [`mew.combat.setCombatSpeed`](combat.md#mew-combat-setcombatspeed), [`mew.ui.toast`](ui_audio_input.md#mew-ui-toast), and [`mew.timers.after`](ui_audio_input.md#mew-timers-after):

```lua
-- Add a menu button directly onto the House screen
mew.ui.addButton("House", "RADIO NEXT", function()
    mew.audio.nextSong(0.5)
    mew.ui.toast("Skipped to next radio track!", 2500)
end)

-- Toggle 2.5x combat speed with Ctrl+Shift+S
local fast = false
mew.input.onKey("Ctrl+Shift+S", function()
    fast = not fast
    mew.combat.setCombatSpeed(fast and 2.5 or 1.0)
    mew.ui.toast(fast and "Combat Speed: 2.5x" or "Combat Speed: 1.0x", 2000)
end)

-- Run a delayed main-thread action safely
mew.timers.after(2000, function()
    mod.log("2 seconds elapsed on frame #" .. tostring(mew.timers.frameCount()))
end)
```

!!! tip "Automatic Hot-Reload Cleanup"
    Menu buttons, timers, hotkeys, and `mod.prefix`/`mod.postfix` hooks are torn down cleanly whenever Lua mods hot-reload, preventing duplicate handlers.

## 6. Cheat-Death Passive

Cancel lethal damage once per combat per player cat using [`combat.characterDie`](events.md#event-combat-characterdie) and reset tracking on [`combat.fightEnd`](events.md#event-combat-fightend):

```lua
local revivedThisFight = {}

mod.postfix("combat.fightEnd", function()
    revivedThisFight = {}
end)

mod.prefix("combat.characterDie", function(ctx)
    if ctx.isPlayer and not revivedThisFight[ctx.charPtr] then
        revivedThisFight[ctx.charPtr] = true
        ctx.reviveHp = 5
        ctx.cancel()
        mew.ui.toast(ctx.actor .. " defied death with 5 HP!")
    end
end)
```
"""


# ── Page Generators ──────────────────────────────────────────────────────────


def generate_all(
    classes: dict[str, LuaClass],
    root_funcs: list[LuaFunction],
    events: list[str],
) -> dict[str, str]:
    struct_pages = build_struct_page_map(classes)
    mew_root_funcs = [f for f in root_funcs if f.owner == "mew" and not f.is_internal]
    mod_funcs = [f for f in root_funcs if f.owner == "mod" and not f.is_internal]

    pages: dict[str, str] = {}
    pages["index.md"] = build_api_index_page(events)
    pages["events.md"] = build_events_page(classes, events, struct_pages)
    pages["recipes.md"] = build_recipes_page()

    # ── combat.md ────────────────────────────────────────────────────────────
    seen: set[str] = set()
    pages["combat.md"] = "\n".join([
        "# Combat, VS Arena, Sync & RNG API\n",
        (
            "Inspect live combatants, modify HP, stats, resources, statuses, passives, and abilities, spawn units or hazards, "
            "run symmetric VS Arena matches, and synchronize deterministic multiplayer state across peers. "
            "See [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md) and [EventBus Hooks](events.md) for narrative examples.\n"
        ),
        render_namespace(
            "mew.combat",
            classes.get("MewCombatApi"),
            "`mew.combat`: Live Units, Statuses, Passives, Abilities, Resources & Spawning",
            "combat.md",
            struct_pages,
            seen,
            intro="Query active combatants and mutate live battle state. Functions taking `nameOrPtr` accept either a display name or a `\"0x...\"` hex pointer from EventBus payloads.",
            example_lua="""-- Grant +2 Shield and 1 stack of Thorns to the active player cat on turn start
mod.postfix("combat.beginTurn", function(ctx)
    if not ctx.isPlayer or not ctx.charPtr or ctx.charPtr == "0x0" then return end
    mew.combat.setShield(ctx.charPtr, (mew.combat.shield(ctx.charPtr) or 0) + 2)
    mew.combat.applyStatus(ctx.charPtr, "Thorns", 1)
end)""",
            admonition='!!! note "Prefer Hex Pointers Inside Hooks"\n    Always pass `ctx.charPtr`, `ctx.targetPtr`, or `ctx.spawnedPtr` instead of unit display names when multiple enemies share the same name (such as two `"Rat"` units).',
            groups=[
                (
                    "Queries & Deep Inspection",
                    "Read live combatants, board dimensions, tile coordinates, facing vectors, spatial queries, and attached components.",
                    ["all", "count", "players", "enemies", "get", "inspect", "activeFighter", "boardSize", "tile", "facing", "faction", "unitAt", "unitsInRadius", "hookCounts"],
                ),
                (
                    "HP, Stats & Resources",
                    "Read and write hit points, core attributes, mana, shields, divine shields, movement points, and action points.",
                    ["setHp", "setMaxHp", "setStat", "recomputeStats", "heal", "damage", "kill", "revive", "mana", "setMana", "maxMana", "setMaxMana", "shield", "setShield", "divineShield", "setDivineShield", "movePoints", "setMovePoints", "actPoints", "setActPoints"],
                ),
                (
                    "Statuses & Passives",
                    "Apply, query, or remove battle status effects, per-unit passives, and board-wide global passives.",
                    ["applyStatus", "removeStatus", "hasStatus", "statusStacks", "addPassive", "removePassive", "addGlobalPassive"],
                ),
                (
                    "Abilities",
                    "Grant new GON abilities at runtime and inspect abilities attached to any combatant.",
                    ["addAbility", "hasAbility", "abilities"],
                ),
                (
                    "Spawning, Positioning & Factions",
                    "Spawn retired cats, GON units, or tactical tiles onto the battle grid and control placement, facing, and factions.",
                    ["canSpawn", "spawnRetiredCat", "spawnUnit", "spawnTile", "moveUnit", "setFacing", "setFaction"],
                ),
                (
                    "Combat Speed",
                    "Read or adjust the live combat animation speed multiplier.",
                    ["combatSpeed", "setCombatSpeed"],
                ),
            ],
        ),
        render_namespace(
            "mew.vs",
            classes.get("MewVsApi"),
            "`mew.vs`: Symmetric VS Arena, Human P2, AI Tournaments & Victory",
            "combat.md",
            struct_pages,
            seen,
            intro="Control retired-cat VS matches, symmetric arena presets, post-KO turn freezing, Human P2 attachment, and AI-vs-AI spectator tournaments without modifying campaign saves.",
            groups=[
                (
                    "Match Lifecycle & State",
                    "Launch, clear, rematch, inspect, freeze, and cleanly complete VS arena battles.",
                    ["startMatch", "rematch", "reset", "state", "clearArena", "clear", "isFrozen", "isClearedIdle", "triggerWin", "setPreventLoss"],
                ),
                (
                    "Arenas & Brain Control",
                    "Manage symmetric arena presets and toggle Human P2, AI tournament control, and auto-end behavior.",
                    ["listArenas", "setArena", "getArena", "applyArena", "reloadArenas", "setHumanP2", "setTournamentAi", "setAutoEnd"],
                ),
                (
                    "Blob Spawning & Turn Inspection",
                    "Spawn transferred remote cats, inspect turn takers, locate abilities, and rebuild player action bars.",
                    ["spawnFromBlob", "refreshAbilityUi", "findAbility", "activeTurnTaker", "activeIsPlayer", "counts"],
                ),
            ],
        ),
        render_namespace(
            "mew.sync",
            classes.get("MewSyncApi"),
            "`mew.sync`: Deterministic Hashing, Aim Guard, Portable Actions & BoardSync",
            "combat.md",
            struct_pages,
            seen,
            intro="Keep online VS and Co-op simulations bit-identical across machines with pointer-free FNV-1a board hashes, aim-preview RNG isolation, turn locks, portable `MTMA` action packets, and authoritative `MTMB` host state snapshots.",
            groups=[
                (
                    "Board Hashing & Control Locks",
                    "Compute pointer-free checksums, guard hover previews from advancing RNG, and lock local input during remote turns.",
                    ["boardHash", "setAimIsolation", "getAimIsolation", "aimRestoredCount", "setControlLock", "isControlLocked", "resetLocks", "setTurnLock", "getTurnLock"],
                ),
                (
                    "Portable `MTMA` Actions",
                    "Encode, decode, and inject CRC32-verified pointer-free turn actions across peers.",
                    ["encodeAction", "decodeAction", "injectPortableAction", "injectAction"],
                ),
                (
                    "Host `MTMB` BoardSync & Test Helpers",
                    "Capture, compare, and apply authoritative host board and RNG snapshots to recover from desyncs.",
                    ["captureSnapshot", "encodeSnapshot", "decodeSnapshot", "diffSnapshot", "applyHostSnapshot", "testInjectDrift", "applyTestDamage"],
                ),
            ],
        ),
        render_namespace(
            "mew.rng",
            classes.get("MewRngApi"),
            "`mew.rng`: Combat Random Number Generator",
            "combat.md",
            struct_pages,
            seen,
            intro="Inspect, seed, hash, and isolate the combat xoshiro256 RNG so deterministic multiplayer matches stay synchronized.",
            example_lua="""local words = mew.rng.get()
if words then
    mod.log("RNG hash=" .. mew.rng.hash() .. " s0=" .. words[1])
end""",
        ),
        render_structs(classes, PAGE_STRUCTS["combat.md"], "combat.md", struct_pages, seen),
    ])

    # ── classes_and_gon.md ───────────────────────────────────────────────────
    seen = set()
    pages["classes_and_gon.md"] = "\n".join([
        "# Custom Classes, GON Data & SWF Assets API\n",
        (
            "Register custom Lua classes, attach class-scoped combat hooks onto vanilla or NexusMods `.gon` classes, "
            "apply runtime GON appends and patches, and register Mewgenics `v1.2` SWF movieclip extensions. "
            "See the [Custom Classes & GON Data Guide](../guides/custom_classes.md) for a full walkthrough.\n"
        ),
        render_namespace(
            "mew.classes",
            classes.get("MewClassesApi"),
            "`mew.classes`: Custom Class Registry & Lua Class SDK",
            "classes_and_gon.md",
            struct_pages,
            seen,
            intro="Discover all vanilla, external `.gon`, and Lua classes loaded in `SpawnDatabase`, validate remote cats before spawning, and register declarative custom classes.",
            groups=[
                (
                    "Scanning & Compatibility",
                    "Inspect loaded classes, abilities, passives, and items, compute matchmaking content hashes, and validate remote cat blobs.",
                    ["scan", "list", "custom", "contentHash", "isVanilla", "has", "hasAbility", "hasPassive", "hasItem", "validateCat", "getMissingPolicy", "setMissingPolicy"],
                ),
                (
                    "Registration & Class-Scoped Hooks",
                    "Register declarative Lua custom classes or attach lifecycle hooks onto any existing class.",
                    ["register", "attachHooks", "unregister"],
                ),
            ],
        ),
        render_namespace(
            "mew.gon",
            classes.get("MewGonApi"),
            "`mew.gon`: Runtime `.gon.append` / `.gon.patch` & Live GON Reader",
            "classes_and_gon.md",
            struct_pages,
            seen,
            intro="Append new definitions or patch existing keys inside virtual GON files at runtime, and inspect decoded GON trees directly as Lua tables.",
            example_lua="""mew.gon.append("data/abilities/abilities.gon", [[
    SparkBolt {
        name "Spark Bolt"
        mana_cost 2
    }
]])
mew.gon.applyLive()""",
        ),
        render_namespace(
            "mew.assets",
            classes.get("MewAssetsApi"),
            "`mew.assets`: Runtime SWF & `v1.2` Asset Extension Registry",
            "classes_and_gon.md",
            struct_pages,
            seen,
            intro="Register custom SWF overrides and Mewgenics `v1.2` unnamed movieclip extensions dynamically from Lua mods.",
            example_lua='mew.assets.appendSwf("mods/my_mod/chronomancer_icons.swf|ChronoIcon")',
        ),
        render_structs(classes, PAGE_STRUCTS["classes_and_gon.md"], "classes_and_gon.md", struct_pages, seen),
    ])

    # ── house_and_campaign.md ────────────────────────────────────────────────
    seen = set()
    pages["house_and_campaign.md"] = "\n".join([
        "# House, Cattery, Save Cats & Campaign API\n",
        (
            "Read and edit live House resources, inspect breeding traits and toggle `noBreed` flags, query the SQLite `.sav` cat roster safely, "
            "apply House-guarded Prestige boosts, and read campaign progression state.\n"
        ),
        render_namespace(
            "mew.house",
            classes.get("MewHouseApi"),
            "`mew.house`: Live House Economy, Cattery Breeding Flags & Day Control",
            "house_and_campaign.md",
            struct_pages,
            seen,
            intro="Interact with live House resource counters and cattery cats while in the House scene. Resource setters synchronize the House HUD automatically.",
            example_lua="""if mew.house.isAvailable() then
    mod.log("House Gold: " .. mew.house.gold() .. ", Food: " .. mew.house.food())
end""",
            groups=[
                (
                    "Economy & Inventory",
                    "Read and adjust live House coins, food, blank collars, storage upgrades, and consolidated House state.",
                    ["isAvailable", "gold", "setGold", "addGold", "food", "setFood", "addFood", "blankCollars", "setBlankCollars", "storageUpgrades", "state"],
                ),
                (
                    "Cattery & Day Progression",
                    "Inspect live cattery cats with breeding traits, toggle breeding protection, and advance to the next day.",
                    ["cats", "setNoBreed", "passDay"],
                ),
            ],
        ),
        render_namespace(
            "mew.cats",
            classes.get("MewCatsApi"),
            "`mew.cats`: Read-Only SQLite `.sav` Cat Database",
            "house_and_campaign.md",
            struct_pages,
            seen,
            intro="Read cat records and raw LZ4 v19 cat blobs directly from the active SQLite `.sav` file without ever writing to the save.",
            example_lua="""local retired = mew.cats.retired()
mod.log("Found " .. tostring(#retired) .. " VS-eligible retired cats")""",
        ),
        render_namespace(
            "mew.liveCats",
            classes.get("MewLiveCatsApi"),
            "`mew.liveCats`: Live In-Memory CatDB & Safe Prestige Boosts",
            "house_and_campaign.md",
            struct_pages,
            seen,
            intro="Inspect live `CatDB` records in memory (including separated base, bonus, and injury stats) and apply automatic-backup-protected Prestige boosts strictly while in the House.",
        ),
        render_namespace(
            "mew.world",
            classes.get("MewWorldApi"),
            "`mew.world`: Campaign Day, Act, Difficulty, Phase & Clocks",
            "house_and_campaign.md",
            struct_pages,
            seen,
            intro="Read campaign progression fields, inspect active encounter type, and query monotonic frame and millisecond clocks.",
        ),
        render_namespace(
            "mew.game",
            classes.get("MewGameApi"),
            "`mew.game`: Save-Level Properties",
            "house_and_campaign.md",
            struct_pages,
            seen,
            intro="Read campaign key-value properties stored in the active `.sav` database.",
        ),
        render_structs(classes, PAGE_STRUCTS["house_and_campaign.md"], "house_and_campaign.md", struct_pages, seen),
    ])

    # ── ui_audio_input.md ────────────────────────────────────────────────────
    seen = set()
    pages["ui_audio_input.md"] = "\n".join([
        "# UI, Native Buttons, Audio, VFX, Timers & Input API\n",
        (
            "Inject native menu buttons into Mewgenics screens, display timed toasts and confirmation prompts, "
            "schedule main-thread timers, bind global hotkeys, override localization text, and control radio music, SFX, and combat speed.\n"
        ),
        '!!! note "Main-Thread Dispatch"\n    Callbacks registered through `mew.ui.addButton`, `mew.ui.confirm`, `mew.timers.*`, and `mew.input.onKey` execute safely on the main game thread.\n',
        render_namespace(
            "mew.ui",
            classes.get("MewUiApi"),
            "`mew.ui`: Menu Buttons, Toasts, Prompts, F8 HUD & F9 VS Lobby",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Create native menu buttons, show notifications and prompts, control the F8 Console HUD, Script Editor, and F9 VS Lobby, and automate UI interactions.",
            groups=[
                (
                    "Custom Menu Buttons, Toasts & Prompts",
                    "Inject native menu buttons, show non-blocking toast banners, and ask Yes/No confirmations.",
                    ["addButton", "removeButton", "listButtons", "toast", "activeToast", "confirm"],
                ),
                (
                    "F8 HUD & Pop-Out Script Editor",
                    "Show, hide, log to, and update the ModTheMew F8 Console HUD and multi-line Lua Script Editor.",
                    ["show", "hide", "toggle", "isVisible", "setStatus", "log", "scriptToggle", "scriptShow", "scriptHide"],
                ),
                (
                    "F9 VS Lobby",
                    "Control the Retired-Cat VS Draft and Matchmaking Lobby window.",
                    ["lobbyToggle", "lobbyVisible", "lobbyRefresh", "lobbyStatus", "lobbySetBanner", "lobbySetRoomCode"],
                ),
                (
                    "UI Automation & Error Diagnostics",
                    "Enumerate live native menu buttons, arm automated clicks, and inspect captured runtime errors.",
                    ["buttons", "clickButton", "errors", "setAutoDismissDialogs"],
                ),
            ],
        ),
        render_namespace(
            "mew.ui.mewui",
            classes.get("MewFlashUiBridgeApi"),
            "`mew.ui.mewui`: Optional `mew_ui_api.dll` Bridge",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Optional runtime bridge to `mewgenics-ui-api` (`mew_ui_api.dll`) when installed alongside ModTheMew. Check `mew.ui.mewui.available()` before calling widget helpers.",
        ),
        render_namespace(
            "mew.menu",
            classes.get("MewMenuApi"),
            "`mew.menu`: Title, House & Pause Arena Launcher",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Enter and exit save-isolated VS Battle Arenas directly from the Title Screen or House without launch options and without modifying campaign saves.",
        ),
        render_namespace(
            "mew.timers",
            classes.get("MewTimersApi"),
            "`mew.timers`: Main-Thread Scheduler & Frame Clock",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Schedule one-shot, repeating, or next-frame callbacks safely on the main game thread.",
        ),
        render_namespace(
            "mew.input",
            classes.get("MewInputApi"),
            "`mew.input`: Global Hotkeys & Client Window Helpers",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Register rising-edge hotkey combinations (`\"F6\"`, `\"Ctrl+Shift+M\"`), poll held keys, or send synthetic clicks and keystrokes for automation.",
        ),
        render_namespace(
            "mew.text",
            classes.get("MewTextApi"),
            "`mew.text`: Localization & Runtime String Overrides",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Query the active game language and register runtime localization overrides individually or in batches.",
            example_lua="""mew.text.patch({
    MY_MOD_TITLE = "Chronomancer",
    MY_MOD_DESC = "Manipulates turn tempo and mana.",
})""",
        ),
        render_namespace(
            "mew.audio",
            classes.get("MewAudioApi"),
            "`mew.audio`: Radio Music & FMOD Sound-Effect Sets",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Skip in-game radio songs, load custom FMOD sound-effect GON sets, and trigger named SFX.",
        ),
        render_namespace(
            "mew.vfx",
            classes.get("MewVfxApi"),
            "`mew.vfx`: Combat Speed, Banners & Effect Cleanup",
            "ui_audio_input.md",
            struct_pages,
            seen,
            intro="Adjust combat animation speed, show banner notifications, and clear temporary visual cat effects.",
        ),
        render_structs(classes, PAGE_STRUCTS["ui_audio_input.md"], "ui_audio_input.md", struct_pages, seen),
    ])

    # ── multiplayer.md ───────────────────────────────────────────────────────
    seen = set()
    pages["multiplayer.md"] = "\n".join([
        "# Multiplayer, Matchmaker, Raids, Tournaments & Gauntlet API\n",
        (
            "Build LAN, Steam P2P, and online multiplayer modes without port forwarding, plus spectator rooms, "
            "shared-HP raid bosses, tournament brackets, and asynchronous Prestige Gauntlet runs in Lua. "
            "See the [Multiplayer Guide](../guides/multiplayer_dev.md) for end-to-end protocol flows.\n"
        ),
        '!!! note "Default Community Relay Server"\n    `mew.net.matchmaker`, `mew.net.raids`, `mew.net.tournaments`, and `mew.net.gauntlet` default to `https://mp.mewvoice.com`. Override the endpoint per session with [`mew.net.matchmaker.setServer`](#mew-net-matchmaker-setserver) or the `MODTHEMEW_MATCHMAKER_URL` environment variable.\n',
        render_namespace(
            "mew.net",
            classes.get("MewNetApi"),
            "`mew.net`: Framed TCP Transport & Cat-Blob Transfer",
            "multiplayer.md",
            struct_pages,
            seen,
            intro="Host or join framed TCP connections, exchange typed binary packets up to `256 KB`, and transfer CRC32-verified `MTMC` cat blobs. When a WebSocket matchmaker room is active, `mew.net.send` routes through the relay transparently.",
            example_lua="""mod.postfix("net.message", function(ctx)
    if ctx.type == "VS_HELLO" then
        mod.log("Peer greeted: " .. ctx.payload)
    end
end)
mew.net.send("VS_HELLO", mew.json.encode({ version = mew.version }))""",
        ),
        render_namespace(
            "mew.net.p2p",
            classes.get("MewSteamP2pApi"),
            "`mew.net.p2p`: Steamworks P2P Lobbies with TCP Fallback",
            "multiplayer.md",
            struct_pages,
            seen,
            intro="Create and join Steam P2P lobbies using `MTM-S-...` invite codes, automatically falling back to `MTM-T-<host:port>` TCP when Steamworks networking is unavailable.",
        ),
        render_namespace(
            "mew.net.matchmaker",
            classes.get("MewMatchmakerApi"),
            "`mew.net.matchmaker`: HTTPS/WSS Matchmaker, Rooms & Spectator Relay",
            "multiplayer.md",
            struct_pages,
            seen,
            intro="Queue for Quick Match, host or join 4-character Room Codes, connect read-only spectators, and relay JSON or binary frames up to `256 KB` over outbound HTTPS/WSS.",
            groups=[
                (
                    "Server Configuration & Discovery",
                    "Configure the matchmaker origin, check server health, browse open lobbies, and read client connection state.",
                    ["setServer", "getServer", "health", "lobbies", "status"],
                ),
                (
                    "Quick Match, Rooms & Spectators",
                    "Enter or cancel Quick Match queues, create or join 4-character Room Codes, spectate live matches, and disconnect cleanly.",
                    ["quickMatch", "cancelQueue", "createRoom", "joinRoom", "spectateRoom", "leaveRoom", "isSpectator", "spectatorCount", "disconnect"],
                ),
                (
                    "Relay Messaging",
                    "Broadcast (`toSeat = 0`) or unicast (`toSeat = 1..4`) JSON and binary frames across the active WebSocket room.",
                    ["sendJson", "sendBinary"],
                ),
            ],
        ),
        render_namespace(
            "mew.net.raids",
            classes.get("MewRaidsApi"),
            "`mew.net.raids`: Shared-HP Raid Boss Events (`/api/raids*`)",
            "multiplayer.md",
            struct_pages,
            seen,
            intro="Create and coordinate asynchronous or live Shared-HP Raid Boss events where multiple squads damage a shared boss pool and trigger cross-squad buffs.",
        ),
        render_namespace(
            "mew.net.tournaments",
            classes.get("MewTournamentsApi"),
            "`mew.net.tournaments`: Online Tournament Brackets (`/api/tournaments*`)",
            "multiplayer.md",
            struct_pages,
            seen,
            intro="Organize seeded online tournament brackets, allocate spectator-enabled match rooms, and advance winners.",
        ),
        render_namespace(
            "mew.net.gauntlet",
            classes.get("MewGauntletApi"),
            "`mew.net.gauntlet`: Prestige Gauntlet & Defender Pool (`/api/gauntlet/*`)",
            "multiplayer.md",
            struct_pages,
            seen,
            intro="Upload retired-cat defender squads with optional live defense rooms and challenge 5-stage Prestige Gauntlet ladders.",
        ),
        render_structs(classes, PAGE_STRUCTS["multiplayer.md"], "multiplayer.md", struct_pages, seen),
    ])

    # ── core_and_mods.md ─────────────────────────────────────────────────────
    seen = set()
    pages["core_and_mods.md"] = "\n".join([
        "# Core, Hooks, Mod Lifecycle, Storage & Resolver API\n",
        (
            "Core platform APIs available to every Lua mod: per-mod isolated context (`mod.*`), persistent JSON config and storage, "
            "EventBus management, hot-reload, cross-mod shared APIs, JSON encoding, engine symbol lookup, and debug utilities. "
            "See [Your First Lua Mod](../getting_started/first_mod.md) and [Mod Lifecycle & Storage](../modding_api.md).\n"
        ),
        render_namespace(
            "mod",
            None,
            "`mod`: Per-Mod Isolated Context (`mod.config`, `mod.storage`, `mod.include`)",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Every packaged mod executes inside an isolated `_ENV` with its own `mod` table exposing metadata fields ([`MewModContext`](#struct-mewmodcontext)) and the scoped helpers below.",
            extra_funcs=mod_funcs,
        ),
        render_namespace(
            "mod.config",
            classes.get("MewModStore"),
            "`mod.config` / `mod.storage`: Persistent JSON Store",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Both `mod.config` (`lua_mods/<id>/config.json`) and `mod.storage` (`mod_storage/<id>.json`) are `MewModStore` instances supporting direct table indexing (`mod.config.enabled = true`) as well as explicit methods. Neither touches Mewgenics `.sav` files.",
            example_lua="""mod.config.defaults({ tier = 1, announce = true })
local tier = mod.config.get("tier", 1)
mod.storage.set("wins", (mod.storage.get("wins", 0)) + 1)""",
            anchor_prefix="mod-store",
        ),
        render_namespace(
            "mew.hooks",
            classes.get("MewHooksApi"),
            "`mew.hooks`: EventBus Subscription & Hook Inspection",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Subscribe or unsubscribe EventBus listeners globally, emit custom cross-mod events, and inspect active Lua and native hooks.",
        ),
        render_namespace(
            "mew.mods",
            classes.get("MewModsApi"),
            "`mew.mods`: Package Discovery & Hot-Reload",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Inspect discovered Lua mod packages and loose scripts, check loaded dependencies, count native DLL plugins, and trigger safe main-thread hot-reloads.",
        ),
        render_namespace(
            "mew.api",
            classes.get("MewSharedApiRegistry"),
            "`mew.api`: Cross-Mod Shared Lua API Registry",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Publish and consume shared Lua libraries across mods (such as `vs_roster` or `coop_campaign`). Declare dependencies in `mod.json` so providers load before consumers.",
            example_lua="""local roster = mew.api.get("vs_roster")
if roster then
    mod.log("Loaded shared vs_roster API")
end""",
        ),
        render_namespace(
            "mew.json",
            classes.get("MewJsonApi"),
            "`mew.json`: JSON Encoding & Decoding",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Encode Lua values to JSON strings and decode JSON strings back into Lua values.",
        ),
        render_namespace(
            "mew.resolver",
            classes.get("MewResolverApi"),
            "`mew.resolver`: Engine Symbol Resolver",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Look up resolved game function addresses for native plugins and diagnostics.",
        ),
        render_namespace(
            "mew.ctrl",
            classes.get("MewCtrlApi"),
            "`mew.ctrl`: Console & Debug Helpers",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Convenience wrappers over engine debug console commands, progression unlocks, and replay macros. For production gameplay mods, prefer high-level APIs (`mew.combat`, `mew.house`, `mew.world`) over console injection.",
            groups=[
                (
                    "Console & Game State",
                    "Execute raw console commands and adjust campaign state or debug overlays.",
                    ["console", "consoleWait", "setDay", "currentDay", "skipTutorial", "softReset", "showDebug", "hideDebug"],
                ),
                (
                    "Combat & Spawning",
                    "Debug combat shortcuts, ability binding, speed control, and enemy spawning.",
                    ["hp1", "hp999", "killAll", "win", "refreshTurn", "setSpeed", "aiTakeover", "spawnEnemy", "kill", "bind", "bindPassive", "clearEffects", "refreshCombat"],
                ),
                (
                    "Economy & Progression",
                    "Grant test resources, items, and progression unlocks.",
                    ["giveCoins", "giveFood", "giveItem", "giveItemSet", "giveRandomItems", "unlockAll", "unlockAdventure", "unlockClass"],
                ),
                (
                    "Macros & Replay Tests",
                    "Record, play back, and verify engine input macros.",
                    ["macroRecord", "macroStop", "macroRun", "macroPause", "replayTest", "replayTestFast"],
                ),
            ],
        ),
        render_namespace(
            "mew.scanner",
            classes.get("MewScannerApi"),
            "`mew.scanner`: Read-Only `.rdata` String Lookup",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Locate exact ASCII string constants inside `Mewgenics.exe`'s `.rdata` section for diagnostics and research.",
        ),
        render_namespace(
            "mew.events",
            classes.get("MewLegacyEventsApi"),
            "`mew.events`: Legacy Event Callback Registry",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Legacy untyped event listener table retained for backward compatibility.",
            admonition='!!! note "Prefer EventBus Hooks"\n    New mods should subscribe via [`mod.prefix`](#mod-prefix) / [`mod.postfix`](#mod-postfix) or [`mew.hooks.prefix`](#mew-hooks-prefix) for priority ordering, cancellation, and fault isolation.',
        ),
        render_namespace(
            "mew",
            None,
            "`mew.*`: Root Utility & Memory Helpers",
            "core_and_mods.md",
            struct_pages,
            seen,
            intro="Top-level logging, direct command execution, and low-level memory inspection helpers on the global `mew` table (alongside scalar fields `mew.version`, `mew.gameBase`, and `mew.gameSize`).",
            extra_funcs=mew_root_funcs,
            groups=[
                (
                    "Logging & Console Execution",
                    "Write to `modthemew.log` / F8 HUD and run engine console commands.",
                    ["log", "cmd", "cmdReady", "delayCmd", "console"],
                ),
                (
                    "Low-Level Memory & Diagnostic Scans",
                    "Direct process memory read/write/dump primitives and heap diagnostic probes.",
                    ["readInt", "readFloat", "readLong", "readString", "readGString", "readWString", "writeInt", "writeFloat", "dumpMem", "probeCats", "findCats", "scanCombat"],
                ),
            ],
        ),
        render_structs(classes, PAGE_STRUCTS["core_and_mods.md"], "core_and_mods.md", struct_pages, seen),
    ])

    return pages


def check_editorial_hygiene(pages: dict[str, str]) -> list[str]:
    """Fail if internal RE offsets, phase labels, or dev-memo jargon leak into generated API docs."""
    violations: list[str] = []
    for fname, content in sorted(pages.items()):
        for lineno, line in enumerate(content.splitlines(), 1):
            for label, pat in HYGIENE_DENYLIST:
                m = pat.search(line)
                if m:
                    violations.append(
                        f"docs/api/{fname}:{lineno} [{label}] matched {m.group(0)!r}"
                    )
    return violations


def main() -> int:
    ap = argparse.ArgumentParser(
        description="Generate ModTheMew MkDocs API reference pages under docs/api/ from docs/lua_types/mew.lua"
    )
    ap.add_argument(
        "--check",
        action="store_true",
        help="Verify generated docs/api/*.md are up-to-date and pass editorial hygiene checks",
    )
    args = ap.parse_args()

    if not os.path.isfile(MEW_LUA_PATH):
        print(f"ERROR: Missing {MEW_LUA_PATH}", file=sys.stderr)
        return 2

    classes, root_funcs, events = parse_mew_lua(MEW_LUA_PATH)
    pages = generate_all(classes, root_funcs, events)

    hygiene_errors = check_editorial_hygiene(pages)
    if hygiene_errors:
        print("ERROR: Editorial hygiene denylist matched in generated API docs:", file=sys.stderr)
        for v in hygiene_errors[:30]:
            print(f"  - {v}", file=sys.stderr)
        return 1

    if args.check:
        stale: list[str] = []
        for fname, content in sorted(pages.items()):
            path = os.path.join(API_DOCS_DIR, fname)
            normalized = content.replace("\r\n", "\n")
            if not os.path.isfile(path):
                stale.append(f"missing: docs/api/{fname}")
                continue
            existing = open(path, "r", encoding="utf-8").read().replace("\r\n", "\n")
            if existing != normalized:
                stale.append(f"outdated: docs/api/{fname}")
        if stale:
            print("ERROR: docs/api/ is out of date with docs/lua_types/mew.lua:", file=sys.stderr)
            for s in stale:
                print(f"  - {s}", file=sys.stderr)
            print("Run: python tools/generate_api_docs.py", file=sys.stderr)
            return 1
        print(
            f"OK: {len(pages)} API reference pages in docs/api/ match docs/lua_types/mew.lua "
            f"({len(events)} events, {len(classes)} classes, 0 hygiene violations)."
        )
        return 0

    os.makedirs(API_DOCS_DIR, exist_ok=True)
    for fname, content in sorted(pages.items()):
        path = os.path.join(API_DOCS_DIR, fname)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(content.replace("\r\n", "\n"))
    print(
        f"Generated {len(pages)} API reference pages in {API_DOCS_DIR} "
        f"({len(events)} events, {len(classes)} EmmyLua classes, 0 hygiene violations)."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
