# CLAUDE.md

Co-op (1–4 player) third-person mech horde shooter with a tower-defence layer, built in Godot 4 .NET (C# + GDScript). Working title: **BULWARK**.

## Read first (every session)
1. `docs/ROADMAP.md`: find the **first feature not marked `[x]`** (or the one the user names). That is the task.
2. `docs/GDD.md`: design rules (*what* the game does). Read the sections relevant to the feature.
3. `docs/ARCHITECTURE.md`: technical rules (*how* it is built). Always re-read §3 (sim/presentation split) before writing gameplay code.

## Workflow
- Build **one roadmap feature at a time**. Mark it `[~]` when you start and `[x]` when all its acceptance criteria are verified. Add a one-line note (date, key files).
- If a feature is too big for one session, split it into sub-items in ROADMAP.md, then continue.
- **Don't change design decisions** in GDD.md silently. If something is unclear or seems wrong, ask the user, or add it to GDD §18 Open Questions and pick a reversible default.
- Record significant technical decisions in ARCHITECTURE §12.
- Write tests for sim logic (GdUnit4). Write or extend a benchmark scene for any performance-sensitive system.
- Commit after each completed feature (only when the user has asked for commits/git is set up).

## Non-negotiable technical rules
- **Swarm enemies and all projectiles are SoA data + MultiMesh.** Never one Node, physics body or Area3D per enemy or projectile.
- **All gameplay intent goes through command objects validated by the host**, even in single player (LoopbackTransport). No direct sim mutation from UI or input code.
- Sim code (`src/Sim/`) has no rendering dependencies. Presentation reads sim state.
- **C# for hot paths** (sim, projectiles, flow fields, netcode, combat, data, save). **GDScript for UI, VFX glue and level scripts.** C# must not depend on GDScript classes.
- No allocations or LINQ in per-tick hot loops.
- Content and tunables live in `.tres` Resources under `/data/`, referenced by stable string IDs.
- Friendly fire and damage rules come only from `DamageResolver` + `CombatRules` (GDD §3.6).
- All names, art and content are original. Do not copy EDF or Armored Core names, characters, art or audio.

## Environment
- Godot version: **4.7.2 stable .NET** (`4.7.2.stable.mono.official.ed1daf0bf`). Do not upgrade without asking. On the dev Mac: `/Applications/Godot_4.7.2_mono.app/Contents/MacOS/Godot` (not on PATH; `godot` below means this binary).
- .NET: C# targets **net9.0** (`Godot.NET.Sdk/4.7.2`). Build: `dotnet build Bulwark.sln`.
- Testing: GdUnit4 C# (`gdUnit4.api` 5.1.0-rc7, `gdUnit4.test.adapter` 3.2.0) + GdUnit4 editor addon v6.2.3 in `addons/gdUnit4`. Tests live in `/tests` inside `Bulwark.csproj` and are excluded from `ExportRelease` builds. Pure C# tests need no Godot; mark tests that need the engine `[RequireGodotRuntime]`.
- Run tests headless: `GODOT_BIN=/Applications/Godot_4.7.2_mono.app/Contents/MacOS/Godot dotnet test Bulwark.sln --settings .runsettings`
- Run a benchmark: build optimized first (`dotnet build Bulwark.sln -p:Optimize=true --no-incremental`; the editor Debug build has the JIT optimizer off), then `godot --headless --path . res://tests/bench/<scene>.tscn`, then `dotnet build Bulwark.sln --no-incremental` to restore the normal build.
- Re-bake the placeholder swarm art (mesh + walk/attack VAT + dead pose) after editing the generator: `godot --headless --path . --script res://scripts/tools/bake_skitter_vat.gd` (Skitter) and `... bake_skitter_vat.gd -- spitter` (Spitter).
- GPU benchmarks: run from a cold machine (the dev MacBook's GPU throttles within a session) and report variance.
- Regenerate the player mech model (original procedural low-poly design: `scenes/mech/mech_model.tscn`, instanced as the mech's `Visual`; walk cycle in `scripts/vfx/mech_walk_anim.gd`) after editing its generator: `godot --headless --path . --script res://scripts/tools/bake_player_mech.gd`.
- After sculpting a map's Terrain3D, re-bake the sim heightfield: `godot --headless --path . --script res://scripts/tools/bake_heightfield.gd -- <scene.tscn> <out.res>` (defaults to the greybox map). `GreyboxMapTest` fails if the bake is stale.
- Playtest: run `scenes/main.tscn` (mech sandbox on the greybox). Click to capture the mouse, Esc to release. WASD / left stick move, mouse / right stick aim, Space / A jump (hold in the air for jump jets), Shift / LB hold-boost, Q / B quick-boost, RMB / RT fire right arm, LMB / LT fire left arm, Tab / R3 cycle lock target, F / RB fire shoulder (missile salvo), R / X reload, F6 / Shift+F6 spawn 100 / 500 Skitters, F9 / Shift+F9 spawn 50 / 200 Spitters, F7 clear enemies, F10 down your mech / F11 full repair / F12 +1,000 team points (debug), Enter / A restart on the fail screen (or the debrief), Enter / A deploy from the mission briefing and Enter / Start ready up in prep/intermission (main.tscn runs the vertical slice "Hold the Line", where the gameplay debug keys F2 and F6–F12 are locked; `scenes/test/mission_test.tscn` runs the debug test mission with all four bonus objectives; the sandbox scene has no mission), F2 / Shift+F2 skip mission phase / force victory (debug), F8 toggle flow-field test wall, F4 cycle flow debug draw (arrows / heatmap), G / D-pad down ping (tap = Attention at the crosshair, hold = wheel; in Command View G or middle-click at the cursor, click your own ping to remove it), V / Back toggle 3P↔1P, F3 debug overlay, M Command View (WASD/edges pan, wheel zoom, Q/E rotate, T routes; build: 1–9 or click a card, LMB place, Shift multi, R rotate, RMB/Esc cancel; click an emplacement: U upgrade, X sell twice; Tab squads: 1 buy, click/box select, RMB move/follow/guard, Ctrl+F1–F6 / F1–F6 groups). When knocked down, Space / Boost / Quick-boost stands up early once allowed. Input defaults live in `scripts/tools/setup_input_actions.gd` (re-run it after editing).
- Vertical slice playtest guide: `docs/PLAYTEST.md`.
- Multi-instance netcode testing (from M6): `--host` / `--join 127.0.0.1`
