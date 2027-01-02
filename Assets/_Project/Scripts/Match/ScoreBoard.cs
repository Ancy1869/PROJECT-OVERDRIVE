using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Kill feed (top right) and scoreboard (hold Tab). Only the local picture of what the server sends
/// through LoadoutManager. Also keeps everybody's player name.
/// </summary>
public static class ScoreBoard
{
    private const float FeedSeconds = 6f;
    private const int FeedLines = 5;

    /// <summary>One player's numbers, also read by the end screen.</summary>
    public struct Row
    {
        public ulong Id;
        public int Team;
        public int Hero;
        public int Kills;
        public int Deaths;
        public int Damage;
        public int FirstBloods;
        public int BestStreak;

        /// <summary>What the MVP is picked by.</summary>
        public int Score => Kills * 200 + Damage + FirstBloods * 60 - Deaths * 40;
    }

    private struct FeedEntry
    {
        public string Text;
        public bool Own;
        public float Until;
    }

    private static readonly List<Row> rows = new List<Row>();
    private static readonly List<FeedEntry> feed = new List<FeedEntry>();
    private static readonly Dictionary<ulong, string> names = new Dictionary<ulong, string>();
    private static ulong localId;
    private static GUIStyle feedStyle;
    private static GUIStyle cellStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear()
    {
        rows.Clear();
        feed.Clear();
        names.Clear();
    }

    /// <summary>The player's name, or "PLAYER n" if there is none.</summary>
    public static string NameOf(ulong id)
    {
        return names.TryGetValue(id, out string name) && name.Length > 0 ? name : "PLAYER " + (id + 1);
    }

    public static void SetRows(ulong[] ids, int[] teams, int[] heroes, int[] kills, int[] deaths, string[] playerNames)
    {
        for (int i = 0; i < ids.Length && i < playerNames.Length; i++)
            names[ids[i]] = playerNames[i];

        rows.Clear();
        for (int i = 0; i < ids.Length; i++)
            rows.Add(new Row { Id = ids[i], Team = teams[i], Hero = heroes[i], Kills = kills[i], Deaths = deaths[i] });

        rows.Sort((a, b) => a.Team != b.Team ? a.Team.CompareTo(b.Team) : b.Kills.CompareTo(a.Kills));
    }

    public static IReadOnlyList<Row> Rows => rows;

    public static void SetDetails(ulong[] ids, int[] damage, int[] firstBloods, int[] bestStreaks)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            int index = System.Array.IndexOf(ids, row.Id);
            if (index < 0)
                continue;

