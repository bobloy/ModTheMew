-- coop_campaign/protocol.lua v0.1.0
-- Deterministic, injection-safe wire message builders, parsers, P2P envelope framing,
-- and 2-4 player route-vote resolution for ModTheMew Open Co-op Campaign.

local protocol = {
    VERSION = 1,
    WIRE_VERSION = "0.1.0",
    ENVELOPE_PREFIX = "MTMCOOP/1",
    MIN_PLAYERS = 2,
    MAX_PLAYERS = 4,
    HOUSE_SHARED = "shared",
    HOUSE_SEPARATE = "separate",
}

protocol.MSG = {
    HELLO = "COOP_HELLO",
    SEAT = "COOP_SEAT",
    CAT_BLOB = "COOP_CAT_BLOB",
    ADVENTURE_BOX = "COOP_ADVENTURE_BOX",
    MAP_VOTE = "COOP_MAP_VOTE",
    MAP_NODE = "COOP_MAP_NODE",
    SHOP_BUY = "COOP_SHOP_BUY",
    LEVELUP = "COOP_LEVELUP",
    WORLD_EVENT = "COOP_WORLD_EVENT",
    PASS_DAY = "COOP_PASS_DAY",
    ACTION = "COOP_ACTION",
    SYNC_HASH = "COOP_SYNC_HASH",
    SNAPSHOT = "COOP_SNAPSHOT",
    RUN_RECONCILE = "COOP_RUN_RECONCILE",
    MOD_SYNC = "COOP_MOD_SYNC",
}

local RESERVED_BYTES = {
    [string.byte("%")] = true,
    [string.byte(";")] = true,
    [string.byte("=")] = true,
    [string.byte(",")] = true,
    [string.byte(":")] = true,
    [string.byte("|")] = true,
}

--- Percent-escape reserved wire delimiters and ASCII control bytes.
function protocol.escape(val)
    if val == nil then
        return ""
    end
    local s = tostring(val)
    local escaped = string.gsub(s, ".", function(ch)
        local b = string.byte(ch)
        if b < 32 or b == 127 or RESERVED_BYTES[b] then
            return string.format("%%%02X", b)
        end
        return ch
    end)
    return escaped
end

--- Invert `protocol.escape`.
function protocol.unescape(val)
    if type(val) ~= "string" or val == "" then
        return ""
    end
    local unescaped = string.gsub(val, "%%(%x%x)", function(hex)
        local code = tonumber(hex, 16)
        if code then
            return string.char(code)
        end
        return "%" .. hex
    end)
    return unescaped
end

local function clampInt(val, lo, hi, fallback)
    local n = tonumber(val)
    if not n then
        return fallback
    end
    n = math.floor(n)
    if lo and n < lo then
        return lo
    end
    if hi and n > hi then
        return hi
    end
    return n
end

local function toBool(val, fallback)
    if type(val) == "boolean" then
        return val
    end
    if val == "true" or val == "1" or val == 1 then
        return true
    end
    if val == "false" or val == "0" or val == 0 then
        return false
    end
    return fallback == true
end

local function normalizeHouseMode(mode)
    if mode == protocol.HOUSE_SEPARATE then
        return protocol.HOUSE_SEPARATE
    end
    return protocol.HOUSE_SHARED
end

local function splitChar(str, sepByte)
    local parts = {}
    local startIdx = 1
    local len = #str
    for i = 1, len do
        if string.byte(str, i) == sepByte then
            table.insert(parts, string.sub(str, startIdx, i - 1))
            startIdx = i + 1
        end
    end
    table.insert(parts, string.sub(str, startIdx))
    return parts
end

--- Deterministically encode a key-value table with sorted keys (`k1=v1;k2=v2`).
function protocol.encodeKv(tbl)
    if type(tbl) ~= "table" then
        return ""
    end
    local keys = {}
    for k, v in pairs(tbl) do
        if v ~= nil then
            table.insert(keys, tostring(k))
        end
    end
    table.sort(keys)
    local chunks = {}
    for _, k in ipairs(keys) do
        local rawVal = tbl[k]
        local strVal
        if type(rawVal) == "boolean" then
            strVal = rawVal and "1" or "0"
        else
            strVal = tostring(rawVal)
        end
        table.insert(chunks, protocol.escape(k) .. "=" .. protocol.escape(strVal))
    end
    return table.concat(chunks, ";")
end

--- Parse a `protocol.encodeKv` wire payload back into a string dictionary.
function protocol.decodeKv(payload)
    local out = {}
    if type(payload) ~= "string" or payload == "" then
        return out
    end
    local pairsList = splitChar(payload, string.byte(";"))
    for _, pairStr in ipairs(pairsList) do
        if pairStr ~= "" then
            local eqPos = string.find(pairStr, "=", 1, true)
            if eqPos and eqPos > 1 then
                local rawKey = string.sub(pairStr, 1, eqPos - 1)
                local rawVal = string.sub(pairStr, eqPos + 1)
                out[protocol.unescape(rawKey)] = protocol.unescape(rawVal)
            end
        end
    end
    return out
end

