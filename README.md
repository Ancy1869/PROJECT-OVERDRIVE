# PROJECT-OVERDRIVE

Unity 6 / URP multiplayer hero-shooter project.

## Unity project
Open this repository folder with Unity Hub after cloning it. The Unity project root contains:
- `Assets/`
- `Packages/`
- `ProjectSettings/`

## Team workflow
- Commit Unity source assets and their `.meta` files.
- Do not commit generated folders such as `Library/`, `Temp/`, or build output.
- Coordinate before changing shared scenes or project settings.

## Match rules (Skirmish test mode)
Two teams (ALPHA / BRAVO), server-authoritative, first team to **5 round wins** takes the match.
- A round is won when **all players of the enemy team are dead at the same time**.
- Every death inside a round makes that player's next respawn longer: 3 s, 7 s, 12 s, 18 s, 25 s, 33 s ... (each step is 1 s more than the one before). Resets every round.
- No time limit. A **shrinking zone** starts closing 20 s after round start; everyone outside takes damage.
- **Capture zones** (speed / damage buff) are held by standing alone inside. They only give team buffs and do not win rounds.
- 20 s buy phase at round start (move freely inside your spawn, barriers close the exits); no damage or shooting outside waiting/live; no friendly fire.
- The match starts automatically once there is at least one player per team. It begins with the **agent select** (see below), then round 1.

Setup: `Tools > PROJECT OVERDRIVE > Rebuild Test Setup` (creates the player prefab), then
`Tools > PROJECT OVERDRIVE > Build Skirmish Test Map` (creates `Assets/Scenes/Skirmish.unity`).
Rules can be tuned on the `MatchManager` object. Scenes without a `MatchManager` (e.g. Test Arena) keep the old free-for-all behaviour.

## Abilities, credits and ultimate
Every hero has 3 abilities (keys **Q**, **E**, **C**) and an ultimate (**X**). Which ability sits in which slot is decided per hero in
`HeroCatalog.cs`; the abilities themselves are in `AbilityKit.cs` (plain C# classes, effects run on the server).
- Abilities use **charges**. Everybody gets the default charges back at the start of every round.
- Extra charges (up to the max) can be **bought with credits** while dead, during the round countdown or while waiting. Dead players see the buy menu automatically; **B** opens and closes it, you buy by clicking (ESC closes it too).
- Credits: 300 at match start, +800 for a round win, +600 for a loss, +200 per kill, +100 per death. Abilities cost 150-300. Weapons (about 1000) are not purchasable yet.
- The ultimate charges by **kills (+2) and deaths (+1)**, needs 8 points and is kept across rounds.
- Abilities cannot be used during countdown or after the round ended.

Setup note: run `Tools > PROJECT OVERDRIVE > Rebuild Test Setup` (adds `PlayerAbilities` to the player prefab), then `Build Skirmish Test Map` (adds the `LoadoutManager`).

## Agent select (pre-match)
Every match starts with the **agent select**: all players leave the arena, pick a hero and **lock in** (30 s, or earlier when everybody locked in).
Click a portrait at the bottom, then **LOCK IN** (or Enter). Your team is on the left, the enemy (picks hidden) on the right; hover the ability tiles for details. Optional art: `Resources/Heroes/<Name>/Portrait` and `Splash`. A hero can only be locked **once per team**. Whoever does not lock in gets the hero
they are on (or a free one if a teammate took it). Then round 1 starts and everybody spawns as their hero. The hero cannot be changed during the match.
Players who join later skip the select and get a hero no teammate plays. Rules: `MatchManager` (Hero select section). UI: `HeroSelectScreen.cs`.

## Heroes
Defined in `Assets/_Project/Scripts/Heroes/HeroCatalog.cs` (health, speed, weapon, 3 abilities + ultimate). New heroes go to the END of the list (ids stay stable).

| Hero | Role | HP / speed | Weapon | Q / E / C | Ultimate (X) |
|---|---|---|---|---|---|
| KESTREL | Duelist | 85 / x1.1 | Carbine, auto, 20 dmg, 25 rounds | Dash / Leap / Rush | Overdrive (speed, +50% damage, heal) |
| GOLIATH | Tank | 150 / x0.85 | Breacher shotgun, 9 pellets x 9 dmg, 6 rounds | Fortify / Quake / Stim | Titan (60% less damage for 8 s) |
| LUMEN | Support | 100 / x1.0 | Pulse rifle, 24 dmg, 14 rounds | Pulse (team heal) / Haste (team speed) / Dash | Sanctuary (full heal for the team) |
| VANTAGE | Recon | 90 / x1.0 | Longbow, 78 dmg, 5 rounds | Sonar / Rush / Stim | Overwatch (reveal all enemies for 8 s) |
| CARDTRICK | Trickster | 90 / x1.05 | 1 Rapid Deal (card SMG, 11 dmg, auto, 30 rounds, inaccurate on the move), 2 Razor Cards (40 dmg, 5 cards) | Dead Man's Hand / Soul Card (passive) / Shadow Shuffle | House of Cards (card duel arena, 12 s) |

Values are first drafts for testing, not balanced. Scenes without a hero applied (e.g. Test Arena) keep the old values from the Inspector.

## Kill feed and scoreboard
Players type their name in the lobby (shown in kill feed, scoreboard, agent select and over teammates). Kills show at the top right for 6 s (own name is **YOU**, zone deaths are **ZONE**). Hold **Tab** for the scoreboard: hero, kills and deaths per team,
counted per match (`ScoreBoard.cs`).

## Weapons and ammo
**Spray:** automatic weapons with the SMG or rifle class (Rapid Deal, Carbine, future ones) follow a fixed recoil pattern (`SprayPattern.cs`): climb, then
sway left and right; the view follows half way, pull down to compensate, releasing the trigger resets it. **Bullet holes** stay on walls and floors for 25 s
(max. 150, `BulletHoles.cs`); thrown cards leave none.
**Buying:** every player always carries the hero's **secondary weapon** (key **2**; Cardtrick: Razor Cards, heroes without one of their own: SIDEARM,
18 dmg, 12 rounds). The **main weapon** (key **1**) costs **1000 credits** (buy menu, key **4**). It stays through respawns within the round and into the next
round if you are alive when the round ends, otherwise it is lost. While waiting for players it is free.
Magazine, reserve ammo and reload (**R**) per weapon, set in `WeaponStats` (`HeroCatalog.cs`). Ammo is server-authoritative; the shooter predicts the
magazine so firing and reloading react instantly. An empty magazine reloads automatically, ammo is full again after every respawn. The ammo is shown
bottom right. Shotguns fire several pellets per shot (damage per target is summed up).
Heroes can carry **two weapons**: **1 / 2** or the mouse wheel switch (0.35 s equip time, each weapon keeps its own ammo, switching cancels a reload).
A weapon can have an **alt fire** on the right mouse button (`WeaponAltFire.ThrowAll`: throws every card left in the magazine as a fan, used by Razor Cards).
**Movement spread:** `WeaponStats.MoveSpreadDegrees` (extra cone while running at full speed) and `AirSpreadDegrees` (extra cone in the air, jumping or
falling) make a weapon inaccurate on the move. The server estimates the shooter's speed from the replicated position (movement is owner-authoritative), so
the value cannot be faked through the shot message. The crosshair opens with the current spread. Used by Rapid Deal (0.4 degrees standing, +3.2 running,
+2.8 in the air); Razor Cards and the older heroes' weapons have none.

