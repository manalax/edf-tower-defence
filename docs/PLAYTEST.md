# BULWARK — Vertical Slice Playtest

The vertical slice (ROADMAP F5.6) is one complete defence mission, **Hold the Line**, on the greybox map, in single player. This document is for the person signing it off.

## Running it
- From the editor: open the project in Godot 4.7.2 .NET, build (`dotnet build Bulwark.sln`), then press **F5** (Run Project). The main scene is `scenes/main.tscn`.
- From the command line:
  ```
  dotnet build Bulwark.sln
  /Applications/Godot_4.7.2_mono.app/Contents/MacOS/Godot --path . res://scenes/main.tscn
  ```
- Click into the window to capture the mouse; **Esc** releases it.
- In the slice, the gameplay-changing debug keys (F2, F6–F12) are locked. **F3** (debug overlay) and **F4** (flow-field view) still work.
- `scenes/test/mission_test.tscn` is the debug test mission, with all keys live.

## The mission
1. **Briefing** (the world is paused): read it, then **Enter / A** to deploy (it auto-deploys after 20 s).
2. **Prep, 90 s:** you have 500 points. Build in the highlighted zone in front of the FOB. **Enter / Start** readies up early.
3. **Five waves** (Scouts → Flanking → Pressure → Siege → The Tide, about 120 → 900 enemies), from the north, west and east, with Spitters from wave 2. Each intermission is 30 s. Kills earn points (Skitter 5, Spitter 10) to spend on more defences between and during waves.
4. **Victory** when wave 5 is cleared. **Defeat** if the FOB falls or your mech is Downed. The debrief shows the payout.

**Bonus objectives** (optional):
- **Destroy the Forward Hive** (west, 6,000 HP, keeps releasing guards). Closes the west spawn for the rest of the mission.
- **Recover the Data Cache** (east). Stand in the zone for 45 s while it uploads; an ambush comes when you start.
- **No Leaks.** No enemy damages the FOB all mission.

## Controls

| | Keyboard / mouse | Gamepad |
|---|---|---|
| Move / aim | WASD / mouse | left / right stick |
| Jump (hold in the air: jump jets) | Space | A |
| Hold-boost / quick-boost | Shift / Q | LB / B |
| Fire right / left arm | RMB / LMB | RT / LT |
| Shoulder missiles / reload | F / R | RB / X |
| Cycle lock target | Tab | R3 |
| 3rd ↔ 1st person | V | Back |
| Ping (tap = here, hold = wheel) | G | D-pad down |
| Command View | M | — |

**In Command View** (your mech holds position and defends itself):
- **Camera:** WASD / screen edges pan, wheel zooms, Q/E rotate, T toggles route arrows.
- **Build:** 1–9 or click a card; LMB places, Shift keeps placing, R rotates, RMB / Esc cancels.
- **Emplacements:** click one to select it; U upgrades, X sells (press twice).
- **Squads:** Tab opens the squads bar, 1 buys; click or box-select squads, RMB orders them (move / follow / guard).
- **Knocked down:** Space / boost stands up early once allowed.

## Things to try
- Win with mostly mech combat, then win again leaning on emplacements and squads.
- Go for the hive early (risky, but it closes a whole approach) vs. late.
- Do the cache during an intermission vs. mid-wave.
- Use barricades to funnel a wave past your autocannons (T shows the routes).
- Stay in Command View for a whole wave and see how the held mech copes.

## Feedback we're looking for
1. **Pacing:** did each wave feel the right length? Were the intermissions too short or too long?
2. **Difficulty:** where did it get hard? Was a loss your fault, or did it feel unfair?
3. **Economy:** were points too tight or too loose? Was there always something worth buying?
4. **Command View:** is switching between mech and commander worth it? Is building and ordering clear?
5. **HUD:** can you read the radar, mission line, warnings and objective markers at a glance?
6. **Objectives:** do they tempt you away from the FOB? Are the rewards worth the risk?
7. **Feel:** movement, boosting, weapons, hits and knockdowns.
8. **Anything** confusing, broken or boring.

## Known gaps (not bugs)
- Placeholder art (procedural enemies, boxes and capsules) and no audio.
- Only Skitters and Spitters: the rest of the roster (F5.4) is skipped for now.
- Single player only; co-op is M6.
- No incoming-projectile warning (deferred). The build UI isn't wired for gamepad yet.
- When you sit in Command View, the held mech at the FOB can shoot at the hive's guards and chip the hive.
- No credits saving, shop or Garage yet (M7). The payout is shown but not kept.