--- Deterministically encode a string/scalar array with an explicit length prefix (`N:a,b,...`).
function protocol.encodeList(list)
    if type(list) ~= "table" or #list == 0 then
        return "0:"
    end
    local items = {}
    for i = 1, #list do
        table.insert(items, protocol.escape(tostring(list[i])))
    end
    return tostring(#items) .. ":" .. table.concat(items, ",")
end

--- Decode a `protocol.encodeList` string back into a 1-indexed array of strings.
function protocol.decodeList(encoded)
    if type(encoded) ~= "string" or encoded == "" then
        return {}
    end
    local colonPos = string.find(encoded, ":", 1, true)
    if not colonPos then
        return {}
    end
    local count = tonumber(string.sub(encoded, 1, colonPos - 1))
    if not count or count <= 0 then
        return {}
    end
    local body = string.sub(encoded, colonPos + 1)
    local rawParts = splitChar(body, string.byte(","))
    local out = {}
    for i = 1, math.min(count, #rawParts) do
        table.insert(out, protocol.unescape(rawParts[i]))
    end
    return out
end

--- Deterministically encode a `seat (1..4) -> string` player roster map (`1:Alice|2:Bob`).
function protocol.encodeSeatPlayers(playersBySeat)
    if type(playersBySeat) ~= "table" then
        return ""
    end
    local seats = {}
    for k, v in pairs(playersBySeat) do
        local s = tonumber(k)
        if s and s >= 1 and s <= protocol.MAX_PLAYERS and v ~= nil then
            table.insert(seats, math.floor(s))
        end
    end
    table.sort(seats)
    local entries = {}
    for _, s in ipairs(seats) do
        local val = playersBySeat[s] or playersBySeat[tostring(s)]
        local name = (type(val) == "table" and val.name) and val.name or tostring(val)
        table.insert(entries, tostring(s) .. ":" .. protocol.escape(name))
    end
    return table.concat(entries, "|")
end

--- Decode `1:Alice|2:Bob` into `{ [1] = "Alice", [2] = "Bob" }`.
function protocol.decodeSeatPlayers(encoded)
    local out = {}
    if type(encoded) ~= "string" or encoded == "" then
        return out
    end
    local chunks = splitChar(encoded, string.byte("|"))
    for _, entry in ipairs(chunks) do
        local colonPos = string.find(entry, ":", 1, true)
        if colonPos and colonPos > 1 then
            local seat = tonumber(string.sub(entry, 1, colonPos - 1))
            if seat and seat >= 1 and seat <= protocol.MAX_PLAYERS then
                out[math.floor(seat)] = protocol.unescape(string.sub(entry, colonPos + 1))
            end
        end
    end
    return out
end

--- Deterministically encode `seat -> { catSaveId1, catSaveId2, ... }` (`1:101,102|2:205`).
function protocol.encodeCatOwnership(catOwners)
    if type(catOwners) ~= "table" then
        return ""
    end
    local seats = {}
    for k, v in pairs(catOwners) do
        local s = tonumber(k)
        if s and s >= 1 and s <= protocol.MAX_PLAYERS and type(v) == "table" then
            table.insert(seats, math.floor(s))
        end
    end
    table.sort(seats)
    local entries = {}
    for _, s in ipairs(seats) do
        local rawIds = catOwners[s] or catOwners[tostring(s)] or {}
        local cleaned = {}
        for _, id in ipairs(rawIds) do
            table.insert(cleaned, protocol.escape(tostring(id)))
        end
        table.insert(entries, tostring(s) .. ":" .. table.concat(cleaned, ","))
    end
    return table.concat(entries, "|")
end

--- Decode `1:101,102|2:205` into `catOwners` (`[seat] = {id,...}`) and `ownerByCat` (`[id] = seat`).
function protocol.decodeCatOwnership(encoded)
    local catOwners = {}
    local ownerByCat = {}
    if type(encoded) ~= "string" or encoded == "" then
        return catOwners, ownerByCat
    end
    local chunks = splitChar(encoded, string.byte("|"))
    for _, entry in ipairs(chunks) do
        local colonPos = string.find(entry, ":", 1, true)
        if colonPos and colonPos > 1 then
            local seat = tonumber(string.sub(entry, 1, colonPos - 1))
            if seat and seat >= 1 and seat <= protocol.MAX_PLAYERS then
                seat = math.floor(seat)
                local body = string.sub(entry, colonPos + 1)
                local list = {}
                if body ~= "" then
                    for _, tok in ipairs(splitChar(body, string.byte(","))) do
                        local idStr = protocol.unescape(tok)
                        if idStr ~= "" then
                            table.insert(list, idStr)
                            ownerByCat[idStr] = seat
                        end
                    end
                end
                catOwners[seat] = list
            end
        end
    end
    return catOwners, ownerByCat
end

--- Recursive deterministic Lua value serializer for `COOP_MOD_SYNC` and structured deltas.
--- Supports nil (`N:`), boolean (`B:1`/`B:0`), number (`D:<num>`), string (`S:<escaped>`),
--- and nested tables (`T:<count>:k1=v1,k2=v2`) up to depth 6.
local function encodeTypedValue(val, depth)
    depth = depth or 0
    if depth > 6 then
        return "S:" .. protocol.escape(tostring(val))
    end
    local t = type(val)
    if t == "nil" then
        return "N:"
    elseif t == "boolean" then
        return "B:" .. (val and "1" or "0")
    elseif t == "number" then
        return "D:" .. tostring(val)
    elseif t == "string" then
        return "S:" .. protocol.escape(val)
    elseif t == "table" then
        local keys = {}
        for k, _ in pairs(val) do
            local kt = type(k)
            if kt == "string" or kt == "number" then
                table.insert(keys, {
                    raw = k,
                    tag = (kt == "number" and "I:" or "K:") .. tostring(k),
                })
            end
        end
        table.sort(keys, function(a, b)
            return a.tag < b.tag
        end)
        local pairsEncoded = {}
        for _, item in ipairs(keys) do
            local encKey = protocol.escape(item.tag)
            local encVal = protocol.escape(encodeTypedValue(val[item.raw], depth + 1))
            table.insert(pairsEncoded, encKey .. "=" .. encVal)
        end
        return "T:" .. tostring(#pairsEncoded) .. ":" .. table.concat(pairsEncoded, ",")
    end
    return "S:" .. protocol.escape(tostring(val))
end

local function decodeTypedValue(encoded, depth)
    depth = depth or 0
    if type(encoded) ~= "string" or #encoded < 2 or depth > 7 then
        return nil
    end
    local prefix = string.sub(encoded, 1, 2)
    local rest = string.sub(encoded, 3)
    if prefix == "N:" then
        return nil
    elseif prefix == "B:" then
        return rest == "1"
    elseif prefix == "D:" then
        return tonumber(rest) or 0
    elseif prefix == "S:" then
        return protocol.unescape(rest)
    elseif prefix == "T:" then
        local colonPos = string.find(rest, ":", 1, true)
        if not colonPos then
            return {}
        end
        local count = tonumber(string.sub(rest, 1, colonPos - 1)) or 0
        if count <= 0 then
            return {}
        end
        local body = string.sub(rest, colonPos + 1)
        local entries = splitChar(body, string.byte(","))
        local tbl = {}
        for i = 1, math.min(count, #entries) do
            local pairStr = entries[i]
            local eqPos = string.find(pairStr, "=", 1, true)
            if eqPos and eqPos > 1 then
                local kTag = protocol.unescape(string.sub(pairStr, 1, eqPos - 1))
                local vEnc = protocol.unescape(string.sub(pairStr, eqPos + 1))
                local keyPrefix = string.sub(kTag, 1, 2)
                local keyBody = string.sub(kTag, 3)
                local k = (keyPrefix == "I:") and (tonumber(keyBody) or keyBody) or keyBody
                tbl[k] = decodeTypedValue(vEnc, depth + 1)
            end
        end
        return tbl
    end
    return protocol.unescape(encoded)
end

protocol.encodeValue = encodeTypedValue
protocol.decodeValue = decodeTypedValue

--- Frame `(msgType, payload)` into a single P2P-safe envelope (`MTMCOOP/1|<TYPE>|<PAYLOAD>`).
function protocol.packEnvelope(msgType, payload)
    assert(type(msgType) == "string" and msgType ~= "", "msgType required")
    return protocol.ENVELOPE_PREFIX .. "|" .. msgType .. "|" .. tostring(payload or "")
end

--- Unpack a `protocol.packEnvelope` P2P packet into `msgType, payload` (or `nil, err`).
function protocol.unpackEnvelope(rawFrame)
    if type(rawFrame) ~= "string" then
        return nil, "envelope must be a string"
    end
    local p1 = string.find(rawFrame, "|", 1, true)
    if not p1 then
        return nil, "missing envelope prefix separator"
    end
    local hdr = string.sub(rawFrame, 1, p1 - 1)
    if hdr ~= protocol.ENVELOPE_PREFIX then
        return nil, "unsupported envelope header: " .. tostring(hdr)
    end
    local p2 = string.find(rawFrame, "|", p1 + 1, true)
    if not p2 or p2 == p1 + 1 then
        return nil, "missing envelope msgType"
    end
    local msgType = string.sub(rawFrame, p1 + 1, p2 - 1)
    local payload = string.sub(rawFrame, p2 + 1)
    return msgType, payload
end

-- ============================================================================
-- Typed Co-op Campaign Wire Builders & Parsers
-- ============================================================================

--- 1. COOP_HELLO: session handshake (protocol version, player name, houseMode, maxPlayers 2..4)
function protocol.buildHello(opts)
    opts = opts or {}
    local playerName = tostring(opts.playerName or "Player")
    if playerName == "" then
        playerName = "Player"
    end
    return protocol.encodeKv({
        protoVer = clampInt(opts.protoVer, 1, 99, protocol.VERSION),
        modVer = tostring(opts.modVer or protocol.WIRE_VERSION),
        playerName = playerName,
        houseMode = normalizeHouseMode(opts.houseMode),
        maxPlayers = clampInt(opts.maxPlayers, protocol.MIN_PLAYERS, protocol.MAX_PLAYERS, 2),
        steamId = tostring(opts.steamId or ""),
    })
end

function protocol.parseHello(payload)
    local kv = protocol.decodeKv(payload)
    if not kv.playerName or kv.playerName == "" then
        return nil, "COOP_HELLO missing playerName"
    end
    if kv.houseMode and kv.houseMode ~= protocol.HOUSE_SHARED and kv.houseMode ~= protocol.HOUSE_SEPARATE then
        return nil, "COOP_HELLO invalid houseMode: " .. tostring(kv.houseMode)
    end
    local maxP = tonumber(kv.maxPlayers) or 2
    if maxP < protocol.MIN_PLAYERS or maxP > protocol.MAX_PLAYERS then
        return nil, "COOP_HELLO maxPlayers out of range 2..4"
    end
    return {
        type = protocol.MSG.HELLO,
        protoVer = clampInt(kv.protoVer, 1, 99, protocol.VERSION),
        modVer = kv.modVer or protocol.WIRE_VERSION,
        playerName = kv.playerName,
        houseMode = normalizeHouseMode(kv.houseMode),
        maxPlayers = math.floor(maxP),
        steamId = kv.steamId or "",
    }
end

--- 2. COOP_SEAT: assigned seat 1..4, player roster, and cat ownership map (`seat -> catSaveIds`)
function protocol.buildSeat(opts)
    opts = opts or {}
    return protocol.encodeKv({
        assignedSeat = clampInt(opts.assignedSeat or opts.seat, 1, protocol.MAX_PLAYERS, 1),
        hostSeat = clampInt(opts.hostSeat, 1, protocol.MAX_PLAYERS, 1),
        houseMode = normalizeHouseMode(opts.houseMode),
        maxPlayers = clampInt(opts.maxPlayers, protocol.MIN_PLAYERS, protocol.MAX_PLAYERS, 2),
        players = protocol.encodeSeatPlayers(opts.players or {}),
        catOwners = protocol.encodeCatOwnership(opts.catOwners or {}),
    })
end

function protocol.parseSeat(payload)
    local kv = protocol.decodeKv(payload)
    local seat = tonumber(kv.assignedSeat)
    if not seat or seat < 1 or seat > protocol.MAX_PLAYERS then
        return nil, "COOP_SEAT invalid assignedSeat"
    end
    local catOwners, ownerByCat = protocol.decodeCatOwnership(kv.catOwners or "")
    return {
        type = protocol.MSG.SEAT,
        assignedSeat = math.floor(seat),
        hostSeat = clampInt(kv.hostSeat, 1, protocol.MAX_PLAYERS, 1),
        houseMode = normalizeHouseMode(kv.houseMode),
        maxPlayers = clampInt(kv.maxPlayers, protocol.MIN_PLAYERS, protocol.MAX_PLAYERS, 2),
        players = protocol.decodeSeatPlayers(kv.players or ""),
        catOwners = catOwners,
        ownerByCat = ownerByCat,
    }
end

--- 3. COOP_CAT_BLOB: separate-house session-cloned cat transfer metadata + hex blob
function protocol.buildCatBlob(opts)
    opts = opts or {}
    local blobHex = string.upper(tostring(opts.blobHex or ""))
    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        catId = clampInt(opts.catId, 0, 2147483647, 0),
        saveId = tostring(opts.saveId or opts.catId or "0"),
        catName = tostring(opts.catName or opts.name or "RemoteCat"),
        collar = tostring(opts.collar or ""),
        level = clampInt(opts.level, 1, 999, 1),
        slotIndex = clampInt(opts.slotIndex, 0, 3, 0),
        tileX = clampInt(opts.tileX, -1, 64, -1),
        tileY = clampInt(opts.tileY, -1, 64, -1),
        blobHex = blobHex,
    })
end

function protocol.parseCatBlob(payload)
    local kv = protocol.decodeKv(payload)
    local seat = tonumber(kv.seat)
    if not seat or seat < 1 or seat > protocol.MAX_PLAYERS then
        return nil, "COOP_CAT_BLOB invalid seat"
    end
    local blobHex = kv.blobHex or ""
    local parsedMtmc = nil
    if blobHex ~= "" and mew and mew.net and type(mew.net.parseCatBlob) == "function" then
        local ok, res = pcall(mew.net.parseCatBlob, blobHex)
        if ok and type(res) == "table" then
            parsedMtmc = res
        end
    end
    return {
        type = protocol.MSG.CAT_BLOB,
        seat = math.floor(seat),
        catId = clampInt(kv.catId, 0, 2147483647, 0),
        saveId = kv.saveId or "0",
        catName = (parsedMtmc and parsedMtmc.name ~= "" and parsedMtmc.name) or (kv.catName or "RemoteCat"),
        collar = kv.collar or "",
        level = clampInt(kv.level, 1, 999, 1),
        slotIndex = clampInt(kv.slotIndex, 0, 3, 0),
        tileX = clampInt(kv.tileX, -1, 64, -1),
        tileY = clampInt(kv.tileY, -1, 64, -1),
        blobHex = (parsedMtmc and parsedMtmc.blobHex) or blobHex,
        rawMtmcHex = parsedMtmc and blobHex or nil,
    }
end

--- 4. COOP_ADVENTURE_BOX: `placeCat` / `removeCat` / `depart` sync
function protocol.buildAdventureBox(opts)
    opts = opts or {}
    local act = tostring(opts.action or "placeCat")
    if act ~= "placeCat" and act ~= "removeCat" and act ~= "depart" then
        act = "placeCat"
    end
    return protocol.encodeKv({
        action = act,
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        slotIndex = clampInt(opts.slotIndex, 0, 3, 0),
        catId = tostring(opts.catId or "0"),
        catName = tostring(opts.catName or ""),
        partyCount = clampInt(opts.partyCount, 0, 4, 0),
        houseMode = normalizeHouseMode(opts.houseMode),
    })
end

function protocol.parseAdventureBox(payload)
    local kv = protocol.decodeKv(payload)
    if kv.action ~= "placeCat" and kv.action ~= "removeCat" and kv.action ~= "depart" then
        return nil, "COOP_ADVENTURE_BOX invalid action"
    end
    return {
        type = protocol.MSG.ADVENTURE_BOX,
        action = kv.action,
        seat = clampInt(kv.seat, 1, protocol.MAX_PLAYERS, 1),
        slotIndex = clampInt(kv.slotIndex, 0, 3, 0),
        catId = kv.catId or "0",
        catName = kv.catName or "",
        partyCount = clampInt(kv.partyCount, 0, 4, 0),
        houseMode = normalizeHouseMode(kv.houseMode),
    }
end

--- 5. COOP_MAP_VOTE & COOP_MAP_NODE: 2-4 player route voting with host tiebreak
function protocol.buildMapVote(opts)
    opts = opts or {}
    local nodeId = tostring(opts.nodeId or opts.nodeIndex or "")
    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        nodeId = nodeId,
        nodeIndex = clampInt(opts.nodeIndex, -1, 9999, -1),
        nodeName = tostring(opts.nodeName or ""),
        round = clampInt(opts.round, 1, 99999, 1),
    })
