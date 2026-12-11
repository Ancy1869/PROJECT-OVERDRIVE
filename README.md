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
- The match starts automatically once there is at least one player per team.

Setup: `Tools > PROJECT OVERDRIVE > Rebuild Test Setup` (creates the player prefab), then
`Tools > PROJECT OVERDRIVE > Build Skirmish Test Map` (creates `Assets/Scenes/Skirmish.unity`).
Rules can be tuned on the `MatchManager` object. Scenes without a `MatchManager` (e.g. Test Arena) keep the old free-for-all behaviour.

## Abilities, credits and ultimate
Every player has 3 abilities (**Q** Dash, **E** Stim, **C** Rush) and an ultimate (**X** Overdrive). The kit lives in `AbilityKit.cs` and is
meant to be replaced by per-hero data later.
- Abilities use **charges**. Everybody gets the default charges back at the start of every round.
- Extra charges (up to the max) can be **bought with credits** while dead, during the round countdown or while waiting. Dead players see the buy menu automatically; **B** toggles it, number keys 1-3 buy.
- Credits: 300 at match start, +800 for a round win, +600 for a loss, +200 per kill, +100 per death. Abilities cost 150 (Dash), 200 (Rush), 300 (Stim). Weapons (about 1000) come with the hero system.
- The ultimate charges by **kills (+2) and deaths (+1)**, needs 8 points and is kept across rounds.
- Abilities cannot be used during countdown or after the round ended.

Setup note: run `Tools > PROJECT OVERDRIVE > Rebuild Test Setup` (adds `PlayerAbilities` to the player prefab), then `Build Skirmish Test Map` (adds the `LoadoutManager`).

## Hero pick (basics)
Heroes are defined in `Assets/_Project/Scripts/Heroes/HeroCatalog.cs` (health, speed, weapon, 3 abilities + ultimate). The three heroes
there (VANGUARD, STRIKER, BULWARK) are **placeholders** to test the system; real heroes replace them later.
- Press **H** to open the hero select (it also opens once after joining, if picking is still possible). Number keys 1-3 or the buttons pick.
- Picking is only possible **before the match starts**: while waiting for players and in the countdown of round 1. It is validated on the server. Inside a running match the hero cannot be changed (players who join later play the default hero until the next match).
- When you pick you respawn immediately as the new hero.
- The hero decides max health, base speed, weapon (damage, fire rate, range, automatic or not) and the ability kit.
- Changing the hero resets ability charges to the new hero's defaults (extra charges bought before are lost).
- Scenes without a hero applied (e.g. Test Arena) keep the old values from the Inspector.

## Weapon sounds
The shooter hears their own shot immediately (local). Everybody else hears it positioned at the shooter (3D, sent by the server).
Each weapon has a sound type (`WeaponSound`: Rifle, Smg, Cannon). The sounds are generated placeholders; real clips can be dropped into any
`Resources/Feedback/` folder as `Shot_Rifle`, `Shot_Smg`, `Shot_Cannon` and replace them automatically.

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
