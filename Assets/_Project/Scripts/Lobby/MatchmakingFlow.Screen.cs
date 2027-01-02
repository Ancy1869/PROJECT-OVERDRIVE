using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Looks of the lobby: mode list on the left, the showcased agent in the middle, abilities, lobby
/// slots and FIND MATCH on the right. Laid out on a virtual 1600 x 900 screen; positions and font
/// sizes are scaled to the window, so the text stays sharp at every resolution.
/// Art and fonts are in Assets/Resources/Lobby. Own art in Resources/Heroes/Name/Splash wins.
/// </summary>
public sealed partial class MatchmakingFlow
{
    private const float ScreenWidth = 1600f;
    private const float ScreenHeight = 900f;

    private static readonly Color Red = new Color(1f, 0.27f, 0.29f);
    private static readonly Color Ink = new Color(0.06f, 0.05f, 0.06f);
    private static readonly Color Panel = new Color(0.07f, 0.055f, 0.065f, 0.78f);
    private static readonly Color Line = new Color(1f, 1f, 1f, 0.11f);
    private static readonly Color Soft = new Color(1f, 1f, 1f, 0.62f);
    private static readonly Color Muted = new Color(1f, 1f, 1f, 0.4f);

    // Card order: 1v1, 3v3, 6v6. The index is the map id (see GameMaps).
    private static readonly string[] ModeNames = { "DUEL", "ARENA", "GRAND WAR" };
    private static readonly string[] ModeSizes = { "1v1", "3v3", "6v6" };

    private readonly Dictionary<long, GUIStyle> lobbyStyles = new Dictionary<long, GUIStyle>();
    private Font displayFont;
    private Font condensedFont;
    private Font textFont;
    private Font monoFont;
    private Texture2D backgroundArt;
    private Texture2D[] agentArt;
    private Texture2D glowTexture;
    private Texture2D fadeTexture;
    private GUIStyle lobbyField;
    private int showcase = -1;
    private int lobbyTab; // 0 = play, 1 = heroes
    private float showcaseSince;

    private float uiScale = 1f;

    private static readonly Color Gold = new Color(1f, 0.78f, 0.28f);

    private static bool Ranked
    {
        get => PlayerPrefs.GetInt("overdrive.ranked", 0) == 1;
        set => PlayerPrefs.SetInt("overdrive.ranked", value ? 1 : 0);
    }
    private Vector2 uiOffset;

    private void DrawLobby()
    {
        EnsureLobbyArt();

        if (showcase < 0)
            showcase = Mathf.Clamp(PlayerPrefs.GetInt("overdrive.showcase", 0), 0, HeroCatalog.Count - 1);

        uiScale = Mathf.Max(0.3f, Mathf.Min(Screen.width / ScreenWidth, Screen.height / ScreenHeight));
        uiOffset = new Vector2((Screen.width - ScreenWidth * uiScale) * 0.5f, (Screen.height - ScreenHeight * uiScale) * 0.5f);

        bool busy = state == MatchmakingState.Connecting
            || state == MatchmakingState.Searching
            || state == MatchmakingState.WaitingForPlayers
            || state == MatchmakingState.StartingMatch;

        // While the ESC panel is open the screen stays visible but takes no clicks.
        bool clickable = !SettingsMenu.IsOpen;
        HeroDefinition hero = HeroCatalog.Get(showcase);

        if (state == MatchmakingState.AgentSelect)
        {
            DrawAgentSelect(hero, clickable);
            GUI.enabled = true;
            return;
        }

        if (state == MatchmakingState.StartingMatch)
        {
            DrawLoadingScreen(hero);
            GUI.enabled = true;
            return;
        }

        DrawBackdrop();
        DrawShowcase(hero);
        DrawTopBar(busy, clickable);
        if (lobbyTab == 0)
        {
            DrawModes(busy, clickable);
            DrawAbilities(hero, 156f, 86f);
            DrawSquad();
            DrawPlay(busy, clickable);
            DrawAgentStrip(clickable);
        }
        else
        {
            DrawHeroGrid(clickable);
            DrawHeroDetails(hero);
        }

        GUI.enabled = true;
    }

    // ------------------------------------------------------------------ parts