end

function protocol.parseMapVote(payload)
    local kv = protocol.decodeKv(payload)
    local seat = tonumber(kv.seat)
    if not seat or seat < 1 or seat > protocol.MAX_PLAYERS then
        return nil, "COOP_MAP_VOTE invalid seat"
    end
    if not kv.nodeId or kv.nodeId == "" then
        return nil, "COOP_MAP_VOTE missing nodeId"
    end
    return {
        type = protocol.MSG.MAP_VOTE,
        seat = math.floor(seat),
        nodeId = kv.nodeId,
        nodeIndex = clampInt(kv.nodeIndex, -1, 9999, -1),
        nodeName = kv.nodeName or "",
        round = clampInt(kv.round, 1, 99999, 1),
    }
end

--- Deterministic 2-4 player route vote tally with host tiebreak.
--- Returns `{ winner = nodeId|nil, votes = count, tiebroken = bool, tallies = { [nodeId] = count } }`.
function protocol.resolveMapVote(votesBySeat, hostSeat)
    hostSeat = clampInt(hostSeat, 1, protocol.MAX_PLAYERS, 1)
    local tallies = {}
    local lowestSeatForNode = {}
    local normalizedVotes = {}

    if type(votesBySeat) == "table" then
        for rawSeat, rawNode in pairs(votesBySeat) do
            local s = tonumber(rawSeat)
            local node = (rawNode ~= nil) and tostring(rawNode) or ""
            if s and s >= 1 and s <= protocol.MAX_PLAYERS and node ~= "" then
                s = math.floor(s)
                normalizedVotes[s] = node
                tallies[node] = (tallies[node] or 0) + 1
                if not lowestSeatForNode[node] or s < lowestSeatForNode[node] then
                    lowestSeatForNode[node] = s
                end
            end
        end
    end

    local maxVotes = 0
    local topNodes = {}
    for node, cnt in pairs(tallies) do
        if cnt > maxVotes then
            maxVotes = cnt
            topNodes = { node }
        elseif cnt == maxVotes then
            table.insert(topNodes, node)
        end
    end

    if #topNodes == 0 then
        return {
            winner = nil,
            votes = 0,
            tiebroken = false,
            tallies = tallies,
        }
    end

    if #topNodes == 1 then
        return {
            winner = topNodes[1],
            votes = maxVotes,
            tiebroken = false,
            tallies = tallies,
        }
    end

    -- Host tiebreak: if host voted for one of the tied top nodes, host's choice wins
    local hostVote = normalizedVotes[hostSeat]
    for _, node in ipairs(topNodes) do
        if node == hostVote then
            return {
                winner = node,
                votes = maxVotes,
                tiebroken = true,
                tallies = tallies,
            }
        end
    end

    -- Secondary deterministic tiebreak: lowest voter seat number, then lexicographical nodeId
    table.sort(topNodes, function(a, b)
        local sa = lowestSeatForNode[a] or 99
        local sb = lowestSeatForNode[b] or 99
        if sa ~= sb then
            return sa < sb
        end
        return a < b
    end)

    return {
        winner = topNodes[1],
        votes = maxVotes,
        tiebroken = true,
        tallies = tallies,
    }
