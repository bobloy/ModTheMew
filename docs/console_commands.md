# Mewgenics Console Commands

Enable with `enable_debugconsole true` in settings.txt. Open with tilde (`~`).

## House/Overworld Commands
(Available when at the house/map screen)

- AddChapterWeather
- DebugClearCatTempEffects
- ObtainCoins [amount]
- ObtainFood [amount]
- ObtainItem
- ObtainItemSet
- ObtainRandomItems
- TriggerAllProgressionUnlocks
- TriggerProgressionUnlock
- UnlockAllAdventureContent
- UnlockClass
- benchmark
- bind
- bind_passive
- calculate_combat_reward_averages_coins
- calculate_combat_reward_averages_Food
- clear
- clear_history
- hidedebug
- listcmds
- set_day
- showdebug
- skip_tutorial
- soft_reset

## Combat Commands
(Available during combat - different command set)

- 1hp — sets HP to 1?
- 999 — sets HP to 999?
- AddChapterWeather
- DebugClearCatTempEffects
- ObtainCoins
- ObtainFood
- ObtainItem
- ObtainItemSet
- ObtainRandomItems (typo in game: "ObotainRandomItems")
- TriggerAllProgressionUnlocks
- TriggerProgressionUnlock
- UnlockAllAdventureContent
- UnlockClass
- benchmark
- bind
- bind_passive
- calculate_combat_reward_averages_coins
- calculate_combat_reward_averages_Food
- clear
- clear_history
- (and more - list was truncated)

## Notes
- ObtainCoins works in combat/adventure, not always in house view
- skip_tutorial confirmed working (may trigger twice)
- Console commands go through PostMessage keystroke injection (tilde → type → Enter → tilde)
