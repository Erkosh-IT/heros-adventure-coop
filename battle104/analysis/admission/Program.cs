using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

if (args.Length != 4) throw new ArgumentException("Specify candidate DLL, verified 0.10.3 results, fatigue controls directory and output file");
var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
var donorType = asm.GetType("HerosAdventureCoop.LearnedDonor", true)!;
T Method<T>(string name) where T : Delegate =>
    donorType.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<T>();
var resolve = Method<Func<string, string, string>>("Resolve");
var foundation = Method<Func<string, string>>("Foundation");
JsonElement Read(string file) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(args[1], file)));
JsonElement Nested(JsonElement value) => JsonSerializer.Deserialize<JsonElement>(value.GetString()!);
var encounter = Read("battle103-D9CC7369-skill.json");
if (encounter.GetProperty("Pilot").GetString() != "D9CC7369B3602E8C04D2D35DA09CCD2559BDE7B3750E6D2A708AB6E0C3FAAF52")
    throw new InvalidDataException("Wrong baseline evidence");
var trial = Nested(Read($"npc99-{encounter.GetProperty("Trial").GetString()}-Host/readback.json")
    .GetProperty("Battle").GetProperty("LastTrial"));
var proof = Nested(Read($"npc99-{encounter.GetProperty("Volunteer").GetString()}-Host/readback.json")
    .GetProperty("Battle").GetProperty("ActionGate")).GetProperty("DonorProof").GetString()!;
var starter = Nested(Read("npc99-002-Join/readback.json").GetProperty("Battle").GetProperty("Personal")).GetProperty("Starter").GetString();
var desc = trial.GetProperty("DonorDescriptor").GetString();
var signed = trial.GetProperty("Matched").GetString();
if (string.IsNullOrEmpty(signed) || string.IsNullOrEmpty(starter) || proof != $"{desc};40201/1,40202/1;{signed}" ||
    resolve(proof, desc) != signed || foundation(signed) != starter)
    throw new InvalidDataException("0.10.4 failed to admit the archived rank-one native donor and recover its original foundation");
foreach (var forged in new[]{proof.Replace("40202/1;", "40202/0;"), proof.Replace("40202/1;", "40202/3;"),
                            proof.Replace("40202/1;", "40203/1;"), proof + ";extra"})
    if (resolve(forged, desc) != null) throw new InvalidDataException("Accepted an invalid skill proof");
if (resolve(proof, desc + "0") != null) throw new InvalidDataException("Accepted a mismatched donor descriptor");
string Volunteer(string stage)
{
    var stageData = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(args[2], $"npc99-{stage}-Join/readback.json")));
    return Nested(stageData.GetProperty("Battle").GetProperty("ActionGate")).GetProperty("DonorProof").GetString()!.Split(';')[2];
}
var moderate = Volunteer("018");
var previousEncoding = Volunteer("035");
var extreme = Convert.FromBase64String(previousEncoding.Substring(3)).Concat(new byte[]{19,72,244,72,244,72,244}).ToArray();
// S3 explicitly records buff 19 followed by three signed little-endian -3000 effects.
var severe = "S3." + Convert.ToBase64String(extreme);
var same = Method<Func<string,string,bool>>("SamePersonalBuild");
if (!moderate.StartsWith("S2.") || !previousEncoding.StartsWith("S1.") || !same(moderate, severe) || !same(severe, moderate) ||
    same(signed, severe) || same(previousEncoding, severe) || foundation(severe) == null)
    throw new InvalidDataException("Known native fatigue transition or independent learned build misclassified");
extreme[^1] ^= 1;
if (same(moderate, "S3." + Convert.ToBase64String(extreme))) throw new InvalidDataException("Accepted mismatched fatigue effects");
File.WriteAllText(args[3], JsonSerializer.Serialize(new { Status = "PASS", SourceEncounter = encounter.GetProperty("Encounter"),
    RankOneAdmission = true, RankTwoFatigueTransitions = "both directions", Controls = "Recorded S2 and reconstructed S3 from independent native rows" }));
