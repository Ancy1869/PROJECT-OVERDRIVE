using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The screen after the last round: victory or defeat, the MVP large and the numbers of both
/// teams. Local UI only; the MatchManager adds it to itself.
/// </summary>
public sealed class MatchEndScreen : MonoBehaviour
{
    private const float Width = 1600f;
    private const float Height = 900f;

    private static readonly Color Red = new Color(1f, 0.27f, 0.29f);
    private static readonly Color Gold = Red;
    private static readonly Color Faded = new Color(1f, 1f, 1f, 0.52f);

    private readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();
    private float openedAt = -1f;

    public static bool IsVisible
    {
        get
        {
            MatchManager match = MatchManager.Instance;
            return match != null && match.IsSpawned && match.Phase == MatchPhase.MatchEnd;
        }
    }

    private void Update()
    {
        if (!IsVisible)
        {
            openedAt = -1f;
            return;
        }

        if (openedAt < 0f)
        {
            openedAt = Time.unscaledTime;
            GameMenus.Close();
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnGUI()
    {
        if (!IsVisible || openedAt < 0f)
            return;

        MatchManager match = MatchManager.Instance;
        float scale = Mathf.Max(0.3f, Mathf.Min(Screen.width / Width, Screen.height / Height));

        Matrix4x4 previousMatrix = GUI.matrix;
        int previousDepth = GUI.depth;
        GUI.depth = -900; // the settings menu stays on top

        GUI.matrix = Matrix4x4.identity;
        float fadeIn = Mathf.Clamp01((Time.unscaledTime - openedAt) / 0.6f);
        Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.018f, 0.012f, 0.02f, 0.985f * fadeIn));

        GUI.matrix = Matrix4x4.TRS(
            new Vector3((Screen.width - Width * scale) * 0.5f, (Screen.height - Height * scale) * 0.5f, 0f),
            Quaternion.identity, new Vector3(scale, scale, 1f));

        int own = Mathf.Clamp(MatchManager.LocalTeam, 0, 1);
        int winner = match.Score(0) >= match.Score(1) ? 0 : 1;
        bool won = own == winner;

        Label(new Rect(0f, 10f, Width, 24f), "PROJECT OVERDRIVE  //  MATCH COMPLETE", 13, Faded, TextAnchor.MiddleCenter);
        Label(new Rect(0f, 30f, Width, 78f), won ? "VICTORY" : "DEFEAT", 68,
            won ? new Color(1f, 0.42f, 0.44f) : new Color(0.72f, 0.25f, 0.28f), TextAnchor.MiddleCenter);
        Fill(new Rect(70f, 110f, Width - 140f, 2f), new Color(Red.r, Red.g, Red.b, 0.8f));
        Label(new Rect(0f, 112f, Width / 2f - 50f, 44f), MatchManager.GetTeamName(0) + "   " + match.Score(0), 32,
            MatchManager.GetTeamColor(0), TextAnchor.MiddleRight);
        Label(new Rect(Width / 2f - 50f, 112f, 100f, 44f), ":", 32, Color.white, TextAnchor.MiddleCenter);
        Label(new Rect(Width / 2f + 50f, 112f, Width / 2f - 50f, 44f), match.Score(1) + "   " + MatchManager.GetTeamName(1), 32,
            MatchManager.GetTeamColor(1), TextAnchor.MiddleLeft);

        IReadOnlyList<ScoreBoard.Row> rows = ScoreBoard.Rows;
        int best = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (best < 0 || rows[i].Score > rows[best].Score)
                best = i;
        }

        if (best >= 0)
            DrawMvp(rows[best]);

        float y = 190f;
        y = DrawTeam(rows, winner, y, best);
        DrawTeam(rows, 1 - winner, y + 24f, best);

        Label(new Rect(0f, 795f, Width, 28f),
            "NEXT MATCH IN " + Mathf.CeilToInt(match.PhaseSecondsLeft), 20, Faded, TextAnchor.MiddleCenter);

        Rect leave = new Rect(Width / 2f - 130f, 832f, 260f, 48f);
        bool hover = leave.Contains(Event.current.mousePosition);
        Fill(leave, hover ? new Color(1f, 0.38f, 0.42f) : new Color(0.78f, 0.12f, 0.17f));
        Frame(leave, new Color(Red.r, Red.g, Red.b, 0.9f), 1f);
        Label(leave, "LEAVE MATCH", 20, Color.white, TextAnchor.MiddleCenter);
        if (GUI.Button(leave, GUIContent.none, GUIStyle.none))
            MatchmakingFlow.LeaveMatch();