    private void DrawBackdrop()
    {
        Rect full = new Rect(0f, 0f, Screen.width, Screen.height);
        Raw(full, Texture2D.whiteTexture, Ink);
        if (backgroundArt != null)
            GUI.DrawTexture(full, backgroundArt, ScaleMode.ScaleAndCrop);

        // Embers drifting upwards.
        float time = Time.unscaledTime;
        for (int i = 0; i < 46; i++)
        {
            float seed = i * 0.6180339f;
            float rise = Mathf.Repeat(seed * 7.3f + time * (0.018f + 0.03f * Mathf.Repeat(seed * 3.1f, 1f)), 1f);
            float x = Mathf.Repeat(seed, 1f) * ScreenWidth + Mathf.Sin(time * 0.7f + i) * 22f;
            float size = 1.5f + Mathf.Repeat(seed * 5.7f, 1f) * 2.5f;
            float alpha = Mathf.Sin(rise * Mathf.PI) * 0.7f;
            Fill(new Rect(x, ScreenHeight - rise * 620f, size, size), new Color(1f, 0.5f, 0.25f, alpha));
        }
    }

    private void DrawShowcase(HeroDefinition hero)
    {
        float appear = Mathf.Clamp01((Time.unscaledTime - showcaseSince) * 4f);
        float slide = (1f - appear) * (1f - appear) * 60f;
        Color accent = hero.AccentColor;

        // Huge name behind the agent.
        Text(new Rect(0f, 120f, ScreenWidth, 360f), hero.Name, condensedFont, 300, new Color(1f, 1f, 1f, 0.05f), TextAnchor.MiddleCenter);

        Draw(new Rect(420f, 150f, 760f, 720f), glowTexture, new Color(accent.r, accent.g, accent.b, 0.13f * appear));

        // Breathing: the figure moves a little.
        float breath = Mathf.Sin(Time.unscaledTime * 1.4f) * 2.5f;
        Texture2D splash = Resources.Load<Texture2D>("Heroes/" + hero.ResourceFolder + "/Splash");
        Texture2D art = splash != null ? splash : agentArt[showcase];
        if (art != null)
            Draw(new Rect(488f + slide, 112f + breath, 624f, 780f), art, new Color(1f, 1f, 1f, appear));

        // Fade into the floor, name plate on top.
        Draw(new Rect(420f, 650f, 760f, 250f), fadeTexture, new Color(0.05f, 0.025f, 0.035f, 0.97f));

        Fill(new Rect(600f, 730f, 400f, 2f), Red);
        Fill(new Rect(600f, 746f, 44f, 60f), Red);
        Text(new Rect(600f, 746f, 44f, 60f), hero.Name.Substring(0, 1), displayFont, 30, Color.white, TextAnchor.MiddleCenter);
        Spaced(660f, 746f, "AGENT / " + hero.Role, 11, 2f, Muted);
        Text(new Rect(658f, 760f, 420f, 48f), hero.Name, condensedFont, 48, Color.white, TextAnchor.MiddleLeft);
    }

    private void DrawAgentStrip(bool clickable)
    {
        const float size = 50f;
        const float gap = 8f;
        int count = HeroCatalog.Count;
        float x = 800f - (count * size + (count - 1) * gap) * 0.5f;

        for (int i = 0; i < count; i++)
        {
            Rect tile = new Rect(x + i * (size + gap), 826f, size, size);
            bool picked = i == showcase;
            if (Click(tile, clickable, out bool hover) && !picked)
                Showcase(i);

            if (hover && !picked)
                tile.y -= 3f;

            Fill(tile, new Color(0.04f, 0.03f, 0.04f, 0.9f));
            DrawHead(i, tile, picked || hover ? 1f : 0.55f);

            Outline(tile, picked ? Red : Line);
            if (picked)
                Fill(new Rect(tile.x, tile.yMax - 3f, tile.width, 3f), Red);
        }
    }

    private void DrawTopBar(bool busy, bool clickable)
    {
        Fill(new Rect(0f, 0f, ScreenWidth, 104f), new Color(0.03f, 0.025f, 0.035f, 0.55f));
        Fill(new Rect(40f, 31f, 42f, 42f), Red);
        Text(new Rect(40f, 31f, 42f, 42f), "O", displayFont, 24, Color.white, TextAnchor.MiddleCenter);
        Text(new Rect(96f, 31f, 300f, 24f), "PROJECT", displayFont, 17, Color.white, TextAnchor.MiddleLeft);
        Text(new Rect(96f, 51f, 300f, 22f), "OVERDRIVE", displayFont, 17, Red, TextAnchor.MiddleLeft);

        // A running search stays visible on every tab.
        DrawTab(0, 320f, 64f, busy && lobbyTab != 0 ? "PLAY *" : "PLAY", clickable);
        DrawTab(1, 420f, 90f, "HEROES", clickable);

        if (Click(new Rect(536f, 34f, 120f, 36f), clickable, out bool hoverSettings))
            SettingsMenu.Open();
        Spaced(546f, 45f, "SETTINGS", 13, 3f, hoverSettings ? Color.white : Muted);

        Spaced(1250f, 45f, "NAME", 12, 3f, Red);
        Rect field = new Rect(1314f, 35f, 246f, 36f);
        Fill(field, new Color(1f, 1f, 1f, 0.07f));
        Fill(new Rect(field.x, field.yMax - 1f, field.width, 1f), Line);
        lobbyField.fontSize = Mathf.RoundToInt(15f * uiScale);
        lobbyField.padding = new RectOffset(Mathf.RoundToInt(12f * uiScale), 4, 0, 0);
        GUI.enabled = clickable && !busy;
        PlayerName.Local = GUI.TextField(Map(field), PlayerName.Local, PlayerName.MaxLength, lobbyField);
        GUI.enabled = true;

        Fill(new Rect(40f, 104f, 1520f, 1f), Line);
    }

