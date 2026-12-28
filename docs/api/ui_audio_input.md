# UI, Native Buttons, Audio, VFX, Timers & Input API

Inject native menu buttons into Mewgenics screens, display timed toasts and confirmation prompts, schedule main-thread timers, bind global hotkeys, override localization text, and control radio music, SFX, and combat speed.

!!! note "Main-Thread Dispatch"
    Callbacks registered through `mew.ui.addButton`, `mew.ui.confirm`, `mew.timers.*`, and `mew.input.onKey` execute safely on the main game thread.

## `mew.ui`: Menu Buttons, Toasts, Prompts, F8 HUD & F9 VS Lobby {: #mew-ui }

Create native menu buttons, show notifications and prompts, control the F8 Console HUD, Script Editor, and F9 VS Lobby, and automate UI interactions.

<div class="api-jump-list"><a href="#mew-ui-show">show</a><a href="#mew-ui-hide">hide</a><a href="#mew-ui-toggle">toggle</a><a href="#mew-ui-isvisible">isVisible</a><a href="#mew-ui-setstatus">setStatus</a><a href="#mew-ui-log">log</a><a href="#mew-ui-scripttoggle">scriptToggle</a><a href="#mew-ui-scriptshow">scriptShow</a><a href="#mew-ui-scripthide">scriptHide</a><a href="#mew-ui-lobbytoggle">lobbyToggle</a><a href="#mew-ui-lobbyvisible">lobbyVisible</a><a href="#mew-ui-lobbyrefresh">lobbyRefresh</a><a href="#mew-ui-lobbystatus">lobbyStatus</a><a href="#mew-ui-lobbysetbanner">lobbySetBanner</a><a href="#mew-ui-lobbysetroomcode">lobbySetRoomCode</a><a href="#mew-ui-buttons">buttons</a><a href="#mew-ui-clickbutton">clickButton</a><a href="#mew-ui-errors">errors</a><a href="#mew-ui-setautodismissdialogs">setAutoDismissDialogs</a><a href="#mew-ui-addbutton">addButton</a><a href="#mew-ui-removebutton">removeButton</a><a href="#mew-ui-listbuttons">listButtons</a><a href="#mew-ui-toast">toast</a><a href="#mew-ui-activetoast">activeToast</a><a href="#mew-ui-confirm">confirm</a></div>

### Custom Menu Buttons, Toasts & Prompts

Inject native menu buttons, show non-blocking toast banners, and ask Yes/No confirmations.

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

Display a non-blocking timed notification toast in the ModTheMew HUD/Lobby status banner and emit `ui.toast`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">message</span> <span class="api-type">string</span>: Toast notification text
- <span class="api-param-name">durationMs</span> <span class="api-type">integer</span> *(optional)*: Display duration in milliseconds (default `3500`)
- <span class="api-param-name">kind</span> <span class="api-type">integer</span> *(optional)*: Banner highlight kind (`0`..`3`, default `3`)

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

### F8 HUD & Pop-Out Script Editor

Show, hide, log to, and update the ModTheMew F8 Console HUD and multi-line Lua Script Editor.

#### show {: .api-func-heading #mew-ui-show }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">show</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Show the native Win32 F8 ModTheMew Console & Status HUD window.

</div>

#### hide {: .api-func-heading #mew-ui-hide }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">hide</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Hide the native Win32 F8 ModTheMew Console & Status HUD window.

</div>

#### toggle {: .api-func-heading #mew-ui-toggle }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">toggle</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Toggle visibility of the native Win32 F8 ModTheMew Console & Status HUD window.

</div>

#### isVisible {: .api-func-heading #mew-ui-isvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">isVisible</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the native Win32 F8 Console & Status HUD window is currently visible.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `visible`: Current HUD visibility
</div>

</div>

#### setStatus {: .api-func-heading #mew-ui-setstatus }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">setStatus</span><span class="sig-punct">(</span><span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Update the custom status text banner inside the F8 ModTheMew HUD window.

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

Toggle the pop-out resizable Win32 Multi-Line Lua Script Editor window.

</div>

#### scriptShow {: .api-func-heading #mew-ui-scriptshow }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">scriptShow</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Show the pop-out Win32 Multi-Line Lua Script Editor window.

</div>

#### scriptHide {: .api-func-heading #mew-ui-scripthide }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">scriptHide</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Hide the pop-out Win32 Multi-Line Lua Script Editor window.

</div>

### F9 VS Lobby

Control the Retired-Cat VS Draft and Matchmaking Lobby window.

#### lobbyToggle {: .api-func-heading #mew-ui-lobbytoggle }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">lobbyToggle</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Toggle the native Win32 Retired-Cat VS Draft & Match Lobby window (`F9`).

</div>

#### lobbyVisible {: .api-func-heading #mew-ui-lobbyvisible }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">lobbyVisible</span><span class="sig-punct">(</span><span class="sig-param">visible?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Query or set visibility of the Win32 Retired-Cat VS Draft & Match Lobby window (`F9`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">visible</span> <span class="api-type">boolean</span> *(optional)*: Optional boolean to show (`true`) or hide (`false`) the window

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `isVisible`: Current visibility state
</div>

