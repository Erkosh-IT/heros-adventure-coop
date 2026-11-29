using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using HerosAdventureCoop.Stash;

// All identities, counts and native proof hashes here are synthetic. Child processes load only this fixture.
internal static class CrashBoundaries
{
    private static readonly string Slot0 = new('A',64), Slot1 = new('D',64);
    private static readonly string Before = new('B',64), After = new('C',64);
    internal static void Child(string[] args)
    {
        string root=args[1], phase=args[2], token=Console.ReadLine()!;
        var campaign=Guid.Parse(args[3]);
        var origin=Guid.Parse(args[4]);
        var operation=Guid.Parse(args[5]);
        using var l=StashLedger.OpenOrCreate(root,campaign,root,token,phase=="Intent");
        switch (phase)
        {
            case "Intent":
                if (!l.Begin(operation,origin,Slot0,Before,After)) throw new Exception(phase);
                break;
            case "Removed":
                // The simulated originating game survived; this is an independent journal test.
                l.Removed(operation,origin,After);
                break;
            case "Saved":
                l.Saved(operation,origin,After,Slot1);
                break;
            case "Committed":
                l.Commit(operation,Guid.NewGuid(),After,Slot1);
                break;
            default: throw new Exception("unknown boundary");
        }
        Console.WriteLine("ready "+phase);
        Console.Out.Flush();
        Thread.Sleep(Timeout.Infinite);
    }

    internal static void Verify(string root)
    {
        var campaign=Guid.NewGuid();
        var origin=Guid.NewGuid();
        var operation=Guid.NewGuid();
        string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        foreach (var phase in Enum.GetNames<DepositPhase>())
        {
            var start=new ProcessStartInfo(Environment.ProcessPath!){
                UseShellExecute=false, RedirectStandardInput=true, RedirectStandardOutput=true, CreateNoWindow=true};
            if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            foreach (var arg in new[]{"--crash-child",root,phase,campaign.ToString(),origin.ToString(),operation.ToString()})
                start.ArgumentList.Add(arg);
            using var child=Process.Start(start)!;
            try
            {
                child.StandardInput.WriteLine(token);
                child.StandardInput.Close();
                var ready=child.StandardOutput.ReadLineAsync();
                if (!ready.Wait(TimeSpan.FromSeconds(15)) || ready.Result!="ready "+phase)
                    throw new Exception("fixture child did not publish "+phase);
            }
            finally
            {
                if (!child.HasExited) child.Kill();
                if (!child.WaitForExit(15000)) throw new Exception("fixture child did not terminate");
            }
            using var recovered=StashLedger.OpenOrCreate(root,campaign,root,token,false);
            var row=recovered.Receipt;
            bool committed=phase=="Committed";
            if (row?.Id!=operation || row.Phase.ToString()!=phase ||
                recovered.Begin(operation,origin,Slot0,Before,After) ||
                recovered.Snapshot.Revision!=(committed?2:1) ||
                recovered.Snapshot.Items.Sum(i=>i.Quantity)!=(committed?1:0))
                throw new Exception("unexpected restoration at "+phase);
            Console.WriteLine($"PASS synthetic writer killed at {phase}; fresh reader recovered matching receipt and balance");
        }
    }
}