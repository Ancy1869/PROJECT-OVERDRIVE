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
- 5 s freeze countdown at round start; no damage or shooting outside waiting/live; no friendly fire.
- The match starts automatically once there is at least one player per team. It begins with the **agent select** (see below), then round 1.

Setup: `Tools > PROJECT OVERDRIVE > Rebuild Test Setup` (creates the player prefab), then
`Tools > PROJECT OVERDRIVE > Build Skirmish Test Map` (creates `Assets/Scenes/Skirmish.unity`).
Rules can be tuned on the `MatchManager` object. Scenes without a `MatchManager` (e.g. Test Arena) keep the old free-for-all behaviour.

## Abilities, credits and ultimate
Every hero has 3 abilities (keys **Q**, **E**, **C**) and an ultimate (**X**). Which ability sits in which slot is decided per hero in
`HeroCatalog.cs`; the abilities themselves are in `AbilityKit.cs` (plain C# classes, effects run on the server).
- Abilities use **charges**. Everybody gets the default charges back at the start of every round.
- Extra charges (up to the max) can be **bought with credits** while dead, during the round countdown or while waiting. Dead players see the buy menu automatically; **B** toggles it, number keys 1-3 buy.
- Credits: 300 at match start, +800 for a round win, +600 for a loss, +200 per kill, +100 per death. Abilities cost 150-300. Weapons (about 1000) are not purchasable yet.
- The ultimate charges by **kills (+2) and deaths (+1)**, needs 8 points and is kept across rounds.
- Abilities cannot be used during countdown or after the round ended.

Setup note: run `Tools > PROJECT OVERDRIVE > Rebuild Test Setup` (adds `PlayerAbilities` to the player prefab), then `Build Skirmish Test Map` (adds the `LoadoutManager`).

## Agent select (pre-match)
Every match starts with the **agent select**: all players leave the arena, pick a hero and **lock in** (30 s, or earlier when everybody locked in).
Click a hero card or press 1-4, then **LOCK IN** (or Enter). A hero can only be locked **once per team**. Whoever does not lock in gets the hero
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

Values are first drafts for testing, not balanced. Scenes without a hero applied (e.g. Test Arena) keep the old values from the Inspector.

## Weapons and ammo
Magazine, reserve ammo and reload (**R**) per weapon, set in `WeaponStats` (`HeroCatalog.cs`). Ammo is server-authoritative; the shooter predicts the
magazine so firing and reloading react instantly. An empty magazine reloads automatically, ammo is full again after every respawn. The ammo is shown
bottom right. Shotguns fire several pellets per shot (damage per target is summed up).

## Movement
Movement is **owner-authoritative**: your own client moves your character immediately (no round trip, so jumps and strafing feel instant) and the
`NetworkTransform` (AuthorityMode = Owner) replicates it. Health, damage, abilities, ammo, economy and match flow stay server-authoritative.
Dash, leap and speed boosts are executed by the owner after the server decided they happen. Cheat protection for movement (speed checks) and lag
compensation for hit detection are still to do. After changing the player prefab run `Tools > PROJECT OVERDRIVE > Rebuild Test Setup`.

## Weapon sounds
The shooter hears their own shot immediately (local). Everybody else hears it positioned at the shooter (3D, sent by the server).
Each weapon has a sound type (`WeaponSound`: Rifle, Smg, Cannon, Shotgun, Sniper). The sounds are generated placeholders; real clips can be dropped into any
`Resources/Feedback/` folder as `Shot_Rifle`, `Shot_Smg`, `Shot_Cannon`, `Shot_Shotgun`, `Shot_Sniper`, `Weapon_Dry`, `Weapon_Reload` and replace them automatically.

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
