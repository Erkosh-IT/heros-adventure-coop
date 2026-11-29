#nullable enable
using System;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace HerosAdventureCoop.Net;

// Shared with the two-process fixture, including its datagram cap and retryable errors.
internal static class UdpWire
{
    internal static bool ValidToken(string token) =>
        token != null && token.Length == 32 && Array.TrueForAll(token.ToCharArray(), Uri.IsHexDigit);

    internal static bool AcceptsInput(long epoch, long currentEpoch, long sequence, long last) =>
        epoch == currentEpoch && sequence > last;

    internal static bool AcceptsSnapshot(long epoch, long currentEpoch, long revision, long last) =>
        epoch >= currentEpoch && revision > last;

    internal static byte[] Encode<T>(T message) => JsonSerializer.SerializeToUtf8Bytes(message);

    internal static bool Transient(SocketError error) => error is SocketError.TimedOut or
        SocketError.ConnectionReset or SocketError.ConnectionRefused or SocketError.WouldBlock or
        SocketError.NetworkUnreachable or SocketError.HostUnreachable or SocketError.NetworkDown;

    internal static bool Receive<T>(UdpClient socket, out T message, out IPEndPoint sender,
        Func<JsonElement, bool>? validShape = null) where T : struct
    {
        message = default;
        sender = new IPEndPoint(IPAddress.Any, 0);
        try
        {
            var bytes = socket.Receive(ref sender);
            if (bytes.Length > 512) return false;
            if (validShape != null)
            {
                using var doc = JsonDocument.Parse(bytes);
                if (!validShape(doc.RootElement)) return false;
                message = doc.RootElement.Deserialize<T>();
            }
            else message = JsonSerializer.Deserialize<T>(bytes);
            return true;
        }
        catch (SocketException e) when (Transient(e.SocketErrorCode)) { return false; }
        catch (JsonException) { return false; }
    }
}
