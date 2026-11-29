using System.Reflection;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using BepInEx.Logging;
using HerosAdventureCoop;
using HerosAdventureCoop.Stash;

// Each instance runs in its own AssemblyLoadContext. A port on real Windows loopback
// connects them. Only native game/Unity dependencies are stubbed.
public static class Peer
{
    private static readonly ManualLogSource logger = new();
    public static void Start(bool host, int port, string token, int reversePort = 0) =>
        BattleRuntime.Start(logger, host, "127.0.0.1", port, token, reversePort);
    public static void StartLan(bool host, int port, string token, string secret, int reversePort = 0)
    {
        var net = new HerosAdventureCoop.Net.CoopNetworkSettings(true, host, "0.0.0.0", "127.0.0.1", port, token, secret);
        BattleRuntime.Start(logger, host, "127.0.0.1", port, token, reversePort, net);
    }
    public static void Tick() => BattleRuntime.Tick();
    public static void Stop() => BattleRuntime.Stop();
    public static void Set(Guid encounter, string value)
    {
        BattleProbe.Encounter = encounter;
        BattleProbe.Latest = string.IsNullOrEmpty(value) ? value : Snapshot(value);
    }
    public static void SetSameMapPeer(int? peerMap)
    {
        BattleRuntime.SameMapPeerCheck = peerMap.HasValue ? (rmap => rmap == peerMap.Value) : null;
    }
    public static bool Accept() => BattleRuntime.AcceptInvitation();
    public static bool Volunteer() => BattleRuntime.Volunteer();
    public static string Descriptor() => BattleRuntime.VolunteerDescriptor;
    public static string Loadout() => BattleRuntime.VolunteerLoadout;
    public static void SetWildLoadout(string w2)
    {
        GuestStarterLoadout.Override = string.IsNullOrEmpty(w2) ? "S1.fixture" : "";
        WildLoadoutCapture.Override = w2 ?? "";
    }
    public static string MakeSampleW2()
    {
        var s = new WildLoadout.Snapshot
        {
            Version = 2, Template = 100401, Level = 22,
            Hp = 980, HpMax = 1200, Ep = 640, EpMax = 800,
            Attack = 510, Defence = 340, Lightness = 260, Force = 1,
            ActiveInternalKungfuId = 50101, ActiveUniqueKungfuId = 60201
        };
        for (byte k = 0; k < WildLoadout.CoreStatKeys.Length; k++) s.CoreStats[k] = 20 + k * 5;
        for (int t = 1; t <= 10; t++) s.Traits.Add(t * 7);
        s.GearV2.Add((4063, 10012, 3));
        s.GearV2.Add((4096, 12015, 2));
        s.SkillsV2.Add((50101, 10, (byte)(WildLoadout.SkillFlagActiveInternal | WildLoadout.SkillFlagInternal)));
        s.SkillsV2.Add((60201, 6, WildLoadout.SkillFlagActiveUnique));
        s.SkillsV2.Add((40201, 10, 0));
        s.SkillsV2.Add((40202, 7, 0));
        return WildLoadout.EncodeV2(s);
    }
    public static Guid Invitation() => BattleRuntime.Invitation;
    public static Guid RemoteInvitation() => BattleRuntime.RemoteInvitation;
    public static bool IsAuthority() => BattleRuntime.IsAuthority;
    public static string Remote()
    {
        var state = BattleRuntime.RemoteState;
        if (string.IsNullOrEmpty(state)) return state;
        try { return JsonDocument.Parse(state).RootElement.GetProperty("label").GetString(); }
        catch { return state; }
    }
    public static string RemoteRaw() => BattleRuntime.RemoteState;
    public static string Terminal() => BattleRuntime.LastCompletedState;
    public static Guid CompletedEncounter() => BattleRuntime.LastCompletedEncounter;
    public static string Rewards() => BattleRuntime.LastCompletedRewards;
    public static void Complete(Guid encounter, string native)
    {
        BattleProbe.CompletedEncounter = encounter;
        BattleProbe.CompletedState = native;
        BattleProbe.CompletedRewards = null;
        Set(Guid.Empty, "");
    }
    public static void CompleteWithRewards(Guid encounter, string native, string rewards)
    {
        BattleProbe.CompletedEncounter = encounter;
        BattleProbe.CompletedState = native;
        BattleProbe.CompletedRewards = rewards;
        Set(Guid.Empty, "");
    }
    public static int Deliveries() => logger.Entries.Count(x => x.StartsWith("BATTLE100 REMOTE "));

