using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Dead Man's Hand, second half: after the homing card has popped at the victim's head, a swarm of
// razor cards bounces off the victim and flies back onto him, again and again, until the cards are
// used up. Every card can be shot down (like the skulls of Graves in Deadlock).
//
// Three parts in this file:
//  - DeadMansSwarmMath:   where a card is at a given time. Pure function of (seed, card, time), so the
//                         server and every client see the same cards without syncing positions.
//  - DeadMansHandServer:  server only. Applies the damage at the moment a card comes back, and lets
//                         shots (NetworkHitscanWeapon) destroy cards.
//  - DeadMansSwarmView:   cosmetic cards on every machine (no colliders, so they never block a shot).

/// <summary>Shared card motion: each card bounces out of the victim's head and returns to it.</summary>
public static class DeadMansSwarmMath
{
    /// <summary>One bounce (out and back) in seconds. A card hits the victim at the end of each bounce.</summary>
    public const float CycleSeconds = 0.7f;

    public const int BouncesPerCard = 2;

    /// <summary>Cards start one after another, so the swarm looks like a fan and not like one blob.</summary>
    public const float StaggerSeconds = 0.12f;

    public const float MinRadius = 1.6f;
    public const float MaxRadius = 3.0f;

    /// <summary>Height of the victim's head above the player object's pivot (the homing card aims here).</summary>
    public const float HeadHeight = 0.6f;

    /// <summary>Size of a card for shooting (a bit more generous than the picture).</summary>
    public const float CardRadius = 0.45f;

    public static float StartOf(int index)
    {
        return index * StaggerSeconds;
    }

    public static float EndOf(int index)
    {
        return StartOf(index) + CycleSeconds * BouncesPerCard;
    }

    public static float TotalSeconds(int cardCount)
    {
        return EndOf(Mathf.Max(0, cardCount - 1));
    }

    /// <summary>How many bounces of this card are over (each one ended with a hit on the victim).</summary>
    public static int HitsDone(int index, float elapsed)
    {
        float local = elapsed - StartOf(index);
        if (local <= 0f)
            return 0;

        return Mathf.Min(BouncesPerCard, Mathf.FloorToInt(local / CycleSeconds));
    }

    /// <summary>
    /// Offset of the card from the victim's head. False before the card started and after its last
    /// bounce. The card moves like a sine: fast at the head, slow at the far end.
    /// </summary>
    public static bool TryGetOffset(int seed, int index, float elapsed, out Vector3 offset)
    {
        offset = Vector3.zero;

        float local = elapsed - StartOf(index);
        if (local < 0f || local >= CycleSeconds * BouncesPerCard)
            return false;

        int bounce = Mathf.FloorToInt(local / CycleSeconds);
        float phase = local / CycleSeconds - bounce;

        float distance = Radius(seed, index, bounce) * Mathf.Sin(phase * Mathf.PI);
        offset = OutDirection(seed, index, bounce) * distance;
        return true;
    }

    private static Vector3 OutDirection(int seed, int index, int bounce)
    {
        uint hash = Hash(seed, index, bounce);
        float angle = (hash & 0xFFFFu) / 65535f * Mathf.PI * 2f;
        float rise = Mathf.Lerp(-0.2f, 0.7f, ((hash >> 16) & 0xFFFFu) / 65535f);

        return new Vector3(Mathf.Cos(angle), rise, Mathf.Sin(angle)).normalized;
    }

    private static float Radius(int seed, int index, int bounce)
    {
        uint hash = Hash(seed + 7919, index, bounce);
        return Mathf.Lerp(MinRadius, MaxRadius, (hash & 0xFFFFu) / 65535f);
    }

    private static uint Hash(int seed, int index, int bounce)
    {
        unchecked
        {
            uint hash = (uint)seed * 747796405u + 2891336453u;
            hash ^= (uint)(index + 1) * 2246822519u;
            hash = (hash ^ (hash >> 15)) * 2654435761u;
            hash ^= (uint)(bounce + 1) * 3266489917u;
            hash = (hash ^ (hash >> 13)) * 668265263u;
            return hash ^ (hash >> 16);
        }
    }
}

