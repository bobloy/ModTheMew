-- helpers/suite_ui_audio_input.lua — Tests mew.timers, mew.input, mew.audio, mew.vfx,
-- mew.ui, mew.ui.mewui, mew.ui.panel, and all 22 mew.ui.swf.* APIs.

local M = {}

function M.runBaseline(T)
    -- ── 1. Timers (`mew.timers`) ─────────────────────────────────────
    T.section("timers")
    T.assertMembers("mew.timers", mew.timers, {
        "after", "every", "nextTick", "cancel", "count", "nowMs", "frameCount",
    })
    T.safeCall("mew.timers.schedule_and_cancel", function()
        local st = T.state()
        assert(type(mew.timers.nowMs()) == "number" and mew.timers.nowMs() > 0, "nowMs invalid")
        assert(type(mew.timers.frameCount()) == "number" and mew.timers.frameCount() >= 0, "frameCount invalid")

        local before = mew.timers.count()
        local idAfter = mew.timers.after(50, function()
            st.timerFired.after = true
        end)
        local idNext = mew.timers.nextTick(function()
            st.timerFired.nextTick = true
        end)
        local idEvery
        idEvery = mew.timers.every(40, function()
            st.timerFired.everyCount = st.timerFired.everyCount + 1
            if st.timerFired.everyCount >= 2 then
                mew.timers.cancel(idEvery)
            end
        end)
        local idCancel = mew.timers.after(20, function()
            st.timerFired.canceledFired = true
        end)
        assert(idAfter > 0 and idNext > 0 and idEvery > 0 and idCancel > 0, "timer IDs must be > 0")
        assert(mew.timers.count() >= before + 4, "timer count did not grow")
        assert(mew.timers.cancel(idCancel) == true, "cancel(idCancel) failed")
        return true
    end, function(v) return v == true end)

    -- ── 2. Input & Hotkeys (`mew.input`) — Zero Mouse Injection ──────
    T.section("input_and_hotkeys")
    T.assertMembers("mew.input", mew.input, {
        "click", "clickPct", "rightClick", "key",
        "screenSize", "onKey", "offKey", "isKeyDown", "listKeys",
    })
    T.safeCall("mew.input.screenSize", function()
        local sz = mew.input.screenSize()
        assert(type(sz) == "table" and type(sz.width) == "number" and type(sz.height) == "number", "screenSize invalid")
        return sz
    end, function(v) return type(v) == "table" end)
    T.safeCall("mew.input.isKeyDown", function() return mew.input.isKeyDown("F24") end,
        function(v) return type(v) == "boolean" end)
    T.safeCall("mew.input.hotkey_roundtrip", function()
        local hkId = mew.input.onKey("Ctrl+Alt+Shift+F11", function() end)
        assert(type(hkId) == "number" and hkId > 0, "onKey failed: " .. tostring(hkId))
        local list = mew.input.listKeys()
        local found = false
        for _, entry in ipairs(list) do
            if entry.id == hkId then found = true break end
        end
        assert(found, "hotkey not listed in mew.input.listKeys()")
        assert(mew.input.offKey(hkId) == true, "offKey failed")
        return true
    end, function(v) return v == true end)

    -- ── 3. Audio & VFX (`mew.audio`, `mew.vfx`) ──────────────────────
    T.section("audio_and_vfx")
    T.assertMembers("mew.audio", mew.audio, {
        "nextSong", "loadSfxSet", "playSfx", "loadedSets", "status",
    })
    T.safeCall("mew.audio.status_and_sets", function()
        local st = mew.audio.status()
        assert(type(st) == "table" and type(st.loadedSetCount) == "number", "audio.status invalid")
        local sets = mew.audio.loadedSets()
        assert(type(sets) == "table", "audio.loadedSets not table")
        return st
    end, function(v) return type(v) == "table" end)

    T.assertMembers("mew.vfx", mew.vfx, {
        "banner", "combatSpeed", "setCombatSpeed", "clearEffects",
    })
    T.safeCall("mew.vfx.combatSpeed_roundtrip", function()
        local orig = mew.vfx.combatSpeed()
        assert(type(orig) == "number", "combatSpeed not number")
        if orig > 0 then
            mew.vfx.setCombatSpeed(1.5)
            mew.vfx.setCombatSpeed(orig)
        end
        return true
    end, function(v) return v == true end)

    -- ── 4. Core UI, MewUI Bridge & Panel API (`mew.ui`, `mew.ui.mewui`, `mew.ui.panel`) ─
    T.section("ui_and_panels")
    T.assertMembers("mew.ui", mew.ui, {
        "show", "hide", "toggle", "isVisible", "overlayAvailable",
        "setStatus", "log", "scriptToggle", "scriptShow", "scriptHide",
        "buttons", "clickButton", "errors", "setAutoDismissDialogs",
        "addButton", "removeButton", "listButtons", "toast", "activeToast", "confirm",
    })
    T.safeCall("mew.ui.queries", function()
        assert(type(mew.ui.isVisible()) == "boolean", "isVisible not bool")
        assert(type(mew.ui.overlayAvailable()) == "boolean", "overlayAvailable not bool")
        assert(type(mew.ui.buttons()) == "table", "buttons not table")
        assert(type(mew.ui.errors()) == "table", "errors not table")
        mew.ui.log("sdk_selftest ui.log probe")
        return true
    end, function(v) return v == true end)

    T.safeCall("mew.ui.addButton_roundtrip", function()
        local bid = mew.ui.addButton("House", "SDK TEST BTN", function() end)
        assert(type(bid) == "number" and bid > 0, "addButton failed")
        local found = false
        for _, b in ipairs(mew.ui.listButtons()) do
            if b.id == bid then found = true break end
        end
        assert(found, "button missing from listButtons")
        assert(mew.ui.removeButton(bid) == true, "removeButton failed")
        return true
    end, function(v) return v == true end)

    T.safeCall("mew.ui.toast_and_activeToast", function()
        mew.ui.toast("Lua SDK Self-Test Toast", 1200, 1)
        local active = mew.ui.activeToast()
        assert(type(active) == "string" and active:find("Self-Test", 1, true) ~= nil,
            "activeToast=" .. tostring(active))
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.ui.mewui", mew.ui.mewui, {
        "available", "status", "bindScene", "log", "setText", "setVisible",
    })
    T.safeCall("mew.ui.mewui.status", function()
        assert(type(mew.ui.mewui.available()) == "boolean", "mewui.available not bool")
        local st = mew.ui.mewui.status()
        assert(type(st) == "string" or type(st) == "table", "mewui.status invalid")
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.ui.panel", mew.ui.panel, {
        "isAvailable", "upsert", "show", "hide", "setVisible", "isVisible", "remove", "onAction",
    })
    T.safeCall("mew.ui.panel.roundtrip", function()
        assert(type(mew.ui.panel.isAvailable()) == "boolean", "panel.isAvailable not bool")
        local pid = "sdk_selftest_panel_compat"
        local upOk = mew.ui.panel.upsert(pid, {
            title = "Compat Panel Test",
            anchor = "top_right",
            width = 360,
            visible = false,
            widgets = {
                { type = "text", id = "lbl", label = "Compat panel probe" },
                { type = "button", id = "btn_ok", label = "OK" },
            },
        })
        if upOk then
            mew.ui.panel.onAction(pid, function() end)
            mew.ui.panel.show(pid)
            mew.ui.panel.hide(pid)
            mew.ui.panel.setVisible(pid, false)
            assert(mew.ui.panel.isVisible(pid) == false, "panel should be hidden")
            mew.ui.panel.onAction(pid, nil)
            mew.ui.panel.remove(pid)
        end
        return true
    end, function(v) return v == true end)

    -- ── 5. Native Flash/SWF Player UI Engine (`mew.ui.swf` — all 22 methods) ─
    T.section("native_swf_ui")
    T.assertMembers("mew.ui.swf", mew.ui.swf, {
        "available", "status", "loadSwf", "confirm",
        "upsertPanel", "showPanel", "hidePanel", "setPanelVisible", "isPanelVisible", "removePanel", "onPanelAction",
        "toast",
        "openScene", "closeScene", "addClip", "addText",
        "setText", "setColor", "setPos", "setScale", "setVisible", "gotoFrame",
    })

    T.safeCall("mew.ui.swf.status_and_loadSwf", function()
        local avail = mew.ui.swf.available()
        local st = mew.ui.swf.status()
        assert(type(avail) == "boolean", "swf.available not bool")
        assert(type(st) == "table", "swf.status not table")
        assert(mew.ui.swf.loadSwf("swfs/selftest_swf_ui.swf|9002") == true, "swf.loadSwf failed")
        return true
    end, function(v) return v == true end)

    T.safeCall("mew.ui.swf.panel_full_widget_lifecycle", function()
        local pid = "sdk_selftest_swf_panel"
        local ok = mew.ui.swf.upsertPanel(pid, {
            title = "SDK Self-Test SWF Panel",
            anchor = "bottom_right",
            theme = "dark",
            width = 420,
            visible = true,
            closable = true,
            dimBackground = false,
            modal = false,
            accentKind = 1,
            widgets = {
                { type = "heading", id = "h1", label = "Widget Coverage" },
                { type = "text", id = "t1", label = "All native SWF widgets exercised." },
                { type = "separator" },
                { type = "progress", id = "p1", label = "Sync", value = 0.75 },
                { type = "checkbox", id = "cb1", label = "Enabled", checked = true },
                { type = "combo", id = "cmb1", label = "Arena", items = { "Four Pillars", "Open Yard" }, selected = 0 },
                { type = "input_text", id = "in1", label = "Chat", placeholder = "Type...", value = "", forceValue = true },
                { type = "list", id = "lst1", label = "Log", items = { "Line 1", "Line 2" }, height = 100 },
                {
                    type = "row",
                    children = {
                        { type = "button", id = "b1", label = "Send", accent = true },
                        { type = "button", id = "b2", label = "Close" },
                    },
                },
            },
        })
        assert(ok == true, "swf.upsertPanel failed")
        assert(mew.ui.swf.onPanelAction(pid, function() end) == true, "swf.onPanelAction bind failed")
        assert(mew.ui.swf.isPanelVisible(pid) == true, "panel should be visible")
        assert(mew.ui.swf.hidePanel(pid) == true and mew.ui.swf.isPanelVisible(pid) == false, "hidePanel failed")
        assert(mew.ui.swf.showPanel(pid) == true and mew.ui.swf.isPanelVisible(pid) == true, "showPanel failed")
        assert(mew.ui.swf.setPanelVisible(pid, false) == true and mew.ui.swf.isPanelVisible(pid) == false, "setPanelVisible failed")
        assert(mew.ui.swf.onPanelAction(pid, nil) == true, "swf.onPanelAction unbind failed")
        assert(mew.ui.swf.removePanel(pid) == true, "swf.removePanel failed")
        return true
    end, function(v) return v == true end)

    T.safeCall("mew.ui.swf.toast", function()
        return mew.ui.swf.toast("Native SWF Toast Legibility Check [OK]", 1500, 2)
    end, function(v) return v == true end)
