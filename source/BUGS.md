# Bug registry

Working branch: `fix/bugs`. Everything gets fixed and committed here.

## States

- `new` - reported, not reviewed
- `reproducing` - confirming the symptom
- `fixing` - fix in progress
- `verifying` - fix applied, checking it
- `done` - solved, clean build, verified
- `dropped` - not a bug / can't reproduce

## Table

| ID | Module | Symptom | State | Commit |
|----|--------|---------|-------|--------|
| #14 | Operations | Ready operations are never collected ("finished but I can't find its collect button") and running ones read as "a slot in an unknown state" when the 4th slot is the gamepass-locked one; OpsCollected=0 and OpsStarted=0 for the account | verifying | d8f22ab |
| #15 | Menu / Crew | "CREW isn't in the game's menu (CONTRACTS and BOSSES are next to each other)" and the hourly crew task logs "couldn't read the crew page" whenever the side menu is rolled down | verifying | 244f641 |
| #16 | Crew | "Didn't press AUTO EQUIP BEST: its button's frame wasn't found around it" with the button plainly on screen (wide Roblox window) | verifying | b3d48de |
| #17 | Bot thread | The bot went quiet at 11:10 ("Doing: operations") and the next line is the app starting again at 12:59 - no error, no "Bot stopped", no "Window closed" | verifying | 2762c18 |

### #14 - Operations not collected with a gamepass-locked slot
- ID: #14 (report zip IdleMafiaBot-report-20261025-133547, account Grawkles, 1.8.4)
- Module: Operations
- File(s): `src/Game.cs` - `ReadOpSlots`
- Symptom: 08:17 "An operation is finished but I can't find its collect button - leaving it for you"; 04:10 first-seen "operation slot in an unknown state". The totals show OpsCollected=0, OpsStarted=0.
- Evidence: 20261025-081745-operation-finished-without-collect-button (three "Open the Old Pilgrim Roads" READY with COLLECT under them, the 4th slot "LOCKED / Unlocks with a GAMEPASS"); 20261025-041044-operation-slot-in-an-unknown-state (the same three running, FINISH NOW / CANCEL).
- Cause: the slot titles are grouped into rows when they sit within 4 text heights of each other. The locked slot's "LOCKED" is centered lower in its card (~47 px below the titles at 1280 wide, the limit ~44-48), so it became a second row, and the first row was cut at its top: READY/"left" stayed inside, COLLECT and FINISH NOW fell out.
- Fix: a title only starts a new row when its column is already taken in the row above (a real second row of cards); a LOCKED/OPEN SLOT card in a free column within ~8 text heights joins the row.
- Verification: the report's two pictures through `ReadOpSlots` - before: no COLLECT on any slot, the running ones not running; after: COLLECT on the three READY slots, the three timers running, the 4th locked by the pass. Still to see in the game: a real collect and start.

### #15 - CREW taken for missing from the menu
- ID: #15 (same report)
- Module: Menu / Crew
- File(s): `src/Game.cs` - `OpenTab`, `MarkNotInMenu`; `src/View.cs` - `Where` (the default-order guess, unchanged)
- Symptom: 04:05 "CREW isn't in the game's menu (CONTRACTS and BOSSES are next to each other)"; 05:20, 06:20, 07:20, 08:20, 09:20 "Crew: couldn't read the crew page"; worked again at 10:21.
- Evidence: every crew-not-read picture is the Heists page with the side menu rolled down (SAFEHOUSE and CREW above the top). 20261025-040546-not-in-the-menu-Crew shows this player's order: SAFEHOUSE, CREW, JOBS, ... - the game lets each player reorder the menu, so it isn't the order of every player.
- Cause: when a tab's name isn't on screen, `View.Where` guesses its place from the default order (CREW between CONTRACTS and BOSSES); seeing those two next to each other, it called CREW absent and `MarkNotInMenu` kept it away for an hour, without ever rolling the menu to look for the name.
- Fix: the default order stays as the guess, but "not in the menu" is only said after the menu was rolled to its top and to its bottom (an end is where a roll leaves the menu unchanged) without the name showing; a name read on the way is pressed as usual. Up to 12 rolls per tab instead of 8, as the look covers both ends.
- Verification: `build.ps1` passes; the rolled-down picture still gives "absent" from `Where` (the guess), which now starts the roll instead of the hour's wait. The roll itself needs the game.

### #16 - AUTO EQUIP BEST's frame rejected as too wide
- ID: #16 (same report)
- Module: Crew
- File(s): `src/Game.cs` - `FindAutoEquip`, `FindUnequipAll`, `src/Crew.cs` - `FindAutoSort`
- Symptom: 04:16 and 10:23 "Didn't press AUTO EQUIP BEST: its button's frame wasn't found around it".
- Evidence: 20261025-041632 / 20261025-102335-auto-equip-best-not-pressed - the four header buttons fill the row; AUTO EQUIP BEST's frame ~261 px around ~103 px of text.
- Cause: the frame was refused when wider than 2x the text + 4 text heights (~246 px). In a wide window (1360x705) the header buttons stretch past that.
- Fix: the width limit follows the header row - a frame up to a third of the page wide is accepted. The checks that no other text sits inside it and no other header button touches it stay.
- Verification: through the report's pictures, AUTO SORT CREW and UNEQUIP ALL go from refused to found (262 px frames). AUTO EQUIP BEST itself still doesn't read there, but for the JPEG: its ringing next to the "A" moves the face shade 5 (`ButtonBox` allows 4); live captures aren't compressed. To see in the game.

### #17 - The bot stops without a word
- ID: #17 (same report)
- Module: Bot thread / Program
- File(s): `src/Program.cs`
- Symptom: last line 11:10:05 "Doing: operations", then 12:59:50 the app starting. The hourly "Bars" lines stop after 11:09.
- Cause: not known. Errors inside a round are logged (`Run` catches them), so either the process ended where nothing could log it (an exception on another thread, or a crash) or it hung and was closed from outside.
- Fix (diagnosis only): an exception no one catches, on any thread, goes to the log with its details before the process ends, so the next report says what happened. It writes the file directly (`LogDetails`), not through the window.
- Verification: `build.ps1` passes. A hang still leaves no line - if it happens again with nothing logged, the bot was stuck, not crashed.

## Feature requests pending

- \@tbear25201 (idea #4): "Stamina flexibility" - the kept stamina groups gifts, player fights and takedowns into one budget; the user wants player fights' kept stamina as a separate value, so it can keep enough to fight while still donating gifts to the family perks.
- \@rocketcrock (report #3): when a level-up is close, the macro should spend the remaining stamina/energy first (donate to the family perks, do a job) instead of rolling straight into the next level-up - "doing this allows less wasting". Priority-order tweak for the round scheduler, not a bug.

## Commit convention

`Module: lowercase description` in the imperative. One bug = one commit.

## Cycle per bug

1. Reproduce and note it (log + screenshot).
2. Locate the module/file.
3. Minimal, local fix.
4. `build.ps1` without errors.
5. Check the symptom (real game; else review `IdleMafiaBot.log`).
6. Commit with the module prefix.

## Regression (don't break)

jobs, crew, fights, heists, bank, operations, safehouse, family and the window (UI).
