# Game Design Document: BULWARK (working title)

> **Status:** Living document. Design decisions here were agreed with the project owner.
> Do **not** change a design decision without asking the owner. Add questions to §18 (Open Questions) instead.
> Numbers marked *(tune)* are starting values meant to be balanced in playtesting. Change them freely and note the change in the commit.

---

## 1. Vision

A co-op (1–4 player) third-person mech shooter in which a squad of customisable mechs holds a Forward Operating Base (FOB) against **thousands** of alien enemies at once, many of which shoot back.
It mixes three things:

1. **EDF-scale horde shooting.** Huge swarms, dense projectile fire, chaotic physics, and comedic knockdowns.
2. **PS1 Armored Core mech feel.** Heavy, weighty mechs built from parts, with boost/energy management and lock-box auto-aim. The controls are modernised, not literally PS1.
3. **Tower-defence strategy.** Enemies push toward the FOB. Players build emplacements in build zones, shape enemy routes with barricades, and command NPC squads from a top-down **Command View**.

### 1.1 Design Pillars
| Pillar | Meaning | Test |
|---|---|---|
| **Overwhelming odds** | The screen should regularly fill with enemies and enemy fire. | ≥1,000 live enemies and ≥5,000 live enemy projectiles at 60 FPS on a mid-range PC. |
| **Weight & mastery** | Mechs feel heavy. Skill shows in energy management, boost-dodging and target selection. | A skilled player takes noticeably less damage by boost-dodging visible projectiles. |
| **Shoot *and* build** | The shooter loop and the TD loop feed each other. | Kills generate the points that pay for emplacements and squads. Emplacements create kill zones the shooters exploit. |
| **Co-op chaos, not griefing** | Friendly fire and knockdowns are funny, never run-ruining. | Player friendly fire is reduced to 25%. NPCs can never damage players. |

### 1.2 Non-goals
- No PvP.
- No literal PS1 tank controls.
- No class system (EDF-style). Role comes from mech assembly.
- No procedural maps for 1.0.
- No mobile, console or web targets for 1.0 (desktop only: Windows primary, Linux/macOS best-effort).
- No recreation of EDF or Armored Core content, names, characters, art or music. All factions, enemies, parts and names are original.

---

## 2. Core Loops

### 2.1 Moment-to-moment (seconds)
Boost to reposition → lock onto targets in the FCS box → fire weapons → watch energy/heat → dodge visible enemy projectiles → collect kill points (automatic) → repeat.

### 2.2 Mission (minutes)
Prep phase (build and position) → wave → intermission (build/repair/reposition) → … → final wave/boss → payout.
During waves, the player chooses between defending at the FOB, killing in the field, attempting off-path **bonus objectives**, and building or commanding from Command View (which leaves their mech exposed).

### 2.3 Meta (hours)
Earn credits → buy parts, weapons and emplacement types in the shop → tune the mech in the Garage → take on harder missions → complete bonus objectives to get **secret unlocks** that the shop doesn't sell.

---

## 3. Player Mech

### 3.1 Assembly (simplified)
A mech has **2 frame parts** and **3 weapon slots**:

| Slot | Options | Determines |
|---|---|---|
| **Legs** | Biped, Reverse-Joint, Tank, Hover | Move speed, turn rate, jump/boost behaviour, load capacity, stability, landing behaviour |
| **Body** | Light / Medium / Heavy cores (several per class) | AP (hit points), armour (kinetic/energy), energy capacity and regen, FCS (lock box size, lock range, multi-lock count), head-camera position for first person |
| **Right Arm** | Hand weapons | Primary weapon |
| **Left Arm** | Hand weapons or melee (blade) | Secondary weapon |
| **Shoulder** | Missiles, artillery, radar, shield, etc. | Special weapon or utility |

**Budgets:**
- **Weight ≤ Leg load capacity.** If the mech is over capacity, it cannot launch.
- **Energy:** the body provides capacity and regen. Boosting and energy weapons drain it. At zero energy the mech is *redlined*: no boost and no energy weapons until energy recovers to 30% *(tune)*.

### 3.2 Derived stats
`AP`, `Kinetic Armour`, `Energy Armour`, `Total Weight`, `Load Capacity`, `Speed` (ground), `Boost Thrust`, `Turn Rate` (deg/s cap), `Energy Capacity`, `Energy Regen`, `Stability` (knockback resistance), `FCS Lock Box` (screen-space size), `Lock Range`, `Max Locks`.
Heavier mechs (relative to capacity) are slower to accelerate and turn. Ground and boost top speed, acceleration and boost acceleration, and turn rate scale with `1 − 0.5 × (load / capacity)` *(tune)*, where load = body + weapons (the legs carry everything above them). Quick-boost, jump, lift and deceleration are not penalised.

### 3.3 Leg types
| Legs | Character |
|---|---|
| **Biped** | All-rounder. Medium speed, medium stability, normal boost. |
| **Reverse-Joint** | High jump. Light. Low stability (easily knocked down). |
| **Tank** | Very high load capacity and stability. Slow. Can fire heavy shoulder weapons without bracing. Cannot jump, only boost-dash on the ground. |
| **Hover** | Fast, glides over water and slow terrain, can't stand still precisely (drifts). Low load. |

### 3.4 Controls (modernised Armored Core feel)
- **Movement:** WASD / left stick. Mechs accelerate and decelerate with inertia.
- **Aim/turn:** mouse / right stick. Yaw is **capped by the Legs' turn rate**, so you can't flick 180° instantly. The camera can lead the body slightly, and the body catches up at the turn-rate cap. Pitch is free within ±60°.
- **Boost:** hold the Boost button to boost (energy drain, higher speed). A separate Quick Boost button gives a quick-boost dash (energy burst). Boost raises horizontal speed on the ground and in the air; it gives no lift.
- **Jump:** short hop. Reverse-joint legs jump much higher. **Jump jets:** keep holding Jump (or press it again) while airborne for lift (energy drain, locked out at redline). Legs without lift (Tank) have no jets. Jets and Boost together give a fast climbing glide, paying both drains.
- **Fire:** RMB/LMB or triggers fire the right/left arm. A dedicated button fires the shoulder weapon.
- **FCS auto-aim:** a lock box sits in the centre of the screen. Targets inside it within lock range get **soft-locked**: arm weapons auto-correct toward the locked target's predicted position. Lock-on weapons (missiles) accumulate locks over time, up to `Max Locks`. Manual aim still matters for targets outside the box and for weak points.
- **Lock cycling:** a button cycles the priority target inside the box.
- **Camera toggle:** cycles Third Person ↔ First Person. A separate button toggles Command View (§5).
- Full rebinding and gamepad support are required.

