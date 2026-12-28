-- retired_roster: self-contained example mod showcasing mew.cats.retired().

local api = {}

function api.summarize()
    local retired = mew.cats.retired()
    local lines = {
        string.format("Retired VS-eligible cats (%d total):", #retired),
    }
    for i, c in ipairs(retired) do
        local eq = {}
        if type(c.equipment) == "table" then
            for slot, item in pairs(c.equipment) do
                if item and item ~= "" then table.insert(eq, slot .. "=" .. item) end
            end
        end
        local eqStr = #eq > 0 and (" eq=[" .. table.concat(eq, ",") .. "]") or ""
        table.insert(lines, string.format(
            "  #%d id=%d %-14s Lv%d %-9s stats=%d (%d/%d/%d/%d/%d/%d/%d)%s",
            i, c.id, tostring(c.name), c.level, tostring(c.collar),
            c.totalStats or 0, c.str, c.dex, c.con, c.int, c.spd, c.cha, c.lck, eqStr))
    end
    return lines
end

function api.print()
    for _, line in ipairs(api.summarize()) do
        mod.log(line)
    end
end

mod.registerApi("retired_roster", api)
mod.log("Initialized v" .. mod.version .. " (call mew.api.get('retired_roster').print() anytime)")
