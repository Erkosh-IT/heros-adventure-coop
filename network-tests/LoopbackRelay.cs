using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace HerosAdventureCoop.NetworkTests;

// Both processes see a stable peer endpoint. Tests can replay a real packet
// with the same endpoint and credentials as the original sender.
internal sealed class LoopbackRelay : IDisposable
{
    private readonly UdpClient socket = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly IPEndPoint host;
    private IPEndPoint? guest;
    internal LoopbackRelay(int hostPort) => host = new IPEndPoint(IPAddress.Loopback, hostPort);
    internal int Port => ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
    internal bool Forward { get; set; } = true;
    internal byte[]? LastToHost { get; private set; }
    internal byte[]? LastToGuest { get; private set; }
    internal void ToHost(byte[] data) => socket.Send(data, data.Length, host);
    internal void ToGuest(byte[] data) => socket.Send(data, data.Length, guest!);

    private void Pump()
    {
        while (socket.Available > 0)
        {
            IPEndPoint? sender = null;
            byte[] data;
            try { data = socket.Receive(ref sender); }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionRefused or SocketError.ConnectionReset)
            {
                // Windows delivers ICMP port-unreachable after a test endpoint exits.
                continue;
            }
            if (sender.Equals(host))
            {
                LastToGuest = data;
                if (Forward && guest != null) ToGuest(data);
            }
            else
            {
                guest = sender;
                LastToHost = data;
                if (Forward) ToHost(data);
            }
        }
    }

    internal void Until(Func<bool> condition, string failure, int timeoutMs = 8000)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            Pump();
            if (condition()) return;
            Thread.Sleep(10);
        } while (clock.ElapsedMilliseconds < timeoutMs);
        throw new InvalidOperationException(failure);
    }

    internal void During(int milliseconds, Action inspect)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds)
        {
            Pump();
            inspect();
            Thread.Sleep(10);
        }
    }

    public void Dispose() => socket.Dispose();
}
