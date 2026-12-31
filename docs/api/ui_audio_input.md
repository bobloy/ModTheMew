# UI, Native Flash/SWF Panels, Menu Buttons, Audio, VFX, Timers & Input API

Build player-facing native Flash/SWF panels (`mew.ui.swf` and `mew.ui.panel`, with `"renderer": "imgui"` reserved for OpenGL developer overlays), inject native menu buttons into Mewgenics screens, display click-through timed toasts and confirmation prompts, schedule main-thread timers, bind global hotkeys, override localization text, and control radio music, SFX, and combat speed.

!!! note "Main-Thread Dispatch"
    Callbacks registered through `mew.ui.panel.onAction`, `mew.ui.addButton`, `mew.ui.confirm`, `mew.timers.*`, and `mew.input.onKey` execute safely on the main game thread.

## `mew.ui`: Menu Buttons, Toasts, Prompts & In-Game F8 HUD {: #mew-ui }

Create native menu buttons, show click-through overlay notifications and prompts, control the in-game F8 Console HUD and Script Editor, and automate UI interactions.

<div class="api-jump-list"><a href="#mew-ui-show">show</a><a href="#mew-ui-hide">hide</a><a href="#mew-ui-toggle">toggle</a><a href="#mew-ui-isvisible">isVisible</a><a href="#mew-ui-overlayavailable">overlayAvailable</a><a href="#mew-ui-setstatus">setStatus</a><a href="#mew-ui-log">log</a><a href="#mew-ui-scripttoggle">scriptToggle</a><a href="#mew-ui-scriptshow">scriptShow</a><a href="#mew-ui-scripthide">scriptHide</a><a href="#mew-ui-buttons">buttons</a><a href="#mew-ui-clickbutton">clickButton</a><a href="#mew-ui-errors">errors</a><a href="#mew-ui-setautodismissdialogs">setAutoDismissDialogs</a><a href="#mew-ui-addbutton">addButton</a><a href="#mew-ui-removebutton">removeButton</a><a href="#mew-ui-listbuttons">listButtons</a><a href="#mew-ui-toast">toast</a><a href="#mew-ui-activetoast">activeToast</a><a href="#mew-ui-confirm">confirm</a></div>

### Custom Menu Buttons, Toasts & Prompts

Inject native menu buttons, show non-blocking click-through overlay toasts, and ask Yes/No confirmations.

#### addButton {: .api-func-heading #mew-ui-addbutton }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.</span><span class="sig-name">addButton</span><span class="sig-punct">(</span><br>    <span class="sig-param">scene</span><span class="sig-punct">:</span> <span class="sig-type">"MainMenu" | "House" | "PauseMenu" | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">label</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">onClick</span><span class="sig-punct">:</span> <span class="sig-type">fun(buttonId: integer, label: string)</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Inject a native cloned Flash/SWF button with authentic hover tween and FMOD SFX into `"MainMenu"`, `"House"`, or `"PauseMenu"`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">scene</span> <span class="api-type">"MainMenu" | "House" | "PauseMenu" | string</span>: Target scene name where the button will be injected
- <span class="api-param-name">label</span> <span class="api-type">string</span>: Visible button label
- <span class="api-param-name">onClick</span> <span class="api-type">fun(buttonId: integer, label: string)</span>: Callback invoked on the main game thread when clicked

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `buttonId`: Handle accepted by `mew.ui.removeButton`
</div>

```lua
local btnId = mew.ui.addButton("House", "NEXT TRACK", function()
    mew.audio.nextSong(0.5)
    mew.ui.toast("Skipped to next radio track!", 2500)
end)
```

</div>

#### removeButton {: .api-func-heading #mew-ui-removebutton }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">removeButton</span><span class="sig-punct">(</span><span class="sig-param">buttonId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Remove and hide a custom Lua SWF button created by `mew.ui.addButton`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">buttonId</span> <span class="api-type">integer</span>: Handle returned by `mew.ui.addButton`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True if button existed and was removed
</div>

</div>

#### listButtons {: .api-func-heading #mew-ui-listbuttons }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">listButtons</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcustombuttoninfo">MewCustomButtonInfo</a>[]</span></div>
<div class="api-body" markdown="1">

List all registered custom Lua SWF buttons.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcustombuttoninfo">MewCustomButtonInfo</a>[]</span> `buttons`: Active custom buttons
</div>

</div>

#### toast {: .api-func-heading #mew-ui-toast }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">toast</span><span class="sig-punct">(</span><span class="sig-param">message</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">durationMs?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">kind?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Display a non-blocking timed click-through toast notification in the in-game OpenGL overlay (with graceful fallback when the overlay is unavailable) and emit `ui.toast`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">message</span> <span class="api-type">string</span>: Toast notification text
- <span class="api-param-name">durationMs</span> <span class="api-type">integer</span> *(optional)*: Display duration in milliseconds (default `3500`)
- <span class="api-param-name">kind</span> <span class="api-type">integer</span> *(optional)*: Toast accent kind (`0`=info, `1`=error/alert, `2`=success, `3`=accent; default `3`)

</div>

</div>

#### activeToast {: .api-func-heading #mew-ui-activetoast }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">activeToast</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the currently active toast text (or `""`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `text`: Active toast text
</div>

</div>

#### confirm {: .api-func-heading #mew-ui-confirm }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">confirm</span><span class="sig-punct">(</span><span class="sig-param">title</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">message</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">onYes?</span><span class="sig-punct">:</span> <span class="sig-type">fun()</span><span class="sig-punct">, </span><span class="sig-param">onNo?</span><span class="sig-punct">:</span> <span class="sig-type">fun()</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Show a non-blocking Yes/No confirmation prompt and invoke `onYes` or `onNo` safely on the main game thread.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">title</span> <span class="api-type">string</span>: Dialog title text
- <span class="api-param-name">message</span> <span class="api-type">string</span>: Confirmation body prompt
- <span class="api-param-name">onYes</span> <span class="api-type">fun()</span> *(optional)*: Optional callback invoked if the user chooses Yes
- <span class="api-param-name">onNo</span> <span class="api-type">fun()</span> *(optional)*: Optional callback invoked if the user chooses No

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `shown`: True when prompt dialog was opened
</div>

```lua
mew.ui.confirm("Reset Tier", "Reset difficulty tier back to 1?", function()
    mod.config.tier = 1
    mew.ui.toast("Tier reset to 1")
end)
```

</div>

### F8 HUD, Overlay Status & Script Editor

Check in-game OpenGL overlay availability and show, hide, log to, or update the F8 Console HUD and multi-line Lua Script Editor.

#### overlayAvailable {: .api-func-heading #mew-ui-overlayavailable }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">overlayAvailable</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true once the in-game OpenGL Dear ImGui overlay is attached and rendering frames.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `available`: True when the in-game OpenGL overlay is active
</div>

</div>

#### show {: .api-func-heading #mew-ui-show }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">show</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Show the in-game F8 ModTheMew Console & Status HUD overlay.

</div>

#### hide {: .api-func-heading #mew-ui-hide }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">hide</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Hide the in-game F8 ModTheMew Console & Status HUD overlay.

</div>

#### toggle {: .api-func-heading #mew-ui-toggle }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">toggle</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Toggle visibility of the in-game F8 ModTheMew Console & Status HUD overlay.

</div>

#### isVisible {: .api-func-heading #mew-ui-isvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">isVisible</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the in-game F8 Console & Status HUD overlay is currently visible.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `visible`: Current HUD visibility
</div>

