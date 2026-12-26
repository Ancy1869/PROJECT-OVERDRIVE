using System;
using Unity.Netcode;

/// <summary>
/// One row of the pre-match agent select: who picked which hero, and whether it is locked in.
/// Synced to everybody through a NetworkList in the MatchManager.
/// </summary>
public struct HeroSelection : INetworkSerializable, IEquatable<HeroSelection>
{
    public ulong ClientId;
    public int Team;
    public int HeroId;
    public bool Locked;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref ClientId);
        serializer.SerializeValue(ref Team);
        serializer.SerializeValue(ref HeroId);
        serializer.SerializeValue(ref Locked);
    }

    public bool Equals(HeroSelection other)
    {
        return ClientId == other.ClientId
            && Team == other.Team
            && HeroId == other.HeroId
            && Locked == other.Locked;
    }
}
