using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Pre-match agent select (local UI, no networking of its own). The MatchManager adds this
/// component to itself on every machine; it is only visible during MatchPhase.HeroSelect.
///
/// Layout: your team on the left, the enemy team on the right, the chosen agent large in the
/// middle (info, abilities, art), LOCK IN below it and the roster of portraits at the bottom.
/// Mouse only (Enter also locks in).
///
/// Art is optional. Without it every agent gets an emblem drawn in their colour:
///   Resources/Heroes/&lt;Name&gt;/Portrait   square, for the roster and the team list
///   Resources/Heroes/&lt;Name&gt;/Splash     tall (about 4:5), for the large view
/// </summary>
public sealed class HeroSelectScreen : MonoBehaviour
{
    // The layout is drawn in a fixed space that is scaled and centred in the window.
    private const float Width = 1600f;
    private const float Height = 900f;

    private static readonly Color Gold = new Color(1f, 0.27f, 0.29f);
    private static readonly Color LockedGreen = new Color(0.35f, 1f, 0.55f);

    private readonly Dictionary<string, Texture2D> art = new Dictionary<string, Texture2D>();
    private readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();

    private Texture2D fade;
    private Color background = new Color(0.018f, 0.012f, 0.02f);
    private int shownHero = -1;
    private int shownAbility;
    private float shownSince;

    private static bool IsVisible
    {
        get
        {
            MatchManager match = MatchManager.Instance;
            return match != null && match.IsSpawned && match.Phase == MatchPhase.HeroSelect
                && !match.UsesLobbyAgentSelection;
        }
    }