</div>

#### setStatus {: .api-func-heading #mew-ui-setstatus }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">setStatus</span><span class="sig-punct">(</span><span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Update the custom status text banner inside the F8 ModTheMew HUD overlay.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">text</span> <span class="api-type">string</span>: Status banner text

</div>

</div>

#### log {: .api-func-heading #mew-ui-log }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">log</span><span class="sig-punct">(</span><span class="sig-param">line</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Append a line directly to the F8 ModTheMew HUD log pane.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">line</span> <span class="api-type">string</span>: Log line text

</div>

</div>

#### scriptToggle {: .api-func-heading #mew-ui-scripttoggle }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">scriptToggle</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Toggle the in-game Multi-Line Lua Script Editor overlay.

</div>

#### scriptShow {: .api-func-heading #mew-ui-scriptshow }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">scriptShow</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Show the in-game Multi-Line Lua Script Editor overlay.

</div>

#### scriptHide {: .api-func-heading #mew-ui-scripthide }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">scriptHide</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Hide the in-game Multi-Line Lua Script Editor overlay.

</div>

### UI Automation & Error Diagnostics

Enumerate live native menu buttons, arm automated clicks, and inspect captured runtime errors.

#### buttons {: .api-func-heading #mew-ui-buttons }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">buttons</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewuibutton">MewUiButton</a>[]</span></div>
<div class="api-body" markdown="1">

Return all currently tracked native Flash/SWF UI buttons in the active scene.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewuibutton">MewUiButton</a>[]</span> `buttons`: Live native UI buttons
</div>

</div>

#### clickButton {: .api-func-heading #mew-ui-clickbutton }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">clickButton</span><span class="sig-punct">(</span><span class="sig-param">nameOrLabel</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Arm an automated zero-mouse click on the first live native button matching `nameOrLabel`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrLabel</span> <span class="api-type">string</span>: Internal button role name or visible label text

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `armed`: Always `true` once click request is armed
</div>

</div>

#### errors {: .api-func-heading #mew-ui-errors }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">errors</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcapturederror">MewCapturedError</a>[]</span></div>
<div class="api-body" markdown="1">

Return all captured native crash, VEH, MessageBox, Lua evaluation, and mod loader errors recorded during this session.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcapturederror">MewCapturedError</a>[]</span> `errors`: Captured session errors
</div>

</div>

#### setAutoDismissDialogs {: .api-func-heading #mew-ui-setautodismissdialogs }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">setAutoDismissDialogs</span><span class="sig-punct">(</span><span class="sig-param">enabled</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Enable or disable automatic dismissal of native Win32 modal error dialogs (useful during headless or automated test runs).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enabled</span> <span class="api-type">boolean</span>: True to auto-dismiss modal error dialogs

</div>

</div>

## `mew.ui.swf`: Native Flash/SWF Player UI Engine {: #mew-ui-swf }

Build player-facing panels, `YesNoPrompt` confirmation modals, stacked click-through toasts, and custom Flash scenes/clips directly inside Mewgenics's native SWF renderer with hand-drawn art, game fonts, and FMOD SFX. Lua-owned SWF panels and scenes are cleaned up automatically on mod reload.

```lua
if mew.ui.swf.available() then
    mew.ui.swf.upsertPanel("victory_banner", {
        anchor = "top_center",
        width = 520,
        accentKind = 1,
        visible = true,
        widgets = {
            { type = "heading", id = "headline", label = "VICTORY!" },
            { type = "text", id = "subtitle", label = "3 cats surviving - Turn 6" },
            {
                type = "row",
                widgets = {
                    { type = "button", id = "rematch", label = "Rematch", accent = true },
                    { type = "button", id = "dismiss", label = "Dismiss" },
                },
            },
        },
    })
end
```

<div class="api-jump-list"><a href="#mew-ui-swf-available">available</a><a href="#mew-ui-swf-status">status</a><a href="#mew-ui-swf-loadswf">loadSwf</a><a href="#mew-ui-swf-confirm">confirm</a><a href="#mew-ui-swf-upsertpanel">upsertPanel</a><a href="#mew-ui-swf-showpanel">showPanel</a><a href="#mew-ui-swf-hidepanel">hidePanel</a><a href="#mew-ui-swf-setpanelvisible">setPanelVisible</a><a href="#mew-ui-swf-ispanelvisible">isPanelVisible</a><a href="#mew-ui-swf-removepanel">removePanel</a><a href="#mew-ui-swf-onpanelaction">onPanelAction</a><a href="#mew-ui-swf-toast">toast</a><a href="#mew-ui-swf-openscene">openScene</a><a href="#mew-ui-swf-closescene">closeScene</a><a href="#mew-ui-swf-addclip">addClip</a><a href="#mew-ui-swf-addtext">addText</a><a href="#mew-ui-swf-settext">setText</a><a href="#mew-ui-swf-setcolor">setColor</a><a href="#mew-ui-swf-setpos">setPos</a><a href="#mew-ui-swf-setscale">setScale</a><a href="#mew-ui-swf-setvisible">setVisible</a><a href="#mew-ui-swf-gotoframe">gotoFrame</a></div>

### available {: .api-func-heading #mew-ui-swf-available }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">available</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true once all native Flash/SWF engine primitives are resolved and `MewDirector` is active.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `available`: True when native SWF player UI rendering is active
</div>

</div>

### status {: .api-func-heading #mew-ui-swf-status }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, any&gt;</span></div>
<div class="api-body" markdown="1">

