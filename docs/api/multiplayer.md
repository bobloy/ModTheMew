# Multiplayer, Matchmaker, Raids, Tournaments & Gauntlet API

Build LAN, Steam P2P, and online multiplayer modes without port forwarding, plus spectator rooms, shared-HP raid bosses, tournament brackets, and asynchronous Prestige Gauntlet runs in Lua. See the [Multiplayer Guide](../guides/multiplayer_dev.md) for end-to-end protocol flows.

!!! note "Default Community Relay Server"
    `mew.net.matchmaker`, `mew.net.raids`, `mew.net.tournaments`, and `mew.net.gauntlet` default to `https://mp.mewvoice.com`. Override the endpoint per session with [`mew.net.matchmaker.setServer`](#mew-net-matchmaker-setserver) or the `MODTHEMEW_MATCHMAKER_URL` environment variable.

## `mew.net`: Framed TCP Transport & Cat-Blob Transfer {: #mew-net }

Host or join framed TCP connections, exchange typed binary packets up to `256 KB`, and transfer CRC32-verified `MTMC` cat blobs. When a WebSocket matchmaker room is active, `mew.net.send` routes through the relay transparently.

```lua
mod.postfix("net.message", function(ctx)
    if ctx.type == "VS_HELLO" then
        mod.log("Peer greeted: " .. ctx.payload)
    end
end)
mew.net.send("VS_HELLO", mew.json.encode({ version = mew.version }))
```

<div class="api-jump-list"><a href="#mew-net-host">host</a><a href="#mew-net-connect">connect</a><a href="#mew-net-send">send</a><a href="#mew-net-sendtyped">sendTyped</a><a href="#mew-net-sendcatblob">sendCatBlob</a><a href="#mew-net-parsecatblob">parseCatBlob</a><a href="#mew-net-poll">poll</a><a href="#mew-net-disconnect">disconnect</a><a href="#mew-net-status">status</a><a href="#mew-net-role">role</a><a href="#mew-net-isconnected">isConnected</a></div>

### host {: .api-func-heading #mew-net-host }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">host</span><span class="sig-punct">(</span><span class="sig-param">port</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Start listening as a framed TCP host on `port` for direct LAN or tunneled multiplayer sessions.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">port</span> <span class="api-type">integer</span>: Local TCP port to bind

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the listener started
</div>

</div>

### connect {: .api-func-heading #mew-net-connect }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">connect</span><span class="sig-punct">(</span><span class="sig-param">host</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">port</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Connect as a framed TCP client to `host:port`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">host</span> <span class="api-type">string</span>: Remote IPv4/IPv6 address or hostname
- <span class="api-param-name">port</span> <span class="api-type">integer</span>: Remote TCP port

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when connection succeeded
</div>

</div>

### send {: .api-func-heading #mew-net-send }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">send</span><span class="sig-punct">(</span><span class="sig-param">msgType</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">payload</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Send a framed UTF-8 application message (`msgType`, `payload`). Automatically routes over the active WebSocket relay room when `mew.net.matchmaker` is connected, otherwise over TCP.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">msgType</span> <span class="api-type">string</span>: Application message type (for example `"VS_HELLO"`, `"VS_ACTION"`)
- <span class="api-param-name">payload</span> <span class="api-type">string</span>: UTF-8 message payload

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when message was sent
</div>

</div>

### sendTyped {: .api-func-heading #mew-net-sendtyped }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">sendTyped</span><span class="sig-punct">(</span><span class="sig-param">msgType</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">hexOrText</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">isHex?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Send a binary (hex) or UTF-8 payload with typed length-prefixed framing (`<= 256 KB`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">msgType</span> <span class="api-type">string</span>: Application message type
- <span class="api-param-name">hexOrText</span> <span class="api-type">string</span>: Hex-encoded bytes (default) or UTF-8 string
- <span class="api-param-name">isHex</span> <span class="api-type">boolean</span> *(optional)*: Interpret `hexOrText` as hex bytes when true (default `true`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when message was sent
</div>

</div>

### sendCatBlob {: .api-func-heading #mew-net-sendcatblob }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.</span><span class="sig-name">sendCatBlob</span><span class="sig-punct">(</span><br>    <span class="sig-param">saveId</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">catName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">blobHex?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Send a session-cloned LZ4 v19 cat blob (`MTMC` v1 + CRC32) by local `catId` or explicit `(saveId, catName, blobHex)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">saveId</span> <span class="api-type">integer | string</span>: Save cat ID (reads from local `.sav` when called with 1 argument)
- <span class="api-param-name">catName</span> <span class="api-type">string</span> *(optional)*: Cat display name when sending an explicit hex blob
- <span class="api-param-name">blobHex</span> <span class="api-type">string</span> *(optional)*: Raw LZ4 v19 cat blob hex string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the `MTMC` frame was sent
</div>

</div>

### parseCatBlob {: .api-func-heading #mew-net-parsecatblob }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">parseCatBlob</span><span class="sig-punct">(</span><span class="sig-param">hexPayload</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewparsedcatblob">MewParsedCatBlob</a> | nil</span></div>
<div class="api-body" markdown="1">

Decode and CRC32-verify an `MTMC` v1 cat-blob payload from hex.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">hexPayload</span> <span class="api-type">string</span>: Uppercase or `0x`-prefixed `MTMC` hex frame

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewparsedcatblob">MewParsedCatBlob</a> | nil</span> `parsed`: Decoded cat blob metadata and inner `blobHex`, or `nil` if invalid
</div>

</div>

### poll {: .api-func-heading #mew-net-poll }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">poll</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Drain queued network lifecycle and message events onto the EventBus (`net.connected`, `net.disconnected`, `net.message`) and return the count processed.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `eventsProcessed`: Number of network events dispatched
</div>

</div>

### disconnect {: .api-func-heading #mew-net-disconnect }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">disconnect</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Close any active TCP host listener or client connection cleanly.

</div>

### status {: .api-func-heading #mew-net-status }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return a human-readable summary of the active TCP / relay transport state.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `summary`: Connection status string
</div>

</div>

### role {: .api-func-heading #mew-net-role }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">role</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">"idle" | "listening_host" | "connected_host" | "client" | string</span></div>
<div class="api-body" markdown="1">

Return the current transport role (`"idle"`, `"listening_host"`, `"connected_host"`, or `"client"`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">"idle" | "listening_host" | "connected_host" | "client" | string</span> `role`: Current transport role
</div>

</div>

### isConnected {: .api-func-heading #mew-net-isconnected }
<div class="api-sig"><span class="sig-ns">mew.net.</span><span class="sig-name">isConnected</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when connected to a remote peer over TCP or an active WebSocket matchmaker room.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `connected`: Active connection flag
</div>

</div>

## `mew.net.p2p`: Steamworks P2P Lobbies with TCP Fallback {: #mew-net-p2p }

Create and join Steam P2P lobbies using `MTM-S-...` invite codes, automatically falling back to `MTM-T-<host:port>` TCP when Steamworks networking is unavailable.

<div class="api-jump-list"><a href="#mew-net-p2p-available">available</a><a href="#mew-net-p2p-status">status</a><a href="#mew-net-p2p-localsteamid">localSteamId</a><a href="#mew-net-p2p-lobbycode">lobbyCode</a><a href="#mew-net-p2p-createlobby">createLobby</a><a href="#mew-net-p2p-joinlobby">joinLobby</a><a href="#mew-net-p2p-send">send</a><a href="#mew-net-p2p-poll">poll</a><a href="#mew-net-p2p-disconnect">disconnect</a></div>

### available {: .api-func-heading #mew-net-p2p-available }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">available</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `steam_api64.dll` networking interfaces are active (transparent TCP fallback available otherwise).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `available`: True when Steamworks P2P is loaded
</div>

</div>

### status {: .api-func-heading #mew-net-p2p-status }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return a human-readable diagnostic summary of the current Steam P2P / TCP fallback session.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `summary`: Status text
</div>

</div>

### localSteamId {: .api-func-heading #mew-net-p2p-localsteamid }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">localSteamId</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the local player's 64-bit SteamID formatted as `"0x..."` (or a zeroed hex ID when Steam is unavailable).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `steamId64`: Hex SteamID64
</div>

</div>

### lobbyCode {: .api-func-heading #mew-net-p2p-lobbycode }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">lobbyCode</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the active P2P lobby invite code (`MTM-S-...` or `MTM-T-...`), or `""` when not in a lobby.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `inviteCode`: Active invite code
</div>

</div>

### createLobby {: .api-func-heading #mew-net-p2p-createlobby }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">createLobby</span><span class="sig-punct">(</span><span class="sig-param">maxMembers?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">fallbackPort?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Create a Steam P2P lobby (automatically falling back to a local TCP host on `fallbackPort` when Steam networking is unavailable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">maxMembers</span> <span class="api-type">integer</span> *(optional)*: Maximum players allowed (default `2`)
- <span class="api-param-name">fallbackPort</span> <span class="api-type">integer</span> *(optional)*: TCP fallback port if Steam is unavailable (default `19450`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when lobby creation succeeded
2. <span class="api-type">string</span> `inviteCode`: Shareable `MTM-S-...` or `MTM-T-...` invite code

</div>

</div>

### joinLobby {: .api-func-heading #mew-net-p2p-joinlobby }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">joinLobby</span><span class="sig-punct">(</span><br>    <span class="sig-param">code</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">fallbackHost?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">fallbackPort?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Join a Steam P2P lobby or TCP fallback host using an invite code generated by `createLobby`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">code</span> <span class="api-type">string</span>: Invite code (`MTM-S-<SteamID64Hex>` or `MTM-T-<host:port>`)
- <span class="api-param-name">fallbackHost</span> <span class="api-type">string</span> *(optional)*: Optional TCP host override (default `"127.0.0.1"`)
- <span class="api-param-name">fallbackPort</span> <span class="api-type">integer</span> *(optional)*: Optional TCP port override (default `19450`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when connection initiated cleanly
</div>

</div>

### send {: .api-func-heading #mew-net-p2p-send }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">send</span><span class="sig-punct">(</span><span class="sig-param">textOrHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">channel?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">isHex?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Send a UTF-8 text or hex-encoded binary packet to connected P2P peers on `channel`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">textOrHex</span> <span class="api-type">string</span>: UTF-8 payload, or uppercase hex string when `isHex` is `true`
- <span class="api-param-name">channel</span> <span class="api-type">integer</span> *(optional)*: Steam networking channel (default `0`)
- <span class="api-param-name">isHex</span> <span class="api-type">boolean</span> *(optional)*: Interpret `textOrHex` as hex bytes when true (default `false`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued for transmission
</div>

</div>

### poll {: .api-func-heading #mew-net-p2p-poll }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">poll</span><span class="sig-punct">(</span><span class="sig-param">channel?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table[]</span></div>
<div class="api-body" markdown="1">

Poll and drain incoming P2P packets queued on `channel`, returning each packet as `{ senderSteamId, senderEndpoint, channel, size, payload, rawHex }`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">channel</span> <span class="api-type">integer</span> *(optional)*: Steam networking channel to poll (default `0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table[]</span> `packets`: Received packets since the last poll
</div>

</div>

### disconnect {: .api-func-heading #mew-net-p2p-disconnect }
<div class="api-sig"><span class="sig-ns">mew.net.p2p.</span><span class="sig-name">disconnect</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Disconnect the active Steam P2P lobby or TCP fallback session cleanly.

</div>

## `mew.net.matchmaker`: HTTPS/WSS Matchmaker, Rooms & Spectator Relay {: #mew-net-matchmaker }

Queue for Quick Match, host or join 4-character Room Codes, connect read-only spectators, and relay JSON or binary frames up to `256 KB` over outbound HTTPS/WSS.

<div class="api-jump-list"><a href="#mew-net-matchmaker-setserver">setServer</a><a href="#mew-net-matchmaker-getserver">getServer</a><a href="#mew-net-matchmaker-health">health</a><a href="#mew-net-matchmaker-quickmatch">quickMatch</a><a href="#mew-net-matchmaker-createroom">createRoom</a><a href="#mew-net-matchmaker-joinroom">joinRoom</a><a href="#mew-net-matchmaker-spectateroom">spectateRoom</a><a href="#mew-net-matchmaker-leaveroom">leaveRoom</a><a href="#mew-net-matchmaker-isspectator">isSpectator</a><a href="#mew-net-matchmaker-spectatorcount">spectatorCount</a><a href="#mew-net-matchmaker-lobbies">lobbies</a><a href="#mew-net-matchmaker-cancelqueue">cancelQueue</a><a href="#mew-net-matchmaker-disconnect">disconnect</a><a href="#mew-net-matchmaker-status">status</a><a href="#mew-net-matchmaker-sendjson">sendJson</a><a href="#mew-net-matchmaker-sendbinary">sendBinary</a></div>

### Server Configuration & Discovery

Configure the matchmaker origin, check server health, browse open lobbies, and read client connection state.

#### setServer {: .api-func-heading #mew-net-matchmaker-setserver }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">setServer</span><span class="sig-punct">(</span><span class="sig-param">url</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Set the active HTTP(S) / WS(S) matchmaker & relay server origin (for example, `"https://mp.mewvoice.com"` or `"http://127.0.0.1:19480"`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">url</span> <span class="api-type">string</span>: Matchmaker server base URL

</div>

</div>

#### getServer {: .api-func-heading #mew-net-matchmaker-getserver }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">getServer</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the currently configured matchmaker & relay server HTTP(S) base URL.

</div>

#### health {: .api-func-heading #mew-net-matchmaker-health }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">health</span><span class="sig-punct">(</span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Query `GET /api/health` on the matchmaker server and return raw JSON.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional one-shot server URL override

</div>

</div>

#### lobbies {: .api-func-heading #mew-net-matchmaker-lobbies }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">lobbies</span><span class="sig-punct">(</span><span class="sig-param">mode?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Query `GET /api/lobbies` filtered by optional `mode` and `protocol`, returning raw JSON (`{"lobbies":[...]}`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">mode</span> <span class="api-type">string</span> *(optional)*: Optional mode filter (for example `"vs_1v1"`, `"coop_2p"`)
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional one-shot server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Protocol filter (default `"modthemew"`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `lobbiesJson`: Raw JSON response body
</div>

</div>

#### status {: .api-func-heading #mew-net-matchmaker-status }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return current `MatchmakerClient` state as JSON (`isConnected`, `isQueuing`, `hasRemotePeer`, `localSeat`, `roomCode`, `peers`, etc.).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `statusJson`: Serialized client state JSON
</div>

</div>

### Quick Match, Rooms & Spectators

Enter or cancel Quick Match queues, create or join 4-character Room Codes, spectate live matches, and disconnect cleanly.

#### quickMatch {: .api-func-heading #mew-net-matchmaker-quickmatch }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">quickMatch</span><span class="sig-punct">(</span><br>    <span class="sig-param">mode?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">arena?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">playerName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Start asynchronous Quick Match (`POST /api/matchmake` + poll + automatic WebSocket relay upgrade).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">mode</span> <span class="api-type">string</span> *(optional)*: Default `"vs_1v1"` (`"vs_1v1"`, `"vs_2v2"`, `"tournament_4v4"`, `"coop_2p"`, `"coop_4p"`, `"raid_coop"`, `"raid_boss"`)
- <span class="api-param-name">arena</span> <span class="api-type">string</span> *(optional)*: Default `"open_pit"`
- <span class="api-param-name">playerName</span> <span class="api-type">string</span> *(optional)*: Default `"Player"`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Default `"modthemew"`

</div>

</div>

#### cancelQueue {: .api-func-heading #mew-net-matchmaker-cancelqueue }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">cancelQueue</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Cancel an active Quick Match queue ticket (`POST /api/queue/cancel`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `canceled`: True when the active ticket was canceled
</div>

</div>

#### createRoom {: .api-func-heading #mew-net-matchmaker-createroom }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">createRoom</span><span class="sig-punct">(</span><br>    <span class="sig-param">mode?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">arena?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">playerName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">maxPlayers?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">isPublic?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">allowSpectators?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Create a 4-character Room Code (`POST /api/rooms`) and connect as Seat 1 (Host) over WebSocket.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">mode</span> <span class="api-type">string</span> *(optional)*: Default `"vs_1v1"`
- <span class="api-param-name">arena</span> <span class="api-type">string</span> *(optional)*: Default `"open_pit"`
- <span class="api-param-name">playerName</span> <span class="api-type">string</span> *(optional)*: Default `"Host"`
- <span class="api-param-name">maxPlayers</span> <span class="api-type">integer</span> *(optional)*: Default 2 (2..4)
- <span class="api-param-name">isPublic</span> <span class="api-type">boolean</span> *(optional)*: Default true
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Default `"modthemew"`
- <span class="api-param-name">allowSpectators</span> <span class="api-type">boolean</span> *(optional)*: Default true (allows up to 16 read-only spectators)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `roomCode`: 4-character Room Code (or `""` on failure)
</div>

```lua
local code = mew.net.matchmaker.createRoom("vs_1v1", "open_pit", "HostCat", 2, true)
if code ~= "" then
    mew.ui.lobbySetRoomCode(code)
    mew.ui.toast("Share Room Code: " .. code)
end
```

</div>

#### joinRoom {: .api-func-heading #mew-net-matchmaker-joinroom }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">joinRoom</span><span class="sig-punct">(</span><br>    <span class="sig-param">roomCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">playerName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Join an existing 4-character Room Code (`POST /api/rooms/<CODE>/join`) and connect over WebSocket.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">roomCode</span> <span class="api-type">string</span>: 4-character Room Code (excluding `0/O/1/I`)
- <span class="api-param-name">playerName</span> <span class="api-type">string</span> *(optional)*: Default `"Player"`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Default `"modthemew"`

</div>

</div>

#### spectateRoom {: .api-func-heading #mew-net-matchmaker-spectateroom }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">spectateRoom</span><span class="sig-punct">(</span><br>    <span class="sig-param">roomCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">spectatorName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Connect to an existing 4-character Room Code as a read-only spectator (`POST /api/rooms/<CODE>/spectate`, `role=spectator`, `seat=0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">roomCode</span> <span class="api-type">string</span>: 4-character Room Code
- <span class="api-param-name">spectatorName</span> <span class="api-type">string</span> *(optional)*: Default `"Spectator"`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Default `"modthemew"`

</div>

</div>

#### leaveRoom {: .api-func-heading #mew-net-matchmaker-leaveroom }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">leaveRoom</span><span class="sig-punct">(</span><br>    <span class="sig-param">roomCode?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">hostToken?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Close a hosted room (`POST /api/rooms/<CODE>/leave`) using the active or supplied `hostToken`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">roomCode</span> <span class="api-type">string</span> *(optional)*: Defaults to currently active room code
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">hostToken</span> <span class="api-type">string</span> *(optional)*: Defaults to active host token stored from `createRoom`

</div>

</div>

#### isSpectator {: .api-func-heading #mew-net-matchmaker-isspectator }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">isSpectator</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when currently connected to a relay room as a read-only spectator.

</div>

#### spectatorCount {: .api-func-heading #mew-net-matchmaker-spectatorcount }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">spectatorCount</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the latest spectator count reported by the active relay room.

</div>

#### disconnect {: .api-func-heading #mew-net-matchmaker-disconnect }
<div class="api-sig"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">disconnect</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Disconnect any active matchmaking queue or WebSocket relay room cleanly.

</div>

### Relay Messaging

Broadcast (`toSeat = 0`) or unicast (`toSeat = 1..4`) JSON and binary frames across the active WebSocket room.

#### sendJson {: .api-func-heading #mew-net-matchmaker-sendjson }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">sendJson</span><span class="sig-punct">(</span><br>    <span class="sig-param">msgType</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">jsonPayload</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">toSeat?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Send a UTF-8 JSON/text relay frame over the active WebSocket room (`toSeat = 0` broadcasts, `1..4` unicasts).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">msgType</span> <span class="api-type">string</span>: Application message type
- <span class="api-param-name">jsonPayload</span> <span class="api-type">string</span>: UTF-8 JSON or text payload
- <span class="api-param-name">toSeat</span> <span class="api-type">integer</span> *(optional)*: Recipient seat (`0`=broadcast, `1..4`=unicast; default `0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `sent`: True when frame was sent
</div>

</div>

#### sendBinary {: .api-func-heading #mew-net-matchmaker-sendbinary }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.matchmaker.</span><span class="sig-name">sendBinary</span><span class="sig-punct">(</span><br>    <span class="sig-param">msgType</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">base64Payload</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">toSeat?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Send a binary relay frame (base64-encoded payload) over the active WebSocket room (`<= 256 KB`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">msgType</span> <span class="api-type">string</span>: Application message type
- <span class="api-param-name">base64Payload</span> <span class="api-type">string</span>: Base64-encoded binary payload (or raw UTF-8 fallback)
- <span class="api-param-name">toSeat</span> <span class="api-type">integer</span> *(optional)*: Recipient seat (`0`=broadcast, `1..4`=unicast; default `0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `sent`: True when frame was sent
</div>

</div>

## `mew.net.raids`: Shared-HP Raid Boss Events (`/api/raids*`) {: #mew-net-raids }

Create and coordinate asynchronous or live Shared-HP Raid Boss events where multiple squads damage a shared boss pool and trigger cross-squad buffs.

<div class="api-jump-list"><a href="#mew-net-raids-create">create</a><a href="#mew-net-raids-list">list</a><a href="#mew-net-raids-get">get</a><a href="#mew-net-raids-join">join</a><a href="#mew-net-raids-reportdamage">reportDamage</a><a href="#mew-net-raids-close">close</a></div>

### create {: .api-func-heading #mew-net-raids-create }
<div class="api-sig"><span class="sig-ns">mew.net.raids.</span><span class="sig-name">create</span><span class="sig-punct">(</span><span class="sig-param">options</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Create a Shared-HP Raid Event (`POST /api/raids`). Accepts a Lua table or raw JSON string.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">options</span> <span class="api-type">table | string</span>: Raid creation payload `{ name, bossId?, maxHp?, hostName?, isPublic?, protocol? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### list {: .api-func-heading #mew-net-raids-list }
<div class="api-sig"><span class="sig-ns">mew.net.raids.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

List public Shared-HP Raid Events (`GET /api/raids`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Default `"modthemew"`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### get {: .api-func-heading #mew-net-raids-get }
<div class="api-sig"><span class="sig-ns">mew.net.raids.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">raidCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Fetch a Shared-HP Raid Event snapshot, participants leaderboard, and feed (`GET /api/raids/<CODE>`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">raidCode</span> <span class="api-type">string</span>: 4-character Raid Code
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### join {: .api-func-heading #mew-net-raids-join }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.raids.</span><span class="sig-name">join</span><span class="sig-punct">(</span><br>    <span class="sig-param">raidCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">payload</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Join a Shared-HP Raid Event (`POST /api/raids/<CODE>/join`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">raidCode</span> <span class="api-type">string</span>: 4-character Raid Code
- <span class="api-param-name">payload</span> <span class="api-type">table | string</span>: `{ playerName, squadName?, cats? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### reportDamage {: .api-func-heading #mew-net-raids-reportdamage }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.raids.</span><span class="sig-name">reportDamage</span><span class="sig-punct">(</span><br>    <span class="sig-param">raidCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">payload</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Report boss damage or trigger a squad buff/curse (`POST /api/raids/<CODE>/damage`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">raidCode</span> <span class="api-type">string</span>: 4-character Raid Code
- <span class="api-param-name">payload</span> <span class="api-type">table | string</span>: `{ playerName, squadName?, damage, buffId?, catName?, note? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### close {: .api-func-heading #mew-net-raids-close }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.raids.</span><span class="sig-name">close</span><span class="sig-punct">(</span><br>    <span class="sig-param">raidCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">hostToken</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Close a Shared-HP Raid Event (`POST /api/raids/<CODE>/close`) with the organizer's `hostToken`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">raidCode</span> <span class="api-type">string</span>: 4-character Raid Code
- <span class="api-param-name">hostToken</span> <span class="api-type">string</span>: Host token returned by `create`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

## `mew.net.tournaments`: Online Tournament Brackets (`/api/tournaments*`) {: #mew-net-tournaments }

Organize seeded online tournament brackets, allocate spectator-enabled match rooms, and advance winners.

<div class="api-jump-list"><a href="#mew-net-tournaments-create">create</a><a href="#mew-net-tournaments-list">list</a><a href="#mew-net-tournaments-get">get</a><a href="#mew-net-tournaments-join">join</a><a href="#mew-net-tournaments-start">start</a><a href="#mew-net-tournaments-openmatchroom">openMatchRoom</a><a href="#mew-net-tournaments-reportresult">reportResult</a></div>

### create {: .api-func-heading #mew-net-tournaments-create }
<div class="api-sig"><span class="sig-ns">mew.net.tournaments.</span><span class="sig-name">create</span><span class="sig-punct">(</span><span class="sig-param">options</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Create an Online Tournament Bracket (`POST /api/tournaments`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">options</span> <span class="api-type">table | string</span>: `{ name, ruleset?, maxEntrants?, teamSize?, arenaRotation?, hostName?, isPublic?, protocol?, meta? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### list {: .api-func-heading #mew-net-tournaments-list }
<div class="api-sig"><span class="sig-ns">mew.net.tournaments.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

List public Online Tournaments (`GET /api/tournaments`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Default `"modthemew"`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### get {: .api-func-heading #mew-net-tournaments-get }
<div class="api-sig"><span class="sig-ns">mew.net.tournaments.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">tournamentCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Fetch an Online Tournament bracket, entrants, matches, and champion (`GET /api/tournaments/<CODE>`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tournamentCode</span> <span class="api-type">string</span>: 4-character Tournament Code
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### join {: .api-func-heading #mew-net-tournaments-join }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.tournaments.</span><span class="sig-name">join</span><span class="sig-punct">(</span><br>    <span class="sig-param">tournamentCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">payload</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Register an entrant in an open Online Tournament (`POST /api/tournaments/<CODE>/join`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tournamentCode</span> <span class="api-type">string</span>: 4-character Tournament Code
- <span class="api-param-name">payload</span> <span class="api-type">table | string</span>: `{ playerName, squadName?, cats? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### start {: .api-func-heading #mew-net-tournaments-start }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.tournaments.</span><span class="sig-name">start</span><span class="sig-punct">(</span><br>    <span class="sig-param">tournamentCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">hostToken</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Seed and start an Online Tournament bracket (`POST /api/tournaments/<CODE>/start`) with organizer `hostToken`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tournamentCode</span> <span class="api-type">string</span>: 4-character Tournament Code
- <span class="api-param-name">hostToken</span> <span class="api-type">string</span>: Host token returned by `create`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### openMatchRoom {: .api-func-heading #mew-net-tournaments-openmatchroom }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.tournaments.</span><span class="sig-name">openMatchRoom</span><span class="sig-punct">(</span><br>    <span class="sig-param">tournamentCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">matchId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">hostToken</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Allocate a spectator-enabled relay room for a scheduled tournament match (`POST /api/tournaments/<CODE>/match/<ID>/room`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tournamentCode</span> <span class="api-type">string</span>: 4-character Tournament Code
- <span class="api-param-name">matchId</span> <span class="api-type">integer</span>: 1-based match ID
- <span class="api-param-name">hostToken</span> <span class="api-type">string</span>: Host token returned by `create`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### reportResult {: .api-func-heading #mew-net-tournaments-reportresult }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.tournaments.</span><span class="sig-name">reportResult</span><span class="sig-punct">(</span><br>    <span class="sig-param">tournamentCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">matchId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">payload</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Report a tournament match winner and advance the bracket (`POST /api/tournaments/<CODE>/match/<ID>/result`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tournamentCode</span> <span class="api-type">string</span>: 4-character Tournament Code
- <span class="api-param-name">matchId</span> <span class="api-type">integer</span>: 1-based match ID
- <span class="api-param-name">payload</span> <span class="api-type">table | string</span>: `{ hostToken, winnerSeed, summary? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

## `mew.net.gauntlet`: Prestige Gauntlet & Defender Pool (`/api/gauntlet/*`) {: #mew-net-gauntlet }

Upload retired-cat defender squads with optional live defense rooms and challenge 5-stage Prestige Gauntlet ladders.

<div class="api-jump-list"><a href="#mew-net-gauntlet-uploaddefender">uploadDefender</a><a href="#mew-net-gauntlet-listdefenders">listDefenders</a><a href="#mew-net-gauntlet-getdefender">getDefender</a><a href="#mew-net-gauntlet-removedefender">removeDefender</a><a href="#mew-net-gauntlet-setlivedefense">setLiveDefense</a><a href="#mew-net-gauntlet-startrun">startRun</a><a href="#mew-net-gauntlet-getrun">getRun</a><a href="#mew-net-gauntlet-reportstage">reportStage</a></div>

### uploadDefender {: .api-func-heading #mew-net-gauntlet-uploaddefender }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">uploadDefender</span><span class="sig-punct">(</span><br>    <span class="sig-param">payload</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Upload an autonomous retired-cat defender squad to the Prestige Gauntlet pool (`POST /api/gauntlet/defenders`). Returns `(parsedTable, rawJson)` including `defenderCode` and `ownerToken`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">payload</span> <span class="api-type">table | string</span>: `{ ownerName, squadName?, tier?, cats: table[], liveDefenseRoom? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### listDefenders {: .api-func-heading #mew-net-gauntlet-listdefenders }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">listDefenders</span><span class="sig-punct">(</span><br>    <span class="sig-param">tier?</span><span class="sig-punct">:</span> <span class="sig-type">"standard" | "veteran" | "prestige" | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">protocol?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

List autonomous Prestige Gauntlet defenders ordered by ELO rating (`GET /api/gauntlet/defenders`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tier</span> <span class="api-type">"standard" | "veteran" | "prestige" | string</span> *(optional)*: Optional stat bracket filter
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override
- <span class="api-param-name">protocol</span> <span class="api-type">string</span> *(optional)*: Default `"modthemew"`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### getDefender {: .api-func-heading #mew-net-gauntlet-getdefender }
<div class="api-sig"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">getDefender</span><span class="sig-punct">(</span><span class="sig-param">defenderCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Fetch a single uploaded autonomous defender squad including LZ4 `blobHex` payloads (`GET /api/gauntlet/defenders/<CODE>`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">defenderCode</span> <span class="api-type">string</span>: 4-character Defender Code
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### removeDefender {: .api-func-heading #mew-net-gauntlet-removedefender }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">removeDefender</span><span class="sig-punct">(</span><br>    <span class="sig-param">defenderCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">ownerToken</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Remove an uploaded defender squad (`POST /api/gauntlet/defenders/<CODE>/remove`) using the `ownerToken` returned by `uploadDefender`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">defenderCode</span> <span class="api-type">string</span>: 4-character Defender Code
- <span class="api-param-name">ownerToken</span> <span class="api-type">string</span>: Owner token returned by `uploadDefender`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### setLiveDefense {: .api-func-heading #mew-net-gauntlet-setlivedefense }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">setLiveDefense</span><span class="sig-punct">(</span><br>    <span class="sig-param">defenderCode</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">ownerToken</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">roomCode?</span><span class="sig-punct">:</span> <span class="sig-type">string | nil</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Attach or clear an optional live 1v1 defense room code on an uploaded defender (`POST /api/gauntlet/defenders/<CODE>/live`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">defenderCode</span> <span class="api-type">string</span>: 4-character Defender Code
- <span class="api-param-name">ownerToken</span> <span class="api-type">string</span>: Owner token returned by `uploadDefender`
- <span class="api-param-name">roomCode</span> <span class="api-type">string | nil</span> *(optional)*: 4-character relay Room Code to enable live 1v1 defense, or `nil`/`""` to revert to autonomous AI defense
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### startRun {: .api-func-heading #mew-net-gauntlet-startrun }
<div class="api-sig"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">startRun</span><span class="sig-punct">(</span><span class="sig-param">options</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Start a 5-stage Elite Four + Champion Prestige Gauntlet run (`POST /api/gauntlet/runs`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">options</span> <span class="api-type">table | string</span>: `{ challengerName, tier?, stageCount?, excludeDefenderCode?, ownerToken? }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

```lua
local run, raw = mew.net.gauntlet.startRun({
    challengerName = "Mittens",
    tier = "standard",
    stageCount = 5,
})
if run and run.runId then
    mod.log("Started Prestige Gauntlet run " .. run.runId)
end
```

</div>

### getRun {: .api-func-heading #mew-net-gauntlet-getrun }
<div class="api-sig"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">getRun</span><span class="sig-punct">(</span><span class="sig-param">runId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Fetch the current state and stages of a Prestige Gauntlet run (`GET /api/gauntlet/runs/<RUN_ID>`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">runId</span> <span class="api-type">string</span>: Gauntlet run UUID
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

### reportStage {: .api-func-heading #mew-net-gauntlet-reportstage }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.net.gauntlet.</span><span class="sig-name">reportStage</span><span class="sig-punct">(</span><br>    <span class="sig-param">runId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">payload</span><span class="sig-punct">:</span> <span class="sig-type">table | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">url?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil, string</span></div>
<div class="api-body" markdown="1">

Report a Gauntlet stage win or loss (`POST /api/gauntlet/runs/<RUN_ID>/stage`), advancing the ladder and updating autonomous defender W/L & ELO.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">runId</span> <span class="api-type">string</span>: Gauntlet run UUID
- <span class="api-param-name">payload</span> <span class="api-type">table | string</span>: `{ stage: integer, won: boolean }`
- <span class="api-param-name">url</span> <span class="api-type">string</span> *(optional)*: Optional server URL override

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">table | nil</span> `parsed`
2. <span class="api-type">string</span> `rawJson`

</div>

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewparsedcatblob">MewParsedCatBlob</a></div>

### MewParsedCatBlob {: .api-struct-heading #struct-mewparsedcatblob }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `saveId` | <span class="api-type">string</span> | Decimal save ID or `"~0ULL"` |
| `catId` | <span class="api-type">number</span> | Numeric save ID (or `-1` for clones exceeding 32-bit range) |
| `name` | <span class="api-type">string</span> | Cat display name embedded in the `MTMC` envelope |
| `size` | <span class="api-type">integer</span> | Raw LZ4 v19 CatData payload length in bytes |
| `blobHex` | <span class="api-type">string</span> | Uppercase hex encoding of the raw CatData payload |

</div>
