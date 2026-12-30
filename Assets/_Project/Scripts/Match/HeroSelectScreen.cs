using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Pre-match agent select screen (local UI, no networking of its own).
/// The MatchManager adds this component to itself on every machine. It is only visible
/// during MatchPhase.HeroSelect and talks to the MatchManager through its public API:
///   click a hero card (or press 1-9) to select, LOCK IN (or Enter) to confirm.
/// A hero that a teammate already locked is greyed out ("TAKEN").
/// </summary>
public sealed class HeroSelectScreen : MonoBehaviour
{
    private static readonly Key[] DigitKeys =
    {
        Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
        Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9
    };

    private GUIStyle titleStyle;
    private GUIStyle headerStyle;
    private GUIStyle nameStyle;
    private GUIStyle textStyle;
    private GUIStyle smallStyle;
    private GUIStyle centerStyle;
    private GUIStyle buttonStyle;

    private static bool IsVisible
    {
        get
        {
            MatchManager match = MatchManager.Instance;
            return match != null && match.IsSpawned && match.Phase == MatchPhase.HeroSelect;
        }
    }

    private void Update()
    {
        if (!IsVisible)
            return;

        // The mouse is needed for the menu (no player exists yet, so nothing locks it).
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (Keyboard.current == null)
            return;

        int heroCount = Mathf.Min(DigitKeys.Length, HeroCatalog.Count);
        for (int i = 0; i < heroCount; i++)
        {
            if (Keyboard.current[DigitKeys[i]].wasPressedThisFrame)
                TrySelect(i);
        }

        if (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)
            TryLock();
    }

    private static void TrySelect(int heroId)
    {
        MatchManager match = MatchManager.Instance;
        if (match == null || !match.TryGetLocalSelection(out HeroSelection local) || local.Locked)
            return;

        if (match.IsHeroTakenByTeammate(local.Team, heroId, local.ClientId))
            return;

        match.RequestSelectHero(heroId);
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

    // ------------------------------------------------------------------------ UI

    private void EnsureStyles()
    {
        if (titleStyle != null)
            return;

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 38,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        headerStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        nameStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 28,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        textStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.UpperLeft,
            fontSize = 13,
            wordWrap = true,
            richText = true
        };

        smallStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.UpperLeft,
            fontSize = 12,
            wordWrap = true,
            richText = true
        };

        centerStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 22,
            fontStyle = FontStyle.Bold
        };
    }

    private static void FillRect(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private static void Frame(Rect rect, Color color, float thickness)
    {
        FillRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
        FillRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
        FillRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
        FillRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
    }

    private static string Hex(Color color)
    {
        return ColorUtility.ToHtmlStringRGB(color);
    }

    private void OnGUI()
    {
        if (!IsVisible)
            return;

        MatchManager match = MatchManager.Instance;
        EnsureStyles();

        // Layout in a fixed 1280 x 720 space that is scaled to the window.
        float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.5f, 2.5f);
        Matrix4x4 previousMatrix = GUI.matrix;
        int previousDepth = GUI.depth;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUI.depth = -1000;

        float width = Screen.width / scale;
        float height = Screen.height / scale;

        FillRect(new Rect(0f, 0f, width, height), new Color(0.03f, 0.04f, 0.07f, 0.97f));

        bool hasLocal = match.TryGetLocalSelection(out HeroSelection local);

        GUI.Label(new Rect(0f, 18f, width, 48f), "AGENT SELECT", titleStyle);
        GUI.Label(
            new Rect(0f, 64f, width, 26f),
            "ENDS IN " + Mathf.CeilToInt(match.HeroSelectSecondsLeft),
            centerStyle);

        DrawTeam(match, hasLocal, local);
        DrawCards(match, hasLocal, local, width);
        DrawLockButton(match, hasLocal, local, width, height);

        GUI.matrix = previousMatrix;
        GUI.depth = previousDepth;
    }

    private void DrawTeam(MatchManager match, bool hasLocal, HeroSelection local)
    {
        float x = 30f;
        float y = 120f;

        int team = hasLocal ? local.Team : 0;
        Color teamColor = MatchManager.GetTeamColor(team);
        GUI.Label(
            new Rect(x, y, 230f, 24f),
            "<color=#" + Hex(teamColor) + ">YOUR TEAM  -  " + MatchManager.GetTeamName(team) + "</color>",
            headerStyle);
        y += 32f;

        int enemyCount = 0;
        int enemyLocked = 0;

        for (int i = 0; i < match.SelectionCount; i++)
        {
            HeroSelection entry = match.GetSelection(i);

            if (hasLocal && entry.Team != local.Team)
            {
                enemyCount++;
                if (entry.Locked)
                    enemyLocked++;
                continue;
            }

            bool isYou = hasLocal && entry.ClientId == local.ClientId;
            HeroDefinition hero = HeroCatalog.Get(entry.HeroId);

            FillRect(new Rect(x, y, 230f, 52f), new Color(1f, 1f, 1f, isYou ? 0.1f : 0.05f));
            FillRect(new Rect(x, y, 4f, 52f), hero.AccentColor);

            GUI.Label(
                new Rect(x + 12f, y + 2f, 214f, 24f),
                ScoreBoard.NameOf(entry.ClientId) + (isYou ? "  (YOU)" : string.Empty),
                headerStyle);

            string state = entry.Locked
                ? "<color=#59ff8a>LOCKED  </color>" + hero.Name
                : "<color=#bbbbbb>choosing  </color>" + hero.Name;
            GUI.Label(new Rect(x + 12f, y + 26f, 214f, 22f), state, smallStyle);

            y += 58f;
        }

        if (hasLocal)
        {
            y += 14f;
            GUI.Label(
                new Rect(x, y, 230f, 22f),
                "<color=#" + Hex(MatchManager.GetTeamColor(1 - local.Team)) + ">ENEMY TEAM  -  "
                    + enemyLocked + " / " + enemyCount + " LOCKED</color>",
                smallStyle);
        }
    }

    private void DrawCards(MatchManager match, bool hasLocal, HeroSelection local, float width)
    {
        const float top = 120f;
        const float cardHeight = 480f;
        const float gap = 10f;

        float areaX = 290f;
        float areaWidth = width - areaX - 30f;
        int count = HeroCatalog.Count;

        float cardWidth = Mathf.Min(270f, (areaWidth - gap * (count - 1)) / Mathf.Max(1, count));
        float rowWidth = cardWidth * count + gap * (count - 1);
        float startX = areaX + (areaWidth - rowWidth) * 0.5f;

        for (int heroId = 0; heroId < count; heroId++)
        {
            HeroDefinition hero = HeroCatalog.Get(heroId);
            Rect card = new Rect(startX + heroId * (cardWidth + gap), top, cardWidth, cardHeight);

            bool selected = hasLocal && local.HeroId == heroId;
            bool taken = hasLocal && match.IsHeroTakenByTeammate(local.Team, heroId, local.ClientId);

            Color accent = hero.AccentColor;
            FillRect(card, new Color(accent.r * 0.18f, accent.g * 0.18f, accent.b * 0.18f, 0.95f));
            FillRect(new Rect(card.x, card.y, card.width, 6f), accent);

            // The whole card is the click target.
            GUI.enabled = hasLocal && !local.Locked && !taken;
            if (GUI.Button(card, GUIContent.none, GUIStyle.none))
                match.RequestSelectHero(heroId);
            GUI.enabled = true;

            float x = card.x + 12f;
            float innerWidth = card.width - 24f;
            float y = card.y + 12f;

            GUI.Label(
                new Rect(x, y, innerWidth, 34f),
                "<color=#" + Hex(accent) + ">" + hero.Name + "</color>",
                nameStyle);
            GUI.Label(new Rect(card.xMax - 40f, y + 4f, 30f, 22f), "[" + (heroId + 1) + "]", smallStyle);
            y += 34f;

            GUI.Label(new Rect(x, y, innerWidth, 20f), hero.Role, headerStyle);
            y += 24f;

            GUI.Label(new Rect(x, y, innerWidth, 54f), hero.Description, textStyle);
            y += 58f;

            WeaponStats weapon = hero.Weapon;
            string damage = weapon.Pellets > 1
                ? weapon.Pellets + " x " + weapon.Damage
                : weapon.Damage.ToString();

            GUI.Label(
                new Rect(x, y, innerWidth, 20f),
                "<b>HP " + hero.MaxHealth + "</b>    SPEED x" + hero.SpeedMultiplier.ToString("0.00"),
                textStyle);
            y += 22f;

            GUI.Label(
                new Rect(x, y, innerWidth, 52f),
                "<b>" + weapon.Name + "</b>  " + damage + " dmg  " + weapon.ShotsPerSecond.ToString("0.#") + "/s"
                    + (weapon.Automatic ? " AUTO" : string.Empty)
                    + "\nMAG " + weapon.MagazineSize + " / " + weapon.ReserveAmmo
                    + "   RELOAD " + weapon.ReloadSeconds.ToString("0.0") + " s",
                textStyle);
            y += 54f;

            // Second weapon (key 2), e.g. the throwing cards of CARDTRICK.
            if (hero.HasSecondaryWeapon)
            {
                WeaponStats second = hero.SecondaryWeapon;
                string secondDamage = second.Pellets > 1
                    ? second.Pellets + " x " + second.Damage
                    : second.Damage.ToString();

                string secondText = "<b>[2] " + second.Name + "</b>  " + secondDamage + " dmg  MAG " + second.MagazineSize;
                if (second.AltFire == WeaponAltFire.ThrowAll)
                    secondText += "\n<color=#b0b0b0>Right click: throw all</color>";

                GUI.Label(new Rect(x, y, innerWidth, 36f), secondText, smallStyle);
                y += 38f;
            }

            for (int slot = 0; slot <= HeroKit.UltimateSlot; slot++)
            {
                AbilityDefinition ability = hero.GetSlot(slot);
                string name = slot == HeroKit.UltimateSlot
                    ? "<color=#ffd91a>[" + HeroKit.SlotKeys[slot] + "] " + ability.DisplayName + "</color>"
                    : "[" + HeroKit.SlotKeys[slot] + "] <b>" + ability.DisplayName + "</b>";

                GUI.Label(new Rect(x, y, innerWidth, 20f), name, textStyle);
                GUI.Label(new Rect(x + 8f, y + 16f, innerWidth - 8f, 32f), "<color=#b0b0b0>" + ability.Description + "</color>", smallStyle);
                y += 50f;
            }

            if (selected)
                Frame(card, Color.white, 3f);
            else
                Frame(card, new Color(accent.r, accent.g, accent.b, 0.35f), 1f);

            if (taken)
            {
                FillRect(card, new Color(0f, 0f, 0f, 0.72f));
                GUI.Label(card, "TAKEN", centerStyle);
            }
        }
    }

    private void DrawLockButton(MatchManager match, bool hasLocal, HeroSelection local, float width, float height)
    {
        const float areaX = 290f;
        float areaWidth = width - areaX - 30f;
        float centerX = areaX + areaWidth * 0.5f;

        if (!hasLocal)
        {
            GUI.Label(new Rect(areaX, height - 84f, areaWidth, 56f), "Waiting for the next match...", centerStyle);
            return;
        }

        bool taken = match.IsHeroTakenByTeammate(local.Team, local.HeroId, local.ClientId);

        string hint = local.Locked
            ? "Waiting for the others..."
            : "Click a hero or press 1-" + HeroCatalog.Count + ", then lock in. "
                + "If time runs out you get the hero you are on.";
        GUI.Label(new Rect(areaX, height - 116f, areaWidth, 26f), hint, centerStyle);

        GUI.enabled = !local.Locked && !taken;
        string label = local.Locked ? "LOCKED IN" : "LOCK IN  [ENTER]";
        if (GUI.Button(new Rect(centerX - 150f, height - 84f, 300f, 56f), label, buttonStyle))
        {
            match.RequestLockHero();
            VoiceLineSystem.PlayPick(local.HeroId);
        }

        GUI.enabled = true;
    }
}
