namespace BepInEx
{
    public static class Paths { public static string BepInExRootPath { get; set; } }
}

namespace BepInEx.Logging
{
    public sealed class ManualLogSource
    {
        public void LogInfo(string line) { }
        public void LogWarning(string line) => Console.WriteLine(line);
    }
}

namespace HerosAdventureCoop
{
    // Native-side test double. The production journal and authenticated wire compile unchanged.
    internal static class NativeDeposit
    {
        internal static Guid ProcessId { get; } = Guid.NewGuid();
        internal static readonly string A = new('A',64), B = new('B',64), C = new('C',64), D = new('D',64);
        internal static bool Fresh = false;
        internal static bool VerifiedCommittedLoad => false;
        internal static bool VerifiedTerminalReadOnly { get; set; }
        internal static int AddCalls;
        internal static string Stage;
        internal static (string Slot,string Before,string After) WithdrawalPreimage() => Stage=="Mismatch" ? (D,B,C) : (A,B,C);
        internal static bool MatchingFreshLoad(string slot,string bag) => Fresh && slot==D && bag==C;
        internal static void AddAndSave(string slot,string before,string after)
        {
            if ((slot,before,after)!=(A,B,C)) throw new Exception("Unexpected grant parameters");
            AddCalls++;
            if (Stage=="Armed") Environment.Exit(65);
            Thread.Sleep(500); WithdrawalRuntime.Added(after);
            if (Stage=="Added") Environment.Exit(66);
            Thread.Sleep(500); WithdrawalRuntime.Saved(after,D);
        }
    }
}