    private static string Snapshot(string label)
    {
        int rmap = label == "unsupported-map" ? 0 : label == "city-bandit" ? 2001 : 1400;
        string padding = label == "oversized" ? new string('x', 2200) : "";
        int[][] actors = label switch
        {
            "city-bandit" => new[]
            {
                new[] { 100401, 100401, 0, 0, 5, 0, 138, 138, 590, 590, 0, 0, 0, 0, 0, 1 },
                new[] { 900201, 31001, 1, 1, 8, 3, 120, 120, 20, 20, 0, 0, 0, 0, 0, 1 }
            },
            "no-alive-enemies" => new[]
            {
                new[] { 100401, 100401, 0, 0, 5, 0, 138, 138, 590, 590, 0, 0, 0, 0, 0, 1 },
                new[] { 900101, 30009, 1, 1, 8, 3, 0, 68, 10, 10, 0, 0, 0, 0, 0, 0 }
            },
            "class-b" => new[]
            {
                new[] { 100401, 100401, 0, 0, 5, 0, 138, 138, 590, 590, 0, 0, 0, 0, 0, 1 },
                new[] { 40289, 40289, 1, 1, 8, 3, 80, 100, 20, 20, 0, 0, 0, 0, 0, 1 }
            },
            "mixed-pack" => new[]
            {
                new[] { 100401, 100401, 0, 0, 5, 0, 138, 138, 590, 590, 0, 0, 0, 0, 0, 1 },
                new[] { 900101, 30009, 1, 1, 8, 3, 68, 68, 10, 10, 0, 0, 0, 0, 0, 1 },
                new[] { 40289, 40289, 1, 1, 9, 3, 80, 100, 20, 20, 0, 0, 0, 0, 0, 1 }
            },
            "turn1;hp80" => new[]
            {
                new[] { 100401, 100401, 0, 0, 5, 0, 138, 138, 590, 590, 0, 0, 0, 0, 0, 1 },
                new[] { 20001, 20001, 0, 0, 4, 1, 220, 220, 120, 120, 0, 0, 0, 0, 0, 1 },
                new[] { 20002, 20002, 0, 0, 4, 2, 190, 190, 100, 100, 0, 0, 0, 0, 0, 1 },
                new[] { -1, 100401, 0, 0, 5, 1, 138, 138, 590, 590, 0, 0, 0, 0, 0, 1 },
                new[] { 900101, 30009, 1, 1, 8, 3, 68, 68, 10, 10, 0, 0, 0, 0, 0, 1 },
                new[] { 900102, 30009, 1, 1, 9, 3, 68, 68, 10, 10, 0, 0, 0, 0, 0, 1 },
                new[] { 900103, 30008, 1, 1, 8, 4, 95, 95, 10, 10, 0, 0, 0, 0, 0, 1 }
            },
            _ => new[]
            {
                new[] { 100401, 100401, 0, 0, 5, 0, 138, 138, 590, 590, 0, 0, 0, 0, 0, 1 },
                new[] { 900101, 30009, 1, 1, 8, 3, 80, 100, 20, 20, 0, 0, 0, 0, 0, 1 }
            }
        };
        int[] cast = label == "cast1;hp60" ? new[] { 1, -1, 40201, 8, 3 } : null;
        object[][] fx = label == "cast1;hp60"
            ? new object[][] { new object[] { 1, 2, -1, "Scoundrel Fist", -1, "", 0 }, new object[] { 2, 1, 900101, "-42", -1, 100, 0 }, new object[] { 3, 7 } }
            : null;
        return JsonSerializer.Serialize(new { v = 1, map = 1001, rmap, mode = 1, friendly = true, story = false,
            turn = 0, control = (int?)null, outcome = (string)null, cast, fx, label, padding, actors });
    }

    // Emit stale application content over the genuine authenticated authority socket.
    public static void Inject(Guid encounter, string content)
    {
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var w = (WithdrawalWire)typeof(BattleRuntime).GetField("outWire", flags).GetValue(null);
        var channel = (Guid)typeof(BattleRuntime).GetField("outChannel", flags).GetValue(null);
        w.Set(WithdrawalVerb.Permit, encounter, content);
        w.Tick(channel);
    }

    public static int DropQueued()
    {
        var w = typeof(BattleRuntime).GetField("inWire", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        var socket = (UdpClient)typeof(WithdrawalWire).GetField("socket", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(w);
        int dropped = 0;
        while (socket.Available > 0)
        {
            IPEndPoint sender = null;
            socket.Receive(ref sender);
            dropped++;
        }
        return dropped;
    }
}