end

function protocol.buildMapNode(opts)
    opts = opts or {}
    return protocol.encodeKv({
        nodeId = tostring(opts.nodeId or opts.nodeIndex or opts.nodeName or ""),
        nodeIndex = clampInt(opts.nodeIndex, -1, 9999, -1),
        nodeName = tostring(opts.nodeName or ""),
        nodeGroup = tostring(opts.nodeGroup or ""),
        nodeType = tostring(opts.nodeType or ""),
        mapFile = tostring(opts.mapFile or ""),
        tiebroken = toBool(opts.tiebroken, false),
        winningVotes = clampInt(opts.winningVotes, 0, protocol.MAX_PLAYERS, 1),
        round = clampInt(opts.round, 1, 99999, 1),
    })
end

function protocol.parseMapNode(payload)
    local kv = protocol.decodeKv(payload)
    if not kv.nodeId or kv.nodeId == "" then
        return nil, "COOP_MAP_NODE missing nodeId"
    end
    return {
        type = protocol.MSG.MAP_NODE,
        nodeId = kv.nodeId,
        nodeIndex = clampInt(kv.nodeIndex, -1, 9999, -1),
        nodeName = kv.nodeName or "",
        nodeGroup = kv.nodeGroup or "",
        nodeType = kv.nodeType or "",
        mapFile = kv.mapFile or "",
        tiebroken = toBool(kv.tiebroken, false),
        winningVotes = clampInt(kv.winningVotes, 0, protocol.MAX_PLAYERS, 1),
        round = clampInt(kv.round, 1, 99999, 1),
    }