/// <summary>Server only: damage and shoot-down logic of the Dead Man's Hand swarms.</summary>
public static class DeadMansHandServer
{
    /// <summary>Damage of one returning card. 3-5 cards x 2 bounces x 3 = 18-30 in total if nothing is shot down.</summary>
    public const int DamagePerHit = 3;

    private sealed class Swarm
    {
        public int Id;
        public int Seed;
        public ulong AttackerClientId;
        public int AttackerTeam;
        public NetworkPlayerHealth Target;
        public float StartTime;          // Time.time at which the cards pop out of the head
        public float DamageMultiplier;
        public bool[] Gone;              // shot down or finished
        public int[] HitsApplied;
        public bool Ended;
    }

    private static readonly List<Swarm> swarms = new List<Swarm>();
    private static int nextId = 1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        swarms.Clear();
        nextId = 1;
    }

    /// <summary>
    /// Server only: a Dead Man's Hand card was thrown. The cards pop out of the victim's head after
    /// delaySeconds (the flight time of the homing card). Returns the swarm id (0 = not started).
    /// </summary>
    public static int Begin(
        PlayerAbilities caster,
        NetworkPlayerHealth target,
        int cardCount,
        float delaySeconds,
        float damageMultiplier,
        out int seed)
    {
        seed = Random.Range(1, int.MaxValue);

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || caster == null || target == null || cardCount <= 0)
            return 0;

        NetworkPlayerHealth casterHealth = caster.GetComponent<NetworkPlayerHealth>();

        Swarm swarm = new Swarm
        {
            Id = nextId++,
            Seed = seed,
            AttackerClientId = caster.OwnerClientId,
            AttackerTeam = casterHealth != null ? casterHealth.Team : -1,
            Target = target,
            StartTime = Time.time + delaySeconds,
            DamageMultiplier = damageMultiplier,
            Gone = new bool[cardCount],
            HitsApplied = new int[cardCount]
        };

        swarms.Add(swarm);

        // Runs on the NetworkManager: the swarm keeps going even if the thrower dies meanwhile.
        manager.StartCoroutine(Run(manager, swarm));
        return swarm.Id;
    }

    /// <summary>Server only: round reset, nothing may keep hitting people.</summary>
    public static void AbortAll()
    {
        for (int i = 0; i < swarms.Count; i++)
            swarms[i].Ended = true;

        swarms.Clear();
    }

    private static IEnumerator Run(NetworkManager manager, Swarm swarm)
    {
        while (!swarm.Ended)
        {
            yield return null;

            if (swarm.Ended || manager == null || !manager.IsListening || !manager.IsServer)
                break;

            if (swarm.Target == null || !swarm.Target.IsSpawned || swarm.Target.CurrentHealth <= 0)
                break;

            if (!MatchManager.CombatAllowed)
                break;

            float elapsed = Time.time - swarm.StartTime;
            if (elapsed < 0f)
                continue; // the homing card is still flying

            bool anyLeft = false;
            for (int i = 0; i < swarm.Gone.Length && !swarm.Ended; i++)
            {
                if (swarm.Gone[i])
                    continue;

                // A card that came back to the head hits once per finished bounce.
                int hitsDue = DeadMansSwarmMath.HitsDone(i, elapsed);
                while (swarm.HitsApplied[i] < hitsDue)
                {
                    swarm.HitsApplied[i]++;

                    int damage = Mathf.Max(1, Mathf.RoundToInt(DamagePerHit * swarm.DamageMultiplier));
                    if (PlayerAbilities.ServerDeadMansDamage(swarm.AttackerClientId, swarm.Target, damage))
                    {
                        swarm.Ended = true; // the victim is down: the cards fall apart
                        break;
                    }
                }

                if (swarm.Ended)
                    break;

                if (swarm.HitsApplied[i] >= DeadMansSwarmMath.BouncesPerCard)
                    swarm.Gone[i] = true;
                else
                    anyLeft = true;
            }

            if (!anyLeft)
                break;
        }

        swarm.Ended = true;
        swarms.Remove(swarm);
    }

    /// <summary>
    /// Server only, called by the weapon for every ray it fires: if a card of an enemy swarm is in
    /// the way (closer than maxDistance, which is the first wall or player), the card is destroyed
    /// and the ray is used up. Only the other team can shoot cards: they are the thrower's attack.
    /// </summary>
    public static bool TryShootCard(Vector3 origin, Vector3 direction, float maxDistance, int shooterTeam)
    {
        if (swarms.Count == 0)
            return false;

        Swarm bestSwarm = null;
        int bestIndex = -1;
        float bestDistance = maxDistance;

        for (int s = 0; s < swarms.Count; s++)
        {
            Swarm swarm = swarms[s];
            if (swarm.Ended || swarm.Target == null || !swarm.Target.IsSpawned)
                continue;

            if (shooterTeam >= 0 && shooterTeam == swarm.AttackerTeam)
                continue;

            float elapsed = Time.time - swarm.StartTime;
            if (elapsed < 0f)
                continue;

            Vector3 head = swarm.Target.transform.position + Vector3.up * DeadMansSwarmMath.HeadHeight;

            for (int i = 0; i < swarm.Gone.Length; i++)
            {
                if (swarm.Gone[i])
                    continue;

                if (!DeadMansSwarmMath.TryGetOffset(swarm.Seed, i, elapsed, out Vector3 offset))
                    continue;

                if (RaySphere(origin, direction, head + offset, DeadMansSwarmMath.CardRadius, out float distance)
                    && distance < bestDistance)
                {
                    bestDistance = distance;
                    bestSwarm = swarm;
                    bestIndex = i;
                }
            }
        }

        if (bestSwarm == null)
            return false;

        bestSwarm.Gone[bestIndex] = true;

        // Everybody sees the card burst. The victim's object carries the message.
        PlayerAbilities host = bestSwarm.Target.GetComponent<PlayerAbilities>();
        if (host != null)
            host.ServerSendCardShot(bestSwarm.Id, bestIndex);

        return true;
    }

    private static bool RaySphere(Vector3 origin, Vector3 direction, Vector3 center, float radius, out float distance)
    {
        distance = 0f;

        Vector3 toCenter = center - origin;
        float along = Vector3.Dot(toCenter, direction);
        if (along < 0f)
            return false;

        float closestSqr = toCenter.sqrMagnitude - along * along;
        float radiusSqr = radius * radius;
        if (closestSqr > radiusSqr)
            return false;

        distance = Mathf.Max(0f, along - Mathf.Sqrt(radiusSqr - closestSqr));
        return true;
    }
}