    private void DrawTab(int tab, float x, float width, string label, bool clickable)
    {
        bool active = lobbyTab == tab;
        if (Click(new Rect(x, 34f, width + 20f, 36f), clickable, out bool hover))
            lobbyTab = tab;

        Spaced(x + 10f, 45f, label, 13, 3f, active || hover ? Color.white : Muted);
        if (active)
            Fill(new Rect(x + 10f, 70f, width - 20f, 2f), Red);
    }

    /// <summary>Unranked / ranked switch above the mode cards.</summary>
    private void DrawRankedToggle(bool usable)
    {
        bool ranked = Ranked;
        for (int i = 0; i < 2; i++)
        {
            bool on = ranked == (i == 1);
            Rect part = new Rect(210f + i * 110f, 460f, 110f, 28f);
            if (Click(part, usable, out bool hover) && !on)
                Ranked = i == 1;

            Color accent = i == 1 ? Gold : Red;
            Fill(part, on ? accent : hover ? new Color(1f, 1f, 1f, 0.12f) : Panel);
            Outline(part, on ? accent : Line);
            Text(part, i == 1 ? "RANKED" : "UNRANKED", displayFont, 11, on ? (i == 1 ? Ink : Color.white) : Soft, TextAnchor.MiddleCenter);
        }
    }

    // ------------------------------------------------------------------ heroes tab

    private void DrawAgentSelect(HeroDefinition hero, bool clickable)
    {
        DrawBackdrop();
        Fill(new Rect(0f, 0f, ScreenWidth, ScreenHeight), new Color(0.015f, 0.01f, 0.02f, 0.48f));

        // The picked agent stands between the grid and the details.
        Color accent = hero.AccentColor;
        Draw(new Rect(610f, 150f, 640f, 720f), glowTexture, new Color(accent.r, accent.g, accent.b, 0.16f));
        Texture2D splash = Resources.Load<Texture2D>("Heroes/" + hero.ResourceFolder + "/Splash");
        Texture2D art = splash != null ? splash : agentArt[showcase];
        if (art != null)
            Draw(new Rect(620f, 128f, 624f, 780f), art, Color.white);
        Draw(new Rect(560f, 700f, 740f, 200f), fadeTexture, new Color(0.05f, 0.025f, 0.035f, 0.97f));

        if (Click(new Rect(1420f, 40f, 140f, 40f), clickable, out bool hoverLeave))
            CancelSearchOrLeave();
        Outline(new Rect(1420f, 40f, 140f, 40f), new Color(1f, 1f, 1f, hoverLeave ? 0.8f : 0.2f));
        Text(new Rect(1420f, 40f, 140f, 40f), "LEAVE", displayFont, 13, Color.white, TextAnchor.MiddleCenter);

        Spaced(48f, 116f, "MATCH FOUND  /  SELECT YOUR AGENT", 12, 3f, Red);
        Text(new Rect(44f, 138f, 620f, 62f), "CHOOSE YOUR AGENT", condensedFont, 46, Color.white, TextAnchor.MiddleLeft);
        Text(new Rect(48f, 202f, 600f, 28f), "Your team is ready. Lock in an operator to deploy.", textFont, 14, Soft, TextAnchor.MiddleLeft);

        for (int i = 0; i < HeroCatalog.Count; i++)
        {
            HeroDefinition item = HeroCatalog.Get(i);
            Rect card = new Rect(48f + (i % 4) * 166f, 260f + (i / 4) * 150f, 156f, 136f);
            bool picked = i == showcase;
            if (Click(card, clickable, out bool hover) && !picked)
                Showcase(i);
            Fill(card, picked ? new Color(0.28f, 0.055f, 0.075f, 0.96f) : hover ? new Color(0.13f, 0.08f, 0.09f, 0.94f) : Panel);
            DrawHead(i, new Rect(card.x + 12f, card.y + 2f, 132f, 96f), picked || hover ? 1f : 0.72f);
            Text(new Rect(card.x + 10f, card.y + 98f, card.width - 20f, 28f), item.Name.ToUpperInvariant(), displayFont, 14, Color.white, TextAnchor.MiddleCenter);
            Outline(card, picked ? Red : Line);
            if (picked) Fill(new Rect(card.x, card.y, 4f, card.height), Red);
        }

        const float right = 1170f;
        Spaced(right, 252f, "SELECTED OPERATOR", 11, 3f, hero.AccentColor);
        Text(new Rect(right, 278f, 390f, 74f), hero.Name.ToUpperInvariant(), condensedFont, 58, Color.white, TextAnchor.MiddleLeft);
        Text(new Rect(right, 352f, 390f, 64f), hero.Description, textFont, 16, Soft, TextAnchor.UpperLeft);
        DrawAbilities(hero, 470f, 82f);

        Rect confirm = new Rect(right, 820f, 390f, 56f);
        bool host = NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost;
        if (Click(confirm, clickable, out bool hoverConfirm))
        {
            PlayerPrefs.SetInt("overdrive.showcase", showcase);
            PlayerPrefs.SetInt("overdrive.lobbyAgentSelect", 1);
            PlayerPrefs.SetInt("overdrive.lobbyAgentConfirmed", 1);
            PlayerPrefs.Save();
            if (host)
                BeginMatch();
            else
                agentSelectionConfirmed = true;
        }
        Fill(confirm, hoverConfirm ? Color.Lerp(Red, Color.white, 0.12f) : Red);
        Text(confirm, agentSelectionConfirmed && !host ? "WAITING FOR HOST" : "CONFIRM AGENT", displayFont, 18, Color.white, TextAnchor.MiddleCenter);
    }