    private void Update()
    {
        if (!IsVisible)
        {
            shownHero = -1;
            return;
        }

        // The mouse is needed for the menu (no player exists yet, so nothing locks it).
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (Keyboard.current != null
            && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
            TryLock();
    }

    private void OnDestroy()
    {
        if (fade != null)
            Destroy(fade);
    }

    private static void TryLock()
    {
        MatchManager match = MatchManager.Instance;
        if (match == null || !match.TryGetLocalSelection(out HeroSelection local) || local.Locked)
            return;

        if (match.IsHeroTakenByTeammate(local.Team, local.HeroId, local.ClientId))
            return;

        match.RequestLockHero();
        VoiceLineSystem.PlayPick(local.HeroId);
    }

    // ------------------------------------------------------------------ drawing

    private void OnGUI()
    {
        if (!IsVisible)
            return;

        MatchManager match = MatchManager.Instance;
        EnsureFade();

        float scale = Mathf.Max(0.3f, Mathf.Min(Screen.width / Width, Screen.height / Height));
        float offsetX = (Screen.width / scale - Width) * 0.5f;
        float offsetY = (Screen.height / scale - Height) * 0.5f;

        Matrix4x4 previousMatrix = GUI.matrix;
        int previousDepth = GUI.depth;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUI.depth = -1000;

        bool hasLocal = match.TryGetLocalSelection(out HeroSelection local);
        int heroId = hasLocal && HeroCatalog.IsValid(local.HeroId) ? local.HeroId : HeroCatalog.DefaultHeroId;
        HeroDefinition hero = HeroCatalog.Get(heroId);

        if (heroId != shownHero)
        {
            shownHero = heroId;
            shownAbility = 0;
            shownSince = Time.unscaledTime;
        }

        DrawBackground(hero, offsetX, offsetY);
        GUI.matrix = Matrix4x4.TRS(
            new Vector3(offsetX * scale, offsetY * scale, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

        DrawHeader(match);
        DrawOwnTeam(match, hasLocal, local);
        DrawEnemyTeam(match, hasLocal, local);
        DrawAgentInfo(hero);
        DrawSplash(hero, hasLocal && local.Locked);
        DrawLockButton(match, hasLocal, local, hero);
        DrawRoster(match, hasLocal, local);

        GUI.matrix = previousMatrix;
        GUI.depth = previousDepth;
    }

    private void DrawBackground(HeroDefinition hero, float offsetX, float offsetY)
    {
        // The whole screen takes on a dark shade of the chosen agent.
        Color accent = hero.AccentColor;
        Color target = new Color(0.018f + accent.r * 0.025f, 0.012f + accent.g * 0.008f, 0.02f + accent.b * 0.01f, 1f);
        if (Event.current.type == EventType.Repaint)
            background = Color.Lerp(background, target, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));

        Rect full = new Rect(0f, 0f, Width + offsetX * 2f, Height + offsetY * 2f);
        Fill(full, background);
        Tinted(new Rect(0f, full.height * 0.45f, full.width, full.height * 0.55f), fade, new Color(0f, 0f, 0f, 0.8f));
    }

    private void DrawHeader(MatchManager match)
    {
        float seconds = match.HeroSelectSecondsLeft;
        Color timeColor = seconds <= 5f ? new Color(1f, 0.3f, 0.25f) : Color.white;

        Label(new Rect(0f, 8f, Width, 22f), "PROJECT OVERDRIVE  //  MATCH FOUND", 13, Gold, TextAnchor.MiddleCenter);
        Label(new Rect(0f, 30f, Width, 30f), "SELECT YOUR AGENT", 20, Color.white, TextAnchor.MiddleCenter);
        Label(new Rect(0f, 57f, Width, 42f), Mathf.CeilToInt(seconds).ToString(), 36, timeColor, TextAnchor.MiddleCenter);
        Fill(new Rect(40f, 102f, Width - 80f, 2f), new Color(Gold.r, Gold.g, Gold.b, 0.8f));
        Label(new Rect(40f, 20f, 400f, 30f), GameMaps.Names[GameMaps.Selected].ToUpperInvariant(), 15,
            new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleLeft);
    }

    // -------------------------------------------------------------------- teams

    private void DrawOwnTeam(MatchManager match, bool hasLocal, HeroSelection local)
    {
        int team = hasLocal ? local.Team : 0;
        Label(new Rect(40f, 106f, 270f, 24f), "YOUR TEAM  -  " + MatchManager.GetTeamName(team), 16,
            MatchManager.GetTeamColor(team), TextAnchor.MiddleLeft);

        float y = 138f;
        for (int i = 0; i < match.SelectionCount; i++)
        {
            HeroSelection entry = match.GetSelection(i);
            if (hasLocal && entry.Team != local.Team)
                continue;

            bool isYou = hasLocal && entry.ClientId == local.ClientId;
            HeroDefinition hero = HeroCatalog.Get(entry.HeroId);
            Rect row = new Rect(40f, y, 270f, 76f);

            Fill(row, new Color(0.12f, 0.025f, 0.035f, isYou ? 0.78f : 0.48f));
            Fill(new Rect(row.x, row.y, 4f, row.height), entry.Locked ? LockedGreen : hero.AccentColor);
            DrawPortrait(new Rect(row.x + 12f, row.y + 6f, 64f, 64f), hero, entry.Locked ? 1f : 0.55f);

            Label(new Rect(row.x + 86f, row.y + 8f, 180f, 22f),
                ScoreBoard.NameOf(entry.ClientId) + (isYou ? "  (YOU)" : string.Empty), 15,
                isYou ? Gold : Color.white, TextAnchor.MiddleLeft);
            Label(new Rect(row.x + 86f, row.y + 30f, 180f, 20f), hero.Name, 14, hero.AccentColor, TextAnchor.MiddleLeft);
            Label(new Rect(row.x + 86f, row.y + 50f, 180f, 18f), entry.Locked ? "LOCKED IN" : "picking...", 12,
                entry.Locked ? LockedGreen : new Color(1f, 1f, 1f, 0.5f), TextAnchor.MiddleLeft);

            y += 84f;
        }
    }

    private void DrawEnemyTeam(MatchManager match, bool hasLocal, HeroSelection local)
    {
        if (!hasLocal)
            return;

        int enemyTeam = 1 - local.Team;
        Label(new Rect(1290f, 106f, 270f, 24f), "ENEMY TEAM  -  " + MatchManager.GetTeamName(enemyTeam), 16,
            MatchManager.GetTeamColor(enemyTeam), TextAnchor.MiddleRight);

        float y = 138f;
        for (int i = 0; i < match.SelectionCount; i++)
        {
            HeroSelection entry = match.GetSelection(i);
            if (entry.Team == local.Team)
                continue;

            // Their agents stay secret, only the lock state shows.
            Rect row = new Rect(1290f, y, 270f, 76f);
            Fill(row, new Color(0.045f, 0.025f, 0.035f, 0.82f));
            Fill(new Rect(row.xMax - 4f, row.y, 4f, row.height),
                entry.Locked ? LockedGreen : MatchManager.GetTeamColor(enemyTeam));

            Rect unknown = new Rect(row.xMax - 76f, row.y + 6f, 64f, 64f);
            Fill(unknown, new Color(0f, 0f, 0f, 0.5f));
            Label(unknown, "?", 30, new Color(1f, 1f, 1f, 0.35f), TextAnchor.MiddleCenter);

            Label(new Rect(row.x + 8f, row.y + 16f, 172f, 22f), ScoreBoard.NameOf(entry.ClientId), 15,
                Color.white, TextAnchor.MiddleRight);
            Label(new Rect(row.x + 8f, row.y + 40f, 172f, 18f), entry.Locked ? "LOCKED IN" : "picking...", 12,
                entry.Locked ? LockedGreen : new Color(1f, 1f, 1f, 0.5f), TextAnchor.MiddleRight);

            y += 84f;
        }
    }

    // ------------------------------------------------------------- chosen agent

    private void DrawAgentInfo(HeroDefinition hero)
    {
        const float x = 350f;
        const float width = 450f;

        Label(new Rect(x, 108f, width, 24f), hero.Role, 18, new Color(1f, 1f, 1f, 0.65f), TextAnchor.MiddleLeft);
        Label(new Rect(x - 3f, 130f, width, 72f), hero.Name, 60, hero.AccentColor, TextAnchor.MiddleLeft);
        Label(new Rect(x, 204f, width, 48f), hero.Description, 16, Color.white, TextAnchor.UpperLeft);
        Label(new Rect(x, 258f, width, 22f),
            "HP " + hero.MaxHealth + "      SPEED x" + hero.SpeedMultiplier.ToString("0.00"), 15,
            new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleLeft);

        // Ability tiles: hover one to read what it does.
        const float tile = 105f;
        for (int slot = 0; slot <= HeroKit.UltimateSlot; slot++)
        {
            Rect rect = new Rect(x + slot * (tile + 10f), 296f, tile, 88f);
            if (rect.Contains(Event.current.mousePosition))
                shownAbility = slot;

            bool active = shownAbility == slot;
            Color color = slot == HeroKit.UltimateSlot ? Gold : hero.AccentColor;

            Fill(rect, new Color(color.r, color.g, color.b, active ? 0.34f : 0.12f));
            Frame(rect, new Color(color.r, color.g, color.b, active ? 1f : 0.4f), active ? 2f : 1f);
            Label(new Rect(rect.x, rect.y + 6f, rect.width, 46f), HeroKit.SlotKeys[slot].ToString(), 34,
                Color.white, TextAnchor.MiddleCenter);
            Label(new Rect(rect.x, rect.y + 56f, rect.width, 24f), hero.GetSlot(slot).DisplayName, 12,
                color, TextAnchor.MiddleCenter);
        }

        AbilityDefinition shown = hero.GetSlot(shownAbility);
        Label(new Rect(x, 394f, width, 22f), shown.DisplayName, 17,
            shownAbility == HeroKit.UltimateSlot ? Gold : hero.AccentColor, TextAnchor.MiddleLeft);
        Label(new Rect(x, 418f, width, 44f), shown.Description, 15, Color.white, TextAnchor.UpperLeft);

        DrawWeapon(new Rect(x, 478f, width, 62f), "BUY", hero.Weapon);
        DrawWeapon(new Rect(x, 548f, width, 62f), "ALWAYS",
            hero.HasSecondaryWeapon ? hero.SecondaryWeapon : HeroCatalog.Sidearm);
    }

    private void DrawWeapon(Rect rect, string tag, WeaponStats weapon)
    {
        Fill(rect, new Color(0.08f, 0.025f, 0.035f, 0.82f));

        string damage = weapon.Pellets > 1 ? weapon.Pellets + " x " + weapon.Damage : weapon.Damage.ToString();
        string ammo = weapon.Sound == WeaponSound.Chain ? "no ammo" : "mag " + weapon.MagazineSize;
        string extra = weapon.AltFire == WeaponAltFire.ThrowAll ? "   right click: throw all" : string.Empty;

        Label(new Rect(rect.x + 12f, rect.y + 6f, 90f, 24f), tag, 12, Gold, TextAnchor.MiddleLeft);
        Label(new Rect(rect.x + 92f, rect.y + 6f, rect.width - 104f, 24f), weapon.Name, 17,
            Color.white, TextAnchor.MiddleLeft);
        Label(new Rect(rect.x + 92f, rect.y + 32f, rect.width - 104f, 22f),
            damage + " dmg   " + weapon.ShotsPerSecond.ToString("0.#") + "/s   " + ammo
                + (weapon.Automatic ? "   auto" : string.Empty) + extra,
            13, new Color(1f, 1f, 1f, 0.7f), TextAnchor.MiddleLeft);
    }

    private void DrawSplash(HeroDefinition hero, bool locked)
    {
        // Slides in when the agent changes.
        float t = Mathf.Clamp01((Time.unscaledTime - shownSince) / 0.25f);
        float slide = (1f - t) * (1f - t) * 60f;
        Rect area = new Rect(850f + slide, 108f, 400f, 502f);

        Color accent = hero.AccentColor;
        Tinted(area, fade, new Color(accent.r, accent.g, accent.b, (locked ? 0.55f : 0.3f) * t));

        Texture2D splash = Art(hero, "Splash");
        if (splash != null)
        {
            Color previous = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, t);
            GUI.DrawTexture(area, splash, ScaleMode.ScaleToFit);
            GUI.color = previous;
        }
        else
        {
            Label(area, hero.Name.Substring(0, 1), 320, new Color(accent.r, accent.g, accent.b, 0.9f * t),
                TextAnchor.MiddleCenter);
        }

        Fill(new Rect(area.x, area.yMax - 4f, area.width, 4f), accent);
        if (locked)
            Frame(area, LockedGreen, 3f);
    }

    private void DrawLockButton(MatchManager match, bool hasLocal, HeroSelection local, HeroDefinition hero)
    {
        Rect button = new Rect(Width * 0.5f - 170f, 630f, 340f, 64f);

        if (!hasLocal)
        {
            Label(button, "Waiting for the next match...", 18, Color.white, TextAnchor.MiddleCenter);
            return;
        }

        bool taken = match.IsHeroTakenByTeammate(local.Team, local.HeroId, local.ClientId);
        bool usable = !local.Locked && !taken;
        bool hover = usable && button.Contains(Event.current.mousePosition);

        Color fill = local.Locked ? new Color(0.1f, 0.35f, 0.2f)
            : taken ? new Color(0.25f, 0.25f, 0.28f)
            : hover ? new Color(1f, 0.38f, 0.42f) : new Color(0.92f, 0.22f, 0.3f);
        Fill(button, fill);
        Frame(button, new Color(1f, 1f, 1f, hover ? 0.9f : 0.35f), 2f);
        Label(button, local.Locked ? "LOCKED IN" : taken ? "TAKEN" : "LOCK IN", 28, Color.white,
            TextAnchor.MiddleCenter);

        if (GUI.Button(button, GUIContent.none, GUIStyle.none) && usable)
            TryLock();

        Label(new Rect(0f, 698f, Width, 22f),
            local.Locked ? "Waiting for the others..." : "If time runs out you get the agent you are on.", 13,
            new Color(1f, 1f, 1f, 0.5f), TextAnchor.MiddleCenter);
    }

    // ------------------------------------------------------------------- roster

    private void DrawRoster(MatchManager match, bool hasLocal, HeroSelection local)
    {
        int count = HeroCatalog.Count;
        const float gap = 12f;
        float size = Mathf.Min(120f, (Width - 80f - gap * (count - 1)) / Mathf.Max(1, count));
        float startX = (Width - (size * count + gap * (count - 1))) * 0.5f;

        for (int heroId = 0; heroId < count; heroId++)
        {
            HeroDefinition hero = HeroCatalog.Get(heroId);
            Rect card = new Rect(startX + heroId * (size + gap), 732f, size, size);

            bool selected = hasLocal && local.HeroId == heroId;
            bool taken = hasLocal && match.IsHeroTakenByTeammate(local.Team, heroId, local.ClientId);
            bool usable = hasLocal && !local.Locked && !taken;
            bool hover = usable && card.Contains(Event.current.mousePosition);

            if (selected || hover)
                card.y -= 8f;

            DrawPortrait(card, hero, selected || hover ? 1f : 0.65f);

            if (selected)
                Frame(card, Color.white, 4f);
            else if (hover)
                Frame(card, hero.AccentColor, 2f);

            if (taken)
            {
                Fill(card, new Color(0f, 0f, 0f, 0.7f));
                Label(card, "TAKEN", 16, Color.white, TextAnchor.MiddleCenter);
            }

            Label(new Rect(card.x - gap * 0.5f, card.yMax + 4f, size + gap, 22f), hero.Name, 14,
                selected ? Color.white : new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);

            if (GUI.Button(card, GUIContent.none, GUIStyle.none) && usable)
                match.RequestSelectHero(heroId);
        }
    }

    // ------------------------------------------------------------------ helpers

    private void DrawPortrait(Rect rect, HeroDefinition hero, float brightness)
    {
        Color accent = hero.AccentColor;
        Fill(rect, new Color(0.035f + accent.r * 0.08f, 0.012f + accent.g * 0.015f, 0.02f + accent.b * 0.02f, 1f));
        Tinted(rect, fade, new Color(accent.r, accent.g, accent.b, 0.6f * brightness));

        Texture2D portrait = Art(hero, "Portrait");
        if (portrait != null)
        {
            Color previous = GUI.color;
            GUI.color = new Color(brightness, brightness, brightness, 1f);
            GUI.DrawTexture(rect, portrait, ScaleMode.ScaleAndCrop);
            GUI.color = previous;
        }
        else
        {
            Label(rect, hero.Name.Substring(0, 1), Mathf.RoundToInt(rect.height * 0.6f),
                new Color(1f, 1f, 1f, brightness), TextAnchor.MiddleCenter);
        }
    }

    private Texture2D Art(HeroDefinition hero, string kind)
    {
        string path = "Heroes/" + hero.ResourceFolder + "/" + kind;
        if (!art.TryGetValue(path, out Texture2D texture))
        {
            texture = Resources.Load<Texture2D>(path); // null while there is no art yet
            art[path] = texture;
        }

        return texture;
    }

    /// <summary>White texture that is solid at the bottom and clear at the top.</summary>
    private void EnsureFade()
    {
        if (fade != null)
            return;

        const int steps = 64;
        fade = new Texture2D(1, steps, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int i = 0; i < steps; i++)
            fade.SetPixel(0, i, new Color(1f, 1f, 1f, 1f - i / (steps - 1f))); // row 0 is the bottom
        fade.Apply();
    }

    private void Label(Rect rect, string text, int size, Color color, TextAnchor anchor)
    {
        int key = size * 16 + (int)anchor;
        if (!styles.TryGetValue(key, out GUIStyle style))
        {
            style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = FontStyle.Bold,
                alignment = anchor,
                wordWrap = anchor == TextAnchor.UpperLeft,
                clipping = TextClipping.Overflow,
                padding = new RectOffset(0, 0, 0, 0)
            };
            style.normal.textColor = Color.white;
            style.hover.textColor = Color.white;
            styles[key] = style;
        }

        Color previous = GUI.contentColor;
        GUI.contentColor = color;
        GUI.Label(rect, text, style);
        GUI.contentColor = previous;
    }

    private static void Tinted(Rect rect, Texture2D texture, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill);
        GUI.color = previous;
    }

    private static void Fill(Rect rect, Color color)
    {
        Tinted(rect, Texture2D.whiteTexture, color);
    }

    private static void Frame(Rect rect, Color color, float thickness)
    {
        Fill(new Rect(rect.x, rect.y, rect.width, thickness), color);
        Fill(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
        Fill(new Rect(rect.x, rect.y, thickness, rect.height), color);
        Fill(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
    }
}
