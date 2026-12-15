using System.Text.Json.Nodes;

namespace Factory.Core;

/// <summary>
/// A human's changes to a list epic's features, kept on the epic idea as <c>edits</c> until a feature's PR carries them
/// (contract, "Ideas", "Changing a feature", spec 32).
/// </summary>
public static class FeatureEdits
{
    /// <summary>One edit: the feature as it is, and its new heading and text, or neither when it is deleted.</summary>
    public static JsonObject Edit(ProductFeature now, ProductFeature? next)
    {
        var e = new JsonObject { ["heading"] = now.Heading, ["was"] = now.Text };
        if (next is not null) { e["newHeading"] = next.Heading; e["text"] = next.Text; }
        return e;
    }

    /// <summary>A feature's new section, one ### heading and its text, or null: anything else would change the list around it.</summary>
    public static ProductFeature? Section(string text) =>
        PsText.Lines(text).Count(l => ProductText.Section().IsMatch(l) || ProductText.Feature().IsMatch(l)) == 1
        && ProductText.Parse($"## Features\n{text}").Features is [{ Heading.Length: > 0, Text.Length: > 0 } f] ? f : null;

    /// <summary>
    /// The document with the edits applied in order; the same string when none did. One applies only to a feature that still
    /// has the heading and the text it was made on: a merged edit does nothing, and a newer text in the document wins.
    /// </summary>
    public static string Apply(string text, JsonArray? edits)
    {
        var lines = PsText.Lines(text).ToList();
        var changed = false;
        foreach (var e in (edits ?? []).OfType<JsonObject>()) changed |= ApplyOne(lines, e);
        return changed ? PsText.Content(lines, text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n") : text;
    }

    private static bool ApplyOne(List<string> lines, JsonObject e)
    {
        var inFeatures = false;
        for (var i = 0; i < lines.Count; i++)
        {
            if (ProductText.Section().Match(lines[i]) is { Success: true } s) { inFeatures = ProductText.IsFeatures(s); continue; }
            if (!inFeatures || ProductText.Feature().Match(lines[i]) is not { Success: true } f || !ProductText.SameHeading(f.Groups[1].Value, PsJsonReader.Str(e["heading"]))) continue;
            var end = i + 1;
            while (end < lines.Count && !ProductText.Section().IsMatch(lines[end]) && !ProductText.Feature().IsMatch(lines[end])) end++;
            if (string.Join('\n', lines[(i + 1)..end]).Trim() != PsJsonReader.Text(e["was"])) return false;
            var last = end == lines.Count;
            lines.RemoveRange(i, end - i);
            if (PsJsonReader.Str(e["newHeading"]) is { Length: > 0 } heading)
                lines.InsertRange(i, [$"### {heading}", .. PsText.Lines(PsJsonReader.Text(e["text"])), .. last ? Array.Empty<string>() : [""]]);
            return true;
        }
        return false;
    }
}