end

--- 6. COOP_SHOP_BUY
function protocol.buildShopBuy(opts)
    opts = opts or {}
    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        isHouseShop = toBool(opts.isHouseShop, false),
        itemType = clampInt(opts.itemType, 0, 9999, 0),
        itemIndex = clampInt(opts.itemIndex, -1, 9999, -1),
        itemId = tostring(opts.itemId or ""),
        cost = clampInt(opts.cost, 0, 999999, 0),
    })
end

function protocol.parseShopBuy(payload)
    local kv = protocol.decodeKv(payload)
    return {
        type = protocol.MSG.SHOP_BUY,
        seat = clampInt(kv.seat, 1, protocol.MAX_PLAYERS, 1),
        isHouseShop = toBool(kv.isHouseShop, false),
        itemType = clampInt(kv.itemType, 0, 9999, 0),
        itemIndex = clampInt(kv.itemIndex, -1, 9999, -1),
        itemId = kv.itemId or "",
        cost = clampInt(kv.cost, 0, 999999, 0),
    }
end

--- 7. COOP_LEVELUP
function protocol.buildLevelUp(opts)
    opts = opts or {}
    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        catId = tostring(opts.catId or "0"),
        catName = tostring(opts.catName or ""),
        optionKind = clampInt(opts.optionKind, -1, 999, -1),
        optionId = tostring(opts.optionId or ""),
        optionInt = clampInt(opts.optionInt, -99999, 99999, 0),
        rerolls = clampInt(opts.rerolls, 0, 999, 0),
    })