</div>

#### lobbyRefresh {: .api-func-heading #mew-ui-lobbyrefresh }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">lobbyRefresh</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Repopulate the Win32 VS Lobby retired-cat listbox from `CatDatabase`.

</div>

#### lobbyStatus {: .api-func-heading #mew-ui-lobbystatus }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">lobbyStatus</span><span class="sig-punct">(</span><span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Update the status bar text inside the Win32 VS Lobby window.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">text</span> <span class="api-type">string</span>: Status bar message text

</div>

</div>

#### lobbySetBanner {: .api-func-heading #mew-ui-lobbysetbanner }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">lobbySetBanner</span><span class="sig-punct">(</span><span class="sig-param">text</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">highlightKind?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Set or clear the highlighted victory / matchmaking alert banner inside the Win32 VS Lobby (`0`=none, `1`=P1 win, `2`=P2 win, `3`=match alert).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">text</span> <span class="api-type">string</span>: Banner text (pass `""` to clear)
- <span class="api-param-name">highlightKind</span> <span class="api-type">integer</span> *(optional)*: Banner highlight style (`0`..`3`; default `0`)

</div>

</div>

#### lobbySetRoomCode {: .api-func-heading #mew-ui-lobbysetroomcode }
<div class="api-sig"><span class="sig-ns">mew.ui.</span><span class="sig-name">lobbySetRoomCode</span><span class="sig-punct">(</span><span class="sig-param">code</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Set the 4-character Room Code displayed inside the Win32 VS Lobby.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">code</span> <span class="api-type">string</span>: 4-character room code string

</div>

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

## `mew.menu`: Title, House & Pause Arena Launcher {: #mew-menu }

Enter and exit save-isolated VS Battle Arenas directly from the Title Screen or House without launch options and without modifying campaign saves.

### openVsArena {: .api-func-heading #mew-menu-openvsarena }
<div class="api-sig"><span class="sig-ns">mew.menu.</span><span class="sig-name">openVsArena</span><span class="sig-punct">(</span><span class="sig-param">showLobby?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Open the save-isolated zero-`-dev_mode` VS Battle Arena from Title Screen or House (suspending origin scene non-destructively).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">showLobby</span> <span class="api-type">boolean</span> *(optional)*: Default true

</div>

</div>

### leaveVsArena {: .api-func-heading #mew-menu-leavevsarena }
<div class="api-sig"><span class="sig-ns">mew.menu.</span><span class="sig-name">leaveVsArena</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Exit the ModTheMew VS Battle Arena and resume the suspended origin scene (`"MainMenu"` or `"House"`) with zero campaign save mutation.

</div>

### state {: .api-func-heading #mew-menu-state }
<div class="api-sig"><span class="sig-ns">mew.menu.</span><span class="sig-name">state</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewmenustate">MewMenuState</a></span></div>
<div class="api-body" markdown="1">

Inspect the built-in native Title/Pause `"VERSUS / CO-OP"` menu hooks and active foreground scene state.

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

<div class="api-jump-list"><a href="#struct-mewcustombuttoninfo">MewCustomButtonInfo</a><a href="#struct-mewhotkeyinfo">MewHotkeyInfo</a><a href="#struct-mewuibutton">MewUiButton</a><a href="#struct-mewmenustate">MewMenuState</a><a href="#struct-mewaudiostatus">MewAudioStatus</a><a href="#struct-mewcapturederror">MewCapturedError</a></div>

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

### MewMenuState {: .api-struct-heading #struct-mewmenustate }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `installed` | <span class="api-type">boolean</span> | True when `InGameMenu` hooks have been initialized |
| `hooksOk` | <span class="api-type">boolean</span> | True when all required menu scene hooks resolved cleanly |
| `inVsBattle` | <span class="api-type">boolean</span> | True when inside a ModTheMew zero-`-dev_mode` VS Battle scene |
| `originScene` | <span class="api-type">string</span> | Suspended origin scene (`"MainMenu"`, `"House"`, or `""`) |
| `titleButtonInjected` | <span class="api-type">boolean</span> | True once native `"VERSUS / CO-OP"` button is live on Title Screen |
| `houseButtonInjected` | <span class="api-type">boolean</span> | True once native `"GAUNTLET / MP"` button is live on House Screen |
| `pauseButtonInjected` | <span class="api-type">boolean</span> | True once native `"VERSUS / CO-OP"` / `"LEAVE VS MATCH"` button was configured on Pause Menu |
| `activeScene` | <span class="api-type">string</span> | Active foreground scene (`"MainMenu"`, `"House"`, `"Battle"`, etc.) |
| `hasDirector` | <span class="api-type">boolean</span> | True once `MewDirector` has been captured |
| `lastError` *(optional)* | <span class="api-type">string</span> | Last scene launcher error string (empty when clean) |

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
