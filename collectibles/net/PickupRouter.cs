#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HerosAdventureCoop.Net;

internal sealed class PickupSet
{
    internal ReadOnlyCollection<PickupTarget> Targets { get; }
    internal string Capability { get; }

    internal PickupSet(params PickupTarget[] targets)
    {
        if (targets == null || targets.Length == 0 || targets.Any(t => t == null))
            throw new ArgumentException("Supply a local catalog of collectible objects.");
        var sorted = targets.OrderBy(t => t.Map).ThenBy(t => t.Building).ToArray();
        // A full rotation at 10 Hz must fit within the ordinary three-second peer lease.
        if (sorted.GroupBy(t => t.Map).Any(g => g.Count() > 8) ||
            sorted.GroupBy(t => (t.Map,t.Building)).Any(g => g.Count() != 1) ||
            sorted.Any(t => t.Campaign != sorted[0].Campaign))
            throw new ArgumentException("Expected distinct object keys and one paired campaign.");
        Targets = Array.AsReadOnly(sorted);
        var descriptor = sorted[0].Campaign + "|" + string.Join("|",sorted.Select(t => t.Descriptor));
        Capability = "collectibles1/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(descriptor)));
    }
}

// Only the socket thread traverses outbound slots; each per-object channel protects
// its own network state while a main-thread Pump calls its own native adapter.
internal sealed class PickupRouter
{
    private readonly PickupChannel[] channels;
    private readonly Dictionary<(int Map,int Building),PickupChannel> byKey;
    private readonly Dictionary<int,PickupChannel[]> byMap;
    private readonly bool host;
    private int sendMap, cursor;
    internal PickupSet Target { get; }

    internal PickupRouter(bool host, PickupSet target, Stopwatch clock)
    {
        Target = target;
        this.host = host;
        channels = target.Targets.Select(t => new PickupChannel(host,t,clock)).ToArray();
        byKey = channels.ToDictionary(c => (c.Target.Map,c.Target.Building));
        byMap = channels.GroupBy(c => c.Target.Map).ToDictionary(g => g.Key,g => g.ToArray());
    }

    internal PickupChannel For(int map,int building) => byKey[(map,building)];

    internal void Position(GridPosition? position,long localGeneration,long now)
    {
        foreach (var channel in channels) channel.Position(position,localGeneration,now);
    }

    internal void Lost()
    {
        sendMap = cursor = 0;
        foreach (var channel in channels) channel.Lost();
    }

    internal void Receive(string nonce,long hostEpoch,long joinEpoch,long localGeneration,
        GridPosition? peer,PickupFrame? payload,long now)
    {
        int map = peer?.Map ?? 0;
        if (sendMap != map) { sendMap = map; cursor = 0; }
        PickupChannel? destination = null;
        if (payload is PickupFrame frame && frame.M == map &&
            byKey.TryGetValue((frame.M,frame.B),out var candidate) && frame.Valid(!host,candidate.Target))
            destination = candidate;
        foreach (var channel in channels)
        {
            bool other = destination != null && channel != destination;
            channel.Receive(nonce,hostEpoch,joinEpoch,localGeneration,peer,
                channel == destination ? payload : null,now,other);
        }
    }

    internal PickupFrame? ToSend(string nonce,long hostEpoch,long joinEpoch)
    {
        if (!byMap.TryGetValue(sendMap,out var slots)) return null;
        // No extra datagrams. Rotate fairly so untouched objects also receive fresh
        // authority snapshots when a restarted player returns to their map.
        for (int i = 0; i < slots.Length; i++)
        {
            var channel = slots[cursor];
            cursor = (cursor + 1) % slots.Length;
            var payload = channel.ToSend(nonce,hostEpoch,joinEpoch);
            if (payload.HasValue) return payload;
        }
        return null;
    }
}
