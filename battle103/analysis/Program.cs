using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if (args.Length != 2) throw new ArgumentException("Specify the paired skill capture index and an output JSON file");
string index = Path.GetFullPath(args[0]);
string results = Path.GetDirectoryName(index)!;
var trial = Read(index);
var output = new List<object>();
string[] stages = ["Before", "After", "PreSave", "Saved", "Post"];
foreach (string role in new[] { "Host", "Join" })
{
    SortedDictionary<string, JsonElement> previous = null;
    string previousStage = null;
    foreach (var stage in stages)
    {
        var tag = trial.GetProperty(stage).GetString();
        var state = Read(Path.Combine(results, $"npc99-{tag}-{role}", "readback.json"));
        var personal = state.GetProperty("Personal");
        var rows = personal.GetProperty("GraphEntries").EnumerateArray()
            .Select(row => row.GetString()!).Order(StringComparer.Ordinal).ToArray();
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, true))
            foreach (string row in rows) writer.Write(row);
        var digest = Convert.ToHexString(SHA256.HashData(bytes.ToArray()));
        if (rows.Length != personal.GetProperty("GraphRows").GetInt32() ||
            digest != personal.GetProperty("GraphDigest").GetString())
            throw new InvalidDataException($"Graph rows differ from the native observer digest for {tag}/{role}");
        var current = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (string raw in rows)
        {
            var row = JsonSerializer.Deserialize<JsonElement>(raw);
            current.Add(row[0].GetString() + "/" + row[1].GetRawText(), row);
        }
        if (previous != null)
        {
            var changes = new List<object>();
            foreach (var key in previous.Keys.Union(current.Keys).Order(StringComparer.Ordinal))
            {
                bool before = previous.TryGetValue(key, out var a), after = current.TryGetValue(key, out var b);
                if (!before || !after)
                {
                    changes.Add(new { Key = key, Change = before ? "removed" : "added", Row = before ? a : b });
                    continue;
                }
                string[] fields = a[0].GetString() == "graph"
                    ? ["State", "noteActive", "note", "LastPlayTime", "OpenedTime", "LimitQuaterFrom", "TimeLimitSaveID", "TimeLimitQuaterStart", "choiceTurnOff"]
                    : a[0].GetString() == "null" ? [] : ["values"];
                if (a.GetArrayLength() != fields.Length + 2 || b.GetArrayLength() != fields.Length + 2)
                    throw new InvalidDataException($"Unexpected observer schema at {key}");
                for (int i = 0; i < fields.Length; i++)
                    if (!JsonElement.DeepEquals(a[i + 2], b[i + 2]))
                        changes.Add(new { Key = key, Field = fields[i], Before = a[i + 2], After = b[i + 2] });
            }
            output.Add(new { Role = role, From = previousStage, To = stage, Changes = changes });
        }
        previous = current;
        previousStage = stage;
    }
}
File.WriteAllText(args[1], JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
static JsonElement Read(string path) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path));