    private void DrawLoadingScreen(HeroDefinition hero)
    {
        DrawBackdrop();
        Fill(new Rect(0f, 0f, ScreenWidth, ScreenHeight), new Color(0.015f, 0.012f, 0.02f, 0.52f));
        Texture2D splash = Resources.Load<Texture2D>("Heroes/" + hero.ResourceFolder + "/Splash");
        Texture2D art = splash != null ? splash : agentArt[showcase];
        Draw(new Rect(720f, 55f, 760f, 840f), glowTexture, new Color(hero.AccentColor.r, hero.AccentColor.g, hero.AccentColor.b, 0.2f));
        if (art != null) Draw(new Rect(700f, 65f, 780f, 830f), art, new Color(1f, 1f, 1f, 0.9f));
        Fill(new Rect(40f, 40f, 42f, 42f), Red);
        Text(new Rect(40f, 40f, 42f, 42f), "O", displayFont, 24, Color.white, TextAnchor.MiddleCenter);
        Text(new Rect(96f, 38f, 300f, 22f), "PROJECT", displayFont, 16, Color.white, TextAnchor.MiddleLeft);
        Text(new Rect(96f, 58f, 300f, 22f), "OVERDRIVE", displayFont, 16, Red, TextAnchor.MiddleLeft);
        Spaced(64f, 610f, "DEPLOYMENT / " + GameMaps.Names[Mathf.Clamp(GameMaps.Selected, 0, GameMaps.Names.Length - 1)].ToUpperInvariant(), 11, 2f, Red);
        Text(new Rect(60f, 638f, 690f, 76f), "PREPARING THE ARENA", condensedFont, 48, Color.white, TextAnchor.MiddleLeft);
        Text(new Rect(64f, 718f, 560f, 28f), "AGENT  " + hero.Name.ToUpperInvariant() + "     //     " + (Ranked ? "RANKED" : "UNRANKED"), monoFont, 12, Soft, TextAnchor.MiddleLeft);
        Rect track = new Rect(64f, 790f, 600f, 5f);
        Fill(track, new Color(1f, 1f, 1f, 0.14f));
        float travel = Mathf.Repeat(Time.unscaledTime * 260f, 750f) - 150f;
        Fill(new Rect(track.x + travel, track.y, 150f, track.height), Red);
        Spaced(64f, 820f, "CONNECTING OPERATORS  //  LOADING MATCH DATA", 9, 2f, Muted);
    }

