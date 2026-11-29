using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace HerosAdventureCoop.SimulatorTests;

// The CLI only targets 127.0.0.1:32181. The other loopback address lets us
// observe that a stale command actually sends an earlier datagram verbatim
// from the same client port, then deliver it to the pinned host on port 32181.
internal sealed class ReportTap : IDisposable
{
    internal static readonly IPEndPoint Host = new(IPAddress.Parse("127.0.0.2"), 32181);
    private readonly UdpClient socket = new(new IPEndPoint(IPAddress.Loopback, 32181));
    private readonly Dictionary<(string Session,long Sequence), (IPEndPoint Sender,byte[] Bytes)> reports = new();
    private IPEndPoint? guest;
    internal long ReplaySequence { get; private set; } = -1;
    internal void Pump()
    {
        while (socket.Available > 0)
        {
            IPEndPoint? sender = null;
            var bytes = socket.Receive(ref sender);
            if (sender.Equals(Host))
            {
                if (guest != null) socket.Send(bytes, bytes.Length, guest);
                continue;
            }
            guest = sender;
            using var doc = JsonDocument.Parse(bytes);
            var packet = doc.RootElement;
            if (packet.GetProperty("Kind").GetInt32() == 3)
            {
                var key = (packet.GetProperty("Session").GetString()!,packet.GetProperty("Sequence").GetInt64());
                if (reports.TryGetValue(key, out var previous) && previous.Sender.Equals(sender) &&
                    previous.Bytes.AsSpan().SequenceEqual(bytes))
                    ReplaySequence = key.Item2;
                reports[key] = (sender, bytes);
            }
            socket.Send(bytes, bytes.Length, Host);
        }
    }
    public void Dispose() => socket.Dispose();
}
