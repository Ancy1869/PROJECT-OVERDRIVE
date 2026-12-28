# Briefing für den 3D-Designer: Heldenmodell (PROJECT OVERDRIVE)

Spiel: kompetitiver First-Person-Hero-Shooter (Unity 6, URP). Erster Held: **CARDTRICK**, ein Kartenmagier (Dealer-Look, Karten als Waffen).
Die Spieler sehen den Helden in der Ego-Perspektive nur als Arme + Waffe, alle anderen sehen den ganzen Körper (Third Person).
Bitte liefere deshalb **zwei Modelle**: den kompletten Körper und separate Ego-Arme.

## 1. Körper (`Cardtrick_Model.fbx`)
- **Größe:** ca. 1,8 m hoch, Maßstab 1 Einheit = 1 m, Scale angewendet (Apply Scale), Rotation 0.
- **Ursprung (Pivot):** zwischen den Füßen am Boden. Der Held schaut in **+Z** (Unity-Vorwärts). Beim FBX-Export bitte die Achsen prüfen; falls es nicht passt, korrigieren wir das im Unity-Import.
- **Rig:** Humanoid-Skelett (Unity Humanoid kompatibel, gleiche Knochenstruktur wie Mixamo: Hips, Spine, Chest, Neck, Head, Arme, Hände, Beine, Füße; Finger optional).
  Pose: T-Pose (oder A-Pose). Wichtig: ein Skelett, ein Mesh pro Material, kein Root-Motion nötig.
- **Polycount:** Ziel 15 000 - 25 000 Dreiecke (max. 30 000).
- **Materialien:** URP Lit, höchstens 3 Material-Slots, Texturen bis 2048 x 2048 (BaseMap, Normal, Metallic/Smoothness, optional Emission).
  **Ein Material-Slot soll `TeamColor` heißen** (Akzentteile wie Weste, Kartenrückseiten, Schulterpolster): Das Spiel färbt ihn in der Teamfarbe ein,
  damit man Freund und Feind unterscheidet. Der Rest behält seine Farben.
- **Keine Collider** im Modell nötig (Treffer laufen über eine Kapsel).
- Haare / Umhang / Ärmel: bitte mitskinnen (keine Physik-Bones nötig).

## 2. Ego-Arme (`Cardtrick_Arms.fbx`)
- Nur Arme und Hände (optional die Waffe in der Hand), eigenes Humanoid-Skelett für Oberkörper-Teile oder ein einfaches Arm-Rig.
- Ursprung an der Kamera (Augenhöhe), Arme zeigen nach vorn (+Z), Hände ca. 0,4 - 0,7 m vor der Kamera.
- Ziel: bis 10 000 Dreiecke, höhere Texturauflösung ist okay (wird aus der Nähe gesehen).

## 3. Waffen (gern als eigene Modelle oder in den Händen)
- **Rapid Deal** (Karten-SMG): schnelle Automatikwaffe, die Karten verschießt.
- **Razor Cards** (Wurfkarten): ein Fächer scharfer Karten in der Hand (wie die Wurfmesser von Jett aus Valorant).
- Beide Waffen können im Spiel gewechselt werden (Taste 1 / 2).

## 4. Animationen (optional, sonst nehmen wir fertige Bibliotheks-Clips)
Wenn der Designer animieren kann, bitte als Clips im selben FBX oder als eigene Dateien. Namen sollten diese Wörter enthalten (Groß-/Kleinschreibung egal),
das Spiel ordnet sie automatisch zu:

| Clip | Name enthält | Hinweis |
|---|---|---|
| Stehen | `idle` | Loop |
| Laufen vor / zurück / links / rechts | `forward`, `back`, `left`, `right` | Loops, gleiche Länge, in place (ohne Root-Motion) |
| Sprung | `jump` | einmalig |
| Fallen | `fall` oder `air` | Loop |
| Schießen | `fire` | kurz, nur Oberkörper |
| Nachladen | `reload` | nur Oberkörper |
| Waffe wechseln | `equip` | kurz |
| Fähigkeit | `ability` oder `cast` oder `throw` | kurze Wurf-/Zauberbewegung |
| Ultimate | `ult` | Pose "all in" (Karten aufdecken) |
| Tod | `death` | später |

Für die Ego-Arme dieselben Clips mit `arms` im Namen (z. B. `arms fire`, `arms reload`).

## 5. Lieferformat
FBX 2020 oder neuer, Texturen als PNG daneben, Dateinamen ohne Leerzeichen. Wir legen die Dateien in `Assets/_Project/Resources/Heroes/Cardtrick/` ab,
mehr ist nicht nötig. Wenn etwas nicht passt (Größe, Achsen, Rig), kann das im Unity-Import noch korrigiert werden.