        GUI.matrix = previousMatrix;
        GUI.depth = previousDepth;
    }

    private void DrawMvp(ScoreBoard.Row row)
    {
        HeroDefinition hero = HeroCatalog.Get(row.Hero);
        Color accent = hero.AccentColor;
        Rect card = new Rect(70f, 190f, 440f, 580f);

        Fill(card, new Color(0.045f, 0.028f, 0.035f, 1f));
        Fill(new Rect(card.x, card.y, card.width, 5f), Red);
        Frame(card, new Color(Red.r, Red.g, Red.b, 0.72f), 2f);
        Label(new Rect(card.x, card.y + 14f, card.width, 40f), "// MATCH MVP", 27, Red, TextAnchor.MiddleCenter);

        Rect art = new Rect(card.x + 40f, card.y + 66f, card.width - 80f, 270f);
        Fill(art, new Color(Red.r, Red.g, Red.b, 0.12f));
        Texture2D splash = Resources.Load<Texture2D>("Heroes/" + hero.ResourceFolder + "/Splash");
        if (splash != null)
            GUI.DrawTexture(art, splash, ScaleMode.ScaleToFit);
        else
            Label(art, hero.Name.Substring(0, 1), 200, accent, TextAnchor.MiddleCenter);

        Label(new Rect(card.x, card.y + 346f, card.width, 44f), ScoreBoard.NameOf(row.Id), 34,
            Color.white, TextAnchor.MiddleCenter);
        Label(new Rect(card.x, card.y + 390f, card.width, 28f), hero.Name, 20, accent, TextAnchor.MiddleCenter);

        Stat(card.x + 20f, card.y + 440f, "KILLS", row.Kills);
        Stat(card.x + 153f, card.y + 440f, "DEATHS", row.Deaths);
        Stat(card.x + 286f, card.y + 440f, "DAMAGE", row.Damage);
        Stat(card.x + 86f, card.y + 510f, "FIRST BLOODS", row.FirstBloods);
        Stat(card.x + 219f, card.y + 510f, "BEST STREAK", row.BestStreak);
    }

    private void Stat(float x, float y, string title, int value)
    {
        Label(new Rect(x, y, 134f, 34f), value.ToString(), 30, Color.white, TextAnchor.MiddleCenter);
        Label(new Rect(x, y + 34f, 134f, 20f), title, 12, Faded, TextAnchor.MiddleCenter);
    }

    private float DrawTeam(IReadOnlyList<ScoreBoard.Row> rows, int team, float y, int mvp)
    {
        const float x = 560f;
        const float width = 970f;
        Color color = MatchManager.GetTeamColor(team);

        Fill(new Rect(x, y, width, 3f), Red);
        Label(new Rect(x + 16f, y + 8f, 220f, 26f), MatchManager.GetTeamName(team), 18, color, TextAnchor.MiddleLeft);
        Columns(x, y + 8f, 13, Faded, "AGENT", "K", "D", "DAMAGE", "1ST", "STREAK");
        y += 40f;

        // Best first.
        List<int> order = new List<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Team == team)
                order.Add(i);
        }

        order.Sort((a, b) => rows[b].Score.CompareTo(rows[a].Score));

        // Big teams get flatter rows so both tables fit.
        float height = rows.Count > 8 ? 30f : 40f;

        foreach (int i in order)
        {
            ScoreBoard.Row row = rows[i];
            HeroDefinition hero = HeroCatalog.Get(row.Hero);

            Fill(new Rect(x, y, width, height), new Color(1f, 1f, 1f, i == mvp ? 0.12f : 0.035f));
            Fill(new Rect(x, y, 4f, height), i == mvp ? Red : new Color(1f, 1f, 1f, 0.18f));
            Label(new Rect(x + 16f, y, 260f, height), ScoreBoard.NameOf(row.Id) + (i == mvp ? "   // MVP" : string.Empty), 17,
                i == mvp ? Red : Color.white, TextAnchor.MiddleLeft);
            Columns(x, y + (height - 26f) * 0.5f, 17, Color.white, hero.Name, row.Kills.ToString(), row.Deaths.ToString(),
                row.Damage.ToString(), row.FirstBloods.ToString(), row.BestStreak.ToString());
            y += height + 4f;
        }

        return y;
    }

    private void Columns(float x, float y, int size, Color color, params string[] values)
    {
        float[] left = { 290f, 500f, 580f, 660f, 780f, 870f };
        for (int i = 0; i < values.Length && i < left.Length; i++)
        {
            Label(new Rect(x + left[i], y, i == 0 ? 190f : 80f, 26f), values[i], size, color,
                i == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);
        }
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
                wordWrap = false,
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

    private static void Fill(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private static void Frame(Rect rect, Color color, float thickness)
    {
        Fill(new Rect(rect.x, rect.y, rect.width, thickness), color);
        Fill(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
        Fill(new Rect(rect.x, rect.y, thickness, rect.height), color);
        Fill(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
    }
}
