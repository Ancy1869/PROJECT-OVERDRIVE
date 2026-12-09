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
- Every death inside a round makes that player's next respawn longer (3.5 s, +2 s per further death, max 15 s). Resets every round.
- Round timer 120 s: team with more living players wins, then more total HP, otherwise the round is drawn.
- 5 s freeze countdown at round start; no damage or shooting outside waiting/live; no friendly fire.
- The match starts automatically once there is at least one player per team.

Setup: `Tools > PROJECT OVERDRIVE > Rebuild Test Setup` (creates the player prefab), then
`Tools > PROJECT OVERDRIVE > Build Skirmish Test Map` (creates `Assets/Scenes/Skirmish.unity`).
Rules can be tuned on the `MatchManager` object. Scenes without a `MatchManager` (e.g. Test Arena) keep the old free-for-all behaviour.