### 3.5 Weapons (1.0 starter set)
Hand weapons use **magazines with infinite reserve** (reload time is the limiter). Some energy weapons draw from mech energy instead of magazines.

| Weapon | Slot | Notes |
|---|---|---|
| Assault Rifle | Arm | Reliable mid-range. Starter. |
| Machine Gun | Arm | High rate of fire, low damage, best vs swarmers. |
| Shotgun | Arm | Wide spread, close range, high knockback. |
| Laser Rifle | Arm | Uses energy. High damage, slow. Pierces through small enemies. |
| Grenade Launcher | Arm | Arcing splash. Friendly-fire risk. |
| Laser Blade | Left Arm | Melee lunge using energy. Cleaves through swarms. |
| Multi-Missile | Shoulder | Uses multi-lock. Homing. |
| Artillery Cannon | Shoulder | Long-range splash. Bipeds/RJ must brace (stop) to fire. Tanks don't. |
| Radar | Shoulder | Shows enemies on the minimap/HUD at long range and widens lock range. |
| Shield Projector | Shoulder | A directional energy shield that blocks enemy projectiles while held. |

### 3.6 Damage, knockdown and friendly fire
- **Damage types:** Kinetic and Energy. Armour reduces each type separately: damage × K / (K + armour), K = 1,000 (`CombatRules`), so 1,000 armour halves a hit and nothing is ever immune. Explosions count as kinetic and add knockback; splash falls off linearly to 25% at the edge of the radius.
- **Knockback & knockdown:** every hit carries an impulse. If accumulated impulse exceeds `Stability` within a short window, the mech is **knocked down**: it topples in a physics-driven tumble, cannot act for ~1.5 s *(tune)*, then gets up. NPC infantry **ragdoll**.
  - Only heavy hits count: a hit adds to the knockdown gauge only if its impulse is at least 25% of `Stability`; the gauge drains at `Stability` per second (1 s window). Lighter hits (Spitter globs, Skitter bites) never add up to a knockdown, and they don't push the mech either (no knockback below the threshold).
  - Hit impulse × `MechImpulseScale` (12) = stability units. Biped (Stability 100) goes down from ~2 close missiles; the tank (320) only counts near-direct missile hits and needs ~4.
  - Knocked down: flung away from the hits and toppled (5 m/s, more for bigger overloads, plus 3 m/s up). No moving, boosting, jumping or firing; the camera still looks around; reloads and energy regen continue. Gets up 1.5 s after coming to rest (4 s hard cap), a 0.6 s get-up with no control.
  - **Early get-up:** after 0.8 s at rest, Jump / Boost / Quick-boost stands up at once for 250 energy (refused while redlined).
  - **Knockdown immunity:** no gauge build-up while down and for 1.5 s after standing (damage still lands). The gauge resets on knockdown.
  - Explosion splash (missiles) hits mechs, the shooter's own included, at the player → player rate below. Bullets pass through mechs.
- **Friendly fire:**
  - Player → player: **25% damage**, full knockback/knockdown.
  - Player → NPC ally: 25% damage, full knockback/ragdoll.
  - NPC (squads, emplacements) → player: **0 damage, ever**, but knockback/knockdown still applies.
  - NPC → NPC ally: 0 damage, knockback/ragdoll still applies.
  - Emplacements and the FOB never take friendly damage.

