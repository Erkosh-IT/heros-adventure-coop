using System.Collections.Concurrent;
using System.Diagnostics;

namespace HerosAdventureCoop.SimulatorTests;

internal sealed class SimulatorProcess : IDisposable
{
    private readonly Process process;
    private readonly ConcurrentQueue<string> output = new();
    internal SimulatorProcess(string executable, string token)
    {
        var dll = Path.GetExtension(executable).Equals(".dll", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(dll ? "dotnet" : executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (dll) start.ArgumentList.Add(executable);
        start.ArgumentList.Add("--stdin-token");
        process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) output.Enqueue(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) output.Enqueue("ERROR " + e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.StandardInput.WriteLine(token);
    }

    internal string Read(string prefix, Action tick)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.ElapsedMilliseconds < 6000)
        {
            tick();
            while (output.TryDequeue(out var line))
            {
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return line;
                if (line.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Simulator error while waiting for {prefix}: {line}");
            }
            if (process.HasExited) throw new InvalidOperationException($"Simulator exited {process.ExitCode} waiting for {prefix}.");
            Thread.Sleep(10);
        }
        throw new TimeoutException($"No simulator output with prefix {prefix}.");
    }

    internal string Command(string command, string prefix, Action tick)
    {
        process.StandardInput.WriteLine(command);
        return Read(prefix, tick);
    }

    internal void Quit()
    {
        process.StandardInput.WriteLine("quit");
        if (!process.WaitForExit(5000) || process.ExitCode != 0) throw new InvalidOperationException("Simulator did not quit cleanly.");
    }

    public void Dispose()
    {
        if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(); }
        process.Dispose();
    }
}