end

function protocol.parseLevelUp(payload)
    local kv = protocol.decodeKv(payload)
    return {
        type = protocol.MSG.LEVELUP,
        seat = clampInt(kv.seat, 1, protocol.MAX_PLAYERS, 1),
        catId = kv.catId or "0",
        catName = kv.catName or "",
        optionKind = clampInt(kv.optionKind, -1, 999, -1),
        optionId = kv.optionId or "",
        optionInt = clampInt(kv.optionInt, -99999, 99999, 0),
        rerolls = clampInt(kv.rerolls, 0, 999, 0),
    }
end

--- 8. COOP_WORLD_EVENT
function protocol.buildWorldEvent(opts)
    opts = opts or {}
    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        eventId = tostring(opts.eventId or ""),
        choiceKey = tostring(opts.choiceKey or ""),
        resultName = tostring(opts.resultName or ""),
    })
end

function protocol.parseWorldEvent(payload)
    local kv = protocol.decodeKv(payload)
    return {
        type = protocol.MSG.WORLD_EVENT,
        seat = clampInt(kv.seat, 1, protocol.MAX_PLAYERS, 1),
        eventId = kv.eventId or "",
        choiceKey = kv.choiceKey or "",
        resultName = kv.resultName or "",
    }
end

--- 9. COOP_PASS_DAY
function protocol.buildPassDay(opts)
    opts = opts or {}
    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        day = clampInt(opts.day, 0, 999999, 0),
    })
end

function protocol.parsePassDay(payload)
    local kv = protocol.decodeKv(payload)
    return {
        type = protocol.MSG.PASS_DAY,
        seat = clampInt(kv.seat, 1, protocol.MAX_PLAYERS, 1),
        day = clampInt(kv.day, 0, 999999, 0),
    }
end

--- 10. COOP_ACTION: pointer-free `MTMA` v1 combat action sync (`mew.sync.encodeAction` / `decodeAction`)
function protocol.buildAction(opts)
    opts = opts or {}
    local actionTbl = type(opts.action) == "table" and opts.action or opts
    local mtmaHex = tostring(opts.mtmaHex or "")
    if mtmaHex == "" and mew and mew.sync and type(mew.sync.encodeAction) == "function" then
        local ok, hex = pcall(mew.sync.encodeAction, {
            actionKind = actionTbl.actionKind or actionTbl.kind or 3,
            slotKind = actionTbl.slotKind or -1,
            slotIndex = actionTbl.slotIndex or -1,
            abilityGonName = tostring(actionTbl.abilityGonName or ""),
            actorIndex = clampInt(actionTbl.actorIndex, -1, 255, -1),
            actorSaveId = tostring(actionTbl.actorSaveId or "0"),
            tileX = clampInt(actionTbl.tileX, -64, 64, 0),
            tileY = clampInt(actionTbl.tileY, -64, 64, 0),
            orientX = clampInt(actionTbl.orientX, -4, 4, 0),
            orientY = clampInt(actionTbl.orientY, -4, 4, 0),
            facingX = clampInt(actionTbl.facingX, -4, 4, 0),
            facingY = clampInt(actionTbl.facingY, -4, 4, 0),
            rngHashBefore = actionTbl.rngHashBefore or opts.rngHash,
            boardHashBefore = actionTbl.boardHashBefore or opts.boardHash,
        })
        if ok and type(hex) == "string" then
            mtmaHex = hex
        end
    end

    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        turnIndex = clampInt(opts.turnIndex, 0, 999999, 0),
        actor = tostring(opts.actor or actionTbl.actor or ""),
        actorIndex = clampInt(actionTbl.actorIndex, -1, 255, -1),
        actorSaveId = tostring(actionTbl.actorSaveId or "0"),
        actionKind = clampInt(actionTbl.actionKind or actionTbl.kind, 0, 16, 3),
        slotKind = clampInt(actionTbl.slotKind, -1, 16, -1),
        slotIndex = clampInt(actionTbl.slotIndex, -1, 32, -1),
        abilityGonName = tostring(actionTbl.abilityGonName or ""),
        tileX = clampInt(actionTbl.tileX, -64, 64, 0),
        tileY = clampInt(actionTbl.tileY, -64, 64, 0),
        orientX = clampInt(actionTbl.orientX, -4, 4, 0),
        orientY = clampInt(actionTbl.orientY, -4, 4, 0),
        facingX = clampInt(actionTbl.facingX, -4, 4, 0),
        facingY = clampInt(actionTbl.facingY, -4, 4, 0),
        noCost = toBool(actionTbl.noCost, false),
        mtmaHex = string.upper(mtmaHex),
        rngHash = tostring(opts.rngHash or actionTbl.rngHashBefore or ""),
        boardHash = tostring(opts.boardHash or actionTbl.boardHashBefore or ""),
    })