### 3.7 Downed & revive (EDF-style)
- At 0 AP the mech is **Downed**. It cannot act, but the player can still look around and open Command View if privileged.
- A teammate revives a downed mech by standing within 5 m *(tune)* for 3 s *(tune)* (uninterrupted, but they can shoot). The revived mech returns with 30% AP *(tune)*.
- Downed mechs **do not bleed out** and **do not respawn**.
- **If every player is Downed at the same time, the mission fails.** In solo play, going Downed means mission failure.
- NPC squads cannot revive players. The Repair Station emplacement (§6.4) heals but does not revive.
- A Downed mech collapses where it stands (a heavy killing hit flings it, like a knockdown), goes dark with its visor off, and stays down. Enemies lose interest in it and hits no longer land on it.
- When every player is Downed, a 3 s *(tune)* beat lets the player see what happened (a revive in that beat cancels), then the mission fails: the world freezes and a MISSION FAILED screen shows the cause, kills and time survived, with a restart prompt. (F5.1's mission flow will take over the outcome screens.)

---

## 4. Camera Views

| View | Description |
|---|---|
| **Third Person** (default) | Over-the-shoulder chase camera with collision avoidance. Wide FOV for situational awareness. |
| **First Person** | The camera sits at the body's head-camera point. HUD frame styled like a diegetic cockpit display. **No modelled cockpit interior.** Same controls as third person. Gives better aim and less visual clutter in swarms. |
| **Command View** | Top-down RTS view (see §5). |

The player can switch views at any time. The HUD layout is shared between 1P and 3P.

---

## 5. Command View

### 5.1 Access & privileges
Each player has a **privilege level**, set by the host in the lobby or mid-mission:

| Privilege | Can open Command View | Build/sell/upgrade emplacements | Buy & command NPC squads |
|---|---|---|---|
| **None** (default for joiners) | Yes (read-only + pings) | ✗ | ✗ |
| **Build** | Yes | ✓ | ✗ |
| **Command** | Yes | ✗ | ✓ |
| **Full** | Yes | ✓ | ✓ |

The host always has **Full**. Every player can open Command View to see the tactical map and place **pings** (an attention marker plus a short text such as "Help", "Build here", "Attack").
- As built (F4.7): five ping types (Attention, Attack, Defend, Help, Build here), no free text. Tap G / D-pad down for Attention at the crosshair, hold for a wheel to pick the type; in Command View G or middle-click at the cursor, and click your own ping to remove it. Pinging an enemy attaches an Attack ping that follows it and fades 1.5 s after it dies. Pings last 8 s, 3 per player (the oldest is replaced), at most one per 0.5 s. Shown as world markers with distance (clamped to the screen edge with an arrow), Command View map markers, and a 4 s feed line; the minimap (§14) gets them with HUD v2.

### 5.2 Behaviour while in Command View
- The game **does not pause** (co-op).
- The player's mech enters **Hold mode**: it stands still, and its FCS auto-fires arm weapons at enemies inside lock range (no shoulder weapons, no boost). The mech is vulnerable. Using Command View is a risk/reward choice.
- The HUD shows the player's own AP prominently, and a warning flashes when the mech takes damage. Leaving Command View is one button press.
- As built (F4.2): Hold targets anything within the body's lock range in 360°, enemies attacking the mech first, then the nearest, skipping enemies without a clear line (terrain, props, the FOB, barricades). The mech turns at its normal rate and fires both arms with lead once turned far enough; energy arm weapons only fire above 40% energy (it never redlines itself). Taking damage flashes `MECH UNDER ATTACK` with a red edge flash and a pulsing AP readout; below 30% AP it becomes `MECH CRITICAL — M to return`. The game never pulls you out.
- Build UI (F4.3): a bottom build bar of cards (name, cost, footprint; greyed when unaffordable); click or 1–9 picks, the ghost follows the mouse (green/red, turret range ring, dashed outline of a barricade's cells), LMB places, Shift+LMB keeps placing, R rotates, RMB/Esc cancels; the reason a spot is refused shows in the status line above the bar. With no card active, clicking an emplacement selects it: a panel with tier, HP, range, rate × damage, kills, the upgrade cost and next-tier stats, and the sell value; U upgrades, X sells (press twice within 3 s). T toggles the route arrows. Building only happens in Command View.

### 5.3 Camera & UI
- Orthographic-ish top-down camera (a perspective camera with a narrow FOV is fine). Pan with WASD, edge-scroll or right stick. Zoom with the wheel. It can rotate in 90° steps.
- Shows the map, FOB, build zones (highlighted), emplacements and their ranges, NPC squads, players, enemy density (a heatmap overlay when zoomed out, individual icons when zoomed in), spawn points, the **current flow-field route preview** (arrows showing where enemies will go), and objective markers.
- Shared team points are displayed top-centre.
- As built (F4.1): **M** (gamepad D-pad up) toggles it. 25° FOV camera looking 60° down, zoom 40–260 m, pan WASD / left stick / screen edges (speed scales with zoom), Q/E rotate 90°, R toggles the route arrows. Enemies show as a red density heatmap (4 m cells) from 120 m up and as dots (Skitter red, Spitter green) closer in. Overlays draw through terrain: route arrows (every 8 m), turret range rings, barricade outlines, FOB turret range, highlighted build zones; markers for players (AP bars), the FOB (HP bar, turret status) and spawn points. The world is slightly desaturated. The mech HUD panels hide; the top strip stays, with a big AP readout bottom-left and a compass. Until Hold mode (F4.2) the mech stands still and holds fire.

### 5.4 Orders to NPC squads
Select a squad (click, box-select or hotkey group), then issue:
- **Move**: go to a point and hold there.
- **Hold Area**: hold within a radius around a point and engage anything that enters.
- **Follow**: escort a chosen player mech.
- **Guard**: defend a chosen emplacement or the FOB.
- **Retreat**: return to the FOB.

Squads follow their order until given a new one. Squads use the flow-field/nav system (§9) to move, not the enemy flow field.
- As built (F4.5): squads path with A* on the 2 m grid (props, the FOB and barricades are walls); members keep a loose 2 × 3 formation. They shoot enemies in range at all times (those attacking the squad first), including while moving. Controls in Command View: Tab switches the build bar to Squads (a card buys at once, "n/6" shown); click a squad marker to select (Shift adds, drag a box for several); right-click the ground = Move, a mech = Follow, an emplacement or the FOB = Guard; panel buttons Hold Area (wheel sets 8–30 m, click places) and Retreat; Ctrl+F1–F6 store a group, F1–F6 recall it.

### 5.5 Squad ownership
A squad belongs to the player who bought it, and only its owner can order it. The **host can take or transfer ownership** of any squad at any time. When a player disconnects, the host gets their squads.

---

## 6. Tower Defence Layer

### 6.1 FOB
- Each defence map has one FOB with **FOB HP**. The mission is lost when FOB HP reaches 0.
- Enemies that reach the FOB damage it, either through melee/ranged attacks or by **detonating** (certain types).
- The FOB has a small built-in defence (one light turret) so it is never completely undefended. It cannot be upgraded or sold.
- Numbers *(tune, `data/emplacements/fob_default.tres`)*: FOB HP 20,000, no armour. Enemies attack it like any other target: melee types bite the bunker walls, ranged types shell it from their firing range. Destroying it triggers a big explosion, a 3 s beat, then defeat ("FOB destroyed").
- The turret: a light autocannon on the FOB's tower, 360°, range 45 m, 4 shots/s of 45 kinetic. It shoots the in-range enemy closest to the FOB that it can see; enemies hugging the bunker walls are in its dead zone. It has 3,000 HP and its own target kind (Turret), which no current enemy lists, but splash and stray hits still damage it. Once destroyed it stays wrecked for the rest of the mission.

### 6.2 Build zones & placement
- Maps define **build zones** (areas in the level). Emplacements can be placed **anywhere inside a build zone**, snapped to the build grid (**2 m**, matching the flow-field cell size, §9).
- Each emplacement has a footprint in grid cells (e.g. turret 2×2, barricade 1×4).
- Rules: no overlap with other emplacements, terrain slope within the limit, and not on a player, squad or enemy (blocked while occupied).
- Numbers *(tune, `data/rules/build_rules.tres`)*: every footprint cell ≤ 15° slope and ≤ 1.5 m height difference under the footprint; the emplacement rests at the average height. Footprints rotate in 90° steps. Mechs and live enemies on the footprint block it; corpses don't. Cells next to static props and the FOB are blocked.
- **Sealing is allowed.** Barricades can fully block routes. Enemies will then **attack blockers** (§6.5).
- **Sell:** refunds 50% *(tune)* of total spent (75% during prep phase). Both live in `data/rules/economy_rules.tres`; the prep rate applies once F5.1 adds the prep phase. Selling a still-deploying emplacement is allowed.
- **Upgrade:** each emplacement has tiers **I → II → III**, which increase range, damage and HP.
- Construction is **not** instant. An emplacement takes 3 s *(tune)* to deploy (it drops in from a supply drone), during which it is vulnerable and inactive. Its cells are reserved at once; it becomes solid to enemies when it lands. A destroyed emplacement explodes and frees its cells; nothing is refunded.

### 6.3 Team points (shared economy)
- **Every enemy killed generates points** into a single **shared team pool**. Kills by players, emplacements and squads all count. Points arrive automatically with no pickups.
- Each mission sets **starting points**. Bonus objectives can award lump sums (as built, F5.3: awarded to the pool the moment an objective completes).
- Points are spent on emplacements, upgrades and NPC squads by players with the right privilege.
- Points do **not** carry over between missions. Credits (§11) are separate.
- Scale *(tune, `data/rules/economy_rules.tres`)*: starting points 500 (until missions set their own), kill points Skitter 5 / Spitter 10, a global kill-point multiplier (1.0), and 75% of the price back when selling an emplacement. Points earned are also tracked per source (each player, the FOB turret, later emplacements and squads) for the debrief.

### 6.4 Emplacements (1.0 set, ~8)
| Emplacement | Role | Notes |
|---|---|---|
| **Autocannon Turret** | General DPS | Ground targets. Medium range. |
| **Flak/Missile Battery** | Anti-air + ground | Prioritises flyers. |
| **Incinerator** | Short-range area DoT | Shreds swarmers. Weak vs armour. |
| **Mortar Pit** | Long-range splash | Has a minimum range. |
| **Cryo/EMP Field** | Crowd control | Slows bio enemies. EMP-stuns machines. No damage. |
| **Barricade** | Blocker (route shaping) | High HP, cheap. Re-routes the flow field. |
| **Mine Cluster** | Consumable trap | Triggers once, then is spent. Does not block. |
| **Repair Station** | Support | Slowly heals player mechs, squads and adjacent emplacements in range. Does not revive. |

Numbers *(tune, `data/emplacements/`)*:
- **Autocannon** (2×2): 300 pts, upgrades 200 → 350. Range 40 / 45 / 50 m, 3 / 4 / 5 shots/s of 40 / 50 / 60 kinetic, HP 1,500 / 2,200 / 3,000. Shoots the in-range enemy closest to the FOB.
- **Barricade** (1×4): 100 pts, upgrades 75 → 125. HP 3,000 / 5,000 / 8,000, kinetic armour 200 / 300 / 400.
- Upgrades keep the emplacement's HP fraction. Kills by an emplacement are credited to it (and to its builder in the stats).

Emplacements have HP, can be targeted by enemies, and are destroyed at 0 HP. Which types are available in a mission comes from the players' **unlocked emplacement types**: the union of all players' unlocks in co-op.

### 6.5 Routing & blockers (key mechanic)
- Enemies path toward the FOB with a **flow field** over mainly open terrain (§9).
- Barricades and emplacement footprints are **blockers** in the flow field.
- A blocker is not infinitely impassable. Its cells have a **breach cost** equal to roughly a 40 m detour *(tune)*. If the shortest route goes through a blocker, enemies walk up to it and **attack it until it breaks**.
- In practice: a long wall with a short detour funnels enemies, while fully sealing the FOB makes enemies attack the weakest point.
- Numbers *(tune, `data/emplacements/`)*: Barricade 40 m per cell; turret footprints are solid but enemies route around them (400 m per cell, only crossed if nothing else is possible). Enemies attack a blocker only when it's on their route: melee types bite the wall in front of them, ranged types shell the next blocker on their route from fire range. When it breaks the route recomputes and they flow through the gap.
- **Flyers ignore blockers and the ground flow field** (they fly direct with light avoidance). Anti-air matters for this reason.

---

## 7. NPC Squads

### 7.1 Types (1.0)
| Squad | Composition | Role |
|---|---|---|
| **Rifle Team** | 6 infantry | Holds areas. 350 pts; each rifleman 300 HP, kinetic armour 100, 6 m/s; rifles 40 m, 2 shots/s × 25. Dead riflemen ragdoll. |
| **Drone Wing** | 4 hover drones | Fast. Weak ground attack. Can chase flyers. |
| **Support Mech** | 1 AI light mech | Expensive, durable. Fights like a basic player mech. |

### 7.2 Rules
- Bought with team points from Command View (needs **Command** or **Full**). Squads deploy at the FOB.
- Members that die are not replaced. When all members are dead, the squad is gone and must be re-bought.
- NPCs **never damage players**. Their friendly fire on other NPCs does knockback only.
- Squads fight autonomously within their order (they pick targets in their engagement radius).
- Squad cap per mission: 6 squads total *(tune)*.

---

## 8. Enemies

### 8.1 Factions (original, working names)
- **The Swarm**: alien bio-forms. Insectoid/crustacean silhouettes, organic projectiles (acid globs, spines, bio-plasma). Fodder and mid-tier.
- **The Overseers**: alien war machines that arrive alongside the Swarm. Angular, glowing, energy projectiles. Elites, support units and bosses.

Visual rule: **silhouettes must stay readable at swarm density.** Each type gets a unique silhouette and size class. Enemy projectiles use a palette that players' own projectiles never use (§13).

### 8.2 Behaviour model
Every enemy has:
- A **flow-field target**: the FOB. The default is to advance along the flow field.
- An **aggro radius** and a **target priority list**, e.g. `[Players, Squads, Emplacements, FOB]` or `[FOB]` only.
- When a valid target enters aggro range, the enemy diverts to attack it. When the target dies or leaves leash range (aggro radius × 1.5), the enemy returns to the flow field.
- A **size class** (Small, Large, Huge), which picks its flow field (§9.2) and its knockback scaling.

### 8.3 Roster (1.0, ~8 + 2 bosses)
| Enemy | Faction | Size | Behaviour | Attack |
|---|---|---|---|---|
| **Skitter** | Swarm | S | Swarmer. Aggros players/squads. | Melee bite. Huge numbers. |
| **Spitter** | Swarm | S | Stops to fire from range (aggro 60 m, fires from ~35 m every 2.5 s, leads its target with a little spread). | Arcing acid globs (dodgeable): 40 m/s, 150 energy damage, 1.5 m splash. |
| **Leaper** | Swarm | S | Jumps at mechs and latches on (drains AP until shaken off by boosting). | Pounce |
| **Breacher** | Swarm | L | **Ignores players.** Priorities: Blockers → FOB. Armoured front. | Heavy melee vs structures |
| **Drifter** | Swarm | S (flyer) | Flies direct to FOB, ignores the ground flow field. | Bomb-drop / suicide on FOB |
| **Lancer Walker** | Overseer | L | Mid-range gunline. | Bursts of plasma bolts |
| **Siege Tripod** | Overseer | L | Long-range artillery. **Priority: Emplacements.** | Slow, telegraphed arcing shells |
| **Aegis Pylon** | Overseer | L | Slow. Projects a projectile-absorbing shield over nearby swarm units. | None (support) |
| **BOSS: Brood Carrier** | Swarm | Huge | Walks the route, spawns Skitters/Spitters, has weak points. | Spawns + acid barrages |
| **BOSS: Colossus Engine** | Overseer | Huge | Slow walker with destructible parts (arm cannons, shield core). | Projectile curtains, sweeping beam |

### 8.4 Enemy projectiles
- **All enemy shots are real, visible, dodgeable projectiles** (no hitscan). They are fairly slow and brightly coloured.
- Types: straight (bolts), arcing (globs, shells), slow homing (rare, elites only), beams (bosses only, telegraphed).
- Boost-dodging and the Shield Projector are the player's answers. Aimed shots lead the target's current velocity, so changing direction or quick-boosting sideways after a launch dodges them.
- Enemy shots splat on terrain, props (passing over props lower than the shot), mechs, corpses and — when low — on other enemies (which take no damage). Splash damages mechs in range and knocks corpses.
- Target: **5,000–10,000 live enemy projectiles** at once.

---

## 9. Pathing (design-level; implementation in ARCHITECTURE.md)

### 9.1 Map assumptions
- Defence maps are **2.5D**: one walkable heightfield, with no walkable overlaps (no bridges over walkable ground). Static props are obstacles.
- The flow-field grid is 2 m cells across the whole map.

### 9.2 Flow fields
- One flow field toward the FOB **per size class** (Small, Large, Huge). Large enemies need wider clearance.
- Cell cost comes from terrain (slope, water, rough ground), static obstacles (impassable), and blockers (**breach cost**, §6.5).
- Recomputed when emplacements are placed or destroyed (asynchronously; enemies keep using the old field until the new one is ready).
- Command View can display the route preview.

### 9.3 Spawning
- Waves spawn at map-defined **spawn points** (hive mounds, drop-ship landing zones) at the map edges.
- Boss and elite spawns are telegraphed (audio cue plus map marker).
- As built (F5.2): each wave lists **spawn groups** on a timeline (enemy, count, spawn point by name or "*" for round-robin, start time, duration). A group's enemies are spread evenly over its duration and placed within the spawn point's scatter radius (8 m default). At the enemy cap spawns wait rather than being lost. A wave can only clear once every group has finished. Telegraphs come with the first elite/boss.

---

## 10. Missions

### 10.1 Defence mission structure
1. **Briefing**: map preview, wave count, enemy types, bonus objectives.
2. **Prep phase**: 60 s *(tune)*, or until the host readies up. Build with starting points.
3. **Wave N**: enemies spawn over time from one or more spawn points.
4. **Intermission**: 20 s *(tune)* to build, repair and revive. There is **no auto-revive**: Downed players only come back through teammates (owner, 2026-12-17).
5. Repeat. The **final wave** may include a boss.
6. **Victory** when the final wave is cleared. **Defeat** when FOB HP reaches 0 or all players are Downed at once.
7. **Debrief**: payout breakdown.
- Vertical slice (F5.6): **Hold the Line** on the greybox, `main.tscn`'s mission: prep 90 s, five waves (Scouts 120, Flanking 210, Pressure 360, Siege 560, The Tide 900; Spitters from wave 2, all three approaches from wave 3), 30 s intermissions, 500 starting points, Hive + Data Cache (`secret.slice_cache`) + No-Leak, payout base 1,500 / 300 per wave. Gameplay debug commands are locked in it.
- As built (F5.1): the briefing pauses the world (Enter / A deploys, or after 15 s); prep 60 s and intermissions 20 s, skipped early by the host's Ready (Enter / Start); 75% sell refund in prep only; a wave ends once its spawner is done and no enemies are alive for 3 s (or after its max duration). Debrief payout: victory = base + per-wave × waves cleared + 1 credit per kill point earned + FOB bonus (50% of base × FOB HP left); defeat = 50% of the per-wave and kill parts. Numbers live in `MissionDef`; credits are saved from M7.

### 10.2 Bonus objectives (off-path)
Optional objectives placed away from the FOB, which tempt players to leave the defence:
- **Destroy Forward Hive**: a hive mound off the route. Killing it removes one spawn point for the rest of the mission.
- **Rescue Stranded Squad**: escort an NPC squad back. It becomes a free squad.
- **Recover Data Cache**: reach it and hold out for N seconds. Grants a **secret unlock** on mission success.
- **No-Leak**: no enemy reaches the FOB for the whole mission.
Each mission has 1–3 bonus objectives. Completing specific ones (on success) grants **secret unlocks**: parts, weapons or emplacement types not sold in the shop.
- As built (F5.3): objectives exist from prep on. Each can award team points the moment it completes, a debrief credits line (victory only) and a secret unlock id (shown as "UNLOCKED: ???" on a victory debrief; granted from M7).
  - **Forward Hive:** 6,000 HP mound tied to one spawn point; 10 guards at deploy, +10 every 20 s up to 50 alive. Guards hold near it, chase players within a 25 m leash and don't hold a wave open. Destroying it closes its spawn point (its groups spawn from the others) and its guards march on the FOB.
  - **Rescue:** a Rifle Team pinned far out; the first mech within 15 m leads it; within 20 m of the FOB's footprint it becomes that player's free squad (no cost, outside the 6-squad cap). Fails if wiped.
  - **Data Cache:** 45 s upload while a (non-Downed) mech is within 12 m; pauses when empty; the first upload tick ambushes with 30 Skitters + 6 Spitters 35–45 m out.
  - **No-Leak:** fails on the first enemy damage to the FOB (not its turret); completes on victory.
  - The test mission has all four (beyond the 1–3, to playtest them).

### 10.3 Player-count & difficulty scaling
- Enemy count and HP scale with the number of players (e.g. ×1.0 / ×1.5 / ×1.9 / ×2.2 *(tune)*). As built (F5.2): only a count multiplier hook on the spawner, fixed at ×1; the tables come with M6 (owner, 2026-12-17).
- Difficulty levels: Normal, Hard, Inferno *(tune)*. They scale enemy HP, damage, projectile speed and payout. Some secret unlocks need Hard or above.

---

## 11. Meta Progression

### 11.1 Credits & shop
- Each player has their **own credit wallet and inventory** (saved locally per player).
- Mission payout = base reward × difficulty multiplier + bonus objective rewards − **repair cost** (proportional to AP lost across the mission; deducted from each player individually).
- A failed mission pays a reduced amount (e.g. 25% of base *(tune)*, minus repair cost, minimum 0).
- The **shop** sells legs, bodies, weapons and **emplacement licences** (unlocking an emplacement type for use in missions).
- Parts sell back for 50% *(tune)*.

### 11.2 Secret unlocks
Granted by completing particular bonus objectives (§10.2). Secret items are shown in the shop as "???" silhouettes, with a hint.

### 11.3 Campaign progression
- Missions unlock in sequence.
- In co-op, the **host picks a mission from the host's unlocked list**. Every participant gets completion credit and payout.
- A player joining a mission they haven't unlocked yet still gets credit for completing it.

### 11.4 Garage
- Assemble the mech: pick legs and body, and assign the 3 weapon slots. The stat panel shows derived stats, and weight/energy budget bars that turn red when over budget.
- Test area (a small range with dummy targets).
- Paint/colour scheme (per-part primary/secondary/accent colours).
- Save up to 4 presets *(tune)*.

---

## 12. Multiplayer (design-level)
- 1–4 players, co-op only. **Steam lobbies** (friends/invite/public list). Direct IP in dev builds.
- **Host-authoritative.** The host runs the simulation.
- Players can join between missions at any time. Joining mid-mission is allowed during **intermission** only; they start at the FOB.
- When the host leaves, the session ends (no host migration for 1.0).
- When a client disconnects, the host takes their squads. Their mech is removed.
- Lobby: player list, mech preview, **privilege assignment** (§5.1), ready-up, mission select (host).

---

## 13. Art & Audio Direction
- **Stylised modern low-poly:** flat or lightly textured shading, strong silhouettes, modern lighting (SDFGI or baked lightmaps plus a directional sun), plenty of particle effects for explosions.
- **Readability rules (strict):**
  - Player projectiles: cool colours (cyan/white/blue).
  - Enemy projectiles: warm or toxic colours (orange/magenta/acid-green), emissive, larger than they physically need to be.
  - NPC ally projectiles: friendly green/teal.
  - Enemies: muted bodies with an emissive "weak point" or eye glow per faction.
- Mechs are chunky and industrial, and parts are visually distinct by silhouette.
- Corpses are physical (EDF-style piles): bodies fall, slide and stack; enemies crawl over them (slowed) and shove them; mechs push through them; shots stop on them, knock them around and, past a low damage threshold, burst them into gore. A FIFO cap (500) sinks the oldest.
- Audio: heavy servo/stomp foley, boost roar, distinct per-weapon sounds, enemy swarm "chorus" built from instanced/aggregated sound (not per-enemy voices).

---

## 14. HUD
- **Centre:** FCS lock box, lock markers, multi-lock counter, crosshair.
- **Top-left:** AP bar, energy bar (with redline), knockdown/stability meter (gauge with a tick at the smallest hit that counts; `STABLE` while immune). Centre-low: `KNOCKED DOWN`, then `GET UP: SPACE` once an early get-up is allowed.
- **Bottom-right:** weapon slots (ammo/magazine/reload, energy cost).
- **Top-right:** minimap with radar range. Shows enemies, allies, pings, FOB.
- **Top-centre:** wave counter, timer, team points (`PTS`, flashing amber on change; your own kills float a "+N" over the body, merged when many die together), FOB HP (bar under the kill counter, amber below 50%, red below 25%, with a turret status icon). While the FOB takes damage: a flashing `FOB UNDER ATTACK` warning and an amber arc pointing toward it.
- Ally markers: player names with AP bars. Downed allies get a revive marker.
- Damage direction indicators (red arcs around the crosshair toward recent attackers, 1 s fade) and a red screen-edge vignette scaled by recent damage. An incoming-projectile warning when a large projectile is about to hit *(deferred by the owner, 2026-12-18)*.
- As built (F5.5):
  - **Radar:** round, top-right, 150 m (rings at 50 / 100 / 150), rotating with the camera (your facing up). It shows flow-route arrows, enemy dots (Skitter red, Spitter green, hive guards dim) that merge into blobs when crowded, spawn points (closed ones grey), emplacements, squads, the FOB, other players, active objectives and pings. The FOB, objectives and pings clamp to the rim when out of range. Hidden in Command View.
  - **Top-centre:** a mission line under the FOB bar: `WAVE n / N · X LEFT · m:ss` (mission time), or the PREP / INTERMISSION countdown with the Ready hint; nothing in the sandbox.
  - **Ally markers:** your squads (name, members alive) and other players' mechs (name, AP bar, `REVIVE` cross while Downed).

---

## 15. Content Scope for 1.0
| Category | Target count |
|---|---|
| Defence maps | 3 |
| Missions | ~8 (several per map, varying spawn points, waves and objectives) |
| Enemy types | ~8 + 2 bosses |
| Legs | 4 types × 2–3 variants |
| Bodies | ~6 |
| Weapons | ~10 (table §3.5) plus a few variants |
| Emplacements | 8 (table §6.4), 3 tiers each |
| Squad types | 3 |

---

## 16. Glossary
| Term | Meaning |
|---|---|
| **AP** | Armour Points (mech HP). |
| **FCS** | Fire Control System: lock box, lock range, lock count. |
| **FOB** | Forward Operating Base. Defend it. |
| **Redline** | Energy depleted. Boost and energy weapons are locked out until energy recovers. |
| **Blocker** | Anything that occupies flow-field cells with a breach cost. |
| **Breach cost** | The flow-field cost of a blocker cell. Enemies choose to attack the blocker if going through it is cheaper than the detour. |
| **Size class** | Small/Large/Huge. Picks the flow field and knockback scaling. |
| **Hold mode** | Mech auto-defence state while its pilot is in Command View. |
| **Privilege** | None/Build/Command/Full. Gates Command View actions. |

---

## 17. Decision Log
Agreed with the owner during the design interview (2026-12-10):
- Modernised AC controls (turn-rate cap, inertia, boost/energy, FCS soft-lock), not literal PS1 tank controls.
- Steam P2P, host-authoritative listen server. ENet direct IP for development.
- Target 1,000–2,000 live enemies on a mid-range PC. 5,000–10,000 live enemy projectiles.
- Stylised modern low-poly art.
- Host mech goes into auto-defending Hold mode in Command View. The game never pauses.
- Command View orders go to AI NPC squads, which are bought with team points.
- Free grid-snapped placement inside build zones.
- Kill points go into a shared team pool automatically.
- Enemies: Swarm (bio) and Overseers (machines). Original designs.
- Simplified mech assembly: Legs + Body + R-Arm + L-Arm + Shoulder.
- Credits + shop, plus secret unlocks from bonus objectives.
- Friendly fire: player→ally 25% damage. NPC→player 0 damage. Knockback/ragdoll always applies.
- Waves plus optional off-path bonus objectives.
- Flow-field pathing over open terrain with aggro diversion. Blockers re-route enemies, but enemies attack them if the detour is too long (breach cost).
- Godot 4.x .NET. C# for hot paths, GDScript for UI/glue.
- Single-player vertical slice first, architected for host-authoritative netcode from day one.
- Privileges: None/Build/Command/Full. Joiners default to None. The host is always Full.
- First person = head-camera with HUD frame, no modelled cockpit.
- EDF-style death: Downed until revived. Fail if everyone is Downed at once.
- A squad is owned by its buyer. The host can reassign.
- All enemy projectiles are visible and dodgeable.
- 1.0 scope: ~8 missions, 3 maps.
- Mech scale: about 4 m tall (power-armour scale). Agreed 2026-12-10 during F1.1.
- Boost uses two buttons: hold Boost for sustained boost, a separate Quick Boost button to dash. Agreed 2026-12-10 during F1.2.
- Load = body + weapons; leg weight does not count against its own load capacity (Total Weight still includes the legs). Agreed 2026-12-10 during F1.4.
- The weight penalty scales ground/boost top speed, both accelerations and turn rate; not quick-boost, jump, lift or deceleration. Agreed 2026-12-10 during F1.4.
- Default bindings: shoulder weapon F / RB, reload R / X (plus automatic reload on empty). Firing the multi-missile with no locks dumb-fires one unguided missile; with locks, one homing missile per lock. The Laser Rifle ships early (F1.7) without pierce (pierce stays F8.2). Agreed 2026-12-11 during F1.7.
- HUD v1 (F1.8): thin-line tactical style (cyan normal, amber locks/caution, red redline/warnings); centre shows the lock box, primary-target brackets, missile lock pips + `LOCK n/N` counter and a lead indicator; AP (bar + big number), energy with the 30% redline marker, speed in km/h, BOOST tag and quick-boost readiness; weapon rows with ammo/magazine or energy cost and reload progress; REDLINE / RELOAD / NO LAUNCH warnings. Same HUD in 3P and 1P (the diegetic 1P frame comes later); stability meter deferred to F2.8; the HUD replaces the training dummies' lock tint. Agreed 2026-12-11.
- Swarm core (F2.1): until FOB HP exists (F3.1) enemies stop and crowd at the FOB's arrival radius; until the flow field (F2.3) they walk straight and pass through obstacles; the Skitter moves at ~7 m/s *(tune)*; enemies are lockable by the FCS immediately (damage from F2.5); sandbox debug keys F6 (+100), Shift+F6 (+500), F7 (clear). Agreed 2026-12-11.
- Flow field (F2.3): static obstacles come from level collision at map load (no bake step); **slope cost is deferred** (a deviation from §9.2 for now: the greybox's rolling hills cost nothing extra; revisit with real maps); integration uses eikonal fast marching for natural routes; enemies collide with solid cells and slide along walls; blocker cells are solid to movement but crossable in the field at their breach cost (40 m default), so a sealed FOB routes enemies into the cheapest blocker (attacking it arrives with F2.6/F3.4). Debug: F4 cycles flow arrows/heatmap, F8 toggles a 40 m test wall. Agreed 2026-12-11.
- Spitter & enemy projectiles (F2.7): a procedural Spitter (bloated glowing acid sac + spout, own walk/spit/dead clips); aggro 60 m, fires from 35 m every 2.5 s; 40 m/s arcing globs (20 m/s² so the arc reads), 150 Energy, 1.5 m splash, no puddles; lead + 2.5° spread; globs hit props (below their tops), corpses and low enemies (blocked, unharmed); debug F9 (+50) / Shift+F9 (+200) Spitters. Agreed 2026-12-11.
- Aggro & melee (F2.6): Skitter aggro radius 25 m, leash ×1.5; bites 90 kinetic once per second with 1.0 m reach (surrounded by ~12 ≈ 12 s at 9,000 AP / 400 armour — punishing); enemies never overlap mechs and a dense crowd blocks a walking mech (hold-boost shoves through moderate crowds, a quick-boost dash through anything, airborne above them clears them); a baked bite clip; damage feedback = direction arcs, red edge vignette (also pulses below 30% AP), hit sparks. At 0 AP nothing happens yet (Downed is F2.9). Agreed 2026-12-11.
- Combat (F2.5): armour is a rating curve (damage × 1000 / (1000 + armour)); missile splash 4 m, linear falloff to 25%; corpses are physical SoA bodies (crawled over and shoved by enemies, pushed by mechs, block and absorb shots, gib at 90 damage, FIFO cap 500, no lifetime); kill counter on the HUD (top-centre) and overlay, hit flash and hit-confirm tick. Agreed 2026-12-11.
- Crowding (F2.4): enemies keep apart (separation + contact constraint) and flow around each other; arrived enemies hold position as solid bodies, and an enemy touching one within GoalRadius + 6 m also arrives. Arrival is a stop-gap until enemies attack the FOB (F3.1): when one side fills, later enemies press at the crowd's edge, which is accepted for now. Enemy↔mech separation waits for F2.6. Agreed 2026-12-11.
- Swarm rendering (F2.2): until real art exists, enemies use a procedural placeholder Skitter (low-poly six-legged crawler, muted rust carapace, emissive eyes) with a procedural tripod-gait walk baked to a VAT; mesh LODs are deferred until real art (or F9.5); swarm shadows on unless they break the 60 FPS budget; per-instance variety = walk-phase offset (scaled to speed) and ±8% tint, no size jitter. Agreed 2026-12-11.

---

- Knockback & knockdown (F2.8): only heavy hits knock down (per-hit minimum 25% of Stability, so globs/bites never add up); Jolt rigid-body tumble; knockdown immunity while down and 1.5 s after standing; no knockback below the threshold; missile splash hits mechs including your own (25% damage, full impulse), bullets pass through; while down only the camera works, auto get-up 1.5 s after resting (4 s cap), early get-up after 0.8 s at rest for 250 energy; HUD stability meter + KNOCKED DOWN warning. Spitter glob impulse retuned 2 → 1.5. Agreed 2026-12-13.

- Downed (F2.9): Downed mechs collapse via the knockdown tumble body and stay down, dark with the visor off; enemies ignore them and hits stop landing. The fail rule is written for co-op already (every player Downed at once); a 3 s beat before the fail, which a revive (debug repair for now) cancels; then the world freezes and the fail screen offers a restart (Enter / A). Debug keys F10 (self-down) and F11 (full repair, cancels the fail only during the beat). Agreed 2026-12-13.

- FOB (F3.1): enemies attack the FOB as an aggro target (melee on the walls, ranged from range), replacing the crowd-at-the-ring stop-gap; FOB HP 20,000, 0 armour; the built-in turret is a light autocannon with 3,000 HP and its own Turret target kind that no current enemy lists (splash and stray hits still count), dead until mission end once destroyed; FOB destroyed → explosion, 3 s beat, fail screen "FOB destroyed"; HUD FOB bar + turret icon + FOB UNDER ATTACK alert and direction arc. Agreed 2026-12-13.

- Team points (F3.2): scale in tens (Skitter 5, Spitter 10, start 500); `EconomyRules` = starting points, kill-point multiplier, sell refund 0.75 (no player-count scaling); per-source earnings tracked; HUD PTS counter + "+N" popups for your own kills only; debug F12 +1,000. Agreed 2026-12-14.

- Build grid (F3.3): until Command View's build UI (F4.3) a temporary in-mech build mode (B toggles, R rotates, 1/2 pick, LMB places, X removes in debug) with unlimited range; accepted requests create placeholder structures that occupy cells and spend points (F3.4 makes them real emplacements); test footprints 2×2 turret (300) and 1×4 barricade (100); slope ≤ 15° and ≤ 1.5 m spread; mechs and enemies block placement as written, corpses don't; build zones always show a faint outline, the grid lights up near the ghost. Agreed 2026-12-15.

- Emplacements (F3.4): sell 50% of total spent (75% in prep, from F5.1); Autocannon and Barricade numbers as in §6.4 ("balanced" / "cheap wall"); a supply drone drops each one over 3 s (cells reserved, vulnerable, inactive); once landed every footprint is solid to enemies (flow-field blocker with breach cost 0 until F3.5); destroyed → explosion, cells freed, no refund; barricades are a new Blocker target kind and Skitter/Spitter priorities are now Player, Squad, Blocker, Fob (turrets are ignored); kill credit per emplacement, rolled up to the builder; build mode U upgrades, X sells. Agreed 2026-12-15.

- Blockers (F3.5): only barricades block routes (40 m/cell); turrets are solid but walked around (400 m/cell); AttackBlocker hits whatever blocker is in the way; the F3.4 Blocker aggro priority is removed (Skitter/Spitter priorities: Player, Squad, Fob) so short walls funnel rather than bait; Spitters shell blockers on their route from range. Agreed 2026-12-15.

- Command View (F4.1): M toggles; perspective 25° FOV at 60° pitch, 40–260 m; until F4.2 the mech stands still and holds fire; heatmap above 120 m, dots below; overlays: route arrows, range rings, player/FOB/turret/spawn markers; normal world, desaturated; compact HUD. F3.6 skipped for now. Agreed 2026-12-15.

- Hold mode (F4.2): 360° targeting, attackers first then nearest; both arms, energy weapons only above 40% energy, no shoulder/boost; line of sight checked against terrain, props and barricades; warnings only (no auto-exit); a separate `HoldModeCommand` tells the host; no target line in Command View. Agreed 2026-12-15.

- Build UI (F4.3): the temporary in-mech B mode is removed (building only in Command View); bottom card bar with hotkeys 1–9, Shift multi-place, R rotate, RMB/Esc cancel; click-to-select panel with Upgrade (U) and Sell (X, twice to confirm); route arrows move to T; ghost shows turret range and barricade cells; gamepad build UI later (F9). Agreed 2026-12-15.

- NPC squads (F4.5): pure C# SquadSim; Rifle Team "sturdier" (350, 6 × 300 HP, armour 100, 40 m, 2/s × 25); A* nav; Jolt ragdolls on death (max 12, 6 s); Squads tab in the build bar; RTS-style selection and orders with F-key groups; real projectiles with attacker NpcAlly, kills credited per squad and owner; squads fire on the move. F4.4 privileges skipped for now (any player may buy; only the owner orders). Agreed 2026-12-15.

- Pings (F4.7): fixed set of 5 types; tap/hold-wheel on G (D-pad down), middle-click in Command View; 8 s life, 3 per player, 0.5 s rate limit; enemy pings follow and fade on death; world markers + edge arrows + feed now, minimap later. F4.6 skipped for now. Agreed 2026-12-16.

- Mission flow (F5.1): no auto-revive between waves; world paused in the briefing; timers + host ready-up; 75% refund in prep only; payout as in §10.1 "as built"; waves end on "spawning done + no enemies" (the spawner is F5.2); F2 / Shift+F2 debug skip / win. Agreed 2026-12-17.
- Spawner (F5.2): spawn groups on a timeline; three named spawn points on the greybox (north, west, east); player-count scaling is a ×1 count hook until M6; boss/elite telegraphs deferred until the first elite; steady trickle with scatter and queueing at the cap; debug spawns still hold a wave open; the strip shows "N LEFT" and Command View pulses active spawn points; test mission 150 → 300 → 600. Agreed 2026-12-17.
- Bonus objectives (F5.3): points + debrief credits (victory only) + secret unlock id per objective; hive 6,000 HP with 10 guards, +10 / 20 s, cap 50, guards hold and don't block waves, released on its death; rescue squad follows the first mech within 15 m and becomes its free squad at the FOB; cache 45 s pausing upload with a one-time 30 + 6 ambush; No-Leak = any enemy FOB damage; available from prep; briefing list, world + Command View markers, debrief section (no HUD tracker); test mission has all four with hive 400/400, rescue 300/300, cache 200/600 + `secret.cache_test`, No-Leak 0/800. Agreed 2026-12-17.
- HUD v2 (F5.5): round rotating radar, 150 m fixed, contents: enemies (dots / blobs), friendlies, emplacements, FOB, pings, objectives, spawn points and route arrows; out-of-range FOB / objectives / pings on the rim; hidden in Command View. Wave / left / mission time folded into the top-centre block (the mission strip removed). Ally markers for squads now and players from M6. The incoming-projectile warning is deferred. F5.4 skipped for now. Agreed 2026-12-18.
- Vertical slice (F5.6): a new `mission.slice` as the default (test mission kept in `scenes/test/mission_test.tscn`); about 12–15 min, 5 waves, winnable first try with building; Hive + Cache + No-Leak; 500 starting points; gameplay debug keys locked (F3 / F4 kept); no automated or pre-check playthrough; playtest from the editor with `docs/PLAYTEST.md`; ticked only after owner sign-off. Agreed 2026-12-18.
- Jump jets (playtest refactor of F1.2): lift in the air comes from holding Jump, not Boost. Boost in the air only adds horizontal speed (ground boost drain); jets use the old air-boost lift numbers and drain (350/s, redline rules); both can be combined. Agreed 2026-12-26.
- Enemy size and HP (playtest change): Skitters and Spitters are 1.5× larger (art via `EnemyDef.ModelScale`; body radius 1.2 m, centre height 1.35 m, corpse size, stride and separation scaled to match) and have +25% HP (Skitter 75, Spitter 50; corpse HP unchanged). Consequence: about 6 Skitters fit around a mech at once instead of ~8, so crowd blocking weights each contact by body size. Agreed 2026-12-26.

## 18. Open Questions
Add questions here instead of deciding them silently. Remove them once the owner answers (and add the answer to §17).
- Should downed players auto-revive at the end of an intermission? (Provisionally yes, §10.1.)
- Should emplacement licences be per player, or should the session use the union of all players' unlocks? (Provisionally union, §6.4.)
- Final game title.