## Movement
Movement is **owner-authoritative**: your own client moves your character immediately (no round trip, so jumps and strafing feel instant) and the
`NetworkTransform` (AuthorityMode = Owner) replicates it. Health, damage, abilities, ammo, economy and match flow stay server-authoritative.
Dash, leap and speed boosts are executed by the owner after the server decided they happen. Cheat protection for movement (speed checks) and lag
compensation for hit detection are still to do. `NetworkFirstPersonController` forces the `NetworkTransform` to Owner authority at runtime (with a warning
in the Console if the prefab had a different setting), so an outdated prefab cannot leave clients stuck. If your own character does not move, a yellow hint at the top of the
screen says why (window without focus, mouse free, controller disabled); the Console logs `[Move] own player spawned ...` for every spawn. Testing two
windows on one PC: only the window with focus receives keys; the cursor lock is taken again when the window gets focus back or on the next click.

## Maps

Picked in the lobby: **SKIRMISH** (40 x 24 m, saved in the scene) or **FOUNDRY** (112 x 76 m, three lanes, built in code by `GameMaps.cs`). Only players with the same choice are matched. Outside the zone you take 15 damage per second.

## Build sockets (Foundry)

Six sockets. Take one by standing next to it alone (4 s) or by shooting it (100 damage), then press **B** while standing at it and click a gadget:
turret, tripwire, camera, ammo box, med station (150 HP), jump pad, jammer (no enemy abilities within 8 m), cash machine (+50 credits for the team every 8 s, 400 in total). Enemies destroy a gadget by shooting it (100 HP) or by taking the socket over.
Sockets reset every round. Everything is unlocked for now (`GadgetCatalog.IsUnlocked`).

## Agent: SHACKLE (chain assassin)

Silenced shotgun (buy) and chains (6 m, no ammo). **Q** thorn trap (damage + slow, 12 s), **E** shackle (30 damage, rooted 1.5 s), **C** grapple hook, **X** execution (aimed enemy within 14 m who is rooted or at half health or less). Code: `ShackleAbilities.cs`, `PlayerAbilities.Shackle.cs`.

## Maps and modes

