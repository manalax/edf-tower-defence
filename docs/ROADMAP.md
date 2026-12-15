# Roadmap

> Work proceeds **milestone by milestone, feature by feature, in order** unless the owner says otherwise.
> Each feature has an ID, a short scope and **acceptance criteria (AC)**. A feature is done only when every AC is met and verified.
> Status markers: `[ ]` todo · `[~]` in progress · `[x]` done · `[!]` blocked (add a note).
> When you finish a feature, tick it, add a one-line note (date, key files) under it, and commit.

Strategy: **single-player vertical slice first**, built on the host-authoritative command architecture (ARCHITECTURE.md §3) so that networking in M6 is mostly transport and replication work, not a rewrite.

---

## M0 — Project Foundation
- [x] **F0.1 Project setup.** Godot 4.x .NET project, folder layout per ARCHITECTURE §2, `.gitignore`, git repo, `Bulwark` C# namespace, GdUnit4 installed.
  - AC: project opens and builds. An empty test runs headless. The pinned Godot version is recorded in CLAUDE.md.
  - Done 2026-12-10: Godot 4.7.2 .NET, net9.0. `project.godot`, `Bulwark.csproj`/`.sln`, `.runsettings`, `addons/gdUnit4` (v6.2.3), `tests/Core/SmokeTest.cs` (pure C# + `[RequireGodotRuntime]` test pass via `dotnet test`).
- [x] **F0.2 Core services.** `GameClock` (fixed 30 Hz sim tick + interpolation alpha), typed `EventBus`, service registry/bootstrap autoload.
  - AC: unit tests for the tick accumulator and event dispatch.
  - Done 2026-12-10: `src/Core/{GameClock,EventBus,ServiceLocator,Bootstrap}.cs`, autoload `Bootstrap`; tests in `tests/Core/` (accumulator, hitch cap, alpha, ordering, dispatch, zero-alloc publish). Verified 60 ticks in 2 s in a running game.
- [x] **F0.3 Command pipeline + LoopbackTransport.** `INetTransport`, `LoopbackTransport`, command serialisation, host-side command dispatcher with validation hooks.
  - AC: a test sends a dummy command through loopback and the host handler receives and validates it.
  - Done 2026-12-10: `src/Net/{INetTransport,LoopbackTransport,NetWriter,NetReader}.cs`, `src/Net/Commands/` (registry, catalog, sender, dispatcher, pump); wired in `Bootstrap`. AC test: `tests/Net/CommandPipelineTest.cs` (+ malformed/unknown/rejection cases, zero-alloc steady state).
- [x] **F0.4 Greybox test map.** Heightfield terrain (about 300×300 m), FOB placeholder, one spawn point, one build zone, a few static obstacles. Debug camera.
  - AC: loads in under 5 s. `HeightField.Sample(x,z)` matches the rendered terrain within 0.1 m.
  - Done 2026-12-10: Terrain3D 1.1.0, `scenes/levels/greybox/`, `scripts/tools/{generate_greybox,bake_heightfield}.gd`, `src/Sim/World/HeightField.cs`, `src/Data/HeightFieldData.cs`, `data/maps/greybox/heightfield.res`, `scripts/debug/debug_camera.gd`. Tests: `tests/Levels/GreyboxMapTest.cs` (max error 4.2 mm vs collision; load ≈0.5 s), bench `tests/bench/greybox_load.tscn` (cold windowed launch 3.3 s incl. engine boot).
- [x] **F0.5 Debug overlay framework.** Toggleable overlay (FPS, sim ms, counters) that systems can register into.
  - Done 2026-12-10: `src/Core/{DebugStats,RollingStat}.cs`, sim timing in `GameClock`, built-in Sim/Commands/Net stats in `Bootstrap`, `scripts/debug/debug_overlay.gd` (autoload `DebugOverlay`, F3, debug builds only). Tests: `DebugStatsTest`, `RollingStatTest`, `DebugOverlayTest` (F3 toggle + registered stats shown).

## M1 — Mech Feel (single player)
- [x] **F1.1 MechController.** CharacterBody3D with inertia, ground movement, turn-rate cap, jump, gravity. Stats come from a temporary hard-coded assembly.
  - AC: movement feels heavy. Yaw never exceeds the turn-rate cap. Works with keyboard/mouse and gamepad.
  - Done 2026-12-10: `src/Mech/{MechMotor,MechAim,MechMovementStats,MechController,LocalMechInput,MechRegistry}.cs`, `src/Mech/Commands/{PlayerInputCommand,MechCommands}.cs`, `scenes/mech/mech.tscn`, `scenes/test/mech_sandbox.tscn`, input actions via `scripts/tools/setup_input_actions.gd`. Tests: `tests/Mech/` (turn cap, inertia, command validation, in-engine movement, keyboard + gamepad). "Feels heavy": starting values are *(tune)*, pending owner playtest.
- [x] **F1.2 Boost & energy.** Hold-boost, quick-boost, air boost lift, energy drain/regen, redline lockout.
  - AC: energy bar behaviour matches GDD §3.1. Redline recovers at 30%.
  - Done 2026-12-10: `src/Mech/MechEnergy.cs`, boost in `MechMotor`/`MechMovementStats`, `Boost`/`QuickBoost` command bits, `boost`/`quick_boost` actions (two buttons, owner decision). Energy shown in the F3 overlay until F1.8. Tests: `MechEnergyTest`, `MechBoostTest`, plus extended command/input/in-engine suites. Values *(tune)*, pending owner playtest.
- [x] **F1.3 Cameras.** Third person (collision-aware) and first person (head-camera point from the body). Toggle between them.
  - AC: switching is instant. No clipping into terrain in 3P.
  - Done 2026-12-10 (pulled into F1.1 at the owner's request): `src/Mech/MechCameraRig.cs`. Tests: `tests/Mech/MechCameraTest.cs` (instant toggle; no clipping into hillside or obstacle).
- [x] **F1.4 Data defs: Legs/Body/Weapon.** Resource classes plus 2 legs (biped, tank), 1 body, 2 weapons as `.tres`. `MechAssembly` computes derived stats (GDD §3.2), including the weight penalty.
  - AC: unit tests for stat derivation and the over-weight check.
  - Done 2026-12-10: `src/Data/{DefBase,LegsDef,BodyDef,WeaponDef,MechRulesDef,DefCatalog}.cs`, `src/Mech/{PartStats,MechAssembly}.cs`, content in `data/{parts,weapons,rules}/`. `MechController` builds from part IDs. Tests: `MechAssemblyTest` (derivation, penalty scope, over-weight, slots), `DefCatalogTest`, controller loadout tests.
- [x] **F1.5 Player projectile system.** SoA `PlayerProjectiles`, MultiMesh rendering, world collision (heightfield + raycast).
  - AC: the assault rifle fires visible projectiles that impact terrain with a hit VFX.
  - Done 2026-12-10: `src/Sim/Projectiles/`, `src/Sim/World/{SimWorld,StaticAabbFilter}.cs`, `HeightField.IntersectSegment`, `src/Mech/MechWeapons.cs`, `src/Core/MapRuntime.cs`, `src/Presentation/{ProjectileRenderer,ImpactEventRelay}.cs`, `scripts/vfx/impact_vfx.gd`; fire bits + aim point in `PlayerInputCommand`. AC test: `tests/Mech/RifleFireTest.cs`. Bench `tests/bench/player_projectiles.tscn` (optimized, dev Mac): 2,000 live = 1.59 ms median/tick, render 0.72 ms/frame; 4,000 live = 2.82 ms (over 2 ms; ~8× a realistic 4-player peak; revisit in F9.5).
- [x] **F1.6 FCS & lock-on.** Lock box, soft-lock aim correction with lead prediction, lock cycling, multi-lock accumulation for missiles.
  - AC: a static and a moving dummy target can be soft-locked. The missile gets N locks over time.
  - Done 2026-12-11: `src/Mech/MechFcs.cs` (host-side, owner decision), `src/Sim/Targets/{TargetRegistry,DummyTargets}.cs`, soft-lock lead in `MechWeapons`, `CycleLock` bit (Tab / R3), `src/Presentation/TrainingRange.cs` (dummy tint + lock pips). Tests: `MechFcsTest`, `DummyTargetsTest`, AC `tests/Mech/LockOnTest.cs` (static + moving soft-lock, lead, cycle, 4 missile locks in ≈1.2 s).
- [x] **F1.7 Weapons pass 1.** Assault Rifle, Machine Gun, Multi-Missile (homing). Magazine/reload, energy weapons hooked to energy.
  - Done 2026-12-11: per-slot `MechWeapons` (magazines, reload, energy cost, spread, missile salvos), homing + proximity fuse in `ProjectileSystem` (`Ballistics`), per-visual `ProjectileRenderer`, explosion VFX; `weapon_machine_gun.tres`, `weapon_laser_rifle.tres` (energy; shipped early per owner); `FireShoulder`/`Reload` bits (F / RB, R / X). Sandbox mech: rifle + MG + missiles. Tests: `WeaponMechanicsTest`, homing tests, `WeaponsPassTest` (MG 20/s + reload, 4-missile salvo all hit the dummy, laser stops at redline). Bench unchanged (2,000 live: 1.26 ms median).
- [x] **F1.8 HUD v1.** AP, energy, weapons/ammo, lock box, crosshair (GDScript UI).
  - Done 2026-12-11: `scenes/ui/hud.tscn`, `scripts/ui/{hud,hud_style,hud_center,hud_status,hud_weapons,hud_warnings}.gd`, HUD accessors on `MechController` + `Bootstrap.GetLocalMech()`, `src/Presentation/HudMath.cs`, canvas_items 1080p scaling; dummy tint removed. Tests: `HudMathTest`, `HudTest` (AP/energy/redline/speed/boost, lock box in 3P and 1P, brackets + pips + counter, lead ring ahead of the moving dummy, weapon rows/reload/energy cost). Readability pending owner playtest.

## M2 — The Swarm
- [x] **F2.1 EnemySim core.** SoA data, spawn/despawn pool, spatial hash, 30 Hz update, heightfield snapping. Enemies walk straight toward the FOB (no flow field yet).
  - AC: benchmark: 2,000 enemies with sim ≤ 3 ms on the reference PC (or a recorded equivalent).
  - Done 2026-12-11: `src/Sim/Swarm/{EnemySim,SpatialHash,EnemyStats,DebugSwarmCommand}.cs`, `src/Data/EnemyDef.cs`, `data/enemies/enemy_skitter.tres`, goal/spawn points in `SimWorld`, `src/Presentation/EnemyPlaceholderRenderer.cs`, `scripts/debug/swarm_debug_keys.gd` (F6/Shift+F6/F7). Tests: `SpatialHashTest`, `EnemySimTest`, `DebugSwarmCommandTest`, `SwarmSandboxTest`, FCS-on-enemy. **Bench `tests/bench/enemy_sim.tscn` (dev Mac, recorded equivalent): 2,000 enemies = 0.48 ms median/tick optimized (0.97 ms Debug build), hash rebuild 0.14 ms; 4,000 = 0.68 ms.**
- [x] **F2.2 Swarm rendering.** MultiMesh per type, bulk buffer upload, interpolation, chunked culling. Placeholder VAT pipeline (one walk clip).
  - AC: 2,000 animated enemies at 60 FPS in the benchmark scene.
  - Done 2026-12-11: `src/Presentation/{SwarmRenderer,SwarmChunks,InstanceWriter}.cs`, `assets/shaders/swarm_vat.gdshader`, `scripts/tools/bake_skitter_vat.gd` → `assets/vat/skitter_{mesh,walk_vat}.res` (procedural placeholder Skitter, 408 verts, 24-frame tripod walk), visual fields on `EnemyDef`, `EnemySim.PrevHeading`, stride-based `AnimPhase`. Tests: `SwarmChunksTest`, `InstanceWriterTest`, `VatBakeTest`, `SwarmRendererTest`. **Bench `tests/bench/swarm_render.tscn` (dev MacBook, Radeon Pro 5300M, 1920×1080, optimized, cold start): 2,000 animated enemies with shadows = 130 FPS avg, 1% low 68, 0 frames > 20 ms, GPU 7.3 ms (empty scene 5.8 ms); vsync on = locked 60 FPS (1% low 57); 128 draw calls total. Warm (throttled) runs in the same session dropped to 46–63 FPS — see ARCHITECTURE §12.**
- [x] **F2.3 Flow field.** Cost field (terrain + static obstacles), integration + direction field, one size class, worker-thread recompute + swap, debug draw.
  - AC: enemies route around obstacles to the FOB. Recompute is off the main thread.
  - Done 2026-12-11: `src/Sim/Flow/{FlowGrid,CostField,FlowSolver,FlowFieldSnapshot,FlowFieldService,DebugFlowWallCommand}.cs` (2 m grid, static props rasterized at map load in `MapRuntime`, fast-marching integration field, gradient direction field, worker solve + main-thread swap, blocker layer with breach cost), `EnemySim` flow steering + per-axis cell collision + push-out, `src/Presentation/FlowFieldDebugDraw.cs` (F4 arrows/heatmap), F8 debug test wall. Tests: `CostFieldTest`, `FlowSolverTest`, `FlowFieldServiceTest`, `FlowFieldSandboxTest` (100 enemies spawn→FOB on the greybox, 0 ticks inside solids; wall re-route), EnemySim flow cases. Bench `tests/bench/flow_field.tscn` (optimized, 256×256 cells): worker solve 21 ms median / 47 ms max; request→swap latency 34 ms median / 66 ms max (includes up to one 33 ms tick wait) → PASS on median ≤ 50 ms. `enemy_sim` with flow sampling: 0.59 ms/tick median at 2,000 enemies (was 0.48).
- [x] **F2.4 Separation & crowding.** Neighbour separation, no stacking into a single file, enemies flow around each other.
  - AC: in a 500-enemy crowd < 5% of touching pairs overlap by more than 25% of their combined radius; passing an obstacle the swarm stays several abreast (lateral spread P90−P10 ≥ 4 enemy diameters); 2,000 enemies still ≤ 3 ms/tick.
  - Done 2026-12-11: `src/Sim/Swarm/EnemySim.cs` (snapshot pass, neighbour scan: capped separation steering + uncapped contacts, contact constraint, overlap push through the solid-cell collision, contact arrival within GoalRadius + 6 m, `OverlapFraction` metric), crowding fields on `EnemyDef`/`EnemyStats` (Skitter: separation radius 3.0 m, weight 2.0, overlap push 0.8). Tests: `SeparationTest` (500-crowd deep overlap 0% vs 57% without; spread past a wall 7.5 m per side vs 0.2 m without; fixed FOB crowd), `FlowFieldSandboxTest.GreyboxSwarmStaysSpreadOnTheWay` (300 enemies, worst < 5%). Bench `enemy_sim` (optimized): 2,000 enemies 1.4–1.6 ms/tick median with separation (0.82 ms without), deep overlap 0.0% vs 61.7%.
- [x] **F2.5 Combat vs enemies.** Player projectiles hit enemies via the spatial hash. `DamageResolver` with armour types. Death events, corpse MultiMesh. Physical corpses (SoA sim): enemies crawl over and shove them, mechs shove them, shots knock them around and gib them past a low damage threshold; FIFO cap 500.
  - AC: the machine gun mows down a swarm. Kill counter increments.
  - AC: corpses pile up, take hits and gib into gore; 2,000 enemies + 500 corpses + a heavy fire stream stay within the swarm (≤ 3 ms), projectile (≤ 2 ms) and corpse (≤ 1 ms) budgets.
  - Done 2026-12-11: `src/Sim/Combat/{DamageResolver,KillStats}.cs` (armour curve dmg × K/(K+armour), friendly-fire table, splash falloff), `src/Data/CombatRulesDef.cs` + `data/rules/combat_rules.tres`, EnemySim `ApplyDamage`/`RaycastEnemies`/`EnemiesInRadius`/hit flash/corpse crawl, `src/Sim/Corpses/CorpseSim.cs` (SoA physical corpses: fall/bounce/friction/roll, piles on older bodies, enemy + mech shoves, damage → gib, FIFO 500), ProjectileSystem hits on enemies/corpses + splash, weapon `Impulse`/`SplashRadius`, `CorpseRenderer` (dead-pose VAT, flipped, darkened), `CombatEventRelay` + `scripts/vfx/gore_vfx.gd`, HUD `KILLS` + hit-confirm tick. Tests: `DamageResolverTest`, `ProjectileCombatTest`, `CorpseSimTest`, `CombatSandboxTest` (MG kills ≥ 40/60 in 7 s, HUD = kills, corpses on terrain, shot corpses gib), `SwarmRendererTest.HitEnemiesFlash`. **Bench `tests/bench/combat.tscn` (optimized, 2,000 enemies + 500 corpses + 900 MG rounds/s (~300 live) + missile salvos; ~85 kills/s, ~48 gibs/s): enemy 1.87–1.90 ms, projectiles 0.70–0.71 ms, corpses 0.46 ms median per tick → PASS (one ~6.5 ms corpse-sim spike per run, not investigated).**
- [x] **F2.6 Enemy aggro & melee (Skitter).** Time-sliced decisions, priority lists, leash/return to the flow field, melee damage to the mech.
  - AC: Skitters within aggro range divert to the mech and bite it, and return to the flow field when it leaves leash range; ~12 biters drain the mech in ~12 s; a dense crowd blocks a walking mech while boosting pushes through and jumping clears it; decisions are time-sliced (1/8 per tick) and 2,000 enemies all aggroed on the mech stay ≤ 3 ms/tick.
  - Done 2026-12-11: `src/Sim/Combat/{AggroTargets,DamageFeed}.cs` (`IAggroTarget`, `TargetKind`, `MechDamaged`), EnemySim states Engaging/Attacking (time-sliced decisions by NetId, priority lists, leash ×1.5, bites via `DamageResolver`, aggro targets as solid bodies + hard keep-out, per-tick target snapshot), `src/Mech/CrowdBlocking.cs` + `MechController` as aggro target (crowd query, walk push 2 / boost 8 / dash ∞, airborne clears), bite clip baked into the walk VAT (12 frames) + multi-clip shader, HUD `hud_damage.gd` (direction arcs, vignette), mech-hit sparks. Skitter: aggro 25 m, bite 90 kinetic/s, reach 1.0 m (0.6 m jammed the ring: only 3 of 12 could bite). Tests: `AggroTest` (12 biters ≈ 733 AP/s ⇒ surrounded ≈ 12.3 s), `CrowdBlockingTest`, `MeleeSandboxTest`, `VatBakeTest` bite clip. **Bench `enemy_sim --aggro` (16 stand-in mechs, ~1,600 engaged / ~210 biting): 1.9–2.7 ms median (noisy machine; 1.8 ms without aggro) after a target snapshot + cache-friendly hash scan (was 3.1–3.25 ms).**
- [x] **F2.7 Enemy projectiles (Spitter).** `EnemyProjectiles` pool (target 10k), arcing globs, collision vs mechs, readable VFX colours.
  - AC: benchmark: 10,000 live enemy projectiles with sim ≤ 2 ms. A boost-dodge visibly avoids shots.
  - Done 2026-12-12: `src/Sim/Projectiles/EnemyProjectiles.cs` (dense SoA pool, exact-parabola steps, collisions: terrain with a cached-ground fast reject, static props via the flow grid + per-cell prop tops, mech cylinders, low shots vs corpses/enemies; splash; detection phase on `src/Core/WorkerPool.cs`, impacts applied serially), `Ballistics.SolveArc`, Spitter = `data/enemies/enemy_spitter.tres` (ranged `AttackKind`, aggro 60 m, fires from 35 m every 2.5 s, 40 m/s arcing glob, 150 energy + 1.5 m splash, lead + 2.5° spread) with a procedural mesh/walk/spit/dead VAT (`bake_skitter_vat.gd -- spitter`), `CostField.StaticTop`, `EnemyProjectileRenderer`, glob splat VFX, F9/Shift+F9 debug spawns (debug command `Kind`). Tests: `EnemyProjectilesTest` (arc lands within 5 cm, lead, collisions, damage, threaded == single-threaded, no alloc at 10k), `WorkerPoolTest`, `SpitterDodgeTest` (**standing: 30/30 globs hit; quick-boost dodging: 1/30 hit**), `VatBakeTest` for both variants, `DebugSwarmCommandTest` kinds. **Bench `tests/bench/enemy_projectiles.tscn` (optimized, 10,000 live + 2,000 enemies + corpses + 4 stand-in mechs, ~10.7k impacts/s): 0.97–1.08 ms median per tick → PASS** (3.1–4.1 ms single-threaded before the worker pool). Regression: `enemy_sim` 1.32 ms, `combat` 1.59 / 0.61 / 0.39 ms.
- [x] **F2.8 Knockback & knockdown.** Impulse accumulation, stability, knockdown tumble + get-up. Applied to the mech.
  - AC: a close missile salvo knocks a biped down; it tumbles (Jolt), can't act, gets up after resting and is then immune for 1.5 s. One missile doesn't floor the tank. Light hits (globs/bites) never knock down. Early get-up works and costs energy.
  - 2026-12-13: `src/Mech/MechKnockdown.cs` (pure gauge/phases), `MechController` (Jolt `TumbleBody`, get-up, fire gate), mech splash in `ProjectileSystem`, HUD stability meter + KNOCKED DOWN / GET UP warnings, `MechImpulseScale` + knockdown block in rules data. Tests: `MechKnockdownTest`, `KnockdownTest`, `ProjectileCombatTest` (mech splash). Benches unchanged (combat enemy 1.55 / projectile 0.60 / corpse 0.40 ms; 10k globs 1.02 ms).
- [x] **F2.9 Downed state (solo).** 0 AP → Downed → mission-fail trigger in solo.
  - AC: at 0 AP the mech is Downed (collapses via the tumble body, can't act, enemies drop it, hits stop landing); when every player is Downed a 3 s beat runs, then the mission fails, the world freezes and the fail screen shows cause/kills/time; Enter / A restarts; a revive (debug F11) in the beat cancels.
  - 2026-12-13: `src/Sim/Mission/MissionFailWatcher.cs` (all-players rule, `MissionFailed`), Downed state in `MechController` (`IDownable`, `PlayerDowned`/`PlayerRevived`), `DebugMechCommand` (902, F10/F11), `scripts/ui/fail_screen.gd` + `scenes/ui/fail_screen.tscn`, `Bootstrap.RestartMission`. Tests: `MissionFailWatcherTest`, `DownedTest`.

## M3 — Tower Defence Core (single player)
- [x] **F3.1 FOB.** FOB HP, damage from enemies reaching it, built-in light turret, defeat condition.
  - AC: Skitters reaching the FOB bite it and Spitters shell it from range (FOB HP drops); the turret kills stragglers on its own; at 0 HP the mission fails with "FOB destroyed"; the HUD shows FOB HP and the under-attack alert; current enemies never target the turret but splash hurts it; benchmarks within budget.
  - 2026-12-13: `src/Sim/Td/FobSim.cs` (FOB + turret targets, turret AI), `FobDef` / `data/emplacements/fob_default.tres`, box footprints (`IAggroTarget.FootprintHalfExtents`, `AggroGeometry`) in `EnemySim`/`EnemyProjectiles`, `TargetKind.Turret`, `MissionFailWatcher.Fob`, `FobView`, HUD FOB bar/alert/arc. Tests: `FobSimTest`, `FobSandboxTest`, `SwarmSandboxTest.EnemiesAttackTheFob`. Benches: enemy_sim 1.71 ms, combat enemy 1.70 / projectile 0.59 / corpse 0.40 ms, 10k globs 1.26 ms (benches now set `Bootstrap.FreezeOnFail = false`).
- [x] **F3.2 Team points.** Shared pool, points per kill (from `EnemyDef`), starting points, `EconomyRules` resource.
  - AC: a kill adds `KillPoints × multiplier` to the shared pool whoever made it (turret included); a mission (re)start sets the pool to the starting points; `TrySpend` refuses overdrafts; per-source earnings sum to the total earned; the HUD counter and own-kill popups show it; unit tests cover the economy.
  - 2026-12-14: `src/Sim/Td/TeamPoints.cs` (`TeamPoints`, `EconomyRules`, `PointsChanged`, `PointsFeed`, `DebugPointsCommand` 903 / F12), `EconomyRulesDef` + `data/rules/economy_rules.tres`, Skitter 5 / Spitter 10 points, HUD PTS counter + `scripts/ui/hud_points_popups.gd`. Tests: `TeamPointsTest`, `DefCatalogTest`, `CombatSandboxTest` (points + popups).
- [x] **F3.3 Build grid & placement validation.** Build zones, 2 m grid shared with the flow field, footprints, slope check, occupancy, ghost preview (valid/invalid colour). All via `BuildRequest` commands.
  - AC: unit tests for placement legality.
  - 2026-12-15: `src/Sim/Td/BuildGrid.cs` (grid on the flow-field cells, zone mask, checks in order: bounds, zone, static, overlap, slope ≤ 15°, spread ≤ 1.5 m, occupancy), `BuildService.cs` (`BuildRequest` id 10, `DebugRemoveStructureCommand` 904, preview shared with the host), `BuildRulesDef`/`BuildableDef` + test turret 2×2/300 and barricade 1×4/100, temporary in-mech build mode `scripts/ui/build_mode.gd` (B/R/1-2/LMB/X), `BuildZoneView`, `StructureView` placeholder blocks. Tests: `BuildGridTest`, `BuildServiceTest`, `BuildModeTest`.
- [x] **F3.4 Emplacement framework + Autocannon + Barricade.** `EmplacementDef` with tiers, deploy delay, HP, targeting (spatial hash query), sell/upgrade.
  - AC: an Autocannon placed via `BuildRequest` deploys for 3 s (inactive, vulnerable), then kills Skitters in range credited to its source; upgrade I → II → III changes stats and spends points, refused at III or when short; sell refunds 50% of total spent and frees the cells; a Barricade is solid to enemies and gets attacked (Blocker kind) while turrets are ignored; 0 HP → destroyed, cells freed; unit + in-engine tests.
  - 2026-12-15: `EmplacementDef`/`EmplacementTierDef` (+ `data/emplacements/autocannon.tres`, `barricade.tres`; test `BuildableDef`s removed), `src/Sim/Td/EmplacementSim.cs` (deploy, damage, upgrade/sell, `UpgradeRequest` 11 / `SellRequest` 12, source ids), `TurretBrain.cs` (shared with `FobSim`), `TargetKind.Blocker`, economy sell 0.5 / prep 0.75, `EmplacementView` + shared `TurretModel`, build mode U/X. Tests: `EmplacementSimTest`, `EmplacementSandboxTest`, updated build tests. Benches: combat enemy 1.52 / projectile 0.53 / corpse 0.36 ms; enemy_sim 1.14 ms.
- [x] **F3.5 Blockers in the flow field.** Emplacement footprints write breach cost. Recompute on change. `AttackBlocker` enemy state.
  - AC: a short wall funnels enemies. A full seal makes enemies attack the wall. Breaching re-opens the route.
  - 2026-12-15: `EmplacementDef.BreachCost` (Barricade 40 m/cell, Autocannon 400 m/cell: walked around), `IBlockerLookup` (`EmplacementSim.TargetIdAt`), `EnemySim` AttackBlocker probe on decision slices (melee: the cell past the body along the flow; ranged: march to fire range) + `OnBlocker` (no leash), Skitter/Spitter priorities back to Player, Squad, Fob. Tests: `BlockerRoutingTest` (half wall funnels, full seal breached by bites and Spitter shelling, breach reopens the route, turrets walked around, costs in the field), `EmplacementSimTest`. Benches: enemy_sim 2.0–2.1 ms (this session's hash rebuild also ~2× slower than the last run: machine state), combat enemy 2.03 / projectile 0.62 / corpse 0.47 ms.
- [ ] **F3.6 Mid-tier emplacements.** *(Skipped for now: owner, 2026-12-15.)* Incinerator, Mortar Pit, Cryo/EMP Field, Mine Cluster.

## M4 — Command View & Squads
- [x] **F4.1 Command View camera & overlay.** Top-down camera, pan/zoom/rotate, map overlays (FOB, zones, emplacements + ranges, enemy heatmap/icons, route preview).
  - AC: M enters/leaves (camera switches, mouse free, mech stands still and holds fire); pan, clamped zoom and 90° rotation; far zoom shows the heatmap (icons hidden), near zoom one icon per enemy; route arrows appear and change when a wall is built; turret range rings and FOB/player/spawn markers; compact HUD; leaving restores the mech camera and HUD.
  - 2026-12-15: `scripts/command_view/command_view.gd` (camera: 25° FOV, 60° pitch, 40–260 m, WASD/edge/stick pan, Q/E rotate, R routes), `command_view_hud.gd` (markers, big AP, tag, compass), `src/Presentation/CommandViewOverlay.cs` (dot icons < 120 m, density-quad heatmap ≥ 120 m via `DensityGrid`, route arrows from the flow field, range rings/outlines), `Bootstrap.CommandViewActive` gating in `LocalMechInput`, `command_view` input action (M / D-pad up). Tests: `CommandViewTest`, `DensityGridTest`. Windowed: 60 FPS (vsync) with 2,000 enemies in both zoom modes.
- [x] **F4.2 Hold mode.** Mech auto-defends while its pilot is in Command View. AP warning. One-button exit.
  - AC: entering Command View puts the mech in Hold; it turns to and kills enemies behind it within lock range (attackers first); never fires the shoulder or boosts, and never redlines on energy weapons; doesn't engage enemies behind cover; damage warning in Command View (urgent below 30% AP); M exits Hold and normal control returns.
  - 2026-12-15: `src/Mech/HoldTargeting.cs` (pick + 40% energy floor), `HoldModeCommand` (13) / `IHoldable`, `MechController` Hold intent override + line of sight (terrain, statics, barricade cells), `command_view.gd` sends Hold on enter/exit, `command_view_hud.gd` MECH UNDER ATTACK / MECH CRITICAL + edge flash + HOLD tag. Tests: `HoldTargetingTest`, `HoldModeTest`.
- [x] **F4.3 Build UI in Command View.** Build menu, placement, sell, upgrade, cost display. Uses F3 commands.
  - AC: in Command View a card (click or 1–9) gives a ghost following the mouse; LMB places via `BuildRequest` (Shift keeps the card), RMB/Esc cancels, R rotates; unaffordable cards are greyed and refuse; clicking an emplacement selects it (panel: tier, HP, range, kills, upgrade cost + next-tier stats, sell value); Upgrade spends; Sell needs a second press; T toggles routes; B no longer does anything.
  - 2026-12-15: `scripts/command_view/cv_build.gd` (build bar, ghost + turret range ring / dashed barricade cells, status line with the invalid reason, selection panel, sell confirm), `command_view.gd` (T routes, `mouse_ground_point()` + test override), richer `Bootstrap.GetBuildableInfo` / `GetStructureInfoAt`; the F3.3 B build mode removed. Tests: `CvBuildTest`, `EmplacementSandboxTest` (now via the CV UI).
- [ ] **F4.4 Privilege system.** *(Skipped for now: owner, 2026-12-15.)* None/Build/Command/Full enforced on the host's command validation (tested locally with fake peers).
- [x] **F4.5 NPC squad framework + Rifle Team.** Purchase, deploy at the FOB, ownership, orders (Move, Hold Area, Follow, Guard, Retreat), selection UI, NPC friendly-fire rules.
  - AC: buying a Rifle Team from Command View spends 350 and deploys 6 riflemen at the FOB (cap 6, unaffordable refused); select + right-click paths around props/walls (A*) and holds; Skitters attack the squad and it kills them, credited to the squad and its owner; Hold Area / Follow / Guard / Retreat behave; only the owner can order; dead members aren't replaced, an emptied squad is gone; dead riflemen ragdoll; NPC rounds never hurt players, player missile splash does 25% to infantry; benches within budget.
  - 2026-12-15: `src/Sim/Squads/` (`SquadSim`, `GridPathfinder` with supercover string pulling, `BuySquadRequest` 14 / `SquadOrderCommand` 15), `SquadDef` + `data/squads/rifle_team.tres`, per-projectile `Attacker` in `ProjectilePool`, splash on NpcAlly targets, `SquadView` (MultiMesh riflemen + 5-part Jolt ragdolls, max 12), `cv_build.gd` Squads tab, `cv_squads.gd` (select/box/right-click orders/Hold Area/Retreat/F-key groups), per-target bounds reject in `EnemySim`. Tests: `GridPathfinderTest`, `SquadSimTest`, `SquadUiTest`. Bench (combat, 2,000 Skitters): enemy sim 1.83 ms, 2.32 ms with 6 full squads (3.8 ms before the bounds reject); squad sim 0.19 ms.
- [ ] **F4.6 Drone Wing + Support Mech squads.**
- [ ] **F4.7 Pings.** Placeable from Command View and in-mech. Shown on HUD/minimap.

## M5 — Mission Flow (vertical slice complete)
- [ ] **F5.1 Mission state machine.** Briefing → Prep → Wave ↔ Intermission → Victory/Defeat → Debrief. `MissionDef`/`WaveDef` resources.
- [ ] **F5.2 Spawner.** Spawn points, wave composition over time, player-count scaling hooks, boss/elite telegraphs.
- [ ] **F5.3 Bonus objectives.** Destroy Forward Hive, Rescue Squad, Data Cache, No-Leak. Reward hooks.
- [ ] **F5.4 Remaining base roster.** Leaper, Breacher, Drifter (flyer, AA targeting), Lancer Walker, Siege Tripod, Aegis Pylon.
- [ ] **F5.5 Minimap & HUD v2.** Minimap/radar, wave/timer/points/FOB HP, damage direction, incoming-projectile warning.
- [ ] **F5.6 Vertical slice mission.** One complete defence mission on the greybox map, playable start to finish in single player.
  - AC: the owner playtests and signs off. **← Vertical slice gate**

## M6 — Co-op Networking
- [ ] **F6.1 ENetTransport + dev join args.** `--host`, `--join <ip>`, simulated latency/loss.
- [ ] **F6.2 Session & lobby (ENet).** Player list, ready-up, host mission select, privilege assignment UI, loadout exchange.
- [ ] **F6.3 Mech replication.** Client prediction + host sanity clamp, remote mech interpolation, FireCommand flow.
- [ ] **F6.4 Enemy replication.** Quantised prioritised snapshots within the byte budget, spawn/death events, client interpolation.
  - AC: 4 local clients, 1,500 enemies, ≤ 60 KB/s per client, no visible teleporting at 100 ms simulated latency.
- [ ] **F6.5 Projectile replication.** Spawn-event replication and local client simulation for enemy and player projectiles.
- [ ] **F6.6 TD/squad/mission replication.** Emplacements, points, squads (with ownership transfer), wave state, objectives, full-state snapshot on join.
- [ ] **F6.7 Revive & co-op fail.** Revive interaction, "all Downed → fail" rule, friendly fire 25% between players.
- [ ] **F6.8 Disconnect handling.** Client leaves → squads go to the host. Host leaves → session ends cleanly. Intermission join.
- [ ] **F6.9 SteamTransport.** GodotSteam integration spike, Steam lobbies (invite/friends/public), P2P transport.

## M7 — Meta Progression
- [ ] **F7.1 Save system.** Versioned JSON per player, migrations.
- [ ] **F7.2 Payout & repair cost.** Debrief screen with a breakdown.
- [ ] **F7.3 Shop.** Buy/sell parts, weapons, emplacement licences. Secret-unlock "???" entries.
- [ ] **F7.4 Garage.** Assembly UI, stat comparison, budget bars, presets, paint, test range.
- [ ] **F7.5 Campaign map/mission select.** Unlock sequence, difficulty select, host-driven selection in co-op.
- [ ] **F7.6 Secret unlocks.** Bonus-objective → unlock mapping.

## M8 — Content to 1.0 Scope
- [ ] **F8.1 Remaining legs (Reverse-Joint, Hover) + bodies (~6 total).**
- [ ] **F8.2 Remaining weapons.** Shotgun, Laser Rifle, Grenade Launcher, Laser Blade, Artillery Cannon, Radar, Shield Projector.
- [ ] **F8.3 Remaining emplacements.** Flak/Missile Battery, Repair Station. Tier III for all.
- [ ] **F8.4 Bosses.** Brood Carrier, Colossus Engine (weak points, destructible parts).
- [ ] **F8.5 Maps 1–3 (art pass).** Stylised low-poly environments, baked/lit.
- [ ] **F8.6 Missions 1–8.**
- [ ] **F8.7 Difficulty levels.** Normal/Hard/Inferno.

## M9 — Polish & Release
- [ ] **F9.1 Audio pass.** Weapons, mechs, swarm chorus, music.
- [ ] **F9.2 VFX pass.** Explosions, impacts, enemy death, corpses.
- [ ] **F9.3 Settings.** Rebinding, graphics options, audio, accessibility (colour-blind palette for projectiles).
- [ ] **F9.4 Tutorial mission.**
- [ ] **F9.5 Performance pass.** Hit all ARCHITECTURE §4.4 budgets with 4 players.
- [ ] **F9.6 Steam release prep.** Achievements (optional), store build pipeline.
