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