| Map | Mode | Size | Extras |
|---|---|---|---|
| SKIRMISH | 1v1 | small | - |
| FOUNDRY | 3v3 | 100 x 70 | doors, breakable walls, ziplines, jump pads |
| CITADEL | 6v6 | 160 x 110 | all of them, 8 sockets |

The map picks the player count; the host can press **START NOW** with at least two players. **F** uses ziplines and door switches (Space lets go), shoot orange walls to break them, minimap top left (**M** enlarges it). Layouts: `Match/MapLayouts.cs` (this replaces the older Foundry size above).

## End screen
After the last round: victory / defeat, the match MVP and kills, deaths, damage, first bloods and best streak of both teams (20 s, then the next match).

## Headshots

Weapon hits on the top of the body deal double damage and play a higher hit sound.

## Settings

**ESC** (or the button in the lobby) opens mouse sensitivity, volume and field of view; saved on the PC (`SettingsMenu.cs`).

## Death
A killed player falls over as a body (8 s, no collision) and the player who died sees it from a camera that moves up and back until the respawn
(`DeathEffects.cs`; cosmetic, local on every machine). Without a hero model the body is the team-coloured capsule.

After 2 s on the own body the camera follows a living teammate during the round (**Space** switches). Enemies cannot be watched.

## CARDTRICK (card magician)
Slots: **Q** Dead Man's Hand, **E** Soul Card, **C** Shadow Shuffle, **X** House of Cards. Weapons: **1** Rapid Deal, **2** Razor Cards. Code: `AbilityKit.cs`
(definitions), `PlayerAbilities.cs` (logic), `DeadMansHandCards.cs` (card swarm), `HouseOfCards.cs` (ultimate), `CardFx.cs` (visual effects). All numbers are first drafts.
- **Dead Man's Hand (Q):** homing card at the enemy closest to the crosshair (45 m, 22 degree cone, line of sight needed, otherwise the charge is kept).
  The card pops at the head and 3-5 razor cards spawn. Each one bounces off the victim and flies back onto him, twice, and hits for 3 damage every time it
  returns (18-30 in total). **The cards can be shot down** by the other team (a card in front of the first wall or player takes the shot; every ray of
  `NetworkHitscanWeapon` is checked, `DeadMansHandServer.TryShootCard`). The card positions are a pure function of seed and time (`DeadMansSwarmMath`), so only a
  start message and "card shot" messages are sent. The swarm ends when the victim dies or the round is reset. The voice line (Ability0) is only spoken when the
  cards kill the victim, and then replaces the normal kill line (`AbilityDefinition.VoiceOnCast`).
