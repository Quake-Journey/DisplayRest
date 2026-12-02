using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DisplayRest;

internal static class ProfileIni
{
    private static readonly JsonSerializerOptions Values = new()
    {
        TypeInfoResolver = SettingsJson.Default, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static string Encode(ProfileDocument profile)
    {
        var root = JsonSerializer.SerializeToNode(profile, SettingsJson.Default.ProfileDocument)!.AsObject();
        var result = new StringBuilder("[PCRest]\r\nFormat=1\r\n");
        foreach (var section in new[] { "Settings", "Cores", "Recovery" })
        {
            result.Append("\r\n[").Append(section).Append("]\r\n");
            foreach (var (name, value) in root[section]!.AsObject())
                result.Append(name).Append('=').Append(value?.ToJsonString(Values) ?? "null").Append("\r\n");
        }
        return result.ToString();
    }

    internal static ProfileDocument Decode(string text)
    {
        // An empty PCRest.ini opts a fresh copy into portable mode at first start.
        if (string.IsNullOrWhiteSpace(text)) return new();
        var root = new JsonObject();
        JsonObject? current = null;
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } raw)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                string section = line[1..^1];
                if (section == "PCRest") { current = root; continue; }
                if (section is not ("Settings" or "Cores" or "Recovery") || root.ContainsKey(section))
                    throw new InvalidDataException("Invalid INI section.");
                root[section] = current = new JsonObject();
                continue;
            }
            int equals = line.IndexOf('=');
            if (current == null || equals <= 0) throw new InvalidDataException("Invalid INI entry.");
            string key = line[..equals].Trim();
            if (key.Length == 0 || current.ContainsKey(key) || (current == root && key != "Format"))
                throw new InvalidDataException("Invalid INI key.");
            current[key] = JsonNode.Parse(line[(equals + 1)..]);
        }
        if (!root.ContainsKey("Format") || !root.ContainsKey("Settings")) throw new InvalidDataException("Missing INI header or settings.");
        return (root.Deserialize(SettingsJson.Default.ProfileDocument) ?? throw new InvalidDataException()).Validate();
    }
}