end

-- Live SWF engine checks run once MewDirector is active (MainMenu / House / Battle)
function M.runLiveSwfSuite(T)
    T.section("native_swf_ui_live")
    T.check("mew.ui.swf.available.live", mew.ui.swf.available() == true,
        "expected mew.ui.swf.available() == true once MainMenu is active")

    T.safeCall("mew.ui.swf.custom_scene_lifecycle", function()
        local scName = "MTM_SdkSelfTestScene"
        assert(mew.ui.swf.openScene(scName, 999980, false) == true, "openScene failed")
        local hClip = mew.ui.swf.addClip(scName, "InventoryGridBGBox", 640, 360, 2.0, 1.0, 32, 0.85)
        assert(type(hClip) == "number" and hClip > 0, "addClip failed: " .. tostring(hClip))
        assert(mew.ui.swf.gotoFrame(hClip, 0) == true, "gotoFrame(int) failed")
        assert(mew.ui.swf.setPos(hClip, 640, 340) == true, "setPos(clip) failed")
        assert(mew.ui.swf.setScale(hClip, 2.2, 1.1) == true, "setScale(clip) failed")
        assert(mew.ui.swf.setColor(hClip, 0.12, 0.12, 0.15, 0.90) == true, "setColor(clip) failed")
        assert(mew.ui.swf.setVisible(hClip, false) == true, "setVisible(false) failed")
        assert(mew.ui.swf.setVisible(hClip, true) == true, "setVisible(true) failed")

        local hTxt = mew.ui.swf.addText(scName, "SDK Self-Test Scene", 640, 340, 1.0, 38, 0.95, 0.94, 0.90, 1.0)
        assert(type(hTxt) == "number" and hTxt > 0, "addText failed: " .. tostring(hTxt))
        assert(mew.ui.swf.setText(hTxt, "SDK Self-Test Updated [100%]") == true, "setText failed")
        assert(mew.ui.swf.setColor(hTxt, 0.96, 0.92, 0.72, 1.0) == true, "setColor(text) failed")
        assert(mew.ui.swf.setPos(hTxt, 640, 344) == true, "setPos(text) failed")
        assert(mew.ui.swf.setScale(hTxt, 0.95, 0.95) == true, "setScale(text) failed")

        assert(mew.ui.swf.closeScene(scName) == true, "closeScene failed")
        return true
    end, function(v) return v == true end)
end

return M
