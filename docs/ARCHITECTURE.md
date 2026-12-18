# Technical Architecture

> Companion to `GDD.md`. This file says **how** things are built. If a technical decision here conflicts with the GDD, the GDD wins on *behaviour* and this file wins on *implementation*. Raise conflicts with the owner.
> When you make a significant technical decision, add it to §12 (Tech Decision Log).

---

## 1. Engine & Languages
- **Godot 4.x, .NET edition.** Pin the exact version in `CLAUDE.md` once the project is created (use the latest stable 4.x .NET at that time) and don't upgrade without asking.
- **Physics:** Jolt (Godot's built-in Jolt integration). It is used **only** for mechs, NPC infantry ragdolls, world collision and a few dynamic props. **The swarm and projectiles never use physics bodies.**
- **Targets:** Windows (primary), Linux and macOS (best effort). Desktop only, so C# is fine.

### 1.1 C# vs GDScript rule
| Use **C#** for | Use **GDScript** for |
|---|---|
| Swarm simulation, flow fields, spatial hashing | Menus, HUD, Garage UI, lobby UI |
| Projectile system (player and enemy) | VFX/SFX glue, animation trees |
| Networking core, serialisation, snapshots | Level scripting (mission triggers, tutorial beats) |
| Damage/combat resolution, mech controller | Editor tool scripts (`@tool`) for level design |
| Data model (Resource classes for parts, enemies, etc.) | Quick prototypes that will be thrown away |
| Save system, economy | |

Cross-language calls: GDScript calls C# through nodes, signals and exported methods. C# **never** depends on GDScript classes. If C# needs UI, it emits a signal or event that GDScript listens to. Keep the boundary thin.

---

## 2. Project Layout
```
/project.godot
/CLAUDE.md
/docs/                         GDD.md, ARCHITECTURE.md, ROADMAP.md
/src/                          C# (namespaces mirror folders: Bulwark.Sim.Swarm, ...)
  Core/                        Bootstrap, GameClock, ServiceLocator, events
  Sim/                         Host-authoritative simulation (no rendering code)
    Swarm/                     EnemySim, SpatialHash, behaviours
    Flow/                      FlowField, CostField, FlowFieldService
    Corpses/                   CorpseSim (physical corpses)
    Projectiles/               ProjectileSim (player + enemy pools)
    Combat/                    DamageResolver (+ CombatRules, friendly fire), KillStats, Knockback
    Td/                        Emplacements, BuildGrid, TeamPoints
    Squads/                    NPC squad AI + orders
    Mission/                   Waves, objectives, mission state machine
    World/                     HeightField and other static map data
    Targets/                   Lockable target sources (TargetRegistry, training dummies; enemies plug in at F2)
  Mech/                        MechController, MechAssembly, FCS, weapons
  Presentation/                C# render bridges that read sim state (MultiMesh renderers, event→signal relays)
  Net/                         Transport abstraction, messages, snapshots, replication
  Data/                        Resource definitions (PartDef, WeaponDef, EnemyDef, ...)
  Meta/                        Save, wallet, shop, unlocks
/scripts/                      GDScript (UI, glue, level scripts; ui/, vfx/, debug/, tools/)
/scenes/                       .tscn (by feature: mech/, ui/, levels/, test/)
/data/                         .tres instances (parts/, weapons/, rules/, enemies/, emplacements/, missions/, maps/)
/assets/                       models/, textures/, audio/, shaders/ (e.g. swarm_vat.gdshader), vat/ (baked meshes + VATs)
/tests/                        GdUnit4 tests (C# + GDScript), benchmark scenes
/addons/                       Third-party Godot plugins (gdUnit4, Terrain3D). Not our code.
```

---

## 3. Simulation / Presentation Split (critical for netcode)
Everything gameplay-relevant runs in a **host-authoritative simulation layer** that does not depend on rendering. Presentation reads sim state and draws it.

```
 Inputs (local player / network clients)
        │  PlayerInputCommand, BuildRequest, SquadOrder, ...
        ▼
 ┌──────────────── SIM (host only) ─────────────────┐
 │ MechSim · EnemySim · ProjectileSim · FlowField    │
 │ Combat · TD · Squads · Mission                   │
 └──────────────────────────────────────────────────┘
        │  state + events
        ▼
 Replication (snapshots/events) ──► Clients' "sim mirror"
        │
        ▼
 PRESENTATION (every peer): MultiMesh, VFX, audio, HUD, cameras
```

Rules:
1. **All player intent goes through command objects** (`PlayerInputCommand`, `BuildRequest`, `SellRequest`, `UpgradeRequest`, `SquadPurchaseRequest`, `SquadOrder`, `PingRequest`, `ReviveProgress`, …), even in single player. Single player is "host with zero remote clients" using a **local loopback** transport.
2. The host **validates** every command: privileges, points, placement legality, and ownership.
3. Sim code never touches `Node3D` transforms of visual nodes directly. It owns plain data (`struct`s / arrays). Presentation nodes read that data each frame.
4. The sim emits **events** (`EnemyKilled`, `EmplacementBuilt`, `PlayerDowned`, `WaveStarted`, …) through a typed event bus. Presentation and replication subscribe.

### 3.1 Tick rates
| System | Rate |
|---|---|
| Godot physics (mechs, ragdolls) | 60 Hz |
| Swarm sim movement + projectiles | 30 Hz fixed, with render interpolation |
| Enemy decision/aggro scans | Time-sliced: each enemy re-thinks every ~8 sim ticks (staggered) |
| Flow field recompute | On demand, background thread |
| Network snapshots | See §8 |

---

## 4. Swarm Simulation (C#)

### 4.1 Data layout
Struct-of-arrays (SoA) in a pooled `EnemySim`:
```
Vector3[] Position; Vector3[] Velocity; float[] Heading;
int[] TypeId; float[] Hp; byte[] State; int[] TargetId; byte[] SizeClass;
float[] StateTimer; float[] AnimPhase; ushort[] NetId; BitArray Alive;
```
- Fixed capacity (e.g. 4,096) and a free-list for spawn/despawn. **No per-enemy Node allocations.**
- Per-type static data comes from an `EnemyDef` Resource table indexed by `TypeId`.

### 4.2 Per-tick update (30 Hz)
1. **Rebuild spatial hash** (uniform grid, e.g. 4 m cells, counting-sort into flat arrays).
2. **Movement:** desired direction = flow field sample (bilinear) for the enemy's size class, or toward its aggro target. Add **separation** from neighbours in the spatial hash (cap at ~8 neighbours checked). Integrate. Snap Y to the heightfield (`HeightField.Sample(x,z)`). Flyers use their own altitude band.
3. **Decisions (time-sliced):** for 1/8 of enemies per tick, query the spatial hash plus the small lists of players, squads and emplacements for aggro targets using the type's priority list.
4. **Attacks:** melee via range checks. Ranged attacks push spawn requests into the `ProjectileSim`.
5. **Blocker contact:** if the next cell is a blocker cell, switch to `AttackBlocker` state targeting that emplacement.
6. **Death:** hp ≤ 0 → emit `EnemyKilled(type, pos, killerId)`, award team points, free the slot.

Use `System.Numerics` / `Godot.Vector3` value types. Avoid LINQ and allocations in hot loops. Consider `Parallel.For` over chunks for movement once profiling justifies it.

### 4.3 Rendering
- One `MultiMeshInstance3D` per (enemy type × LOD level). Instance transforms are written once per frame from interpolated sim state, using `MultiMesh.Buffer` bulk-set (one `float[]` upload), **not** per-instance setters.
- **Animation: Vertex Animation Textures (VAT).** Bake skeletal clips (walk, attack, die) to textures and play them in the vertex shader. Per-instance `INSTANCE_CUSTOM` carries (clip, phase, hit-flash, tint).
- LOD: 2–3 mesh LODs swapped by distance, plus frustum culling done per chunk (split each type's MultiMesh into spatial chunks so Godot can cull them).
- Corpses: a separate SoA `CorpseSim` (physical bodies, FIFO cap) drawn with one MultiMesh per type using a one-frame dead-pose VAT (F2.5).

### 4.4 Performance budget (mid-range PC, 1080p, 60 FPS)
| System | Budget per frame |
|---|---|
| Swarm sim (2,000 enemies) | ≤ 3 ms avg (amortised 30 Hz) |
| Projectile sim (10,000) | ≤ 2 ms |
| Flow field recompute | Off main thread, ≤ 50 ms total latency |
| Render (enemies) | ≤ 200 draw calls for enemies + projectiles |

**Reference "mid-range PC":** 6-core CPU circa 2020 (e.g. Ryzen 5 3600), GTX 1660 / RX 5600-class GPU, 16 GB RAM. Benchmark scenes (`/tests/bench/`) must report these numbers. They are regression tests for performance.

---

## 5. Flow Fields (C#)
- Grid over the map XZ bounds, **2 m cells** (shared with the build grid).
- **Cost field** per size class: base terrain cost (slope, water, mud; deferred, see GDD §17), impassable statics (rasterized from level collision when the map loads: `MapRuntime` → `CostField`), and blockers (breach cost, default ≈ 20 cells / 40 m equivalent, from `EmplacementDef.BreachCost`). Large/Huge classes erode passable space by their radius.
- **Integration field:** fast marching (first-order eikonal) from FOB goal cells.
- **Direction field:** per-cell gradient, sampled bilinearly by enemies.
- **Recompute:** when a blocker changes, run on a worker thread, then double-buffer swap on the main thread. Enemies use the old field until the swap.
- Expose a debug draw (arrows and cost heatmap) and the Command View route preview.

Flyers do not use the flow field. They steer straight to the FOB with simple local avoidance.

---

## 6. Projectiles (C#)
- Two SoA pools: `PlayerProjectiles` (higher fidelity, few thousand) and `EnemyProjectiles` (target 10,000).
- Kinematic only: position, velocity, gravity factor, lifetime, damage, damage type, impulse, ownerId, visualId, optional homing target.
- **Collision:**
  - vs **enemies**: swept segment vs spatial hash (sphere per enemy).
  - vs **mechs/squads/emplacements/FOB**: swept segment vs small lists (capsules/AABBs). Few targets, cheap.
  - vs **world**: heightfield segment test. Static props via batched `PhysicsDirectSpaceState3D.IntersectRay` **only** for player projectiles. Enemy projectiles test heightfield and a coarse static-obstacle grid (flow-field impassable mask + per-cell prop top height) to stay cheap; only shots within 3 m of the ground also test corpses and enemies.
- **Rendering:** one MultiMesh per projectile visual type, emissive billboard/mesh with a trail done in the shader (stretched by velocity).
- **Hitscan is not used for enemies.** Player weapons may use fast projectiles (and the laser's pierce) via the same system.

---

## 7. Combat Rules
A single `DamageResolver` applies GDD §3.6:
```
Resolve(DamageEvent e):
  if attacker is NPC and victim is Player     → damage = 0
  if attacker is NPC and victim is NPC ally   → damage = 0
  if attacker is Player and victim is ally    → damage *= 0.25
  if victim is Emplacement/FOB and attacker is friendly → ignore entirely
  apply armour by damage type
  always apply impulse (knockback/knockdown/ragdoll) unless victim is Emplacement/FOB
```
All constants come from a `CombatRules` Resource so they can be tuned.

Mech knockdown: accumulate impulse in a decaying window. Above `Stability` → `KnockedDown` state. The mech body is temporarily driven by Jolt (a simplified rigid body or a few joints), then a get-up animation blends back to the controller. As built (F2.8): the pure `MechKnockdown` struct owns the gauge and phases; on knockdown `MechController` spawns a host-side `RigidBody3D` (`TumbleBody`, box ≈ the mech, mass = total weight), disables its own capsule and each physics frame moves the CharacterBody node to the body's position (yaw-only) and gives `Visual` the body's tilt, so the camera, aggro snapshot, corpse pusher and HUD keep reading the mech node. Get-up stands the CharacterBody where the body lies (pushed out of solid flow cells, onto the heightfield), frees the body and blends `Visual` upright. In M6 clients receive the mech transform + visual tilt in snapshots; they never simulate the tumble.

---

## 8. Networking

### 8.1 Transport
- `INetTransport` abstraction with three implementations:
  1. `LoopbackTransport`: single player (in-process, zero latency).
  2. `ENetTransport`: Godot `ENetMultiplayerPeer`, direct IP, dev/LAN.
  3. `SteamTransport`: GodotSteam (GDExtension) Steam lobbies plus `SteamMultiplayerPeer`. *Spike in M6: confirm C# bindings. If they're awkward, wrap Steam in a thin GDScript autoload and talk to it via signals.*
- Prefer **custom binary messages** over Godot RPC/MultiplayerSynchronizer for hot data (enemy snapshots, projectile events). Godot RPCs are fine for low-frequency things (lobby, chat, privileges).

### 8.2 Authority model
| Thing | Authority |
|---|---|
| Own mech movement | **Client-predicted**, sent to host at 30 Hz. Host accepts within sanity bounds (co-op: trust-but-clamp). |
| Own weapon firing | Trigger state (`FireRight`/`FireLeft` held bits) and the client's crosshair **aim point** ride in the 30 Hz `PlayerInputCommand` (lock targets join in F1.6). The host runs each weapon's rate of fire and spawns the authoritative projectiles. Lock targets are chosen by the **host FCS** from the aim direction (F1.6), not sent by the client; only a lock-cycle button bit travels in the command. Client shows local cosmetic muzzle/projectile immediately (M6). *(Changed from a per-shot `FireCommand` by owner decision, 2026-12-10.)* |
| Damage, deaths, points, waves, emplacements, squads, enemies | **Host** |
| Pings | Host relays |

### 8.3 Replication strategy (bandwidth is the main constraint)
- **Enemies:** quantised snapshots. Per enemy: `NetId (u16)`, X/Z (u16 each, map-relative), heading (u8), state/anim (u8) ≈ 8 bytes. Y is recomputed from the client's heightfield. Each tick, every client gets a **priority-ordered subset** (near own mech or near camera focus = higher rate) within a **byte budget** (~40–60 KB/s per client *(tune)*). Clients interpolate with ~100 ms delay. Spawn and death are reliable events.
- **Enemy projectiles:** **only spawn events** are replicated (`origin, velocity, type, spawnTick`). Clients simulate ballistic flight locally. Host decides all hits. Removal is implicit (lifetime) or explicit by event when the host detects an impact.
- **Player projectiles:** the same spawn-event approach.
- **Mechs:** state snapshots at 30 Hz (few entities).
- **Emplacements, squads, points, wave state:** delta-compressed state, reliable when changed.

### 8.4 Join flow
Lobby (Steam or ENet) → host sends `SessionConfig` (mission, privileges, mech loadouts) → clients load the map → host sends a **full state snapshot** → play. Mid-mission joining is allowed only during intermission.

### 8.5 Testing netcode
- Run 2–4 instances locally with ENet (`--host` / `--join 127.0.0.1` command-line args).
- Add a **simulated latency/packet-loss** option to the transport layer for testing.

---

## 9. Data-Driven Content
All tunables and content live in Godot `Resource` classes (C#, `[GlobalClass]`) saved as `.tres` in `/data/`:
`LegsDef`, `BodyDef`, `WeaponDef`, `EnemyDef`, `EmplacementDef` (with per-tier stats, footprint, breach cost), `SquadDef`, `WaveDef`, `MissionDef` (map, waves, spawn points, objectives, starting points, payout), `CombatRules`, `EconomyRules`.
Defs are referenced by **stable string IDs** (e.g. `"weapon.assault_rifle"`) in saves and network messages, never by resource path.

---

## 10. Save System
- Per-player local save in `user://` (JSON, versioned with a `schemaVersion` field and migrations).
- Contents: wallet, owned item IDs, secret unlocks, mech presets, mission completion (+difficulty), settings/keybinds.
- No cloud saves for 1.0 (Steam Cloud may be added later).

---

## 11. Testing & Tooling
- **GdUnit4** for unit tests (C# and GDScript). Sim code must be testable headless without a scene tree where possible (pure C# classes).
- **Benchmark scenes** in `/tests/bench/`: spawn N enemies + M projectiles, measure frame times, print a summary, exit. Run headless: `godot --headless --path . res://tests/bench/<scene>.tscn`.
- **Debug overlays** (toggle with F-keys in debug builds): flow-field arrows, cost heatmap, spatial hash, enemy counts, projectile counts, sim ms, network bytes/s.
- **Test scenes** per feature in `/scenes/test/` that run standalone (F6 in the editor).

---

## 12. Tech Decision Log
- 2026-12-10: Swarm and projectiles are SoA data with MultiMesh + VAT rendering, no physics bodies.
- 2026-12-10: Single player runs through LoopbackTransport using the same host-authoritative command path.
- 2026-12-10: Enemy projectiles are replicated as spawn events only. Clients simulate the flight.
- 2026-12-10: 2.5D maps (single heightfield) to keep flow fields and enemy Y cheap.
- 2026-12-10: Pinned Godot 4.7.2 .NET. C# targets net9.0 (the dev machine has no .NET 8 runtime; Godot 4.7 supports net9.0).
- 2026-12-10: GdUnit4 C# tests live in the game assembly (`/tests`, `Bulwark.Tests.*` namespaces) and run via `dotnet test` + the GdUnit4 test adapter. `ExportRelease` excludes `tests/**`, the test packages and the addon's C# file. Uses prerelease `gdUnit4.api` 5.1.0-rc7 because it is the first line that supports Godot 4.7.
- 2026-12-10: Greybox terrain is authored/rendered with the Terrain3D plugin; the sim never reads Terrain3D. An editor tool bakes heights to a `HeightFieldData` resource under `/data/maps/` that `HeightField` loads (implemented in F0.4).
- 2026-12-10: `LoopbackTransport` always serialises commands to bytes and back, so single player exercises the same serialisation path as networking (implemented in F0.3).
- 2026-12-10: `GameClock` is pure C#, stepped by the `Bootstrap` autoload from `_Process` (ProcessPriority = int.MinValue, so it runs before presentation). Max 5 catch-up ticks per frame; excess whole ticks are dropped (`DroppedTime`), the fractional remainder is kept for `Alpha`. Systems implement `ISimTickable` and register with an order. Pausing the SceneTree pauses the sim.
- 2026-12-10: `EventBus` events are structs passed by `in`; dispatch is synchronous, in subscription order, allocation-free, and handler exceptions propagate. Subscribe/unsubscribe is setup-time only (copy-on-write).
- 2026-12-10: `ServiceLocator` (via `Bootstrap.Services`) is for nodes and glue code. Sim classes take dependencies through constructors.
- 2026-12-10: Commands are `struct`s implementing `ICommand` (`Serialize`/`Deserialize`) with explicit stable `ushort` ids assigned in `CommandCatalog` (1–999 gameplay, 60000+ tests/tools). Packet = `[u8 MessageKind][u16 id][payload]`, little-endian, built by `NetWriter`/`NetReader` (bounds-checked; malformed input never throws past the dispatcher).
- 2026-12-10: `INetTransport` is pull-based: `Send` copies bytes, delivery happens only in `Poll`. `CommandPump` (tick order −1000) polls at the start of each sim tick, so commands apply at tick boundaries and are stamped with that tick.
- 2026-12-10: `CommandDispatcher` order: header → unknown id → payload decode (truncated/trailing bytes = `Malformed`) → global validators (privileges, F4.4) → per-command validators → the command's single handler. Rejections are counted and published as `CommandRejected` with a stable `RejectReason` byte. Send + dispatch are allocation-free in steady state.
- 2026-12-10: Terrain3D 1.1.0 (GDExtension) in `addons/terrain_3d`, desktop binaries only (Windows/Linux x86_64, macOS universal; GDD §1.2). Its C# bindings compile into our assembly but are only for tools/tests; game code must not depend on them in sim.
- 2026-12-10: Map conventions: north = −Z, maps centred on the origin. Terrain3D: 1 m vertex spacing, 256 m regions, `world_background = NONE`, collision `FULL_GAME` on physics layer 1 ("terrain"). Static props use layer 2 ("static_world").
- 2026-12-10: `HeightField` (Sim/World) stores every Terrain3D vertex (row-major, origin = first vertex) and samples bilinearly, identical to Terrain3D's `get_surface_height`. Baked by `scripts/tools/bake_heightfield.gd` to `data/maps/<map>/heightfield.res` (`HeightFieldData`). Measured on the greybox: max error 0.3 mm vs Terrain3D, 4.2 mm vs collision raycasts (AC: 0.1 m). Holes are not supported. Distant terrain renders at lower LODs, so the match is against the full-detail (LOD0) surface.
- 2026-12-10: The greybox map is generated by `scripts/tools/generate_greybox.gd` (seeded noise + flattened pads). Map markers for now are nodes in groups `fob`, `spawn_points`, `build_zones` (meta `size`), `static_obstacles`. F3.3/F5.1 will move them into `MissionDef`/map data.
- 2026-12-10: Debug overlay: C# `DebugStats` registry (service) holds push stats (`Add` → write `stat.Value`, allocation-free) and pull stats (`AddProvider`, polled at overlay refresh). GDScript publishes via `Bootstrap.SetDebugValue`. The `DebugOverlay` autoload (GDScript, F3, debug builds only, refresh 4 Hz) shows engine stats from `Performance` plus all registered stats. "Sim ms" = wall time inside `GameClock.Advance` per frame (avg/max over 60 frames). Future F-key overlays (flow field, spatial hash) should follow the same pattern.
- 2026-12-10: Mech input path: `LocalMechInput` (client) samples devices and sends a `PlayerInputCommand` (id 1) every sim tick at clock order −2000, before `CommandPump` (−1000), so loopback delivers it the same tick. The host validates it (`MechCommands`: finite, |move| ≤ 1, pitch ≤ limit, sender owns a mech) and passes a `MechIntent` to the peer's `MechController` via `MechRegistry`. Button presses are latched from input events and sent exactly once. The local aim (`MechAim`) updates every frame so the camera never waits for the host. Client prediction is still F6.3.
- 2026-12-10: Mech movement: pure `MechMotor.Step` (inertia, aim-relative strafing, turn-rate cap, jump/gravity) runs in `MechController._PhysicsProcess` at 60 Hz, then `MoveAndSlide` and the post-collision velocity is written back. The aim may lead the body by `MaxAimLead` (45°, *tune*). `MechMovementStats.Default` is a temporary hard-coded biped until F1.4.
- 2026-12-10: Physics interpolation is on project-wide. Cameras are driven in `_Process` from interpolated transforms with interpolation off on the rig. The 3P camera uses its own sphere sweep (`CastMotion`) instead of SpringArm3D, which updates on the physics tick and would lag. Layers: physics 3 = "mechs"; render 2 = own-mech parts hidden in first person.
- 2026-12-10: Energy (F1.2): `MechEnergy` (host state on `MechController`) with `TryDrain` (continuous) and `TryBurst` (one-off), shared by boost now and energy weapons in F1.7. Any use resets a regen delay; at 0 the mech is redlined and every use fails until energy is back to `RedlineRecoverFraction` (30%). `MechMotor.Step` order: turn → quick-boost burst → hold-boost drain (ground needs move input; airborne = lift) → horizontal inertia (skipped on the dash step) → vertical (jump/gravity/lift, lift never slows a faster rise) → regen. `MechButtons.Boost` is held state sent every tick; `Jump`/`QuickBoost` are latched from input events and sent once; unknown bits are rejected. `MechEnergyStats.Default` is temporary until F1.4. `MechController` exposes `GetEnergy()/GetEnergyFraction()/IsRedlined()` for GDScript (structs aren't readable from GDScript).
- 2026-12-10: Content defs (F1.4): `[GlobalClass]` Resources in `src/Data` (one class per file: `LegsDef`, `BodyDef`, `WeaponDef`, `MechRulesDef`, base `DefBase` with `Id`, `DisplayName`, `Validate()`). Each converts to a pure record (`LegsStats`, `BodyStats`, `WeaponStats`, `MechRules` in `src/Mech/PartStats.cs`) so sim logic and tests never need the engine. IDs are `legs.*`, `body.*`, `weapon.*`, `rules.*` and must not be renamed. `DefCatalog` (service) loads `/data/{parts,weapons,rules}` at startup (handles `.remap` in exports); invalid or duplicate defs are reported and skipped. `MechAssembly` (pure) derives GDD §3.2 stats, `MechMovementStats` and `MechEnergyStats`; `MechLoadout` (part IDs) is what saves and network messages will carry. `MechController` assembles its exported part IDs in `_Ready`; a loadout that can't launch leaves it inert and unregistered. `MechMovementStats.Default`/`MechEnergyStats.Default` remain only as fixed references for pure tests.
- 2026-12-10: Player projectiles (F1.5): `ProjectilePool` is SoA with a dense active list (swap-remove) and a free list; `FirstStep` lets a shot fired at a sub-tick time fly only the rest of that tick from the muzzle (exact spacing at any fire rate; the muzzle segment is still collision-tested). Tick orders: commands −1000, `MechWeaponsSystem` +50 (fires every registered `IWeaponHost`), `ProjectileSystem` +100. Collision per projectile per tick: integrate → `HeightField.IntersectSegment` (tile-sized chunks skipped via an 8×8-cell max-height grid; chunks that might hit are marched with slope-bounded steps never coarser than half a cell, then bisected to 2 cm) → `IStaticRaycaster` (pure AABB pre-filter; only ~0.2% of segments reach Godot's allocating `IntersectRay`) → nearest hit publishes `ProjectileImpact`. `SimWorld` (service) holds the current map's heightfield + raycaster, set by the level's `MapRuntime` node. Rendering: `ProjectileRenderer` writes one reused `float[]` per frame via `RenderingServer.MultimeshSetBuffer`, interpolating with `GameClock.Alpha`. VFX: `ImpactEventRelay` re-emits the C# event as a Godot signal for the GDScript `ImpactVfx` pool (GDScript can't subscribe to C# struct events).
- 2026-12-10: Benchmarks must be read from an optimized build: the editor's Debug configuration runs with the JIT optimizer off (~1.5–2× slower). Build with `dotnet build Bulwark.sln -p:Optimize=true --no-incremental` before running a bench, then rebuild normally. In-game projectile cost (~0.7 µs per live projectile per tick on the dev Mac) is ~2.5× a tight loop because the data is cache-cold at 30 Hz; benches must measure inside the game loop.
- 2026-12-10: FCS (F1.6, owner decision: host-side). `MechFcs` (pure, per mech, stepped at the start of the weapons tick) evaluates the GDD's screen-space lock box as an angular frustum from the head along the aim: half-extent `atan(LockBoxSize × tan(80°/2))` (80° = 3P vertical FOV), square in aim space, within `LockRange`. Line of sight (heightfield + statics) is checked only for chosen targets. The primary (soft-lock) is sticky; `CycleLock` (edge bit) moves it left-to-right with wrap; lost targets keep their lock for 0.25 s grace. Arm weapons lead the primary via the closed-form intercept `|P + V·t − S| = s·t`. Lock-on shoulder weapons accumulate one lock per `LockTimePerLock`, round-robin over in-box targets, capped at `min(weapon, body)` MaxLocks; `ClearLocks()` for firing (F1.7). Targets come from `ILockTargetSource`s in `TargetRegistry` (allocation-free `Get(index)`); ID ranges: enemies 1–65535 (F2), dummies 1,000,000+. Candidate buffer is fixed at 64 (nearest to box centre win).
- 2026-12-11: Weapons pass 1 (F1.7): `MechWeapons` keeps per-slot state (right/left/shoulder): ammo, reload timer, fire timer. Magazines auto-reload on empty and on the manual `Reload` edge; energy weapons pay `EnergyPerShot` via `MechEnergy.TryBurst` (so redline stops them), magazine and energy costs can combine. Spread is a uniform cone from a per-mech xorshift32 seeded by peer ID (host-authoritative, reproducible). The shoulder `FireShoulder` edge starts a salvo: one missile per FCS lock (interleaved across lock slots, limited by ammo; locks consumed via `ClearLocks`), one per `SalvoInterval` with exact sub-tick timing, launched up and fanned out by golden-angle; no locks → one unguided at the aim point. Projectiles carry `HomingTargetId` (0 = unguided; target IDs are never 0), `TurnRate`, `ProximityRadius`: `ProjectileSystem` steers toward the target's intercept (`Ballistics`, shared with the FCS) at ≤ TurnRate and detonates by proximity (`ImpactSurface.Target`). The renderer keeps one MultiMesh per `VisualId` (0 tracer, 1 missile, 2 laser). `MechButtons` (u8) is now full (Jump, Boost, QuickBoost, FireRight, FireLeft, CycleLock, FireShoulder, Reload): the next button must widen the field to u16 in `PlayerInputCommand` (wire format change).
- 2026-12-11: HUD (F1.8) is GDScript (`scenes/ui/hud.tscn`, `scripts/ui/`): each frame it gets the local pilot's mech from `Bootstrap.GetLocalMech()` and polls `MechController` accessors (AP, energy, speed, weapons, FCS lock targets as dictionaries, lead point). UI-rate allocations are acceptable there; C# never references GDScript. `MechController.CurrentAP` is real state (full until F2 damage). The lock box is drawn with half-size `tan(halfAngle) / tan(fov/2) × viewport_h/2` (`HudMath`, mirrored in GDScript), so it matches the host FCS in both camera views. Lock markers are smoothed on screen because target positions are 30 Hz sim state. UI is authored for a 1920×1080 base with `canvas_items` stretch and `expand` aspect. `hud.get_state()` is a read-only test hook.
- 2026-12-11: EnemySim (F2.1): SoA per §4.1 (capacity 4,096, dense active list + free list, swap-remove), tick order −400. `NetId` is a rolling u16 (1..65535, skipping live IDs) with an O(1) `slotByNetId[65536]` table; it doubles as the FCS lock target ID, so a recycled slot never inherits a lock. EnemySim is an `ILockTargetSource` in `TargetRegistry`. The spatial hash is a uniform 4 m XZ grid over the heightfield bounds (rebuilt on map change), refilled every tick by counting sort into flat `cellStart`/`items` arrays; queries filter by exact XZ distance. Per-type stats come from `EnemyDef` (`enemy.*`) through `EnemyTypeTable` (byte TypeId, ordered by string ID). `SimWorld` now carries the goal (FOB), goal radius and spawn points, read by `MapRuntime` from the level's `fob`/`spawn_points` groups. Events: `EnemySpawned`, `EnemyDespawned`, `EnemyReachedGoal`. Debug commands use catalog IDs 900–999 and are rejected by the host outside debug builds (`DebugSwarmCommand`, sent by the `SwarmDebugKeys` autoload via `Bootstrap.SendDebugSwarm`). `EnemyPlaceholderRenderer` (one MultiMesh of boxes) was temporary and is replaced by `SwarmRenderer` (F2.2).
- 2026-12-11: Swarm rendering (F2.2): `SwarmRenderer` keeps one MultiMesh per (enemy type × 64 m chunk) with a tight `CustomAabb` (chunk XZ ± 2 m, heightfield Y range; edge chunks extend outward) so Godot culls whole chunks; each frame it buckets live enemies by (type, chunk) in two passes and uploads every non-empty bucket with one `MultimeshSetBuffer` (16 floats per instance: transform + custom). Bucket capacity grows by doubling (GPU realloc only past a new peak). Instances interpolate position, heading (`EnemySim.PrevHeading`, shortest arc) and walk phase (`AnimPhase + speed·alpha·dt / StrideLength`). VAT layout: RGBAH texture, width = vertex count, rows 0..F−1 = position offsets, rows F..2F−1 = animated normals, `UV2.x` = vertex index; `assets/shaders/swarm_vat.gdshader` lerps adjacent frames with `texelFetch` (vertex colours are sRGB → linearised). `INSTANCE_CUSTOM` = (clip, phase, hit flash, tint). Placeholder content is generated by `scripts/tools/bake_skitter_vat.gd`; `EnemyDef` carries `VisualMesh`, `VatTexture`, `VatFrames`, `StrideLength`, `EyeColor`. The renderer has diagnostic switches (`DisableVat`, `DebugBoxMesh`, `ChunkSize`) used by `tests/bench/swarm_render.tscn`.
- 2026-12-11: Flow field (F2.3), `src/Sim/Flow/`: 2 m `FlowGrid` over the heightfield bounds (greybox 256×256). `CostField` rasterizes static_world collision at map load (exact Y-rotated boxes and cylinders, AABB fallback), conservatively: a cell is solid if its centre is within clearance (Small = 0.8 m) + half a cell of the prop, so an enemy centre in a free cell keeps its clearance despite quantization; this replaces the editor bake in §5 (cheap, never stale). Cells are Free / Static / Blocker; the solver input is slowness (1 open, ∞ static, 1 + breachCost/cellSize on blockers, so crossing one blocker cell costs ≈ the breach detour). `FlowSolver` = fast marching (binary heap, lazy deletion, preallocated) seeded with free cells within GoalRadius; direction = normalised −∇T (central differences, one-sided next to solid/unreachable). `FlowFieldService` (tick −450) composes on the main thread, solves on `Task.Run` into the back `FlowFieldSnapshot`, swaps on the next sim tick (`SimWorld.Flow`), coalesces requests while in flight; host-only. `EnemySim` samples the direction bilinearly (fallback: straight to goal), moves per axis against solid cells (slide), and pops enemies found inside a solid cell to the nearest free cell (ring search ≤ 8). Blocker API (`SetBlocker`/`RemoveBlocker`) is what F3.4 emplacements use; debug command id 901 toggles a test wall. Debug draw (`FlowFieldDebugDraw`, F4) is presentation-only.
- 2026-12-11: Separation (F2.4), `EnemySim.Step`: a snapshot pass copies tick-start positions to `PrevPosition`; all neighbour reads use them (with the hash built from the same positions), so movement is order-independent (Jacobi) and deterministic. Per advancing enemy, `Neighbours` scans its hash cell then the 8 around it: separation steering Σ(1 − d/R)·away uses at most 8 neighbours within `SeparationRadius` (own cell first), while contacts are resolved against every neighbour (an earlier cap-on-everything version missed touching neighbours in adjacent cells and let crowds compress). Desired = flow + weight·separation, clamped to speed; then a contact constraint removes the velocity component into touching neighbours (slide, don't burrow); then the overlap push (½ share vs movers, full vs arrived, × OverlapPush, ≤ 0.5 m/tick) is added to the move, and the whole move goes through the per-axis solid-cell collision. Arrived enemies don't move. Contact arrival: touching an arrived enemy within GoalRadius + 6 m. `OverlapFraction()` (touching pairs with d < 0.75 (rᵢ + rⱼ)) is the crowding metric for tests, benches and the overlay.
- 2026-12-11: Combat (F2.5). `DamageResolver.Resolve(DamageEvent, CombatRules)` in `src/Sim/Combat` is the only place damage numbers are computed: friendly-fire table, then armour × K/(K + armour) by damage type; impulse kept except for structures. `ProjectileSystem` picks the nearest hit along each swept segment among terrain, static props, the homing fuse, enemy spheres (`EnemySim.RaycastEnemies`: hash cells over the segment's AABB widened by 0.6 m for movement since the hash rebuild) and corpse spheres (`CorpseSim.RaycastCorpses`); the direct victim takes full damage, then splash (radius > 0) hits enemies and corpses in range with linear falloff, skipping the direct victim. Enemy death publishes `EnemyKilled` (velocity includes the killing impulse) → `CorpseSim` spawns the body and `KillStats` counts it. `CorpseSim` (tick −350, after EnemySim): SoA discs with gravity, a weak bounce, ground friction and a visual roll onto the back; support = terrain or the top of an *older* corpse underneath (piles form deterministically); same-layer neighbours slide apart; walking enemies drift them along, `IBodyPusher`s (mechs) push them out of their radius; all moves respect the flow field's solid cells; hits add impulse/mass + lift + spin and subtract HP, at 0 → `CorpseGibbed` (gore VFX) and free; FIFO cap 500 (+32 sinking headroom). Enemies read `IPileHeight` to ride over piles (Y += pile height, speed × 0.7 while > 0.2 m). Presentation: `CorpseRenderer`, `CombatEventRelay` → `gore_vfx.gd`, hit flash via INSTANCE_CUSTOM.b.
- 2026-12-11: Aggro & melee (F2.6). `AggroTargets` (service) lists `IAggroTarget`s (mechs now; squads/emplacements later). Each tick `EnemySim` snapshots them into flat arrays (no interface/Godot interop calls in the per-enemy loop), then per enemy: leash check every tick (target gone or beyond AggroRadius × LeashFactor → Advancing); a decision scan when `(NetId + tick) % 8 == 0` picks the nearest target of the first priority kind in range (Fob ends the search). Engaging enemies steer straight at the target (half separation), Attacking ones (within radius + target radius + reach, 0.3 m hysteresis) stand with no separation steering and run the bite cycle (clip 0.4 s, hit at the windup through `DamageResolver`, every MeleeInterval). Targets are solid cylinders: overlap push + contact normal in the movement step, plus a hard keep-out after integration. Mechs resolve the swarm in `MechController` with the pure `CrowdBlocking` (contacts ahead weighted by cos; resistance vs push strength 2 walk / 8 boost / ∞ dash; blocked = remove the velocity into the crowd face; shoved contacts are moved via `EnemySim.Shove` through solid cells). `MechDamaged` → `DamageFeed` ring buffer → HUD arcs/vignette; → `CombatEventRelay.MechHit` → sparks. VAT multi-clip layout: walk rows [0, 2F), bite rows [2F, 2F + 2B) (positions then normals), shader uniforms `frame_count`, `bite_frames`, INSTANCE_CUSTOM.r = clip. `SpatialHash` also stores item X/Z in cell order so neighbour scans stream contiguous memory.
- 2026-12-12: Enemy projectiles (F2.7). `EnemyProjectiles` (tick +110) is a dense SoA pool (live entries at 0..Count−1; freeing moves the last entry in) so the per-tick loop streams memory. Each step follows the exact parabola (pos += v·dt − ½g·dt²), matching `Ballistics.SolveArc` (low-arc launch for a speed and gravity; 45° when out of reach). Tick = phase 1 on the `WorkerPool` (integrate + nearest hit, read-only on shared state, writes only per-entry results) then phase 2 serially in index order (damage through `DamageResolver`, splash, events, frees) — deterministic regardless of thread count. Collision order: terrain (fast reject using the cached ground under the previous position), props (flow grid `BlocksProjectileAt` below `StaticTop`, skipped above the map's tallest prop), mechs (aggro-target snapshot cylinders with a reach pre-check), and for low shots corpses/enemies via their hashes. `WorkerPool` (src/Core) = persistent threads (cores − 1, max 7), allocation-free `Run(IParallelRange, count)`; Parallel.For was avoided because it allocates per call. Ranged enemies (`AttackKind.Ranged`) engage to `FireRange` (+5 m hysteresis), keep full separation while firing, and launch at `FireWindup` with lead (target velocity from the aggro snapshot) + deterministic spread. The bite clip fields became generic attack-clip fields (`AttackFrames`, `AttackClipSeconds`); clip 1 = bite or spit.
- 2026-12-13: Knockdown (F2.8). `MechKnockdown` (pure, `src/Mech`): hits with impulse × `CombatRules.MechImpulseScale` ≥ `MinHitFraction` × Stability fill a gauge draining at Stability/`Window` per s; at ≥ Stability → Tumbling (gauge reset, impulse-weighted push direction kept) → Resting (tumble body below 0.5 m/s and 0.6 rad/s for 0.3 s) → GettingUp (after `RestSeconds`, the 4 s cap, or an early get-up paid with `MechEnergy.TryBurst`) → Standing with `ImmunitySeconds` of no build-up. Tunables: `MechRulesDef` knockdown group → `MechRules.Knockdown`. `MechController.ApplyDamage` no longer drops 0-damage hits (impulse-only NPC hits still count). Tumble: a per-mech Jolt `RigidBody3D` created on demand (allowed: mechs are few; the "no body per entity" rule is about swarm/projectiles), CCD on, damped, friction 0.9; while down the motor and crowd resolve are skipped and fire inputs are gated, energy and reloads still tick. `ProjectileSystem` splash now also resolves Player-kind `AggroTargets` (cylinder distance, Player → Player via `DamageResolver`, shooter included); there is still no direct projectile-vs-mech test. Enemy glob hits now pass their impulse too. Events: `MechKnockedDown`, `MechGotUp`.
- 2026-12-13: Downed & mission fail (F2.9). `MechController` implements `IDownable`: damage taking AP to 0 → Downed (`PlayerDowned`), reusing the F2.8 tumble body for the collapse (frozen once it rests); Downed mechs report `IsAlive = false`, so aggro, glob and splash code drop them without new checks; weapons/FCS skip them; `ApplyDamage` ignores further hits. `MissionFailWatcher` (`src/Sim/Mission`, tick +900) fails when every `IDownable` in the `MechRegistry` is Downed for `FailDelay` (3 s) and publishes `MissionFailed` once; `Bootstrap` pauses the SceneTree on it (which also stops the clock) unless `Bootstrap.FreezeOnFail` is off. The fail screen is a `PROCESS_MODE_ALWAYS` CanvasLayer. `Bootstrap.RestartMission()` clears the swarm, corpses, both projectile pools, kill stats and the watcher, unpauses and reloads the scene: host-local mission control, not a gameplay command (sim is frozen, so a command could not run); F5.1 will own it. `DebugMechCommand` (id 902) downs/repairs the sender's own mech in debug builds.
- 2026-12-13: FOB (F3.1). `FobSim` (`src/Sim/Td`, tick +60) owns FOB HP and the built-in turret; stats from `FobDef` (`fob.default`, `data/emplacements`). It registers two `IAggroTarget`s while `SimWorld.Goal` is set: the bunker (kind Fob, `CombatantKind.Structure`, a box footprint) and the turret (new kind Turret). `IAggroTarget.FootprintHalfExtents` (default zero = cylinder) makes a target an axis-aligned box rounded by `BodyRadius`; `AggroGeometry` gives nearest point / distances, used by `EnemySim` for leash, picking, reach, steering, contact keep-out and spit aim, and by `EnemyProjectiles` (bisected segment vs rounded box, radius + 1 m so the FOB is hit before its own static cells; splash). The FOB's rounding radius is a 1 m attack skin so melee reach works from outside the solid flow cells. `PickTarget` now treats Fob like any kind; AtGoal arrival only applies when no live Fob target exists (pure rigs). The turret retargets every 0.2 s to the in-range enemy nearest the FOB that is not hidden behind the bunker block, slews at its turn rate, and fires into the player `ProjectilePool` with `OwnerId = −2` (kills count; no player hit-confirm); rounds start clear of the tower column. `MissionFailWatcher.Fob`: a destroyed FOB pends the fail with cause "FOB destroyed" (uncancellable). Events: `FobDamaged`, `FobDestroyed`, `FobTurretDamaged`, `FobTurretDestroyed`; `CombatEventRelay` forwards them to VFX. `FobView` draws the placeholder turret from sim state.
- 2026-12-14: Team points (F3.2). `TeamPoints` (`src/Sim/Td`, host service) subscribes to `EnemyKilled` and awards `round(KillPoints × EconomyRules.KillPointsMultiplier)` to one shared `Balance`, tracking `EarnedBy(sourceId)` (the kill's `KillerId`: peer id, FOB turret −2, later emplacement/squad ids); `TrySpend` never overdraws, `Refund` isn't counted as earned, `Award` covers bonuses/debug; every change publishes `PointsChanged`. `Reset(StartingPoints)` at startup and in `Bootstrap.ResetMissionState`. `EconomyRulesDef` (`rules.economy`) → `EconomyRules` via `DefCatalog.EconomyRules` (defaults if absent). `PointsFeed` is a presentation ring of own-kill gains for the HUD popups. `DebugPointsCommand` (903) awards 1,000 in debug builds.
- 2026-12-15: Build grid (F3.3). `BuildGrid` (`src/Sim/Td`) uses the flow field's `FlowGrid` cells (2 m), the cost field's static mask (so props and the FOB block building, with the same clearance), a zone mask from `SimWorld.BuildZones` (rects from the level's `build_zones` markers via `MapRuntime`) and an occupant id per cell. `Validate` checks in order: bounds, zone, static, overlap, slope (`HeightField.SlopeDegrees` per cell), height spread over the cell corners (rest height = their average), bodies (`IOccupancy`). `BuildService` (host service) rebuilds the grid when the cost field or zones change, adds the points check, previews for the UI (footprint centred on the aim point) and handles `BuildRequest` (id 10: type, anchor cell, rotation; rejects InvalidArgument / InvalidPlacement / InsufficientPoints) by spending through `TeamPoints` and publishing `StructurePlaced`. Occupancy = Player/Squad aggro targets + live enemies (hash query); corpses ignored. `DebugRemoveStructureCommand` (904). The temporary build mode is GDScript UI calling `Bootstrap` previews; `Bootstrap.BuildModeActive` makes `LocalMechInput` drop fire/reload bits. Buildables are placeholder `BuildableDef`s (`build.*`) until `EmplacementDef` (F3.4).
- 2026-12-15: Emplacements (F3.4). `EmplacementDef` (`emplacement.*`, three embedded `EmplacementTierDef`s) → `EmplacementStats` in an `EmplacementTable` (sorted ids) that `BuildService` places. `EmplacementSim` (`src/Sim/Td`, tick +60) creates an `Emplacement` on `StructurePlaced`: an `IAggroTarget` (box footprint minus a 0.2 m skin, `CombatantKind.Structure`, kind `Emplacement` for turrets, new `Blocker` for barricades; ids 2,000,000 + structure id) registered at once; after `DeploySeconds` it lands and becomes a flow-field blocker (id 100,000 + structure id) with breach cost 0, so it is solid to movement without changing routes until F3.5. Turrets run a `TurretBrain` (extracted from `FobSim`, which now uses it too: retarget every 0.2 s to the in-range enemy closest to the FOB, slew 240°/s, lead, 4° cone, player-pool rounds) with owner id `SourceIdOf(id)` = −(1000 + id); `TeamPoints.SetSourceOwner` rolls those earnings up to the builder. Upgrades (`UpgradeRequest` 11) keep the HP fraction; sells (`SellRequest` 12) refund floor(total spent × SellRefundFraction or PrepSellRefundFraction). Sold/destroyed emplacements drop their target and blocker and free their grid cells through `BuildService.RemoveStructure` (`StructureRemoved`). `EmplacementView` builds placeholder visuals from sim state (shared `TurretModel` with `FobView`).
- 2026-12-15: Blockers in the flow field (F3.5). Landed emplacements set their flow blocker at `EmplacementDef.BreachCost` per cell (Barricade 40, Autocannon 400, so routes avoid turrets but stay finite). AttackBlocker: on an Advancing enemy's decision slice (1/8 per tick), `EnemySim.ProbeBlocker` samples the flow direction and checks the cell one cell past its body (melee) or marches to `FireRange` (ranged) for the first non-free cell; a `Blocker` cell resolved through `IBlockerLookup` (`EmplacementSim.TargetIdAt`: grid occupant → the emplacement's aggro target) becomes its target with `OnBlocker` set (no leash; the existing footprint attack path bites/spits it). A higher-priority aggro pick (players) still overrides. When the blocker dies it leaves the aggro snapshot, the enemy disengages and follows the recomputed field. No separate enum state was needed. The F8 debug wall has no target: enemies just press against it.
- 2026-12-15: Command View (F4.1) is presentation only. `command_view.gd` owns its Camera3D and toggles `Bootstrap.CommandViewActive`; while set, `LocalMechInput` sends neutral `PlayerInputCommand`s (no move/buttons, aim kept) and ignores look/capture, `MechCameraRig` ignores V, build mode is refused, the HUD hides its mech panels. `CommandViewOverlay` (C#) reads sim services directly: enemy dots as one billboard MultiMesh (no depth test, colours per type, `GameClock.Alpha` interpolation), a density heatmap as a MultiMesh of 4 m quads from the pure `DensityGrid` at 5 Hz (a `Decal` did not draw on Terrain3D's shader), route arrows from the published flow snapshot (rebuilt on `Generation` change), range rings/outlines as an `ImmediateMesh` rebuilt on a cheap state hash. Edge-scrolling only starts after the mouse has moved inside the window (a parked cursor must not drag the map).
- 2026-12-15: Hold mode (F4.2). `HoldModeCommand` (id 13, sent by `command_view.gd` on enter/exit) toggles `MechController.HoldMode` on the host. While held, `SetIntent` ignores pilot intent and `StepWeapons` (sim tick) writes the intent itself: every 0.25 s `HoldTargeting.Pick` (pure; attackers of this mech first, then nearest within `LockRange`; line of sight for the best 8 only: `HeightField.IntersectSegment`, `IStaticRaycaster`, barricade cells of the flow snapshot) picks a target; aim yaw/pitch at its lead point, arms fire once the body is within `MaxAimLead`, energy weapons only above 40%. The motor turns the body toward the aim as usual; no move/boost/shoulder. The warnings are Command View HUD presentation from `DamageFeed`.
- 2026-12-15: Build UI in Command View (F4.3). `cv_build.gd` is pure presentation over the F3 commands (`BuildRequest` 10, `UpgradeRequest` 11, `SellRequest` 12): previews through `Bootstrap.PreviewBuild` (the host's own checks), the mouse's ground point from `command_view.gd` (`RaycastTerrain` along the camera ray; tests set `mouse_point_override`), info from `GetStructureInfoAt`. The temporary F3.3 build mode (`build_mode.gd`, `Bootstrap.BuildModeActive`) was removed. Test note: the GdUnit scene runner can step several physics frames before a process frame, so UI tests wait on `ProcessFrame`.
- 2026-12-15: NPC squads (F4.5). `SquadSim` (`src/Sim/Squads`, tick −340, host) holds squads plus flat member arrays (capacity MaxSquads × 12); each member is an `IAggroTarget` wrapper (kind Squad, `CombatantKind.NpcAlly`, ids 3,000,000 + member) so the swarm's existing aggro/melee/glob code fights them. Movement: the formation anchor follows a `GridPathfinder` A* path (8-neighbour, no corner cutting, octile heuristic, preallocated heap, supercover string pulling; walls = static cells + flow-snapshot blocker cells); repaths on order, on flow-generation changes and every 1 s for Follow/Guard; members steer to rotated formation slots, fall back to the anchor (or its last waypoint) when a wall is in the way, and slide along walkable cells. Shooting: per member, a target every 0.3 s (attackers of this squad first, terrain LOS), player-pool rounds with the new per-projectile `Attacker` = NpcAlly (`ProjectileSpawn.Attacker`, used by `ProjectileSystem` for `DamageResolver`), owner id −(5000 + squad id) rolled up to the buyer. Player explosion splash now also resolves against NpcAlly aggro targets (25%). Commands: `BuySquadRequest` 14, `SquadOrderCommand` 15 (≤ 6 ids; owner-only). `EnemySim` now rejects aggro targets by precomputed XZ bounds before the exact contact maths (36 extra small targets had pushed the swarm from 1.7 to 3.8 ms; now 2.3 ms). `SquadView` draws riflemen as MultiMeshes and spawns presentation-only Jolt ragdolls on `SquadMemberDied`.
- 2026-12-16: Pings (F4.7). `PingSim` (`src/Sim/Pings`, tick −330, host) keeps a small list of pings (id, owner, type, point, attached enemy NetId, killed, age, life); attached pings copy their enemy's position each tick and, when it's gone, detach as killed with a 1.5 s fade. `PingRequest` (16: type, point, enemy NetId) is validated for type, finite point, heightfield bounds and a per-player rate limit on sim time (new `RejectReason.RateLimited`); a dead or unknown NetId places the ping unattached, and the owner's oldest is replaced past the cap. `PingRemoveRequest` (17) is owner-only. The client resolves its ray (camera through crosshair or cursor) in `Bootstrap.SendPingRay` against the heightfield, static props and `EnemySim.RaycastEnemies`. Presentation is one GDScript CanvasLayer (`pings_layer.gd`): it reads `GetPings()`/`GetPingFeed()`, consumes G / middle-click / own-ping clicks in `_input` (before Command View's `_unhandled_input`), and sets `Bootstrap.PingWheelOpen` so `LocalMechInput` ignores look input while the wheel is open. Tunables in `rules.pings`.
- 2026-12-17: Mission state machine (F5.1). `MissionSim` (`src/Sim/Mission`, tick 880, just before `MissionFailWatcher` at 900) holds the phase (None = free sandbox, Briefing, Prep, Wave, Intermission, Victory, Defeat), timers, current wave and waves cleared. A `MissionRunner` node on a level (`main.tscn`) loads a `MissionDef` (`mission.*`, with embedded `WaveDef`s) through `Bootstrap.LoadMission`, which pauses the `GameClock` for the briefing; `DeployMission` (Briefing → Prep) and `RestartMission` are host-local mission controls because no command can run while the clock is paused. Prep/intermission end on their timer or a host-only `MissionReadyCommand` (18). A wave ends when `SpawningDone` (set at wave start until F5.2's spawner drives it) and `EnemySim.Count == 0` for 3 s, or at `WaveDef.MaxDuration`. Defeat is `MissionFailed` from the watcher, which is now gated by `MissionFailWatcher.Enabled` (on in None and while playing, off in Briefing/after the end). Victory pauses the tree like a fail. `EmplacementSim.PrepPhase` follows the phase. Payout is pure (`MissionPayout.Compute`) over `TeamPoints.KillPointsEarned` (kill awards only). Events: `MissionPhaseChanged`, `WaveStarted`, `WaveCleared`, `MissionVictory`. `DebugMissionCommand` (905) skips/wins in debug builds. UI: `mission_screens.gd` (PROCESS_ALWAYS); with a mission loaded, the old fail screen only shows the Downed countdown.
- 2026-12-17: Wave spawner (F5.2). `WaveSpawner` (`src/Sim/Mission`, host-side, tick 870, just before `MissionSim`) plays a `WaveStats`' spawn groups: preallocated per-group arrays (type, point, total, spawned, start, duration), `due = ceil(total × progress)`, at most 64 spawns per tick, and at the enemy cap it waits (checks free capacity first, so `EnemySim.Dropped` stays 0). `MissionSim.StartWave` calls `Begin`; leaving the Wave phase calls `Stop`; `SpawningDone` is now `override ?? Spawner.Done`. Spawn points are named by meta `spawn_id` (else the lowercase node name) with meta `spawn_radius`, collected by `MapRuntime` into `SimWorld.SpawnPointIds` / `SpawnRadii`. `Bootstrap.LoadMission` refuses a mission whose groups name an unknown enemy or spawn point (`MissionStats.CheckRefs`). `CountMultiplier` is the player-count hook (1 until M6).
- 2026-12-17: Bonus objectives (F5.3). `ObjectiveSim` (`src/Sim/Mission`, tick 875, between the spawner and `MissionSim`) is loaded by `MissionSim.Deploy` from `MissionStats.Objectives` and ticks only while the mission is played (`Running` follows the phase gates). Positions come from level markers in group `objective_markers` (meta `objective_id`) collected into `SimWorld.ObjectiveMarkers`. Forward Hives are an `ILockTargetSource` (ids 4,000,000 + index) and an `IHostileStructures` that `ProjectileSystem` tests directly (segment-vs-sphere, splash, homing fuse), resolved through `DamageResolver` as an Enemy-side victim (not `CombatantKind.Structure`, which is the friendly side). Guards are ordinary `EnemySim` rows with a `GuardTag` / `GuardHome` / `GuardLeash`: no route, they drift back to a post and drop targets past the leash; `EnemySim.WaveCount` (Count − GuardCount) drives wave clearing and the strip. A destroyed hive calls `SimWorld.DisableSpawnPoint`; `WaveSpawner` remaps a closed point's groups to round-robin over the open ones; `EnableAllSpawnPoints` on reset. Rescue squads are `SquadSim.SpawnStranded` (owner 0, `Free`, outside `MaxSquads`), ordered to Follow the first mech in range, then `SetOwner` at the FOB. Objective points use `PointsReason.Bonus`; credits are extra `MissionPayout` lines on victory. Presentation: `objectives_layer.gd`, `ObjectiveView`.
- 2026-12-18: HUD v2 (F5.5). The radar is drawn in GDScript (`hud_minimap.gd`) but the swarm is binned in C#: `RadarSnapshot` (`src/Presentation`, pure) rotates enemies within range into radar space (facing = −y) and returns up to 400 dots with kinds, turning crowded 24×24 cells (≥ 4 enemies) into blobs once more than 400 are in range. `Bootstrap.GetRadar(centre, yaw, range)` rebins at most once per frame and hands the results over with `Variant.CreateFrom(Span<T>)`, so no managed garbage per frame. Route arrows come from `SimWorld.Flow` on a 16 m lattice, rebuilt every 0.5 s or 8 m and rotated per call. Other markers reuse existing accessors plus `GetEmplacementMarkers`, `GetAllyMechs` (mechs other than the local peer; `IAllyStatus` gives AP for non-`MechController` mechs) and `GetMissionSeconds`. The wave / countdown line moved from `mission_screens.gd` into `hud_top.gd`. Panels hidden by Command View reset their test state, because a hidden control doesn't redraw.
- 2026-12-18: Debug command lockout (F5.6). `MissionDef.AllowDebugCommands` → `MissionSim.DebugAllowed` (true with no mission loaded). Bootstrap registers a `CommandDispatcher` global validator that rejects command ids 900–999 with `NotPermitted` while it is false, so the lockout is host-side and covers every debug command without per-command changes; `swarm_debug_keys.gd` also stops sending them. Read-only debug views (F3 overlay, F4 flow draw) aren't commands and stay available. `main.tscn` runs `mission.slice` (locked); `scenes/test/mission_test.tscn` runs the debug-enabled test mission for in-engine tests.
- 2026-12-11: GPU benchmarks on the dev MacBook (Radeon Pro 5300M) drift by ~2× within a session (empty-scene GPU time 6.4 → 14.2 ms over repeated runs, most likely thermal throttling that macOS does not report). Record GPU-bound benchmarks from a cold start and report the variance; compare A/B variants back-to-back only.
