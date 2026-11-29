using System.Diagnostics;
using HerosAdventureCoop.SimulatorTests;

if (args.Length != 2) throw new ArgumentException("Expected paths to the archived 0.7.0 DLL and simulator executable/DLL.");
var token = Guid.NewGuid().ToString("N");
using var host = new PinnedHost(Path.GetFullPath(args[0]), token);
using var tap = new ReportTap();
using var simulator = new SimulatorProcess(Path.GetFullPath(args[1]), token);
var hostGrid = new Grid(5006, 13, 8);
var guestGrid = new Grid(5006, 17, 12);
void Tick()
{
    host.Publish(hostGrid);
    tap.Pump();
}
void Require(bool ok, string reason)
{
    if (!ok) throw new InvalidOperationException(reason);
}
void Until(Func<bool> ok, string reason)
{
    var timer = Stopwatch.StartNew();
    do
    {
        Tick();
        if (ok()) return;
        Thread.Sleep(25);
    } while (timer.ElapsedMilliseconds < 8500);
    throw new TimeoutException(reason);
}
string Command(string command) => simulator.Command(command, "OK " + command.Split(' ')[0], Tick);
Dictionary<string,string> Status()
{
    var line = simulator.Command("status", "STATUS ", Tick);
    return line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
        .Select(field => field.Split('=', 2)).Where(parts => parts.Length == 2)
        .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);
}
bool SamePair()
{
    if (host.Remote(hostGrid.Map) != guestGrid) return false;
    var status = Status();
    return status["local"] == guestGrid.ToString() && status["remote"] == hostGrid.ToString();
}
void Pass(string text) => Console.WriteLine("PASS " + text);

simulator.Read("READY", Tick);
Command("hold 5006 17 12 0");
Until(SamePair, "pinned DLL and simulator failed to exchange distinct actor positions");
Pass("simulator CLI joins pinned host through 127.0.0.1:32181 loopback observer");

guestGrid = guestGrid with { X = 18 };
Command("grid 18 12 0");
Until(SamePair, "host failed to observe new guest cell while host stayed still");
Pass("moving simulator changes the host's remote cell; simulator still sees the stationary host");

hostGrid = hostGrid with { X = 14 };
Until(SamePair, "simulator failed to observe new host cell while guest stayed still");
Pass("moving host changes the simulator's remote cell; host still sees the held simulator cell");

Command("path");
Until(() => host.Remote(hostGrid.Map) is Grid position && position != guestGrid &&
    Status()["remote"] == hostGrid.ToString(), "automatic path failed to move the simulator");
guestGrid = new Grid(5006, 22, 12);
Command("hold 5006 22 12 0");
Until(SamePair, "hold did not stop the path at the new tile");
Pass("path walks and hold stops at the requested committed cell");

// The simulator replays a captured older report from its active socket and
// suppresses normal reports briefly. Check across the interval to catch any
// rollback before subsequent reports could overwrite it.
void CheckUnchanged()
{
    Tick();
    Require(host.Remote(hostGrid.Map) == guestGrid, "replay reverted or cleared the host's remote marker");
}
var replay = simulator.Command("stale", "OK stale ", CheckUnchanged);
Require(replay.Contains("sequence=") && replay.Contains("position=") &&
    !replay.Contains("position=" + guestGrid) && replay.Contains("pauseMs=500"),
    "replay did not select an older distinct position and suspend fresh reports");
var watch = Stopwatch.StartNew();
while (watch.ElapsedMilliseconds < 430) { CheckUnchanged(); Thread.Sleep(5); }
Require(tap.ReplaySequence >= 0 && replay.Split(' ').Contains("sequence=" + tap.ReplaySequence),
    "wire observer did not see the reported old bytes and original sender port");
Pass("stale command replays a distinct old observation from the live endpoint without rewinding host");

Command("map 1301");
guestGrid = guestGrid with { Map = 1301 };
Until(() => host.Remote(hostGrid.Map) == null && Status()["remote"] == "none",
    "different maps retained stale markers");
hostGrid = new Grid(1301, 9, 4);
Until(SamePair, "peers did not recover when host reached the same map");
Pass("map mismatch hides both views; matching map restores positions");

Command("disconnect");
Until(() => host.Remote(hostGrid.Map) == null && Status()["remote"] == "none",
    "disconnected simulator remained visible beyond the host timeout");
Pass("disconnect hides simulator on the host");
Command("reconnect");
guestGrid = guestGrid with { Y = 15 };
Command("hold 1301 22 15 0");
Until(SamePair, "reconnect did not restore fresh observations");
simulator.Quit();
Pass("reconnect publishes a fresh cell and simulator exits normally");
Console.WriteLine("8/8 simulator scenarios passed against the pinned 0.7.0 DLL (loopback only).");
