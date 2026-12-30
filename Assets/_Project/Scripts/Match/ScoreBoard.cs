using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Kill feed (top right) and scoreboard (hold Tab). Only the local picture of what the server sends
/// through LoadoutManager. There are no player names yet, so players are shown by their hero.
/// </summary>
public static class ScoreBoard
{
    private const float FeedSeconds = 6f;
    private const int FeedLines = 5;

    private struct Row
    {
        public ulong Id;
        public int Team;
        public int Hero;
        public int Kills;
        public int Deaths;
    }

    private struct FeedEntry
    {
        public string Text;
        public bool Own;
        public float Until;
    }

    private static readonly List<Row> rows = new List<Row>();
    private static readonly List<FeedEntry> feed = new List<FeedEntry>();
    private static ulong localId;
    private static GUIStyle feedStyle;
    private static GUIStyle cellStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear()
    {
        rows.Clear();
        feed.Clear();
    }

    public static void SetRows(ulong[] ids, int[] teams, int[] heroes, int[] kills, int[] deaths)
    {
        rows.Clear();
        for (int i = 0; i < ids.Length; i++)
            rows.Add(new Row { Id = ids[i], Team = teams[i], Hero = heroes[i], Kills = kills[i], Deaths = deaths[i] });

        rows.Sort((a, b) => a.Team != b.Team ? a.Team.CompareTo(b.Team) : b.Kills.CompareTo(a.Kills));
    }

    public static void AddKill(bool hasKiller, ulong killerId, int killerHero, int killerTeam, ulong victimId, int victimHero, int victimTeam)
    {
        string killer = hasKiller ? Name(killerId, killerHero, killerTeam) : "<color=#c060ff>ZONE</color>";

        feed.Add(new FeedEntry
        {
            Text = killer + "   >   " + Name(victimId, victimHero, victimTeam),
            Own = (hasKiller && killerId == localId) || victimId == localId,
            Until = Time.time + FeedSeconds
        });

        if (feed.Count > FeedLines)
            feed.RemoveAt(0);
    }

    private static string Name(ulong id, int hero, int team)
    {
        string name = id == localId ? "YOU" : HeroCatalog.Get(hero).Name;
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
        const float width = 420f;
        const float rowHeight = 26f;
        float height = 70f + rows.Count * rowHeight;
        Rect panel = new Rect((Screen.width - width) * 0.5f, Screen.height * 0.18f, width, height);

        int previousDepth = GUI.depth;
        GUI.depth = -600;
        GUI.Box(panel, "SCOREBOARD");
        GUI.Box(panel, GUIContent.none); // drawn twice: the default box alone is hard to read

        DrawRow(panel.x, panel.y + 30f, "HERO", "K", "D");

        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            string name = Name(row.Id, row.Hero, row.Team);
            if (row.Id == localId)
                name += "  (" + HeroCatalog.Get(row.Hero).Name + ")";

            DrawRow(panel.x, panel.y + 58f + i * rowHeight, name, row.Kills.ToString(), row.Deaths.ToString());
        }

        GUI.depth = previousDepth;
    }

    private static void DrawRow(float x, float y, string name, string kills, string deaths)
    {
        GUI.Label(new Rect(x + 24f, y, 260f, 24f), name, cellStyle);
        GUI.Label(new Rect(x + 300f, y, 40f, 24f), kills, cellStyle);
        GUI.Label(new Rect(x + 360f, y, 40f, 24f), deaths, cellStyle);
    }
}
