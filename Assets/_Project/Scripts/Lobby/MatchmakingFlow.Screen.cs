using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Looks of the lobby: mode list on the left, the showcased agent in the middle, squad and FIND
/// MATCH on the right. Drawn on a virtual 1600 x 900 screen. Optional art:
/// Resources/Heroes/Name/Splash replaces the drawn silhouette.
/// </summary>
public sealed partial class MatchmakingFlow
{
    private const float ScreenWidth = 1600f;
    private const float ScreenHeight = 900f;

    private static readonly Color Red = new Color(1f, 0.27f, 0.29f);
    private static readonly Color Ink = new Color(0.075f, 0.07f, 0.078f);
    private static readonly Color Muted = new Color(1f, 1f, 1f, 0.5f);

    // Card order: 1v1, 3v3, 6v6. The index is the map id (see GameMaps).
    private static readonly string[] ModeNames = { "DUEL", "ARENA", "GRAND WAR" };
    private static readonly string[] ModeSizes = { "1v1", "3v3", "6v6" };

    private readonly Dictionary<int, GUIStyle> lobbyStyles = new Dictionary<int, GUIStyle>();
    private GUIStyle lobbyField;
    private Texture2D glowTexture;
    private Texture2D fadeTexture;
    private Texture2D figureTexture;
    private Texture2D visorTexture;
    private int showcase = -1;

    private void DrawLobby()
    {
        EnsureLobbyArt();

        if (showcase < 0)
            showcase = Mathf.Clamp(PlayerPrefs.GetInt("overdrive.showcase", 0), 0, HeroCatalog.Count - 1);

        HeroDefinition hero = HeroCatalog.Get(showcase);

        // Background over the whole window, whatever its shape.
        Rect full = new Rect(0f, 0f, Screen.width, Screen.height);
        Paint(full, Texture2D.whiteTexture, Ink);
        Paint(new Rect(0f, Screen.height * 0.25f, Screen.width, Screen.height * 0.75f), fadeTexture,
            new Color(0.5f, 0.07f, 0.09f, 0.6f));
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 1.3f);
        Paint(new Rect(Screen.width * 0.17f, Screen.height * 0.1f, Screen.width * 0.66f, Screen.height * 1.1f), glowTexture,
            new Color(0.75f, 0.08f, 0.1f, 0.3f + 0.08f * pulse));

        float scale = Mathf.Max(0.3f, Mathf.Min(Screen.width / ScreenWidth, Screen.height / ScreenHeight));
        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(
            new Vector3((Screen.width - ScreenWidth * scale) * 0.5f, (Screen.height - ScreenHeight * scale) * 0.5f, 0f),
            Quaternion.identity, new Vector3(scale, scale, 1f));

        bool busy = state == MatchmakingState.Connecting
            || state == MatchmakingState.Searching
            || state == MatchmakingState.WaitingForPlayers
            || state == MatchmakingState.StartingMatch;

        // While the ESC panel is open the screen stays visible but takes no clicks.
        bool clickable = !SettingsMenu.IsOpen;

        DrawShowcase(hero, busy, clickable);
        DrawTopBar(busy, clickable);
        DrawModes(busy, clickable);
        DrawSidePanel(hero);
        DrawPlay(busy, clickable);

