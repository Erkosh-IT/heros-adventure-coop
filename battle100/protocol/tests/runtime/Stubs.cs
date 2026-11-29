namespace UnityEngine
{
    public class Object
    {
        public static implicit operator bool(Object obj) => obj != null;
        public static void DontDestroyOnLoad(Object obj) { }
        public static void Destroy(Object obj) { }
    }
    public class GameObject : Object
    {
        public GameObject(string name) { }
        public void AddComponent<T>() { }
    }
    public class MonoBehaviour : Object { public MonoBehaviour(IntPtr ptr) { } }
    public enum KeyCode { F9, F10 }
    public static class Input { public static bool GetKeyDown(KeyCode key) => false; }
}
namespace Il2CppInterop.Runtime.Injection
{
    public static class ClassInjector { public static void RegisterTypeInIl2Cpp<T>() { } }
}
namespace BepInEx.Logging
{
    public class ManualLogSource
    {
        public readonly List<string> Entries = new();
        public void LogInfo(string message) => Entries.Add(message);
        public void LogError(string message) => throw new Exception(message);
    }
}
namespace HerosAdventureCoop
{
    internal static class GuestCombatDescriptor { internal static string Local() => "100:" + new string('A',64); }
    internal static class GuestStarterLoadout
    {
        internal static string Override = "S1.fixture";
        internal static string Local() => Override;
        internal static bool Valid(string value) => value == "S1.fixture";
    }
    internal static class WildLoadoutCapture
    {
        internal static string Override = "";
        internal static string Local() => Override;
    }
    internal static class BattleProbe
    {
        internal static Guid Encounter;
        internal static string Latest;
        internal static Guid CompletedEncounter;
        internal static string CompletedState;
        internal static string CompletedRewards;
        internal static void Start(BepInEx.Logging.ManualLogSource log, bool host) { }
        internal static void Stop() { Encounter = CompletedEncounter = default; Latest = CompletedState = CompletedRewards = null; }
    }
}