            row.Damage = damage[index];
            row.FirstBloods = firstBloods[index];
            row.BestStreak = bestStreaks[index];
            rows[i] = row;
        }
    }

    public static void AddKill(bool hasKiller, ulong killerId, int killerHero, int killerTeam, ulong victimId, int victimHero, int victimTeam)
    {
        string killer = hasKiller ? Label(killerId, killerTeam) : "<color=#c060ff>ZONE</color>";

        feed.Add(new FeedEntry
        {
            Text = killer + "   >   " + Label(victimId, victimTeam),
            Own = (hasKiller && killerId == localId) || victimId == localId,
            Until = Time.time + FeedSeconds
        });

        if (feed.Count > FeedLines)
            feed.RemoveAt(0);
    }

    private static string Label(ulong id, int team)
    {
        string name = id == localId ? "YOU" : NameOf(id);
        if (team < 0)
            return name;

        return "<color=#" + ColorUtility.ToHtmlStringRGB(MatchManager.GetTeamColor(team)) + ">" + name + "</color>";
    }

    /// <summary>Called from OnGUI of the LoadoutManager.</summary>
    public static void Draw(ulong localClientId)
    {
        localId = localClientId;

        if (feedStyle == null)
        {
            feedStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleRight,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                richText = true,
                padding = new RectOffset(8, 10, 2, 2)
            };
            feedStyle.normal.textColor = new Color(0.94f, 0.93f, 0.94f);
            cellStyle = new GUIStyle(feedStyle) { alignment = TextAnchor.MiddleLeft, fontSize = 14 };
            cellStyle.normal.textColor = new Color(0.92f, 0.91f, 0.92f);
        }

        DrawFeed();

        if (Keyboard.current != null && Keyboard.current.tabKey.isPressed)
            DrawTable();
    }

    private static void DrawFeed()
    {
        float y = 72f;
        Color previous = GUI.color;
        int visible = 0;

        for (int i = 0; i < feed.Count; i++)
        {
            if (Time.time >= feed[i].Until)
                continue;

            Rect line = new Rect(Screen.width - 365f, y, 345f, 27f);
            Color tint = feed[i].Own
                ? new Color(0.30f, 0.035f, 0.055f, 0.94f)
                : new Color(0.025f, 0.025f, 0.035f, 0.78f);

            GUI.color = tint;
            GUI.DrawTexture(line, Texture2D.whiteTexture);
            GUI.color = new Color(1f, 0.16f, 0.22f, feed[i].Own ? 1f : 0.65f);
            GUI.DrawTexture(new Rect(line.x, line.y, 3f, line.height), Texture2D.whiteTexture);
            GUI.color = feed[i].Own ? Color.white : new Color(0.82f, 0.81f, 0.84f, 0.9f);
            GUI.Label(new Rect(line.x + 5f, line.y, line.width - 12f, line.height), feed[i].Text, feedStyle);

            y += 31f;
            visible++;
            if (visible >= FeedLines)
                break;
        }

        GUI.color = previous;
    }

    private static void DrawTable()
    {
        const float width = 620f;
        const float rowHeight = 34f;
        float height = 94f + rows.Count * rowHeight;
        Rect panel = new Rect((Screen.width - width) * 0.5f, Screen.height * 0.16f, width, height);

        Color previous = GUI.color;
        int previousDepth = GUI.depth;
        GUI.depth = -600;

        GUI.color = new Color(0.012f, 0.012f, 0.019f, 0.97f);
        GUI.DrawTexture(panel, Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.13f, 0.2f, 1f);
        GUI.DrawTexture(new Rect(panel.x, panel.y, panel.width, 4f), Texture2D.whiteTexture);
        GUI.color = new Color(1f, 1f, 1f, 0.09f);
        GUI.DrawTexture(new Rect(panel.x + 18f, panel.y + 55f, panel.width - 36f, 1f), Texture2D.whiteTexture);

        GUIStyle heading = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 19,
            fontStyle = FontStyle.Bold
        };
        heading.normal.textColor = Color.white;
        GUI.Label(new Rect(panel.x + 22f, panel.y + 12f, 300f, 32f), "PROJECT OVERDRIVE  //  SCOREBOARD", heading);

        DrawRow(panel.x + 4f, panel.y + 60f, "PLAYER", "AGENT", "K", "D");

        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            float rowY = panel.y + 88f + i * rowHeight;
            GUI.color = row.Id == localId
                ? new Color(0.30f, 0.035f, 0.055f, 0.75f)
                : (i % 2 == 0 ? new Color(1f, 1f, 1f, 0.035f) : new Color(1f, 1f, 1f, 0.015f));
            GUI.DrawTexture(new Rect(panel.x + 12f, rowY, panel.width - 24f, rowHeight - 2f), Texture2D.whiteTexture);
            GUI.color = Color.white;
            DrawRow(panel.x + 4f, rowY + 4f, Label(row.Id, row.Team),
                HeroCatalog.Get(row.Hero).Name, row.Kills.ToString(), row.Deaths.ToString());
        }

        GUI.color = previous;
        GUI.depth = previousDepth;
    }

    private static void DrawRow(float x, float y, string name, string hero, string kills, string deaths)
    {
        GUI.Label(new Rect(x + 24f, y, 190f, 24f), name, cellStyle);
        GUI.Label(new Rect(x + 220f, y, 170f, 24f), hero, cellStyle);
        GUI.Label(new Rect(x + 400f, y, 40f, 24f), kills, cellStyle);
        GUI.Label(new Rect(x + 460f, y, 40f, 24f), deaths, cellStyle);
    }
}
