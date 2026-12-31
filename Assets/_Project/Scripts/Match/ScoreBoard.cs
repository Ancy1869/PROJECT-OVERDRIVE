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
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true
            };
            cellStyle = new GUIStyle(feedStyle) { alignment = TextAnchor.MiddleLeft, fontSize = 16 };
        }

        DrawFeed();

        if (Keyboard.current != null && Keyboard.current.tabKey.isPressed)
            DrawTable();
    }

    private static void DrawFeed()
    {
        float y = 68f;
        Color previous = GUI.color;

        for (int i = 0; i < feed.Count; i++)
        {
            if (Time.time >= feed[i].Until)
                continue;

            Rect line = new Rect(Screen.width - 360f, y, 340f, 24f);

            GUI.color = feed[i].Own ? new Color(1f, 1f, 1f, 0.95f) : new Color(1f, 1f, 1f, 0.6f);
            GUI.Box(line, GUIContent.none);
            GUI.color = previous;
            GUI.Label(new Rect(line.x, line.y, line.width - 10f, line.height), feed[i].Text, feedStyle);

            y += 28f;
        }
    }

    private static void DrawTable()
    {
        const float width = 520f;
        const float rowHeight = 26f;
        float height = 70f + rows.Count * rowHeight;
        Rect panel = new Rect((Screen.width - width) * 0.5f, Screen.height * 0.18f, width, height);

        int previousDepth = GUI.depth;
        GUI.depth = -600;
        GUI.Box(panel, "SCOREBOARD");
        GUI.Box(panel, GUIContent.none); // drawn twice: the default box alone is hard to read

        DrawRow(panel.x, panel.y + 30f, "PLAYER", "HERO", "K", "D");

        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            DrawRow(panel.x, panel.y + 58f + i * rowHeight, Label(row.Id, row.Team),
                HeroCatalog.Get(row.Hero).Name, row.Kills.ToString(), row.Deaths.ToString());
        }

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
