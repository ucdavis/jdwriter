using System.Text.Json.Nodes;

namespace Server.Core.Ingest;

/// <summary>
/// <see cref="PersonalInfo"/> over every string value of a JSON document: what a JD's text is cleaned
/// of, cleaned from text kept as JSON (a builder's saved screen, a department template's envelope).
/// Names and structure are kept; only string values change.
/// </summary>
public static class JsonPersonalInfo
{
    /// <summary>The cleaned JSON and how many details were removed. The same string comes back when none were.</summary>
    public static (string Json, int Removed) Remove(string json) => Remove(JsonNode.Parse(json), json);

    /// <summary>As <see cref="Remove(string)"/>, on a document already parsed (and changed in place).</summary>
    public static (string Json, int Removed) Remove(JsonNode? root, string? original = null)
    {
        var removed = CleanStrings(root);
        return (removed == 0 && original != null ? original : root?.ToJsonString() ?? "null", removed);
    }

    /// <summary>Cleans every string value in place; a node is never moved, only a string replaced.</summary>
    private static int CleanStrings(JsonNode? node)
    {
        var removed = 0;
        if (node is JsonObject obj)
        {
            foreach (var name in obj.Select(p => p.Key).ToList())
            {
                var child = obj[name];
                if (child is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    var r = PersonalInfo.Remove(text);
                    if (r.Removed > 0)
                    {
                        obj[name] = r.Text;
                        removed += r.Removed;
                    }
                }
                else
                {
                    removed += CleanStrings(child);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++)
            {
                var child = arr[i];
                if (child is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    var r = PersonalInfo.Remove(text);
                    if (r.Removed > 0)
                    {
                        arr[i] = r.Text;
                        removed += r.Removed;
                    }
                }
                else
                {
                    removed += CleanStrings(child);
                }
            }
        }

        return removed;
    }
}