        GUI.matrix = previousMatrix;
        GUI.enabled = true;
    }

    // ------------------------------------------------------------------ parts

    private void DrawTopBar(bool busy, bool clickable)
    {
        Paint(new Rect(40f, 40f, 42f, 42f), Texture2D.whiteTexture, Red);
        Text(new Rect(40f, 40f, 42f, 42f), "O", 26, Color.white, TextAnchor.MiddleCenter);
        Text(new Rect(96f, 40f, 300f, 42f), "PROJECT OVERDRIVE", 18, Color.white, TextAnchor.MiddleLeft);

        Text(new Rect(420f, 40f, 90f, 42f), "PLAY", 15, Red, TextAnchor.MiddleCenter);
        Paint(new Rect(445f, 80f, 40f, 2f), Texture2D.whiteTexture, Red);

        if (Click(new Rect(520f, 40f, 130f, 42f), clickable, out bool hoverSettings))
            SettingsMenu.Open();
        Text(new Rect(520f, 40f, 130f, 42f), "SETTINGS", 15, hoverSettings ? Color.white : Muted, TextAnchor.MiddleCenter);

        Text(new Rect(1190f, 40f, 110f, 42f), "NAME", 13, Red, TextAnchor.MiddleRight);
        Rect field = new Rect(1314f, 44f, 246f, 34f);
        Paint(field, Texture2D.whiteTexture, new Color(1f, 1f, 1f, 0.07f));
        GUI.enabled = clickable && !busy;
        PlayerName.Local = GUI.TextField(field, PlayerName.Local, PlayerName.MaxLength, lobbyField);
        GUI.enabled = true;

        Paint(new Rect(40f, 98f, 1520f, 1f), Texture2D.whiteTexture, new Color(1f, 1f, 1f, 0.12f));
    }

    private void DrawModes(bool busy, bool clickable)
    {
        Text(new Rect(40f, 392f, 420f, 56f), "MULTIPLAYER", 44, Color.white, TextAnchor.LowerLeft);
        Text(new Rect(300f, 450f, 110f, 22f), "0" + ModeNames.Length + " MODES", 13, Red, TextAnchor.MiddleRight);

        for (int i = 0; i < GameMaps.Names.Length && i < ModeNames.Length; i++)
        {
            bool picked = GameMaps.Selected == i;
            Rect card = new Rect(40f, 480f + i * 82f, 370f, 72f);

            if (Click(card, clickable && !busy, out bool hover) && !picked)
                GameMaps.Selected = i;

            if (hover && !picked)
                card.x += 6f;

            Color back = picked ? Red : new Color(0.05f, 0.05f, 0.06f, hover ? 0.95f : 0.75f);
            Paint(card, Texture2D.whiteTexture, back);
            Outline(card, new Color(1f, 1f, 1f, picked ? 0f : hover ? 0.35f : 0.1f));

            Text(new Rect(card.x + 12f, card.y, 30f, card.height), "0" + (i + 1), 12, picked ? Color.white : Muted, TextAnchor.MiddleLeft);
            Text(new Rect(card.x + 48f, card.y + 14f, 240f, 24f), ModeNames[i], 19, Color.white, TextAnchor.MiddleLeft);
            Text(new Rect(card.x + 48f, card.y + 42f, 240f, 18f), "Map: " + GameMaps.Names[i], 13,
                picked ? Color.white : Muted, TextAnchor.MiddleLeft);
            Text(new Rect(card.xMax - 80f, card.y, 64f, card.height), ModeSizes[i], 15, Color.white, TextAnchor.MiddleRight);
        }
    }

    private void DrawShowcase(HeroDefinition hero, bool busy, bool clickable)
    {
        // Huge name behind the agent.
        Text(new Rect(0f, 150f, ScreenWidth, 320f), hero.Name, 250, new Color(1f, 1f, 1f, 0.045f), TextAnchor.MiddleCenter);

        Rect figure = new Rect(500f, 150f, 600f, 750f);
        Texture2D splash = Resources.Load<Texture2D>("Heroes/" + hero.ResourceFolder + "/Splash");
        if (splash != null)
        {
            GUI.DrawTexture(figure, splash, ScaleMode.ScaleToFit);
        }
        else
        {
            Paint(figure, figureTexture, Color.white);
            Color accent = hero.AccentColor;
            Paint(new Rect(figure.x + 130f, figure.y + 130f, 340f, 190f), glowTexture, new Color(accent.r, accent.g, accent.b, 0.35f));
            Paint(figure, visorTexture, accent);
        }

        // Fade the feet into the floor, name plate on top.
        Paint(new Rect(440f, 640f, 720f, 260f), fadeTexture, new Color(0.08f, 0.03f, 0.04f, 0.95f));

        Paint(new Rect(590f, 776f, 420f, 2f), Texture2D.whiteTexture, Red);
        Text(new Rect(590f, 788f, 280f, 20f), "AGENT  -  " + hero.Role, 12, Muted, TextAnchor.MiddleLeft);
        Text(new Rect(590f, 808f, 280f, 40f), hero.Name, 32, Color.white, TextAnchor.MiddleLeft);

        Rect change = new Rect(880f, 798f, 130f, 42f);
        if (Click(change, clickable, out bool hover))
        {
            showcase = (showcase + 1) % HeroCatalog.Count;
            PlayerPrefs.SetInt("overdrive.showcase", showcase);
        }

        Outline(change, new Color(1f, 1f, 1f, hover ? 0.8f : 0.2f));
        Text(change, "CHANGE  >", 13, Color.white, TextAnchor.MiddleCenter);
    }

    private void DrawSidePanel(HeroDefinition hero)
    {
        const float x = 1180f;
        const float width = 380f;

        Text(new Rect(x, 128f, width, 22f), "ABILITIES", 14, Red, TextAnchor.MiddleLeft);
        for (int slot = 0; slot <= HeroKit.UltimateSlot; slot++)
        {
            AbilityDefinition ability = hero.GetSlot(slot);
            Rect card = new Rect(x, 158f + slot * 84f, width, 76f);
            Paint(card, Texture2D.whiteTexture, new Color(0.05f, 0.05f, 0.06f, 0.75f));
            Outline(card, new Color(1f, 1f, 1f, 0.1f));
            Text(new Rect(card.x + 14f, card.y + 10f, 280f, 22f), ability.DisplayName, 16, Color.white, TextAnchor.MiddleLeft);
            Text(new Rect(card.xMax - 44f, card.y + 10f, 30f, 22f), HeroKit.SlotKeys[slot], 15, Red, TextAnchor.MiddleRight);
            Text(new Rect(card.x + 14f, card.y + 36f, width - 28f, 36f), ability.Description, 12, Muted, TextAnchor.UpperLeft);
        }

        // Squad: one slot per player of the match.
        int size = Mathf.Clamp(PlayersPerMatch, 1, 12);
        int joined = session != null ? Mathf.Clamp(session.PlayerCount, 1, size) : 1;
        Text(new Rect(x, 510f, 200f, 22f), "LOBBY", 14, Red, TextAnchor.MiddleLeft);
        Text(new Rect(x + width - 100f, 510f, 100f, 22f), joined + " / " + size, 13, Muted, TextAnchor.MiddleRight);

        for (int i = 0; i < size; i++)
        {
            Rect slot = new Rect(x + (i % 6) * 64f, 540f + (i / 6) * 64f, 56f, 56f);
            if (i < joined)
            {
                Paint(slot, Texture2D.whiteTexture, new Color(0.3f, 0.07f, 0.09f, 0.9f));
                Outline(slot, Red);
                string initial = i == 0 && PlayerName.Local.Length > 0 ? PlayerName.Local.Substring(0, 1).ToUpperInvariant() : "P";
                Text(slot, initial, 22, Color.white, TextAnchor.MiddleCenter);
            }
            else
            {
                Outline(slot, new Color(1f, 1f, 1f, 0.16f));
                Text(slot, "+", 20, Muted, TextAnchor.MiddleCenter);
            }
        }
    }

    private void DrawPlay(bool busy, bool clickable)
    {
        const float x = 1180f;
        const float width = 380f;
        int map = Mathf.Clamp(GameMaps.Selected, 0, ModeNames.Length - 1);
        string playlist = ModeSizes[map].ToUpperInvariant() + "  -  " + ModeNames[map];

        Text(new Rect(x, 676f, width, 18f), "PLAYLIST", 11, Muted, TextAnchor.MiddleRight);
        Text(new Rect(x - 60f, 696f, width + 60f, 34f), playlist, 24, Color.white, TextAnchor.MiddleRight);

        string status = message;
        if (state == MatchmakingState.WaitingForPlayers && session != null)
            status = "Waiting for players" + (session.IsHost ? " - you are the host" : string.Empty);
        if (!string.IsNullOrEmpty(status))
            Text(new Rect(x - 40f, 842f, width + 40f, 56f), status, 13, Color.white, TextAnchor.UpperLeft);

        // Not full yet: the host can start with whoever is there (at least two).
        NetworkManager network = NetworkManager.Singleton;
        bool canStart = state == MatchmakingState.WaitingForPlayers && network != null && network.IsListening
            && network.IsHost && network.ConnectedClientsIds.Count >= 2;

        Rect button = new Rect(x, 746f, canStart ? width - 140f : width, 86f);
        bool usable = clickable && state != MatchmakingState.StartingMatch;
        if (Click(button, usable, out bool hover))
        {
            if (busy)
                CancelSearchOrLeave();
            else
                StartSearch();
        }

        Color back = busy ? new Color(0.25f, 0.22f, 0.24f) : Red;
        if (hover)
            back = Color.Lerp(back, Color.white, 0.14f);

        Paint(button, Texture2D.whiteTexture, back);
        string small = state == MatchmakingState.Idle || state == MatchmakingState.Error ? playlist
            : state == MatchmakingState.StartingMatch ? "STARTING" : "SEARCHING";
        string big = state == MatchmakingState.StartingMatch ? "LOADING..." : busy ? "CANCEL" : "FIND MATCH";
        Text(new Rect(button.x + 22f, button.y + 14f, button.width - 30f, 18f), small, 11, Color.white, TextAnchor.MiddleLeft);
        Text(new Rect(button.x + 22f, button.y + 38f, button.width - 30f, 36f), big, 28, Color.white, TextAnchor.MiddleLeft);

        if (canStart)
        {
            Rect start = new Rect(x + width - 130f, 746f, 130f, 86f);
            if (Click(start, clickable, out bool hoverStart))
                BeginMatch();

            Paint(start, Texture2D.whiteTexture, hoverStart ? Color.Lerp(Red, Color.white, 0.14f) : Red);
            Text(start, "START NOW", 15, Color.white, TextAnchor.MiddleCenter);
        }
    }

    // ------------------------------------------------------------------ drawing helpers

    /// <summary>An invisible button; the caller draws the looks on top.</summary>
    private static bool Click(Rect rect, bool usable, out bool hover)
    {
        hover = usable && rect.Contains(Event.current.mousePosition);
        return usable && GUI.Button(rect, GUIContent.none, GUIStyle.none);
    }

    private static void Paint(Rect rect, Texture texture, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, texture);
        GUI.color = previous;
    }

    private static void Outline(Rect rect, Color color)
    {
        Paint(new Rect(rect.x, rect.y, rect.width, 1f), Texture2D.whiteTexture, color);
        Paint(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), Texture2D.whiteTexture, color);
        Paint(new Rect(rect.x, rect.y, 1f, rect.height), Texture2D.whiteTexture, color);
        Paint(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), Texture2D.whiteTexture, color);
    }

    private void Text(Rect rect, string text, int size, Color color, TextAnchor anchor)
    {
        int key = size * 16 + (int)anchor;
        if (!lobbyStyles.TryGetValue(key, out GUIStyle style))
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
            lobbyStyles[key] = style;
        }

        Color previous = GUI.contentColor;
        GUI.contentColor = color;
        GUI.Label(rect, text, style);
        GUI.contentColor = previous;
    }

    // ------------------------------------------------------------------ generated art

    private void EnsureLobbyArt()
    {
        if (lobbyField == null)
        {
            lobbyField = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(12, 8, 0, 0)
            };
        }

        if (glowTexture != null)
            return;

        // Soft round glow.
        glowTexture = Generate(128, 128, (u, v) =>
        {
            float distance = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
            float alpha = Mathf.Clamp01(1f - distance);
            return new Color(1f, 1f, 1f, alpha * alpha);
        });

        // Transparent at the top, solid at the bottom.
        fadeTexture = Generate(4, 128, (u, v) => new Color(1f, 1f, 1f, Mathf.Clamp01(v * 1.15f)));

        // A masked agent: head, neck, shoulders, chest. u/v run from the top left.
        figureTexture = Generate(320, 400, (u, v) =>
        {
            float x = (u - 0.5f) * 600f;
            float y = v * 750f;
            if (!InFigure(x, y))
                return new Color(0f, 0f, 0f, 0f);

            // Red rim light on the outline, a little lighter on the left side.
            bool rim = !InFigure(x - 7f, y) || !InFigure(x + 7f, y) || !InFigure(x, y - 7f);
            if (rim)
                return x < 0f ? new Color(0.62f, 0.14f, 0.16f, 1f) : new Color(0.38f, 0.09f, 0.11f, 1f);

            float shade = 0.105f - x * 0.00009f - y * 0.00006f;
            bool vest = y > 420f && Mathf.Abs(x) < 120f && (int)(y / 62f) % 2 == 0;
            if (vest)
                shade += 0.018f;

            return new Color(shade, shade, shade * 1.1f, 1f);
        });

        visorTexture = Generate(320, 400, (u, v) =>
        {
            float x = (u - 0.5f) * 600f;
            float y = v * 750f;
            bool visor = Mathf.Abs(y - 212f + x * x * 0.0018f) < 13f && Mathf.Abs(x) < 72f;
            return new Color(1f, 1f, 1f, visor ? 0.95f : 0f);
        });
    }

    private static bool InFigure(float x, float y)
    {
        float side = Mathf.Abs(x);
        bool head = (x * x) / (96f * 96f) + ((y - 205f) * (y - 205f)) / (125f * 125f) <= 1f;
        bool neck = side < 58f && y > 260f && y < 390f;
        bool shoulders = y >= 340f && (side * side) / (245f * 245f) + ((y - 495f) * (y - 495f)) / (155f * 155f) <= 1f;
        bool body = y >= 490f && side < 245f - (y - 490f) * 0.22f;
        return head || neck || shoulders || body;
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