/// <summary>
/// Cosmetic side of a swarm, one per swarm on every machine: moves the card objects with the shared
/// formula, shows a puff whenever a card hits the head and bursts a card that the server reports
/// as shot down.
/// </summary>
public sealed class DeadMansSwarmView : MonoBehaviour
{
    private static readonly Dictionary<int, DeadMansSwarmView> views = new Dictionary<int, DeadMansSwarmView>();

    // A "card shot" message can arrive before the homing card has popped on this machine.
    private static readonly Dictionary<int, List<int>> earlyShots = new Dictionary<int, List<int>>();

    private int swarmId;
    private int seed;
    private Transform target;
    private float startTime;
    private GameObject[] cards;
    private bool[] gone;
    private int[] hitsShown;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        views.Clear();
        earlyShots.Clear();
    }

    /// <summary>
    /// The homing card flies to the victim's head, pops, and the swarm starts. Lives in this class
    /// (not in the RPC method) because it needs a callback.
    /// </summary>
    public static void PlayCast(Vector3 from, Transform target, float travelSeconds, int cardCount, int swarmId, int seed)
    {
        Vector3 headOffset = Vector3.up * DeadMansSwarmMath.HeadHeight;
        Vector3 fallback = from;

        CardFx.HomingFlight(from, target, headOffset, travelSeconds, () =>
        {
            Vector3 pop = target != null ? target.position + headOffset : fallback;
            CardFx.Burst(pop, 8, 5f);
            Spawn(swarmId, target, seed, cardCount);
        });
    }

    private static void Spawn(int swarmId, Transform target, int seed, int cardCount)
    {
        if (Application.isBatchMode || target == null || cardCount <= 0)
            return;

        GameObject holder = new GameObject("Dead Man's Hand swarm");
        DeadMansSwarmView view = holder.AddComponent<DeadMansSwarmView>();
        view.Setup(swarmId, target, seed, cardCount);
        views[swarmId] = view;

        if (earlyShots.TryGetValue(swarmId, out List<int> pending))
        {
            earlyShots.Remove(swarmId);
            for (int i = 0; i < pending.Count; i++)
                view.Pop(pending[i]);
        }
    }

    /// <summary>The server destroyed one card (somebody shot it).</summary>
    public static void CardShot(int swarmId, int cardIndex)
    {
        if (Application.isBatchMode)
            return;

        if (views.TryGetValue(swarmId, out DeadMansSwarmView view) && view != null)
        {
            view.Pop(cardIndex);
            return;
        }

        if (!earlyShots.TryGetValue(swarmId, out List<int> pending))
        {
            pending = new List<int>();
            earlyShots[swarmId] = pending;
        }

        pending.Add(cardIndex);
    }

    private void Setup(int id, Transform victim, int randomSeed, int cardCount)
    {
        swarmId = id;
        target = victim;
        seed = randomSeed;
        startTime = Time.time;

        cards = new GameObject[cardCount];
        gone = new bool[cardCount];
        hitsShown = new int[cardCount];

        for (int i = 0; i < cardCount; i++)
        {
            GameObject card = CardFx.CreateLooseCard(i % 2 == 0, 0.55f);
            if (card == null)
            {
                gone[i] = true;
                continue;
            }

            card.transform.SetParent(transform, false);
            card.SetActive(false); // appears when its turn comes
            cards[i] = card;
        }
    }

    private void Update()
    {
        if (target == null)
        {
            Finish();
            return;
        }

        float elapsed = Time.time - startTime;
        Vector3 head = target.position + Vector3.up * DeadMansSwarmMath.HeadHeight;
        bool anyLeft = false;

        for (int i = 0; i < cards.Length; i++)
        {
            if (gone[i])
                continue;

            GameObject card = cards[i];
            if (card == null)
            {
                gone[i] = true;
                continue;
            }

            // A little puff every time the card smacks into the head.
            int hits = DeadMansSwarmMath.HitsDone(i, elapsed);
            while (hitsShown[i] < hits)
            {
                hitsShown[i]++;
                CardFx.Burst(head, 2, 3f);
            }

            if (DeadMansSwarmMath.TryGetOffset(seed, i, elapsed, out Vector3 offset))
            {
                if (!card.activeSelf)
                    card.SetActive(true);

                card.transform.position = head + offset;
                card.transform.Rotate(0f, 0f, 900f * Time.deltaTime, Space.Self);
                anyLeft = true;
            }
            else if (elapsed >= DeadMansSwarmMath.EndOf(i))
            {
                Destroy(card);
                gone[i] = true;
            }
            else
            {
                anyLeft = true; // not started yet
            }
        }

        if (!anyLeft)
            Finish();
    }

    private void Pop(int cardIndex)
    {
        if (cards == null || cardIndex < 0 || cardIndex >= cards.Length || gone[cardIndex])
            return;

        GameObject card = cards[cardIndex];
        gone[cardIndex] = true;

        if (card != null)
        {
            CardFx.Burst(card.transform.position, 5, 5f);
            Destroy(card);
        }
    }

    private void Finish()
    {
        views.Remove(swarmId);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (views.TryGetValue(swarmId, out DeadMansSwarmView registered) && registered == this)
            views.Remove(swarmId);
    }
}