    private void DrawHeroGrid(bool clickable)
    {
        Text(new Rect(38f, 126f, 420f, 56f), "HEROES", displayFont, 40, Color.white, TextAnchor.LowerLeft);
        Spaced(42f, 190f, "0" + HeroCatalog.Count + " AGENTS", 12, 3f, Red);

        for (int i = 0; i < HeroCatalog.Count; i++)
        {
            HeroDefinition hero = HeroCatalog.Get(i);
            Rect card = new Rect(40f + (i % 2) * 200f, 218f + (i / 2) * 162f, 190f, 152f);
            bool picked = i == showcase;
            if (Click(card, clickable, out bool hover) && !picked)
                Showcase(i);

            if (hover && !picked)
                card.y -= 4f;

            Color accent = hero.AccentColor;
            Fill(card, Panel);
            Draw(new Rect(card.x + 15f, card.y - 10f, 160f, 160f), glowTexture, new Color(accent.r, accent.g, accent.b, picked ? 0.4f : 0.18f));
            DrawHead(i, new Rect(card.x + 30f, card.y + 6f, 130f, 112f), picked || hover ? 1f : 0.7f);

            Rect plate = new Rect(card.x, card.yMax - 34f, card.width, 34f);
            Fill(plate, picked ? Red : new Color(0f, 0f, 0f, 0.65f));
            Text(new Rect(plate.x + 10f, plate.y, plate.width - 20f, plate.height), hero.Name, displayFont, 13, Color.white, TextAnchor.MiddleLeft);
            Outline(card, picked ? Red : new Color(1f, 1f, 1f, hover ? 0.35f : 0.1f));
        }
    }

    private void DrawHeroDetails(HeroDefinition hero)
    {
        const float x = 1170f;
        const float width = 390f;

        Spaced(x, 130f, hero.Role, 12, 3f, hero.AccentColor);
        Text(new Rect(x, 152f, width, 52f), hero.Description, textFont, 15, Soft, TextAnchor.UpperLeft);

        DrawStat(216f, "HEALTH", hero.MaxHealth.ToString(), hero.MaxHealth / 180f);
        DrawStat(248f, "SPEED", Mathf.RoundToInt(hero.SpeedMultiplier * 100f) + "%", hero.SpeedMultiplier / 1.2f);

        Spaced(x, 292f, "WEAPONS", 12, 3f, Red);
        DrawHeroWeapon(316f, "1", "BUY", hero.Weapon);
        DrawHeroWeapon(374f, "2", "FREE", hero.HasSecondaryWeapon ? hero.SecondaryWeapon : HeroCatalog.Sidearm);

        DrawAbilities(hero, 478f, 90f);
    }

