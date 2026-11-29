using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HerosAdventureCoop;

// Only names and key times from the pinned game's native PPtr animation bindings.
// Sprite pixels and materials are resolved from the running game's own resources.
internal static class NativeFrameCatalog
{
    private static readonly Lazy<Dictionary<string, string>> Rows = new(ReadRows);

    private static Dictionary<string, string> ReadRows()
    {
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = typeof(NativeFrameCatalog).Assembly.GetManifestResourceStream("Hero.NativeFrames")
            ?? throw new InvalidDataException("Missing native roaming frame metadata.");
        using var reader = new StreamReader(stream);
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            int split = line.IndexOf('|');
            if (split <= 0) throw new InvalidDataException("Invalid roaming animation entry.");
            string name = line.Substring(0, split), data = line.Substring(split + 1);
            if (rows.TryGetValue(name, out var old) && old != data) rows[name] = null;
            else rows[name] = data;
        }
        return rows;
    }

    internal static bool TryGet(string clip, out string[] frameNames, out float[] frameTimesSeconds)
    {
        frameNames = null;
        frameTimesSeconds = null;
        if (!Rows.Value.TryGetValue(clip, out var data) || data == null) return false;
        var entries = data.Split(',');
        frameNames = new string[entries.Length];
        frameTimesSeconds = new float[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            int split = entries[i].IndexOf('@');
            frameTimesSeconds[i] = float.Parse(entries[i].Substring(0, split), CultureInfo.InvariantCulture);
            frameNames[i] = entries[i].Substring(split + 1);
        }
        return true;
    }
}