- **Soul Card (E, no charges, no cost):** every kill drops a card above the corpse (stays 14 s). **Aim at it and press F** to pull it in from up to 30 m
  (like Hush's Telekinesis; walls block it), or walk over it. It then lies at the right edge of the screen for **10 s**. **E** takes it in hand, **right click**
  switches HEAL (+70 HP) / BUFF (6 s: +30 % damage, +15 % speed, +20 % fire rate), **left click** uses it, **E** puts it away. One stored card at a time. The
  weapon does not fire while a card is in hand. Cards from kills inside House of Cards come back with Cardtrick.
- **Shadow Shuffle (C):** throws a card in an arc up to 14 m along the crosshair (stops at walls, needs room for the player). The card hangs in the air for
  0.4 s, then the player is **pulled** to it within 0.12-0.3 s (`NetworkFirstPersonController.PullTo`; the owner moves itself, walls still stop the pull).
  You can keep moving during the wait; the pull starts from wherever you are. Dying or the round ending cancels it.
- **House of Cards (X):** every enemy within 14 m is pulled into a card-table arena together with Cardtrick. The duel ends after 12 s, when Cardtrick dies or
  when all pulled enemies are dead; everybody still alive returns to the spot where the ultimate was used. The arenas are built at runtime far below the map
  (one per team index, `HouseOfCardsArena`), the shrinking zone ignores players inside. Not used when no enemy is in range (the ultimate is kept).
- **Razor Cards (weapon 2):** left click = one accurate card (40 dmg), right click = throws all remaining cards at once (22 dmg each, 4 degree spread).

## Voice lines
Per hero and event (`VoiceEvent`: Pick, Kill, Ace, Ability0-2, Ultimate, UltimateWin) in `HeroCatalog.cs` (`VoiceLineSet`). The **text is always shown as a
subtitle** (bottom center), so lines work before any recording exists. The server picks the line, so everybody sees / hears the same one; lines of other
players are only heard within 35 m. `Pick` plays when the local player locks in. **Ace** = all enemies (at least 2) killed by one player in one life.
Audio: put clips at `Assets/_Project/Resources/Voice/[Hero]/[Event]_[Number]` (e.g. `Voice/Cardtrick/Kill_3.wav`; Number counts from 1 in the order of the lines in
`HeroCatalog`). No code change needed when the recordings arrive. Cardtrick has no Shadow Shuffle (C) line in the voice sheet yet.

## Hero models and animation
Without art every player is the capsule. As soon as a hero has a model it replaces the capsule (`HeroModelBinder`, added automatically):
`Assets/_Project/Resources/Heroes/[Hero]/Model.prefab` (third person body), optional `Arms.prefab` (first person, only the owner sees it), optional per-hero
`Controller` / `ArmsController`. Hits still use the player capsule, so the model needs no colliders. Material slots named `TeamColor...` are tinted in the team color.
Animation: `Tools > PROJECT OVERDRIVE > Build Hero Animator Controllers` builds the shared controllers (`HeroLocomotion`, `HeroArms`) from clips in
`Assets/_Project/Animations` (Mixamo / asset store / designer clips, matched by name, a console report lists what is missing). `HeroAnimatorDriver` feeds them
from the replicated position and weapon state (no NetworkAnimator needed), fire / reload / ability animations are triggered for everybody.
Not done yet: death animation (the player object is despawned on death), hit reactions, weapon models, IK. Brief for the 3D designer: `Docs/Hero-Model-Brief.md`.

## Weapon sounds
The shooter hears their own shot immediately (local). Everybody else hears it positioned at the shooter (3D, sent by the server).
Each weapon has a sound type (`WeaponSound`: Rifle, Smg, Cannon, Shotgun, Sniper, Card). The sounds are generated placeholders; real clips can be dropped into any
`Resources/Feedback/` folder as `Shot_Rifle`, `Shot_Smg`, `Shot_Cannon`, `Shot_Shotgun`, `Shot_Sniper`, `Shot_Card`, `Weapon_Dry`, `Weapon_Reload` and replace them automatically.

## Lobby and quick match (Closed Beta networking)
Entry point is the **Lobby** scene (`Tools > PROJECT OVERDRIVE > Build Lobby Scene`, it becomes the first scene in the Build Settings).
- **FIND MATCH** uses Unity *Quick Join* (Multiplayer Services SDK): it joins an open session or, if there is none, creates one and
  that player automatically becomes the **host** (over Unity Relay, no port forwarding).
- Once the session is full (2 players = one per team for now) the host locks it and loads the `Skirmish` scene for everybody.
- Players are spawned by the `MatchManager` in the game scene, not in the lobby.
- **LEAVE MATCH** (button or **F10**) returns to the lobby. If the host leaves, the session ends and everybody returns to the lobby.
- Start a build with `-players 1` for a solo test (the match then stays in the waiting phase), or `-profile name` to choose the login profile.
  Every launch uses its own anonymous profile by default, so several instances on one PC are different players.

One-time setup: link the project to a Unity project (`Project Settings > Services`) and enable Lobby and Relay in the Unity dashboard.
The `Skirmish` scene can still be started directly with its own Host / Client buttons for development.
Known limits of this stage: the host has a latency advantage and can cheat, and there is no host migration. Early Access replaces the host with a dedicated server;
only the networking layer (`MatchmakingFlow`) changes for that, the match rules stay.

## Agent REMIX (DJ, placeholder name)

- Weapon 1: GOLD CUT (sword, bought like every main weapon, free while waiting). In `visuals`: curved golden-edged blade, slash / backhand / thrust combo, V twirls it. Weapon 2: BEAT PISTOL, every 4th shot hits twice as hard.
- Q BOOMBOX: thrown music box, mates run faster, enemies are slowed.
- E REFRAIN: drop a beacon, press E again within 8 s to snap back.
- C MIX CONSOLE: stand next to it and press F, buy upgrades with credits; they last the whole match.
- X DARK DROP: 10 s pitch black and much faster.

## Branch `visuals`
Polished look on top of the prototype (`main`). Code in `Assets/_Project/Scripts/Visuals/`: sun, sky, fog, post processing, map surfaces and glowing team trims. Gameplay changes go to `main` and are merged into this branch.

Lobby screen in this branch: `Lobby/MatchmakingFlow.Screen.cs` (tabs PLAY / HEROES, mode cards, unranked / ranked switch, showcased agent, lobby slots). Ranked is a separate queue that only starts with a full lobby; there are no rank points yet. Art and fonts (Archivo, JetBrains Mono, both SIL OFL, licence files next to them) are in `Assets/Resources/Lobby/`; the agent pictures are placeholders. Own art: `Resources/Heroes/<Name>/Splash`.

## Training room

Lobby → TRAINING starts a local host alone on the picked map (no sign-in or relay). Four target
dummies (one walks), damage numbers and damage per second, endless credits, ability charges and
ultimate. **T** opens the menu (switch agent, dummies walk/stand, back to lobby), **F10** leaves.
House of Cards does not catch dummies.