    private void DrawStat(float y, string label, string value, float fill)
    {
        Spaced(1170f, y + 4f, label, 11, 2f, Muted);
        Rect bar = new Rect(1260f, y + 7f, 236f, 6f);
        Fill(bar, new Color(1f, 1f, 1f, 0.1f));
        Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(fill), bar.height), Red);
        Text(new Rect(1500f, y, 60f, 20f), value, monoFont, 13, Color.white, TextAnchor.MiddleRight);
    }

    private void DrawHeroWeapon(float y, string key, string tag, WeaponStats weapon)
    {
        Rect card = new Rect(1170f, y, 390f, 50f);
        Fill(card, Panel);
        Outline(card, Line);
        Text(new Rect(card.x + 12f, card.y, 24f, card.height), key, monoFont, 16, Red, TextAnchor.MiddleLeft);
        Text(new Rect(card.x + 42f, card.y + 6f, 250f, 20f), weapon.Name, displayFont, 13, Color.white, TextAnchor.MiddleLeft);
        string damage = weapon.Damage + (weapon.Pellets > 1 ? " x " + weapon.Pellets : string.Empty) + " damage";
        Text(new Rect(card.x + 42f, card.y + 28f, 300f, 16f), damage, textFont, 12, Soft, TextAnchor.MiddleLeft);
        Text(new Rect(card.xMax - 70f, card.y, 58f, card.height), tag, monoFont, 11, Muted, TextAnchor.MiddleRight);
    }

    private void Showcase(int hero)
    {
        showcase = hero;
        showcaseSince = Time.unscaledTime;
        PlayerPrefs.SetInt("overdrive.showcase", hero);
    }

    /// <summary>Head and shoulders cut out of an agent's big picture.</summary>
    private void DrawHead(int hero, Rect rect, float alpha)
    {
        if (agentArt[hero] == null)
            return;

        // As wide a cut as the target needs, so nothing is stretched.
        const float height = 0.368f;
        float width = height * 1.25f * rect.width / rect.height;
        Color previous = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.DrawTextureWithTexCoords(Map(rect), agentArt[hero], new Rect(0.5f - width * 0.5f, 0.54f, width, height));
        GUI.color = previous;
    }

    // ------------------------------------------------------------------ play tab

    private void DrawModes(bool busy, bool clickable)
    {
        Text(new Rect(38f, 400f, 460f, 60f), "MULTIPLAYER", displayFont, 40, Color.white, TextAnchor.LowerLeft);
        Spaced(42f, 468f, "0" + ModeNames.Length + " MODES", 12, 3f, Red);
        DrawRankedToggle(clickable && !busy);

        for (int i = 0; i < GameMaps.Names.Length && i < ModeNames.Length; i++)
        {
            bool picked = GameMaps.Selected == i;
            Rect card = new Rect(40f, 494f + i * 88f, 390f, 78f);

            if (Click(card, clickable && !busy, out bool hover) && !picked)
                GameMaps.Selected = i;

            if (hover && !picked)
                card.x += 6f;

            Fill(card, picked ? Red : hover ? new Color(0.13f, 0.09f, 0.1f, 0.94f) : Panel);
            if (picked)
            {
                Fill(new Rect(card.x, card.y, 8f, card.height), new Color(0.65f, 0.1f, 0.13f));
                Draw(new Rect(card.x + 130f, card.y - 40f, 320f, 160f), glowTexture, new Color(1f, 0.6f, 0.5f, 0.25f));
            }
            else
            {
                Outline(card, new Color(1f, 1f, 1f, hover ? 0.32f : 0.1f));
            }

            Color sub = picked ? new Color(1f, 1f, 1f, 0.85f) : Muted;
            Spaced(card.x + 20f, card.y + 32f, "0" + (i + 1), 11, 0f, sub);
            Text(new Rect(card.x + 54f, card.y + 14f, 260f, 28f), ModeNames[i], displayFont, 19, Color.white, TextAnchor.MiddleLeft);
            Text(new Rect(card.x + 54f, card.y + 45f, 260f, 20f), "Map: " + GameMaps.Names[i], textFont, 13, sub, TextAnchor.MiddleLeft);
            Text(new Rect(card.xMax - 90f, card.y, 70f, card.height), ModeSizes[i], monoFont, 15, Color.white, TextAnchor.MiddleRight);
        }
    }

    private void DrawAbilities(HeroDefinition hero, float top, float step)
    {
        const float x = 1170f;
        const float width = 390f;

        Spaced(x, top - 26f, "ABILITIES", 12, 3f, Red);
        for (int slot = 0; slot <= HeroKit.UltimateSlot; slot++)
        {
            AbilityDefinition ability = hero.GetSlot(slot);
            bool ultimate = slot == HeroKit.UltimateSlot;
            Rect card = new Rect(x, top + slot * step, width, 78f);
            Fill(card, Panel);
            Outline(card, Line);

            Rect key = new Rect(card.x + 12f, card.y + 18f, 42f, 42f);
            Fill(key, ultimate ? Red : new Color(1f, 1f, 1f, 0.06f));
            Outline(key, ultimate ? Red : new Color(1f, 0.27f, 0.29f, 0.65f));
            Text(key, HeroKit.SlotKeys[slot], monoFont, 18, ultimate ? Color.white : Red, TextAnchor.MiddleCenter);

            Text(new Rect(card.x + 68f, card.y + 10f, width - 80f, 22f), ability.DisplayName, displayFont, 14, Color.white, TextAnchor.MiddleLeft);
            Text(new Rect(card.x + 68f, card.y + 35f, width - 80f, 40f), ability.Description, textFont, 12, Soft, TextAnchor.UpperLeft);
        }
    }

    /// <summary>One slot per player of the match.</summary>
    private void DrawSquad()
    {
        const float x = 1170f;
        const float width = 390f;
        int size = Mathf.Clamp(PlayersPerMatch, 1, 12);
        int joined = session != null ? Mathf.Clamp(session.PlayerCount, 1, size) : 1;

        Spaced(x, 520f, "LOBBY", 12, 3f, Red);
        Text(new Rect(x + width - 100f, 516f, 100f, 22f), joined + " / " + size, monoFont, 12, Muted, TextAnchor.MiddleRight);

        for (int i = 0; i < size; i++)
        {
            Rect slot = new Rect(x + (i % 6) * 66f, 544f + (i / 6) * 58f, 60f, 52f);
            if (i < joined)
            {
                Fill(slot, new Color(0.34f, 0.07f, 0.1f, 0.92f));
                Outline(slot, Red);
                string initial = i == 0 && PlayerName.Local.Length > 0 ? PlayerName.Local.Substring(0, 1).ToUpperInvariant() : "P";
                Text(slot, initial, displayFont, 20, Color.white, TextAnchor.MiddleCenter);
            }
            else
            {
                Fill(slot, new Color(0.05f, 0.04f, 0.05f, 0.6f));
                Outline(slot, new Color(1f, 1f, 1f, 0.14f));
                Text(slot, "+", textFont, 20, Muted, TextAnchor.MiddleCenter);
            }
        }
    }

    private void DrawPlay(bool busy, bool clickable)
    {
        const float x = 1170f;
        const float width = 390f;
        int map = Mathf.Clamp(GameMaps.Selected, 0, ModeNames.Length - 1);
        bool ranked = Ranked;
        string playlist = ModeSizes[map].ToUpperInvariant() + " / " + ModeNames[map];

        Text(new Rect(x, 690f, width, 16f), ranked ? "RANKED PLAYLIST" : "UNRANKED PLAYLIST", monoFont, 11, ranked ? Gold : Muted, TextAnchor.MiddleRight);
        Text(new Rect(x - 40f, 708f, width + 40f, 36f), playlist, condensedFont, 32, Color.white, TextAnchor.MiddleRight);

        string status = message;
        if (state == MatchmakingState.WaitingForPlayers && session != null)
            status = "Waiting for players" + (session.IsHost ? " - you are the host" : string.Empty);
        if (!string.IsNullOrEmpty(status))
            Text(new Rect(x - 20f, 850f, width + 20f, 48f), status, textFont, 12, Color.white, TextAnchor.UpperLeft);

        // Not full yet: the host can start with whoever is there (at least two).
        NetworkManager network = NetworkManager.Singleton;
        // Ranked always waits for a full lobby.
        bool canStart = !ranked && state == MatchmakingState.WaitingForPlayers && network != null && network.IsListening
            && network.IsHost && network.ConnectedClientsIds.Count >= 2;

        Rect button = new Rect(x, 754f, canStart ? width - 142f : width, 90f);
        bool usable = clickable && state != MatchmakingState.StartingMatch;
        if (Click(button, usable, out bool hover))
        {
            if (busy)
                CancelSearchOrLeave();
            else
                StartSearch();
        }

        Color back = busy ? new Color(0.24f, 0.2f, 0.23f) : Red;
        if (hover)
            back = Color.Lerp(back, Color.white, 0.12f);

        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.4f);
        Draw(new Rect(button.x - 60f, button.y - 50f, button.width + 120f, button.height + 100f), glowTexture,
            new Color(1f, 0.2f, 0.25f, busy ? 0.12f : 0.18f + 0.16f * pulse));
        Fill(button, back);

        // A light sweeping over the button.
        float sweep = Mathf.Repeat(Time.unscaledTime * 0.45f, 2.2f);
        if (sweep < 1f)
            Fill(new Rect(button.x + sweep * (button.width - 46f), button.y, 46f, button.height), new Color(1f, 1f, 1f, 0.09f));

        string small = state == MatchmakingState.Idle || state == MatchmakingState.Error ? (ranked ? "RANKED / " : "QUICK PLAY / ") + ModeSizes[map].ToUpperInvariant()
            : state == MatchmakingState.StartingMatch ? "STARTING" : "SEARCHING" + new string('.', 1 + (int)(Time.unscaledTime * 2f) % 3);
        string big = state == MatchmakingState.StartingMatch ? "LOADING" : busy ? "CANCEL" : "FIND MATCH";
        Spaced(button.x + 24f, button.y + 18f, small, 11, 2f, new Color(1f, 1f, 1f, 0.85f));
        Text(new Rect(button.x + 22f, button.y + 40f, button.width - 30f, 38f), big, displayFont, canStart ? 22 : 30, Color.white, TextAnchor.MiddleLeft);
        if (!canStart && !busy)
            Text(new Rect(button.xMax - 66f, button.y, 44f, button.height), ">", displayFont, 30, Color.white, TextAnchor.MiddleRight);

        if (canStart)
        {
            Rect start = new Rect(x + width - 132f, 754f, 132f, 90f);
            if (Click(start, clickable, out bool hoverStart))
                BeginMatch();

            Fill(start, hoverStart ? Color.Lerp(Red, Color.white, 0.12f) : Red);
            Text(start, "START NOW", displayFont, 14, Color.white, TextAnchor.MiddleCenter);
        }
    }

    // ------------------------------------------------------------------ drawing helpers
    // All rects are on the virtual screen; Map turns them into window pixels.

    private Rect Map(Rect rect)
    {
        return new Rect(uiOffset.x + rect.x * uiScale, uiOffset.y + rect.y * uiScale, rect.width * uiScale, rect.height * uiScale);
    }

    /// <summary>An invisible button; the caller draws the looks on top.</summary>
    private bool Click(Rect rect, bool usable, out bool hover)
    {
        Rect area = Map(rect);
        hover = usable && area.Contains(Event.current.mousePosition);
        return usable && GUI.Button(area, GUIContent.none, GUIStyle.none);
    }

    private static void Raw(Rect pixels, Texture texture, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(pixels, texture);
        GUI.color = previous;
    }

    private void Draw(Rect rect, Texture texture, Color color) => Raw(Map(rect), texture, color);

    private void Fill(Rect rect, Color color) => Raw(Map(rect), Texture2D.whiteTexture, color);

    private void Outline(Rect rect, Color color)
    {
        Fill(new Rect(rect.x, rect.y, rect.width, 1f), color);
        Fill(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), color);
        Fill(new Rect(rect.x, rect.y, 1f, rect.height), color);
        Fill(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), color);
    }

    /// <summary>Small spaced-out label in the monospace font (every letter placed by hand).</summary>
    private void Spaced(float x, float y, string text, int size, float spacing, Color color)
    {
        float advance = size * 0.6f + spacing;
        for (int i = 0; i < text.Length; i++)
            Text(new Rect(x + i * advance, y, size, size + 4f), text.Substring(i, 1), monoFont, size, color, TextAnchor.MiddleLeft);
    }

    private void Text(Rect rect, string text, Font font, int size, Color color, TextAnchor anchor)
    {
        int pixels = Mathf.Max(1, Mathf.RoundToInt(size * uiScale));
        int fontIndex = font == displayFont ? 0 : font == condensedFont ? 1 : font == textFont ? 2 : 3;
        long key = ((long)pixels << 8) | ((long)fontIndex << 4) | (long)anchor;
        if (!lobbyStyles.TryGetValue(key, out GUIStyle style))
        {
            style = new GUIStyle(GUI.skin.label)
            {
                font = font,
                fontSize = pixels,
                fontStyle = font != null ? FontStyle.Normal : FontStyle.Bold,
                alignment = anchor,
                wordWrap = anchor == TextAnchor.UpperLeft,
                clipping = TextClipping.Overflow,
                padding = new RectOffset(0, 0, 0, 0)
            };
            style.normal.textColor = Color.white;
            style.hover.textColor = Color.white;
            lobbyStyles[key] = style;
        }

        Color previous = GUI.contentColor;
        GUI.contentColor = color;
        GUI.Label(Map(rect), text, style);
        GUI.contentColor = previous;
    }

    // ------------------------------------------------------------------ art

    private void EnsureLobbyArt()
    {
        if (glowTexture != null)
            return;

        displayFont = Resources.Load<Font>("Lobby/Fonts/ODDisplay");
        condensedFont = Resources.Load<Font>("Lobby/Fonts/ODCondensed");
        textFont = Resources.Load<Font>("Lobby/Fonts/ODText");
        monoFont = Resources.Load<Font>("Lobby/Fonts/ODMono");
        backgroundArt = Resources.Load<Texture2D>("Lobby/Background");

        agentArt = new Texture2D[HeroCatalog.Count];
        for (int i = 0; i < agentArt.Length; i++)
            agentArt[i] = Resources.Load<Texture2D>("Lobby/Agents/" + HeroCatalog.Get(i).ResourceFolder);

        lobbyField = new GUIStyle(GUI.skin.label)
        {
            font = textFont,
            alignment = TextAnchor.MiddleLeft,
            fontStyle = FontStyle.Normal
        };
        lobbyField.normal.textColor = Color.white;
        lobbyField.hover.textColor = Color.white;

        // Soft round glow.
        glowTexture = Generate(128, 128, (u, v) =>
        {
            float distance = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
            float alpha = Mathf.Clamp01(1f - distance);
            return new Color(1f, 1f, 1f, alpha * alpha);
        });

        // Transparent at the top, solid at the bottom.
        fadeTexture = Generate(4, 128, (u, v) => new Color(1f, 1f, 1f, Mathf.Clamp01(v * 1.25f)));
    }

    private static Texture2D Generate(int width, int height, System.Func<float, float, Color> pixel)
    {
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        Color[] pixels = new Color[width * height];

        // Texture rows run bottom up, the functions think top down.
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
                pixels[(height - 1 - row) * width + column] = pixel((column + 0.5f) / width, (row + 0.5f) / height);
        }

        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }
}
