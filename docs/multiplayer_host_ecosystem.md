# Mewgenics Multiplayer Ecosystem & Shared Host Compatibility Matrix

## Goal

Position **`server/matchmaker/`** (Cloudflare Workers + Durable Objects Hibernatable WebSocket relay hosted at `https://mp.mewvoice.com`) as the **open-source, zero-port-forwarding multiplayer matchmaking & relay hub for the Mewgenics community**.

Every room and lobby entry carries an explicit `protocol` tag (for example `modthemew`, `modthemew_vs`, `modthemew_coop`, `modthemew_tournament`, `mgmp`, `comeow`, `steam_lobby`, `generic_relay`) plus opaque client metadata (`meta`), so multiple Mewgenics multiplayer mods can share one fast, globally distributed edge host without stepping on each other's wire formats.

---

## Mewgenics Multiplayer Projects

| Project | Author / Source | License & Status | Mode(s) | Wire Transport | Host Support Tier |
|---|---|---|---|---|---|
| **ModTheMew** (this repo) | ModTheMew | Open-source, active (`v0.11.0`) | Opt-in MP Package: Custom Class Compat, Retired-Cat Prestige Gauntlet, VS, Spectator Tournaments, Shared-HP Raids, 2–4p Co-op + `COOP_MOD_SYNC` | Native WebSocket (`ClientWebSocket`), TCP, Steam P2P (`MTMA`/`MTMB`/`MTMC` + JSON) | **Tier 1 — Native First-Party** |
| **Purrgatory TV** | Community streaming / autobattler | Community project | 4v4 AI cat-fight single-elimination tournaments & spectator voting | Local automated arena / stream integration | **Tier 1B — Native Consumer** (`modthemew_tournament` + spectator relay) |
| **SanTertrust/mgmp** | `SanTertrust` ([GitHub](https://github.com/SanTertrust/mgmp)) | AGPL-3.0 | 2–4p deterministic co-op (`mgmp_proto.h`, `TurnAction` kinds 2 & 3) | Raw direct TCP (`27600`), little-endian `u32` length-prefixed; **no lobby or NAT relay** | **Tier 2 — Zero-Patch TCP-to-WSS Bridge** (`tools/mp_bridge.py`, `protocol: "mgmp"`) |
| **DcrfYang/CoMeow** | `DcrfYang` ([GitHub](https://github.com/DcrfYang/CoMeow)) | MIT (fork of `mgmp`) | 2–4p co-op (own cats/items, optional voice & house-boss assist) | Newline-JSON TCP signaling (`27700`) + TCP `27600` / Steam P2P / TCP pipe relay (`ptok`) | **Tier 2 — Bridge + Optional Native WS Adapter** (`protocol: "comeow"`) |
| **TheMegax/Mewtiplayer** | `TheMegax` ([GitHub](https://github.com/TheMegax/Mewtiplayer)) | Open-source, hiatus | 2–4p co-op (action-queue sync, RNG save/restore) | Steamworks `ISteamMatchmaking` + `ISteamNetworkingSockets` | **Tier 3 — Public Lobby Discovery** (`protocol: "steam_lobby"` metadata) |
| **Mewgenics PvP mode** | Nexus #561 | Closed source, Nexus download | 2p online PvP arena using save cats + desync halt | Steam / direct P2P | **Tier 3 — Lobby Discovery / Bridgeable** (`protocol: "steam_lobby"` or `generic_relay`) |
| **FFB Co-op** | `ffbcoop.com` | Closed-source binary | 2–4p co-op (shared/separate houses, short join codes) | Proprietary closed relay server | **Tier 4 — Closed / Incompatible** (proprietary relay) |

---

## Technical Protocol Analysis & Support Design

### Why Cloudflare Workers + Durable Objects (`server/matchmaker/`) Works for Everyone
- **Global low-latency edge + Hibernatable WebSockets:** Turn-based Mewgenics traffic is tiny (a few hundred bytes per turn action, plus occasional 2–10 KB CatBlob transfers at match start). Durable Object WebSocket hibernation keeps idle connections nearly free while supporting instant bursts.
- **No port forwarding, no VPS babysitting:** Players connect outbound over standard HTTPS/WSS port `443`, bypassing home NAT, CGNAT, and symmetric firewalls cleanly.
- **Protocol-agnostic framing:** Rooms are partitioned by `protocol` (`modthemew`, `mgmp`, `comeow`, `generic_relay`, `steam_lobby`, etc.). Quick-match queues only pair players with identical `(protocol, mode, version)`. Relay rooms forward both JSON control messages and binary/base64 framed payloads verbatim to room peers (unicast by `to` peer ID or broadcast).

### Detailed Integration Path per External Project

1. **`SanTertrust/mgmp` (`protocol: "mgmp"`) — Immediate Zero-Code-Change Support**
   - `mgmp` speaks raw little-endian `u32`-prefixed frames over TCP port `27600` and currently has **no matchmaking, no room codes, and no NAT traversal**.
   - Our thin local bridge (`tools/mp_bridge.py`) eliminates port forwarding without touching `mgmp` binaries:
     - **Host** runs `python tools/mp_bridge.py host --server wss://mp.mewvoice.com --protocol mgmp --target 127.0.0.1:27600` -> creates a room on the shared host, prints a 4-char join code (e.g. `K7QM`), and tunnels each remote WebSocket peer into a local TCP socket to `mgmp`'s host listener.
     - **Client** runs `python tools/mp_bridge.py join K7QM --server wss://mp.mewvoice.com --listen 127.0.0.1:27600` and points `mgmp.json` at `127.0.0.1:27600`.

2. **`DcrfYang/CoMeow` (`protocol: "comeow"`) — Bridge Today, Native WebSocket PR Tomorrow**
   - `CoMeow` already designed a clean newline-delimited JSON signaling protocol (`server/mgmp_server.cpp`: `hello`, `list`, `create`, `join`, `leave`, `lock`, `away`, `reach`, `steamrev`, `pipe`) plus a raw-byte TCP relay (`ptok` + `{"t":"pipe","id":N}` -> `{"t":"piped"}`), hosted on raw TCP `27700`.
   - Because Cloudflare Workers speak HTTP/HTTPS/WSS rather than raw TCP `27700`, `CoMeow` integrates cleanly in two ways:
     - **Today (no client changes):** Tunnel direct game port `27600` through `tools/mp_bridge.py` (`protocol: "comeow"`), OR run a lightweight local TCP `27700` -> WSS translator.
     - **Upstream PR option:** Add a tiny WinHTTP/WebSocket carrier in `CoMeow/src/net/` targeting `wss://mp.mewvoice.com/ws/rooms/<code>` so `CoMeow` gets free global relay capacity with zero `comeow.top` VPS hosting bills.

3. **Steam P2P Mods (`protocol: "steam_lobby"`) — Public Lobby Directory**
   - Steam P2P mods only discover friends directly; finding public matches otherwise requires sharing lobby IDs out of band.
   - Any Steam P2P mod can POST a room listing with `protocol: "steam_lobby"` and `meta: { "steam_lobby_id": "...", "mod": "..." }` to the REST lobby API so players can browse and join public matches in-game or via a web lobby page.

4. **`Purrgatory TV` (`protocol: "modthemew_tournament"`) — Automated Spectatable Tournaments & Raid Events**
   - `server/matchmaker/` rooms support read-only spectator connections (`POST /api/rooms/:code/spectate`, `role: "spectator"`, `seat: 0`, `SPECTATOR_READ_ONLY` enforced server-side) that receive relayed battle actions and board state without holding a player turn slot, alongside online bracket orchestration (`/api/tournaments*`) and Shared-HP Raid Events (`/api/raids*`), pairing directly with ModTheMew's `tournament_arena` v0.2.0 and `raid_events` v0.1.0 Lua mods (see [docs/tournaments_and_raids.md](tournaments_and_raids.md)).

---

## Live Production Host (`mp.mewvoice.com`)

- `MewVoice` operates a separate Cloudflare Workers deployment on `mewvoice.com` (`mewvoice.com/api/*`).
- **`server/matchmaker/`** runs on **`https://mp.mewvoice.com`** as an **isolated Cloudflare Worker Custom Domain** (`modthemew-matchmaker`) under strict isolation constraints:
  - **Zero shared bindings:** Uses only its own `MATCHMAKER_QUEUE` and `GAME_ROOMS` SQLite Durable Objects, with zero shared databases or object storage from `mewvoice.com`.
  - **HTTPS / WSS only:** Zone enforces `always_use_https: "on"` and `Strict-Transport-Security: max-age=31536000; includeSubDomains`.
  - **Zero cross-subdomain cookies:** Never emit cookies with `Domain=.mewvoice.com`.
  - **Browser Integrity Check (`browser_check: "on"`):** Native C# (`MatchmakerClient.cs`) and Python (`tools/mp_bridge.py`) HTTP/WebSocket clients send a standard `User-Agent` header (`Mozilla/5.0 (Windows NT 10.0; Win64; x64) ModTheMew/0.11.0`).
  - **Auth & Rate-Limit Hardening:** Organizer/owner-only actions (`/leave`, raid `/close`, tournament `/start`/`/room`/`/result`, gauntlet defender `/live`/`/remove`) require SHA-256 `timingSafeEqual` `hostToken`/`ownerToken` validation, and write endpoints enforce per-IP SQLite DO fixed-window rate limits (`429 Too Many Requests` + `Retry-After`) with zero zone-wide `mewvoice.com` rule modifications.
