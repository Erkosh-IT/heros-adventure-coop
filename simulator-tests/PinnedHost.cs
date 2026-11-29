using System.Reflection;
using System.Security.Cryptography;

namespace HerosAdventureCoop.SimulatorTests;

internal readonly record struct Grid(int Map, int X, int Y, int Z = 0)
{
    public override string ToString() => $"{Map},{X},{Y},{Z}";
}

// Load only the production socket type. The test executable contains no
// recompiled copy of DiamondLink and never initializes a plugin or Unity.
internal sealed class PinnedHost : IDisposable
{
    internal const string ExpectedSha256 = "82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566";
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly IDisposable link;
    private readonly MethodInfo publish;
    private readonly MethodInfo remote;
    private readonly PropertyInfo fault;
    private readonly PropertyInfo[] coordinates;

    internal PinnedHost(string path, string token)
    {
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != ExpectedSha256)
            throw new InvalidOperationException("Pinned 0.7.0 plugin fingerprint changed.");
        var assembly = Assembly.Load(bytes);
        var type = assembly.GetType("HerosAdventureCoop.Net.DiamondLink", true)!;
        var grid = assembly.GetType("HerosAdventureCoop.Net.GridPosition", true)!;
        publish = type.GetMethod("Publish", Members)!;
        remote = type.GetMethod("TryGetRemote", Members)!;
        fault = type.GetProperty("Fault", Members)!;
        coordinates = new[] { "Map", "X", "Y", "Z" }.Select(n => grid.GetProperty(n, Members)!).ToArray();
        link = (IDisposable)Activator.CreateInstance(type, Members, null,
            [true,ReportTap.Host.Address.ToString(),ReportTap.Host.Port,token], null)!;
    }

    internal void Publish(Grid p) => publish.Invoke(link, [p.Map, p.X, p.Y, p.Z]);

    internal Grid? Remote(int localMap)
    {
        if (fault.GetValue(link) is string error) throw new InvalidOperationException("Host worker failed: " + error);
        object?[] args = [localMap, null];
        if (!(bool)remote.Invoke(link, args)!) return null;
        int Get(int i) => (int)coordinates[i].GetValue(args[1])!;
        return new Grid(Get(0), Get(1), Get(2), Get(3));
    }

    public void Dispose() => link.Dispose();
}