Return a status snapshot table (`available`, `targetsOk`, `bridgeRegistered`, `sceneAlive`, `activePanels`, `activePanelCount`, `activeToastCount`, `lobbyVisible`, `confirmCount`, `focusedInput`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, any&gt;</span> `status`: Native SWF UI status table
</div>

</div>

### loadSwf {: .api-func-heading #mew-ui-swf-loadswf }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">loadSwf</span><span class="sig-punct">(</span><span class="sig-param">swfPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Register and load a custom `.swf` asset or `"file.swf|ID"` extension via `ApplicationBase::load_swf`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">swfPath</span> <span class="api-type">string</span>: Virtual `.swf` path or `"file.swf|ID"` specification

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when registered cleanly
</div>

</div>

### confirm {: .api-func-heading #mew-ui-swf-confirm }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">confirm</span><span class="sig-punct">(</span><br>    <span class="sig-param">prompt</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">onYes?</span><span class="sig-punct">:</span> <span class="sig-type">fun(confirmed: boolean)</span><span class="sig-punct">,</span><br>    <span class="sig-param">onNo?</span><span class="sig-punct">:</span> <span class="sig-type">fun(confirmed: boolean)</span><span class="sig-punct">,</span><br>    <span class="sig-param">yesLabel?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">noLabel?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Open Mewgenics's native `YesNoPrompt` (`ConfirmationBox` SWF) confirmation modal with arbitrary raw text and optional custom button labels.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">prompt</span> <span class="api-type">string</span>: Confirmation prompt message
- <span class="api-param-name">onYes</span> <span class="api-type">fun(confirmed: boolean)</span> *(optional)*: Optional callback invoked on the main game thread when confirmed
- <span class="api-param-name">onNo</span> <span class="api-type">fun(confirmed: boolean)</span> *(optional)*: Optional callback invoked on the main game thread when declined
- <span class="api-param-name">yesLabel</span> <span class="api-type">string</span> *(optional)*: Optional replacement label for the confirm button
- <span class="api-param-name">noLabel</span> <span class="api-type">string</span> *(optional)*: Optional replacement label for the cancel button

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `opened`: True when the modal was scheduled to open
</div>

</div>

### upsertPanel {: .api-func-heading #mew-ui-swf-upsertpanel }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">upsertPanel</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">spec</span><span class="sig-punct">:</span> <span class="sig-type"><a href="#struct-mewoverlaypanelspec">MewOverlayPanelSpec</a> | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Create or update a retained native Flash/SWF player UI panel using either a Lua table or JSON string.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier
- <span class="api-param-name">spec</span> <span class="api-type"><a href="#struct-mewoverlaypanelspec">MewOverlayPanelSpec</a> | string</span>: Panel specification table or raw JSON object string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when created or updated cleanly
</div>

</div>

### showPanel {: .api-func-heading #mew-ui-swf-showpanel }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">showPanel</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Show an existing retained native SWF panel.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when shown
</div>

</div>

### hidePanel {: .api-func-heading #mew-ui-swf-hidepanel }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">hidePanel</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Hide an existing retained native SWF panel without removing its state or callbacks.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when hidden
</div>

</div>

### setPanelVisible {: .api-func-heading #mew-ui-swf-setpanelvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">setPanelVisible</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">visible</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Explicitly set visibility on an existing retained native SWF panel.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier
- <span class="api-param-name">visible</span> <span class="api-type">boolean</span>: True to show, false to hide

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### isPanelVisible {: .api-func-heading #mew-ui-swf-ispanelvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">isPanelVisible</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the named native SWF panel exists and is visible.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `visible`: Current visibility state
</div>

</div>

### removePanel {: .api-func-heading #mew-ui-swf-removepanel }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">removePanel</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Remove a retained native SWF panel and detach its action callback.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True when removed
</div>

</div>

### onPanelAction {: .api-func-heading #mew-ui-swf-onpanelaction }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">onPanelAction</span><span class="sig-punct">(</span><br>    <span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">callback?</span><span class="sig-punct">:</span> <span class="sig-type">fun(widgetId: string, payload: table&lt;string, any&gt;, panelId: string)</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Register (or pass `nil` to clear) a widget action callback on a retained native SWF panel.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier
- <span class="api-param-name">callback</span> <span class="api-type">fun(widgetId: string, payload: table&lt;string, any&gt;, panelId: string)</span> *(optional)*: Callback receiving `(widgetId, payloadTable, panelId)`, or `nil` to detach

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### toast {: .api-func-heading #mew-ui-swf-toast }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">toast</span><span class="sig-punct">(</span><span class="sig-param">message</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">durationMs?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">kind?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Display a stacked click-through native SWF toast notification.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">message</span> <span class="api-type">string</span>: Toast notification text
- <span class="api-param-name">durationMs</span> <span class="api-type">integer</span> *(optional)*: Display duration in milliseconds (default `3500`)
- <span class="api-param-name">kind</span> <span class="api-type">integer</span> *(optional)*: Toast accent kind (`0`=info, `1`=error, `2`=success, `3`=accent; default `3`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued
</div>

</div>

### openScene {: .api-func-heading #mew-ui-swf-openscene }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">openScene</span><span class="sig-punct">(</span><br>    <span class="sig-param">sceneName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">sortDepth?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">blockUnderlying?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Create a dedicated native Flash/SWF `Scene` with a `48`-layer `RenderCore` and `1280x720` virtual `Camera`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">sceneName</span> <span class="api-type">string</span>: Unique custom SWF scene name
- <span class="api-param-name">sortDepth</span> <span class="api-type">number</span> *(optional)*: Optional scene sort depth (default `999985.0`)
- <span class="api-param-name">blockUnderlying</span> <span class="api-type">boolean</span> *(optional)*: When true, blocks pointer input on underlying scenes while open

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when opened
</div>

</div>

### closeScene {: .api-func-heading #mew-ui-swf-closescene }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">closeScene</span><span class="sig-punct">(</span><span class="sig-param">sceneName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Close and destroy a custom native SWF scene opened by `mew.ui.swf.openScene`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">sceneName</span> <span class="api-type">string</span>: Custom SWF scene name

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when closed
</div>

</div>

### addClip {: .api-func-heading #mew-ui-swf-addclip }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">addClip</span><span class="sig-punct">(</span><br>    <span class="sig-param">sceneName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">clipSymbol</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">sx?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">sy?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">layer?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">alpha?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Instantiate an exported Flash symbol (`Renderer`) inside a custom SWF scene and return its element handle (`0` on failure).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">sceneName</span> <span class="api-type">string</span>: Target custom SWF scene name
- <span class="api-param-name">clipSymbol</span> <span class="api-type">string</span>: Exported SWF clip/symbol name (for example `"InventoryGridBGBox"`)
- <span class="api-param-name">x</span> <span class="api-type">number</span>: Virtual X position (`0..1280`)
- <span class="api-param-name">y</span> <span class="api-type">number</span>: Virtual Y position (`0..720`)
- <span class="api-param-name">sx</span> <span class="api-type">number</span> *(optional)*: Horizontal scale (default `1.0`)
- <span class="api-param-name">sy</span> <span class="api-type">number</span> *(optional)*: Vertical scale (default `sx`)
- <span class="api-param-name">layer</span> <span class="api-type">integer</span> *(optional)*: Render layer (`0..47`, default `32`)
- <span class="api-param-name">alpha</span> <span class="api-type">number</span> *(optional)*: Opacity (`0.0..1.0`, default `1.0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `handle`: Element handle (`> 0` on success, `0` on failure)
</div>

</div>

### addText {: .api-func-heading #mew-ui-swf-addtext }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">addText</span><span class="sig-punct">(</span><br>    <span class="sig-param">sceneName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">scale?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">layer?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">r?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">g?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">b?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">a?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Instantiate a native Flash `DynamicTextBox` label inside a custom SWF scene and return its element handle (`0` on failure).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">sceneName</span> <span class="api-type">string</span>: Target custom SWF scene name
- <span class="api-param-name">text</span> <span class="api-type">string</span>: Initial label text
- <span class="api-param-name">x</span> <span class="api-type">number</span>: Virtual center X position (`0..1280`)
- <span class="api-param-name">y</span> <span class="api-type">number</span>: Virtual center Y position (`0..720`)
- <span class="api-param-name">scale</span> <span class="api-type">number</span> *(optional)*: Text scale multiplier (default `1.2`)
- <span class="api-param-name">layer</span> <span class="api-type">integer</span> *(optional)*: Render layer (`0..47`, default `38`)
- <span class="api-param-name">r</span> <span class="api-type">number</span> *(optional)*: Red channel (`0.0..1.0`, default `0.12`)
- <span class="api-param-name">g</span> <span class="api-type">number</span> *(optional)*: Green channel (`0.0..1.0`, default `0.10`)
- <span class="api-param-name">b</span> <span class="api-type">number</span> *(optional)*: Blue channel (`0.0..1.0`, default `0.08`)
- <span class="api-param-name">a</span> <span class="api-type">number</span> *(optional)*: Alpha channel (`0.0..1.0`, default `1.0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `handle`: Element handle (`> 0` on success, `0` on failure)
</div>

</div>

### setText {: .api-func-heading #mew-ui-swf-settext }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">setText</span><span class="sig-punct">(</span><span class="sig-param">handle</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Update the text of a custom SWF text element handle.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">handle</span> <span class="api-type">integer</span>: Handle returned by `mew.ui.swf.addText`
- <span class="api-param-name">text</span> <span class="api-type">string</span>: Replacement text

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued
</div>

</div>

### setColor {: .api-func-heading #mew-ui-swf-setcolor }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">setColor</span><span class="sig-punct">(</span><br>    <span class="sig-param">handle</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">r</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">g</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">b</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">,</span><br>    <span class="sig-param">a?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Update the RGBA tint or text color of a custom SWF element handle.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">handle</span> <span class="api-type">integer</span>: Element handle returned by `addClip` or `addText`
- <span class="api-param-name">r</span> <span class="api-type">number</span>: Red multiplier (`0.0..2.0`)
- <span class="api-param-name">g</span> <span class="api-type">number</span>: Green multiplier (`0.0..2.0`)
- <span class="api-param-name">b</span> <span class="api-type">number</span>: Blue multiplier (`0.0..2.0`)
- <span class="api-param-name">a</span> <span class="api-type">number</span> *(optional)*: Alpha multiplier (`0.0..1.0`, default `1.0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued
</div>

</div>

### setPos {: .api-func-heading #mew-ui-swf-setpos }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">setPos</span><span class="sig-punct">(</span><span class="sig-param">handle</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">, </span><span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Move a custom SWF element handle to virtual coordinates `(x, y)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">handle</span> <span class="api-type">integer</span>: Element handle returned by `addClip` or `addText`
- <span class="api-param-name">x</span> <span class="api-type">number</span>: Virtual X position (`0..1280`)
- <span class="api-param-name">y</span> <span class="api-type">number</span>: Virtual Y position (`0..720`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued
</div>

</div>

### setScale {: .api-func-heading #mew-ui-swf-setscale }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">setScale</span><span class="sig-punct">(</span><span class="sig-param">handle</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">sx</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">, </span><span class="sig-param">sy</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Resize a custom SWF element handle to scale `(sx, sy)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">handle</span> <span class="api-type">integer</span>: Element handle returned by `addClip` or `addText`
- <span class="api-param-name">sx</span> <span class="api-type">number</span>: Horizontal scale
- <span class="api-param-name">sy</span> <span class="api-type">number</span>: Vertical scale

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued
</div>

</div>

### setVisible {: .api-func-heading #mew-ui-swf-setvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">setVisible</span><span class="sig-punct">(</span><span class="sig-param">handle</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">visible</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Show or hide a custom SWF element handle.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">handle</span> <span class="api-type">integer</span>: Element handle returned by `addClip` or `addText`
- <span class="api-param-name">visible</span> <span class="api-type">boolean</span>: True to show, false to hide

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued
</div>

</div>

### gotoFrame {: .api-func-heading #mew-ui-swf-gotoframe }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.swf.</span><span class="sig-name">gotoFrame</span><span class="sig-punct">(</span><br>    <span class="sig-param">handle</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">frameOrLabel</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">childName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Seek a custom SWF clip (or named child `MovieClip`) to a frame number or frame label and stop playback.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">handle</span> <span class="api-type">integer</span>: Element handle returned by `mew.ui.swf.addClip`
- <span class="api-param-name">frameOrLabel</span> <span class="api-type">integer | string</span>: 1-based frame index or Flash frame label string
- <span class="api-param-name">childName</span> <span class="api-type">string</span> *(optional)*: Optional child `MovieClip` instance name inside the clip

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when queued
</div>

</div>

## `mew.ui.panel`: Retained JSON Panels (Native SWF & Dev Overlay) {: #mew-ui-panel }

Create and update interactive retained JSON panels routed by default to Mewgenics's native Flash/SWF renderer for player-facing UI (or OpenGL Dear ImGui when specifying `renderer = "imgui"` for developer tools). Supports `theme = "dark"`, `focusWidget`, `forceValue`, and `clear` on input widgets. Lua-owned panels and action callbacks are automatically cleaned up when Lua mods reload.

```lua
mew.ui.panel.upsert("boss_status", {
    title = "Raid Boss",
    anchor = "top_center",
    width = 460,
    accentKind = 1,
    visible = true,
    widgets = {
        { type = "heading", text = "SHARED BOSS ENCOUNTER", align = "center" },
        { type = "progress", fraction = 0.65, overlayText = "650 / 1000 HP" },
        {
            type = "row",
            widgets = {
                { type = "button", id = "ready", label = "Ready", accent = true },
                { type = "button", id = "close", label = "Close" },
            },
        },
    },
})

mew.ui.panel.onAction("boss_status", function(widgetId, payload, panelId)
    if widgetId == "close" then
        mew.ui.panel.hide(panelId)
    elseif widgetId == "ready" then
        mew.ui.toast("Marked ready!", 2500, 2)
    end
end)
```

<div class="api-jump-list"><a href="#mew-ui-panel-isavailable">isAvailable</a><a href="#mew-ui-panel-upsert">upsert</a><a href="#mew-ui-panel-show">show</a><a href="#mew-ui-panel-hide">hide</a><a href="#mew-ui-panel-setvisible">setVisible</a><a href="#mew-ui-panel-isvisible">isVisible</a><a href="#mew-ui-panel-remove">remove</a><a href="#mew-ui-panel-onaction">onAction</a></div>

### isAvailable {: .api-func-heading #mew-ui-panel-isavailable }
<div class="api-sig"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">isAvailable</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true once the in-game OpenGL Dear ImGui overlay context is initialized and ready to render panels.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `available`: True when the in-game OpenGL overlay is active
</div>

</div>

### upsert {: .api-func-heading #mew-ui-panel-upsert }
<div class="api-sig"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">upsert</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">spec</span><span class="sig-punct">:</span> <span class="sig-type"><a href="#struct-mewoverlaypanelspec">MewOverlayPanelSpec</a> | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Create or update a retained in-game overlay panel in-place using either a Lua spec table or a raw JSON string.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier (for example `"my_mod_hud"`)
- <span class="api-param-name">spec</span> <span class="api-type"><a href="#struct-mewoverlaypanelspec">MewOverlayPanelSpec</a> | string</span>: Panel specification table (automatically JSON-encoded) or raw JSON object string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the panel was created or updated cleanly
</div>

</div>

### show {: .api-func-heading #mew-ui-panel-show }
<div class="api-sig"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">show</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Show an existing retained overlay panel.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the panel existed and was shown
</div>

</div>

### hide {: .api-func-heading #mew-ui-panel-hide }
<div class="api-sig"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">hide</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Hide an existing retained overlay panel without deleting its state or callbacks.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the panel existed and was hidden
</div>

</div>

### setVisible {: .api-func-heading #mew-ui-panel-setvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">setVisible</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">visible</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Explicitly set visibility on an existing retained overlay panel.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier
- <span class="api-param-name">visible</span> <span class="api-type">boolean</span>: True to show, false to hide

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when visibility was updated
</div>

</div>

### isVisible {: .api-func-heading #mew-ui-panel-isvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">isVisible</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the named retained overlay panel exists and is currently visible.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `visible`: Current visibility state
</div>

</div>

### remove {: .api-func-heading #mew-ui-panel-remove }
<div class="api-sig"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">remove</span><span class="sig-punct">(</span><span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Remove a retained overlay panel and detach any Lua action callback registered for it.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True when the panel existed and was removed
</div>

</div>

### onAction {: .api-func-heading #mew-ui-panel-onaction }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.ui.panel.</span><span class="sig-name">onAction</span><span class="sig-punct">(</span><br>    <span class="sig-param">panelId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">callback?</span><span class="sig-punct">:</span> <span class="sig-type">fun(widgetId: string, payload: table&lt;string, any&gt;, panelId: string)</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Register (or pass `nil` to clear) a widget action callback for a retained overlay panel. Invoked safely on the main game thread whenever a button is clicked, a form control changes, or a closable panel closes (`"__close__"`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">panelId</span> <span class="api-type">string</span>: Unique panel identifier
- <span class="api-param-name">callback</span> <span class="api-type">fun(widgetId: string, payload: table&lt;string, any&gt;, panelId: string)</span> *(optional)*: Callback receiving `(widgetId, payloadTable, panelId)`, or `nil` to detach

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the callback binding was updated
</div>

</div>

## `mew.ui.mewui`: Optional `mew_ui_api.dll` Bridge {: #mew-ui-mewui }

Optional runtime bridge to `mewgenics-ui-api` (`mew_ui_api.dll`) when installed alongside ModTheMew. Check `mew.ui.mewui.available()` before calling widget helpers.

<div class="api-jump-list"><a href="#mew-ui-mewui-available">available</a><a href="#mew-ui-mewui-status">status</a><a href="#mew-ui-mewui-bindscene">bindScene</a><a href="#mew-ui-mewui-log">log</a><a href="#mew-ui-mewui-settext">setText</a><a href="#mew-ui-mewui-setvisible">setVisible</a></div>

### available {: .api-func-heading #mew-ui-mewui-available }
<div class="api-sig"><span class="sig-ns">mew.ui.mewui.</span><span class="sig-name">available</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `Pseudonym-Tim/mewgenics-ui-api` (`mew_ui_api.dll`) is loaded in the process.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `available`: True when `mew_ui_api.dll` is present
</div>

</div>

### status {: .api-func-heading #mew-ui-mewui-status }
<div class="api-sig"><span class="sig-ns">mew.ui.mewui.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return a human-readable diagnostic status string for the `mew_ui_api.dll` bridge.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `summary`: Bridge status summary
</div>

</div>

### bindScene {: .api-func-heading #mew-ui-mewui-bindscene }
<div class="api-sig"><span class="sig-ns">mew.ui.mewui.</span><span class="sig-name">bindScene</span><span class="sig-punct">(</span><span class="sig-param">sceneName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Bind the optional `mew_ui_api.dll` bridge to the named Flash/SWF scene.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">sceneName</span> <span class="api-type">string</span>: Target scene identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when scene binding succeeded
</div>

</div>

### log {: .api-func-heading #mew-ui-mewui-log }
<div class="api-sig"><span class="sig-ns">mew.ui.mewui.</span><span class="sig-name">log</span><span class="sig-punct">(</span><span class="sig-param">message</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Write a diagnostic log message through the `mew_ui_api.dll` logging sink.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">message</span> <span class="api-type">string</span>: Log message text

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when forwarded to `mew_ui_api.dll`
</div>

</div>

### setText {: .api-func-heading #mew-ui-mewui-settext }
<div class="api-sig"><span class="sig-ns">mew.ui.mewui.</span><span class="sig-name">setText</span><span class="sig-punct">(</span><span class="sig-param">elementPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set text on a Flash/SWF display element path managed by `mew_ui_api.dll`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">elementPath</span> <span class="api-type">string</span>: Dot-delimited Flash element path
- <span class="api-param-name">text</span> <span class="api-type">string</span>: New display text

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when element text was updated
</div>

</div>

### setVisible {: .api-func-heading #mew-ui-mewui-setvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.mewui.</span><span class="sig-name">setVisible</span><span class="sig-punct">(</span><span class="sig-param">elementPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">visible</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Show or hide a Flash/SWF display element path managed by `mew_ui_api.dll`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">elementPath</span> <span class="api-type">string</span>: Dot-delimited Flash element path
- <span class="api-param-name">visible</span> <span class="api-type">boolean</span>: True to show, false to hide

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when visibility was updated
</div>

</div>

## `mew.timers`: Main-Thread Scheduler & Frame Clock {: #mew-timers }

Schedule one-shot, repeating, or next-frame callbacks safely on the main game thread.

<div class="api-jump-list"><a href="#mew-timers-after">after</a><a href="#mew-timers-every">every</a><a href="#mew-timers-nexttick">nextTick</a><a href="#mew-timers-cancel">cancel</a><a href="#mew-timers-count">count</a><a href="#mew-timers-nowms">nowMs</a><a href="#mew-timers-framecount">frameCount</a></div>

### after {: .api-func-heading #mew-timers-after }
<div class="api-sig"><span class="sig-ns">mew.timers.</span><span class="sig-name">after</span><span class="sig-punct">(</span><span class="sig-param">delayMs</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun()</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Run `fn` once on the main game thread after `delayMs` milliseconds.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">delayMs</span> <span class="api-type">integer</span>: Delay in milliseconds (`>= 0`)
- <span class="api-param-name">fn</span> <span class="api-type">fun()</span>: Callback executed on the main game thread

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `timerId`: Handle accepted by `mew.timers.cancel`
</div>

```lua
mew.timers.after(1500, function()
    mew.ui.toast("1.5 seconds elapsed on frame #" .. tostring(mew.timers.frameCount()))
end)
```

</div>

### every {: .api-func-heading #mew-timers-every }
<div class="api-sig"><span class="sig-ns">mew.timers.</span><span class="sig-name">every</span><span class="sig-punct">(</span><span class="sig-param">intervalMs</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun()</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Run `fn` repeatedly on the main game thread every `intervalMs` milliseconds (`>= 16`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">intervalMs</span> <span class="api-type">integer</span>: Repeat interval in milliseconds (clamped `>= 16`)
- <span class="api-param-name">fn</span> <span class="api-type">fun()</span>: Callback executed on each tick interval

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `timerId`: Handle accepted by `mew.timers.cancel`
</div>

</div>

### nextTick {: .api-func-heading #mew-timers-nexttick }
<div class="api-sig"><span class="sig-ns">mew.timers.</span><span class="sig-name">nextTick</span><span class="sig-punct">(</span><span class="sig-param">fn</span><span class="sig-punct">:</span> <span class="sig-type">fun()</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Run `fn` once on the very next main game-thread frame.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">fn</span> <span class="api-type">fun()</span>: Callback executed on the next frame

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `timerId`: Handle accepted by `mew.timers.cancel`
</div>

</div>

### cancel {: .api-func-heading #mew-timers-cancel }
<div class="api-sig"><span class="sig-ns">mew.timers.</span><span class="sig-name">cancel</span><span class="sig-punct">(</span><span class="sig-param">timerId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Cancel a scheduled one-shot or repeating timer.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">timerId</span> <span class="api-type">integer</span>: Handle returned by `after`, `every`, or `nextTick`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True if timer existed and was canceled
</div>

</div>

### count {: .api-func-heading #mew-timers-count }
<div class="api-sig"><span class="sig-ns">mew.timers.</span><span class="sig-name">count</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return count of currently active timers.

</div>

### nowMs {: .api-func-heading #mew-timers-nowms }
<div class="api-sig"><span class="sig-ns">mew.timers.</span><span class="sig-name">nowMs</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">number</span></div>
<div class="api-body" markdown="1">

Return monotonic milliseconds since ModTheMew boot.

</div>

### frameCount {: .api-func-heading #mew-timers-framecount }
<div class="api-sig"><span class="sig-ns">mew.timers.</span><span class="sig-name">frameCount</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">number</span></div>
<div class="api-body" markdown="1">

Return total main-thread frames pumped since ModTheMew boot.

</div>

## `mew.input`: Global Hotkeys & Client Window Helpers {: #mew-input }

Register rising-edge hotkey combinations (`"F6"`, `"Ctrl+Shift+M"`), poll held keys, or send synthetic clicks and keystrokes for automation.

<div class="api-jump-list"><a href="#mew-input-click">click</a><a href="#mew-input-clickpct">clickPct</a><a href="#mew-input-rightclick">rightClick</a><a href="#mew-input-key">key</a><a href="#mew-input-screensize">screenSize</a><a href="#mew-input-onkey">onKey</a><a href="#mew-input-offkey">offKey</a><a href="#mew-input-iskeydown">isKeyDown</a><a href="#mew-input-listkeys">listKeys</a></div>

### click {: .api-func-heading #mew-input-click }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">click</span><span class="sig-punct">(</span><span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Send a synthetic left mouse click at client window pixel coordinates `(x, y)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">x</span> <span class="api-type">integer</span>: Client X pixel coordinate
- <span class="api-param-name">y</span> <span class="api-type">integer</span>: Client Y pixel coordinate

</div>

</div>

### clickPct {: .api-func-heading #mew-input-clickpct }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">clickPct</span><span class="sig-punct">(</span><span class="sig-param">xPct</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">, </span><span class="sig-param">yPct</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Send a synthetic left mouse click at normalized client window percentages (`0.0`..`1.0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">xPct</span> <span class="api-type">number</span>: Horizontal window fraction (`0.0`..`1.0`)
- <span class="api-param-name">yPct</span> <span class="api-type">number</span>: Vertical window fraction (`0.0`..`1.0`)

</div>

</div>

### rightClick {: .api-func-heading #mew-input-rightclick }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">rightClick</span><span class="sig-punct">(</span><span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Send a synthetic right mouse click at client window pixel coordinates `(x, y)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">x</span> <span class="api-type">integer</span>: Client X pixel coordinate
- <span class="api-param-name">y</span> <span class="api-type">integer</span>: Client Y pixel coordinate

</div>

</div>

### key {: .api-func-heading #mew-input-key }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">key</span><span class="sig-punct">(</span><span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Send a synthetic key press for a named key (`"space"`, `"escape"`, `"tab"`, `"enter"`, `"1"`..`"5"`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">name</span> <span class="api-type">string</span>: Case-insensitive key name

</div>

</div>

### screenSize {: .api-func-heading #mew-input-screensize }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">screenSize</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="../combat/#struct-mewboardsize">MewBoardSize</a></span></div>
<div class="api-body" markdown="1">

Return the game window client area dimensions `{ width, height }` in pixels.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="../combat/#struct-mewboardsize">MewBoardSize</a></span> `size`: Client window pixel dimensions
</div>

</div>

### onKey {: .api-func-heading #mew-input-onkey }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">onKey</span><span class="sig-punct">(</span><span class="sig-param">spec</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">callback</span><span class="sig-punct">:</span> <span class="sig-type">fun(spec: string)</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer, string</span></div>
<div class="api-body" markdown="1">

Register a rising-edge global hotkey (`"F6"`, `"Ctrl+R"`, `"Alt+1"`, `"Ctrl+Shift+D"`) invoked safely on the main game thread.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">spec</span> <span class="api-type">string</span>: Key combination spec (for example `"F6"`, `"Ctrl+Shift+M"`)
- <span class="api-param-name">callback</span> <span class="api-type">fun(spec: string)</span>: Handler invoked when the hotkey is pressed

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">integer</span> `hotkeyId`
2. <span class="api-type">string</span> `errorOrEmpty`

</div>

```lua
mew.input.onKey("Ctrl+Shift+S", function()
    local nextSpeed = (mew.combat.combatSpeed() or 1.0) > 1.5 and 1.0 or 2.5
    mew.combat.setCombatSpeed(nextSpeed)
    mew.ui.toast("Combat speed: " .. tostring(nextSpeed) .. "x", 2000)
end)
```

</div>

### offKey {: .api-func-heading #mew-input-offkey }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">offKey</span><span class="sig-punct">(</span><span class="sig-param">hotkeyId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Unregister a hotkey created by `mew.input.onKey`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">hotkeyId</span> <span class="api-type">integer</span>: Handle returned by `mew.input.onKey`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True if hotkey existed and was removed
</div>

</div>

### isKeyDown {: .api-func-heading #mew-input-iskeydown }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">isKeyDown</span><span class="sig-punct">(</span><span class="sig-param">spec</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true if the specified key/modifier combination is currently held down.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">spec</span> <span class="api-type">string</span>: Key combination spec to query

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `down`: True while held
</div>

</div>

### listKeys {: .api-func-heading #mew-input-listkeys }
<div class="api-sig"><span class="sig-ns">mew.input.</span><span class="sig-name">listKeys</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewhotkeyinfo">MewHotkeyInfo</a>[]</span></div>
<div class="api-body" markdown="1">

List all registered Lua hotkeys.

</div>

## `mew.text`: Localization & Runtime String Overrides {: #mew-text }

Query the active game language and register runtime localization overrides individually or in batches.

```lua
mew.text.patch({
    MY_MOD_TITLE = "Chronomancer",
    MY_MOD_DESC = "Manipulates turn tempo and mana.",
})
```

<div class="api-jump-list"><a href="#mew-text-language">language</a><a href="#mew-text-set">set</a><a href="#mew-text-get">get</a><a href="#mew-text-remove">remove</a><a href="#mew-text-all">all</a><a href="#mew-text-patch">patch</a></div>

### language {: .api-func-heading #mew-text-language }
<div class="api-sig"><span class="sig-ns">mew.text.</span><span class="sig-name">language</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return active game localization language code (for example `"en"`).

</div>

### set {: .api-func-heading #mew-text-set }
<div class="api-sig"><span class="sig-ns">mew.text.</span><span class="sig-name">set</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Store a runtime localization / text override key-value pair.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Localization string key
- <span class="api-param-name">value</span> <span class="api-type">string</span>: Replacement text value

</div>

</div>

### get {: .api-func-heading #mew-text-get }
<div class="api-sig"><span class="sig-ns">mew.text.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string | nil</span></div>
<div class="api-body" markdown="1">

Read a stored text override by key (or `nil`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Localization string key

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string | nil</span> `value`: Override text, or `nil` if unset
</div>

</div>

### remove {: .api-func-heading #mew-text-remove }
<div class="api-sig"><span class="sig-ns">mew.text.</span><span class="sig-name">remove</span><span class="sig-punct">(</span><span class="sig-param">key</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Remove a text override by key.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">key</span> <span class="api-type">string</span>: Localization string key to remove

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True if override existed and was deleted
</div>

</div>

### all {: .api-func-heading #mew-text-all }
<div class="api-sig"><span class="sig-ns">mew.text.</span><span class="sig-name">all</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, string&gt;</span></div>
<div class="api-body" markdown="1">

Return a table of all active text overrides.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, string&gt;</span> `overrides`: Map of `key -> value`
</div>

</div>

### patch {: .api-func-heading #mew-text-patch }
<div class="api-sig"><span class="sig-ns">mew.text.</span><span class="sig-name">patch</span><span class="sig-punct">(</span><span class="sig-param">tbl</span><span class="sig-punct">:</span> <span class="sig-type">table&lt;string, string&gt;</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Batch-register multiple text overrides from a key-value table.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tbl</span> <span class="api-type">table&lt;string, string&gt;</span>: Map of localization keys to override strings

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Number of overrides applied
</div>

</div>

## `mew.audio`: Radio Music & FMOD Sound-Effect Sets {: #mew-audio }

Skip in-game radio songs, load custom FMOD sound-effect GON sets, and trigger named SFX.

<div class="api-jump-list"><a href="#mew-audio-nextsong">nextSong</a><a href="#mew-audio-loadsfxset">loadSfxSet</a><a href="#mew-audio-playsfx">playSfx</a><a href="#mew-audio-loadedsets">loadedSets</a><a href="#mew-audio-status">status</a></div>

### nextSong {: .api-func-heading #mew-audio-nextsong }
<div class="api-sig"><span class="sig-ns">mew.audio.</span><span class="sig-name">nextSong</span><span class="sig-punct">(</span><span class="sig-param">fadeSeconds?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Advance the in-game radio to the next song.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">fadeSeconds</span> <span class="api-type">number</span> *(optional)*: Crossfade duration in seconds (default `1.0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `queued`: True when queued on the audio controller
</div>

</div>

### loadSfxSet {: .api-func-heading #mew-audio-loadsfxset }
<div class="api-sig"><span class="sig-ns">mew.audio.</span><span class="sig-name">loadSfxSet</span><span class="sig-punct">(</span><span class="sig-param">gonPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">preload?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Load a GON sound-effect set into the audio engine.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">gonPath</span> <span class="api-type">string</span>: Virtual path to the SFX set GON file
- <span class="api-param-name">preload</span> <span class="api-type">boolean</span> *(optional)*: Preload audio buffers immediately when true (default `true`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `queued`: True when load request was queued
</div>

</div>

### playSfx {: .api-func-heading #mew-audio-playsfx }
<div class="api-sig"><span class="sig-ns">mew.audio.</span><span class="sig-name">playSfx</span><span class="sig-punct">(</span><span class="sig-param">sfxName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Emit `audio.playSfx` and play a named sound effect when console command context is ready.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">sfxName</span> <span class="api-type">string</span>: Sound effect identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when played
</div>

</div>

### loadedSets {: .api-func-heading #mew-audio-loadedsets }
<div class="api-sig"><span class="sig-ns">mew.audio.</span><span class="sig-name">loadedSets</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string[]</span></div>
<div class="api-body" markdown="1">

Return list of sound-effect GON sets observed loading since startup.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string[]</span> `sets`: Loaded SFX GON paths
</div>

</div>

### status {: .api-func-heading #mew-audio-status }
<div class="api-sig"><span class="sig-ns">mew.audio.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewaudiostatus">MewAudioStatus</a></span></div>
<div class="api-body" markdown="1">

Return live `AudioCore` and `MewsicController` capture status.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewaudiostatus">MewAudioStatus</a></span> `status`: Live audio controller readiness
</div>

</div>

## `mew.vfx`: Combat Speed, Banners & Effect Cleanup {: #mew-vfx }

Adjust combat animation speed, show banner notifications, and clear temporary visual cat effects.

<div class="api-jump-list"><a href="#mew-vfx-banner">banner</a><a href="#mew-vfx-combatspeed">combatSpeed</a><a href="#mew-vfx-setcombatspeed">setCombatSpeed</a><a href="#mew-vfx-cleareffects">clearEffects</a></div>

### banner {: .api-func-heading #mew-vfx-banner }
<div class="api-sig"><span class="sig-ns">mew.vfx.</span><span class="sig-name">banner</span><span class="sig-punct">(</span><span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">durationMs?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">kind?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Show a timed overlay/banner notification (`mew.ui.toast` alias).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">text</span> <span class="api-type">string</span>: Banner notification text
- <span class="api-param-name">durationMs</span> <span class="api-type">integer</span> *(optional)*: Display duration in milliseconds (default `3500`)
- <span class="api-param-name">kind</span> <span class="api-type">integer</span> *(optional)*: Banner highlight kind (`0`..`3`, default `3`)

</div>

</div>

### combatSpeed {: .api-func-heading #mew-vfx-combatspeed }
<div class="api-sig"><span class="sig-ns">mew.vfx.</span><span class="sig-name">combatSpeed</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">number</span></div>
<div class="api-body" markdown="1">

Read the live combat animation speed multiplier.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">number</span> `speed`: Current combat speed multiplier
</div>

</div>

### setCombatSpeed {: .api-func-heading #mew-vfx-setcombatspeed }
<div class="api-sig"><span class="sig-ns">mew.vfx.</span><span class="sig-name">setCombatSpeed</span><span class="sig-punct">(</span><span class="sig-param">mult</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the live combat animation speed multiplier (`0.1..16.0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">mult</span> <span class="api-type">number</span>: Target combat speed multiplier (`0.1`..`16.0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

### clearEffects {: .api-func-heading #mew-vfx-cleareffects }
<div class="api-sig"><span class="sig-ns">mew.vfx.</span><span class="sig-name">clearEffects</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Clear visual cat status VFX via engine command helper.

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewoverlaypanelspec">MewOverlayPanelSpec</a><a href="#struct-mewoverlaywidgetspec">MewOverlayWidgetSpec</a><a href="#struct-mewcustombuttoninfo">MewCustomButtonInfo</a><a href="#struct-mewhotkeyinfo">MewHotkeyInfo</a><a href="#struct-mewuibutton">MewUiButton</a><a href="#struct-mewaudiostatus">MewAudioStatus</a><a href="#struct-mewcapturederror">MewCapturedError</a></div>

### MewOverlayPanelSpec {: .api-struct-heading #struct-mewoverlaypanelspec }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `title` *(optional)* | <span class="api-type">string</span> | Optional panel title text |
| `anchor` *(optional)* | <span class="api-type">"top_center" &#124; "center" &#124; "top_left" &#124; "top_right" &#124; "bottom_center" &#124; "bottom_left" &#124; "bottom_right" &#124; "free" &#124; string</span> | Viewport anchor position (default `"center"`) |
| `offsetX` *(optional)* | <span class="api-type">number</span> | Horizontal pixel offset from the anchor position (default `0`) |
| `offsetY` *(optional)* | <span class="api-type">number</span> | Vertical pixel offset from the anchor position (default `0`) |
| `width` *(optional)* | <span class="api-type">number</span> | Panel width in logical pixels (default `420`) |
| `height` *(optional)* | <span class="api-type">number</span> | Panel height in logical pixels (`0` for auto-fit height) |
| `visible` *(optional)* | <span class="api-type">boolean</span> | Panel visibility (`true` by default; passing `true` re-shows a hidden or closed panel) |
| `draggable` *(optional)* | <span class="api-type">boolean</span> | Allow dragging the panel (defaults to `true` when `anchor == "free"`) |
| `closable` *(optional)* | <span class="api-type">boolean</span> | Show a title-bar close button that fires the `"__close__"` action (default `false`) |
| `titleBar` *(optional)* | <span class="api-type">boolean</span> | Render a title bar (defaults to `true` when `title` is non-empty) |
| `dimBackground` *(optional)* | <span class="api-type">boolean</span> | Render a dimmed backdrop behind the panel when true (default `false`) |
| `modal` *(optional)* | <span class="api-type">boolean</span> | Block underlying game clicks outside the panel when true (defaults to `dimBackground`) |
| `theme` *(optional)* | <span class="api-type">"parchment" &#124; "dark" &#124; string</span> | Visual panel theme (`"parchment"` default, or `"dark"` charcoal backdrop with crisp light text) |
| `darkTheme` *(optional)* | <span class="api-type">boolean</span> | Alias for `theme = "dark"` |
| `focusWidget` *(optional)* | <span class="api-type">string</span> | Optional `input_text` widget ID to focus automatically after upsert |
| `renderer` *(optional)* | <span class="api-type">"swf" &#124; "imgui" &#124; string</span> | Panel renderer (`"swf"` default for player UI; `"imgui"` reserved for developer tools) |
| `accentKind` *(optional)* | <span class="api-type">integer</span> | Accent stripe style (`0`=none, `1`=gold, `2`=crimson, `3`=blue; default `0`) |
| `widgets` *(optional)* | <span class="api-type"><a href="#struct-mewoverlaywidgetspec">MewOverlayWidgetSpec</a>[]</span> | Ordered list of widgets rendered inside the panel body |

</div>

### MewOverlayWidgetSpec {: .api-struct-heading #struct-mewoverlaywidgetspec }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `type` | <span class="api-type">"heading" &#124; "text" &#124; "button" &#124; "row" &#124; "separator" &#124; "progress" &#124; "input_text" &#124; "combo" &#124; "list" &#124; "checkbox" &#124; string</span> | Widget primitive kind |
| `id` *(optional)* | <span class="api-type">string</span> | Optional widget ID reported in action callbacks and form payload keys |
| `label` *(optional)* | <span class="api-type">string</span> | Display label for buttons, inputs, combos, lists, checkboxes, progress bars, or headings/text |
| `text` *(optional)* | <span class="api-type">string</span> | Display text for `heading` and `text` widgets (alias of `label`) |
| `align` *(optional)* | <span class="api-type">"left" &#124; "center" &#124; "right" &#124; string</span> | Optional text alignment for `heading` and `text` widgets |
| `placeholder` *(optional)* | <span class="api-type">string</span> | Placeholder hint text for `input_text` |
| `overlayText` *(optional)* | <span class="api-type">string</span> | Overlay text rendered inside a `progress` bar |
| `value` *(optional)* | <span class="api-type">string</span> | Initial or updated string value for `input_text` |
| `forceValue` *(optional)* | <span class="api-type">boolean</span> | When true, overwrite the live `input_text` buffer even if the spec string matches the previous spec value (useful to clear chat inputs on send) |
| `clear` *(optional)* | <span class="api-type">boolean</span> | Shorthand to clear an `input_text` buffer to `""` on upsert |
| `muted` *(optional)* | <span class="api-type">boolean</span> | Render text with dimmed secondary color when true |
| `wrap` *(optional)* | <span class="api-type">boolean</span> | Enable automatic text wrapping (default `true`) |
| `enabled` *(optional)* | <span class="api-type">boolean</span> | Enable or disable widget interaction (default `true`) |
| `readOnly` *(optional)* | <span class="api-type">boolean</span> | Make an `input_text` widget read-only when true |
| `accent` *(optional)* | <span class="api-type">boolean</span> | Highlight a `button` widget using the panel accent palette |
| `sameLine` *(optional)* | <span class="api-type">boolean</span> | Place this widget on the same horizontal line as the previous widget |
| `checked` *(optional)* | <span class="api-type">boolean</span> | Initial or updated toggle state for `checkbox` |
| `width` *(optional)* | <span class="api-type">number</span> | Optional widget width in logical pixels (`0` for auto) |
| `height` *(optional)* | <span class="api-type">number</span> | Optional widget height in logical pixels (`0` for auto) |
| `fraction` *(optional)* | <span class="api-type">number</span> | Progress fill ratio (`0.0`..`1.0`) for `progress` |
| `spacing` *(optional)* | <span class="api-type">number</span> | Horizontal spacing in pixels between child widgets inside a `row` (default `8`) |
| `maxLen` *(optional)* | <span class="api-type">integer</span> | Maximum input buffer length for `input_text` (`16`..`4096`, default `256`) |
| `selectedIndex` *(optional)* | <span class="api-type">integer</span> | 0-based selected item index for `combo` and `list` |
| `color` *(optional)* | <span class="api-type">string</span> | Optional `#RRGGBB` or `#RRGGBBAA` hex color override |
| `items` *(optional)* | <span class="api-type">string[]</span> | Option labels for `combo` and `list` widgets |
| `widgets` *(optional)* | <span class="api-type"><a href="#struct-mewoverlaywidgetspec">MewOverlayWidgetSpec</a>[]</span> | Child widgets laid out horizontally inside a `row` container |
| `children` *(optional)* | <span class="api-type"><a href="#struct-mewoverlaywidgetspec">MewOverlayWidgetSpec</a>[]</span> | Alias of `widgets` for child widgets inside a `row` container |

</div>

### MewCustomButtonInfo {: .api-struct-heading #struct-mewcustombuttoninfo }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">integer</span> | Handle returned by `mew.ui.addButton` |
| `scene` | <span class="api-type">"MainMenu" &#124; "House" &#124; "PauseMenu" &#124; string</span> | Target scene |
| `label` | <span class="api-type">string</span> | Visible SWF button text |
| `owner` | <span class="api-type">string</span> | Owning mod ID |
| `injected` | <span class="api-type">boolean</span> | True once cloned into the live Flash scene |

</div>

### MewHotkeyInfo {: .api-struct-heading #struct-mewhotkeyinfo }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">integer</span> | Handle returned by `mew.input.onKey` |
| `spec` | <span class="api-type">string</span> | Key combination (for example, `"Ctrl+Shift+D"`, `"F6"`) |
| `owner` | <span class="api-type">string</span> | Owning mod ID |

</div>

### MewUiButton {: .api-struct-heading #struct-mewuibutton }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `name` | <span class="api-type">string</span> | Internal role or button identifier |
| `label` | <span class="api-type">string</span> | Display or setup label text |
| `ptr` | <span class="api-type">string</span> | Hex pointer address |
| `state` | <span class="api-type">integer</span> | 0=Idle, 1=Hover, 2=Press, 4=Disabled |

</div>

### MewAudioStatus {: .api-struct-heading #struct-mewaudiostatus }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `audioCoreReady` | <span class="api-type">boolean</span> | True once `AudioCore*` has been captured |
| `mewsicReady` | <span class="api-type">boolean</span> | True once `MewsicController*` has been captured |
| `loadedSetCount` | <span class="api-type">integer</span> | Number of loaded sound effect sets observed |
| `loadedSets` | <span class="api-type">string[]</span> | Loaded SFX GON paths |

</div>

### MewCapturedError {: .api-struct-heading #struct-mewcapturederror }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `time` | <span class="api-type">string</span> | UTC or session timestamp |
| `kind` | <span class="api-type">string</span> | Error source ("MessageBox", "VEH", "Eval", "ModLoader", etc.) |
| `title` | <span class="api-type">string</span> | Dialog title or mod context |
| `text` | <span class="api-type">string</span> | Full error message and stack trace |

</div>