end

function protocol.parseAction(payload)
    local kv = protocol.decodeKv(payload)
    local mtmaHex = kv.mtmaHex or ""
    local decoded = nil
    if mtmaHex ~= "" and mew and mew.sync and type(mew.sync.decodeAction) == "function" then
        local ok, res = pcall(mew.sync.decodeAction, mtmaHex)
        if ok and type(res) == "table" then
            decoded = res
        end
    end
    return {
        type = protocol.MSG.ACTION,
        seat = clampInt(kv.seat, 1, protocol.MAX_PLAYERS, 1),
        turnIndex = clampInt(kv.turnIndex, 0, 999999, 0),
        actor = kv.actor or "",
        actorIndex = (decoded and decoded.actorIndex) or clampInt(kv.actorIndex, -1, 255, -1),
        actorSaveId = (decoded and decoded.actorSaveId) or (kv.actorSaveId or "0"),
        actionKind = (decoded and decoded.actionKind) or clampInt(kv.actionKind, 0, 16, 3),
        slotKind = (decoded and decoded.slotKind) or clampInt(kv.slotKind, -1, 16, -1),
        slotIndex = (decoded and decoded.slotIndex) or clampInt(kv.slotIndex, -1, 32, -1),
        abilityGonName = (decoded and decoded.abilityGonName) or (kv.abilityGonName or ""),
        tileX = (decoded and decoded.tileX) or clampInt(kv.tileX, -64, 64, 0),
        tileY = (decoded and decoded.tileY) or clampInt(kv.tileY, -64, 64, 0),
        orientX = (decoded and decoded.orientX) or clampInt(kv.orientX, -4, 4, 0),
        orientY = (decoded and decoded.orientY) or clampInt(kv.orientY, -4, 4, 0),
        facingX = (decoded and decoded.facingX) or clampInt(kv.facingX, -4, 4, 0),
        facingY = (decoded and decoded.facingY) or clampInt(kv.facingY, -4, 4, 0),
        noCost = toBool(kv.noCost, false),
        mtmaHex = mtmaHex,
        rngHash = kv.rngHash or "",
        boardHash = kv.boardHash or "",
        action = decoded,
    }
end

--- 11. COOP_SYNC_HASH: per-turn determinism checksum verification
function protocol.buildSyncHash(opts)
    opts = opts or {}
    return protocol.encodeKv({
        seat = clampInt(opts.seat, 1, protocol.MAX_PLAYERS, 1),
        turnIndex = clampInt(opts.turnIndex, 0, 999999, 0),
        boardHash = tostring(opts.boardHash or ""),
        rngHash = tostring(opts.rngHash or ""),
        unitCount = clampInt(opts.unitCount, 0, 999, 0),
    })
end

function protocol.parseSyncHash(payload)
    local kv = protocol.decodeKv(payload)
    return {
        type = protocol.MSG.SYNC_HASH,
        seat = clampInt(kv.seat, 1, protocol.MAX_PLAYERS, 1),
        turnIndex = clampInt(kv.turnIndex, 0, 999999, 0),
        boardHash = kv.boardHash or "",
        rngHash = kv.rngHash or "",
        unitCount = clampInt(kv.unitCount, 0, 999, 0),
    }
end

--- 12. COOP_SNAPSHOT: host-authoritative board-state snapshot (`mew.sync.encodeSnapshot` / `applyHostSnapshot`)
function protocol.buildSnapshot(opts)
    opts = opts or {}
    local snapHex = tostring(opts.snapshotHex or "")
    if snapHex == "" and mew and mew.sync and type(mew.sync.encodeSnapshot) == "function" then
        local ok, hex = pcall(mew.sync.encodeSnapshot, opts.turnIndex or 0)
        if ok and type(hex) == "string" then
            snapHex = hex
        end
    end
    return protocol.encodeKv({
        turnIndex = clampInt(opts.turnIndex, 0, 999999, 0),
        boardHash = tostring(opts.boardHash or ""),
        rngHash = tostring(opts.rngHash or ""),
        reason = tostring(opts.reason or "desync_recovery"),
        snapshotHex = string.upper(snapHex),
    })
end

function protocol.parseSnapshot(payload)
    local kv = protocol.decodeKv(payload)
    return {
        type = protocol.MSG.SNAPSHOT,
        turnIndex = clampInt(kv.turnIndex, 0, 999999, 0),
        boardHash = kv.boardHash or "",
        rngHash = kv.rngHash or "",
        reason = kv.reason or "desync_recovery",
        snapshotHex = kv.snapshotHex or "",
    }
end

--- 13. COOP_RUN_RECONCILE: post-run XP/level/injury/loot delta summary persisted to `mod.storage`
function protocol.buildRunReconcile(opts)
    opts = opts or {}
    return protocol.encodeKv({
        runId = tostring(opts.runId or "run_1"),
        outcome = tostring(opts.outcome or "completed"),
        chapter = tostring(opts.chapter or ""),
        day = clampInt(opts.day, 0, 999999, 0),
        coinsDelta = clampInt(opts.coinsDelta, -999999, 999999, 0),
        foodDelta = clampInt(opts.foodDelta, -999999, 999999, 0),
        lootItems = protocol.encodeList(opts.lootItems or {}),
        catDeltas = encodeTypedValue(opts.catDeltas or {}, 0),
    })
end

function protocol.parseRunReconcile(payload)
    local kv = protocol.decodeKv(payload)
    if not kv.runId or kv.runId == "" then
        return nil, "COOP_RUN_RECONCILE missing runId"
    end
    local deltas = decodeTypedValue(kv.catDeltas or "", 0)
    if type(deltas) ~= "table" then
        deltas = {}
    end
    return {
        type = protocol.MSG.RUN_RECONCILE,
        runId = kv.runId,
        outcome = kv.outcome or "completed",
        chapter = kv.chapter or "",
        day = clampInt(kv.day, 0, 999999, 0),
        coinsDelta = clampInt(kv.coinsDelta, -999999, 999999, 0),
        foodDelta = clampInt(kv.foodDelta, -999999, 999999, 0),
        lootItems = protocol.decodeList(kv.lootItems or ""),
        catDeltas = deltas,
    }
end

--- 14. COOP_MOD_SYNC: third-party ModTheMew mod custom multiplayer packet channel
function protocol.buildModSync(opts)
    opts = opts or {}
    local modId = tostring(opts.modId or "")
    assert(modId ~= "", "COOP_MOD_SYNC requires non-empty modId")
    local rawPayload = opts.payload
    return protocol.encodeKv({
        modId = modId,
        senderSeat = clampInt(opts.senderSeat or opts.seat, 1, protocol.MAX_PLAYERS, 1),
        seq = clampInt(opts.seq, 0, 2147483647, 0),
        event = tostring(opts.event or "sync"),
        dataType = type(rawPayload),
        data = encodeTypedValue(rawPayload, 0),
    })
end

function protocol.parseModSync(payload)
    local kv = protocol.decodeKv(payload)
    if not kv.modId or kv.modId == "" then
        return nil, "COOP_MOD_SYNC missing modId"
    end
    return {
        type = protocol.MSG.MOD_SYNC,
        modId = kv.modId,
        senderSeat = clampInt(kv.senderSeat, 1, protocol.MAX_PLAYERS, 1),
        seq = clampInt(kv.seq, 0, 2147483647, 0),
        event = kv.event or "sync",
        dataType = kv.dataType or "nil",
        payload = decodeTypedValue(kv.data or "N:", 0),
    }
end

local BUILDERS = {
    [protocol.MSG.HELLO] = protocol.buildHello,
    [protocol.MSG.SEAT] = protocol.buildSeat,
    [protocol.MSG.CAT_BLOB] = protocol.buildCatBlob,
    [protocol.MSG.ADVENTURE_BOX] = protocol.buildAdventureBox,
    [protocol.MSG.MAP_VOTE] = protocol.buildMapVote,
    [protocol.MSG.MAP_NODE] = protocol.buildMapNode,
    [protocol.MSG.SHOP_BUY] = protocol.buildShopBuy,
    [protocol.MSG.LEVELUP] = protocol.buildLevelUp,
    [protocol.MSG.WORLD_EVENT] = protocol.buildWorldEvent,
    [protocol.MSG.PASS_DAY] = protocol.buildPassDay,
    [protocol.MSG.ACTION] = protocol.buildAction,
    [protocol.MSG.SYNC_HASH] = protocol.buildSyncHash,
    [protocol.MSG.SNAPSHOT] = protocol.buildSnapshot,
    [protocol.MSG.RUN_RECONCILE] = protocol.buildRunReconcile,
    [protocol.MSG.MOD_SYNC] = protocol.buildModSync,
}

local PARSERS = {
    [protocol.MSG.HELLO] = protocol.parseHello,
    [protocol.MSG.SEAT] = protocol.parseSeat,
    [protocol.MSG.CAT_BLOB] = protocol.parseCatBlob,
    [protocol.MSG.ADVENTURE_BOX] = protocol.parseAdventureBox,
    [protocol.MSG.MAP_VOTE] = protocol.parseMapVote,
    [protocol.MSG.MAP_NODE] = protocol.parseMapNode,
    [protocol.MSG.SHOP_BUY] = protocol.parseShopBuy,
    [protocol.MSG.LEVELUP] = protocol.parseLevelUp,
    [protocol.MSG.WORLD_EVENT] = protocol.parseWorldEvent,
    [protocol.MSG.PASS_DAY] = protocol.parsePassDay,
    [protocol.MSG.ACTION] = protocol.parseAction,
    [protocol.MSG.SYNC_HASH] = protocol.parseSyncHash,
    [protocol.MSG.SNAPSHOT] = protocol.parseSnapshot,
    [protocol.MSG.RUN_RECONCILE] = protocol.parseRunReconcile,
    [protocol.MSG.MOD_SYNC] = protocol.parseModSync,
}

function protocol.build(msgType, opts)
    local fn = BUILDERS[msgType]
    if not fn then
        return nil, "unknown Co-op message type: " .. tostring(msgType)
    end
    return fn(opts)
end

function protocol.parse(msgType, payload)
    local fn = PARSERS[msgType]
    if not fn then
        return nil, "unknown Co-op message type: " .. tostring(msgType)
    end
    return fn(payload)
end

return protocol
