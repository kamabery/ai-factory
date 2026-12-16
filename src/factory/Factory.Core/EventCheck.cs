using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace Factory.Core;

/// <summary>
/// <c>factory check events</c>'s rules (contract, "factory commands", spec 29): <c>events/asyncapi.yaml</c> declares sound
/// CloudEvents, none of them broke against the base, and the code names them only through the generated contracts.
/// </summary>
public static partial class EventCheck
{
    public const string Manifest = "events/asyncapi.yaml";

    /// <summary>What a pass with no document prints.</summary>
    public const string NoManifest = "events: no events/asyncapi.yaml, nothing to check";

    private static readonly string[] Attributes = ["type", "source", "dataschema"];

    /// <summary>The schema keywords that say nothing about a value, so changing one breaks nobody.</summary>
    private static readonly string[] Prose = ["title", "description", "examples", "default", "$comment"];

    /// <param name="head">The clone's document, null when it has none.</param>
    /// <param name="base">The document where the branch left its base, null when there is none to compare with.</param>
    /// <param name="sources">The source files <see cref="FlagCheck.IsScanned"/> lets through.</param>
    public static EventCheckResult Check(EventCheckRequest request, EventFiles? head, EventFiles? @base, IReadOnlyList<FlagSource> sources)
    {
        if (head is null) return new(request.Events.Count == 0 ? [] : [Failed("does not exist")], []);
        var failures = new List<string>();
        if (Messages(head.Spec, failures) is not { } messages) return new(failures, []);

        var types = new List<string>();
        var events = new List<EventDeclaration>();
        foreach (var (name, message) in messages)
        {
            if (Read(name, message, head, failures, out var type) is { } e) events.Add(e);
            if (type is not null) types.Add(type);
        }
        failures.AddRange(types.GroupBy(t => t, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => Failed($"declares the type '{g.Key}' more than once")));

        var declared = types.Distinct(StringComparer.Ordinal).ToList();
        var old = Base(@base);
        foreach (var e in events)
            if (old.FirstOrDefault(o => o.Type == e.Type) is { } was)
                failures.AddRange(Breaks(was, e).Select(change => Failed($"breaks '{e.Type}': {change}; a breaking change is a new {Next(e.Type)} message")));

        failures.AddRange(Literals(declared, sources));
        failures.AddRange(request.Events.Where(t => !declared.Contains(t)).Distinct().Select(t => Failed($"has no '{t}', which --event names")));

        List<string> warnings =
        [
            .. old.Where(o => !declared.Contains(o.Type)).Select(o => Warning($"no longer has '{o.Type}'; nothing may still consume it")),
            .. events.Where(e => !sources.Any(s => Regex.IsMatch(s.Text, $@"\b{e.ClrName}\b"))).Select(e => Warning($"has '{e.Type}', published and consumed nowhere")),
        ];
        return new(failures, warnings);
    }

    /// <summary>The document's messages by name; null, with the one failure added, for a document that is not AsyncAPI 3.</summary>
    private static List<(string Name, Dictionary<object, object?> Message)>? Messages(string spec, List<string> failures)
    {
        object? root;
        try { root = new DeserializerBuilder().Build().Deserialize<object?>(spec); }
        catch (YamlException e) { failures.Add(Failed($"is not valid YAML: {e.Message.ReplaceLineEndings(" ")}")); return null; }
        if (root is Dictionary<object, object?> doc && doc.GetValueOrDefault("asyncapi") is string v && v.StartsWith("3.", StringComparison.Ordinal))
            return [.. Map(Map(doc, "components"), "messages").Select(m => ((string)m.Key, m.Value as Dictionary<object, object?> ?? []))];
        failures.Add(Failed("is not an AsyncAPI 3 document"));
        return null;
    }

    /// <summary>One message, or null with its failures added. <paramref name="type"/> is the type it declares, sound or not.</summary>
    private static EventDeclaration? Read(string name, Dictionary<object, object?> message, EventFiles files, List<string> failures, out string? type)
    {
        var before = failures.Count;
        void Fail(string what) => failures.Add(Failed(what));

        if (!IsType(name)) Fail($"message '{name}' is not named <resource>.<past-tense>.v<n>");
        var attributes = Map(Map(message, "headers"), "properties");
        var missing = Attributes.Where(a => string.IsNullOrEmpty(Const(attributes, a))).ToList();
        if (missing.Count > 0) Fail($"message '{name}' has no {Join(missing)} const{(missing.Count > 1 ? "s" : "")} in headers.properties");
        type = Const(attributes, "type");
        if (!string.IsNullOrEmpty(type) && type != name) Fail($"message '{name}' has the type '{type}'");

        if (Map(message, "payload").GetValueOrDefault("$ref") is not string reference)
        {
            Fail($"message '{name}' has no payload $ref");
            return null;
        }
        var path = "events/" + (reference.StartsWith("./", StringComparison.Ordinal) ? reference[2..] : reference);
        // A schema stays in events/: a path that climbs out of it is as good as missing.
        if (path.Split('/', '\\').Contains("..") || files.Read(path) is not { } text) { Fail($"message '{name}': {path} does not exist"); return null; }
        var payload = Schema(text, out var why);
        if (payload is not { } p) { Fail($"message '{name}': {path} {why}"); return null; }
        return failures.Count == before ? new EventDeclaration(name, p.Properties, p.Required) : null;
    }

    private static (Dictionary<string, string> Properties, List<string> Required)? Schema(string text, out string why)
    {
        why = "is not an object schema with properties";
        JsonElement root;
        try { root = JsonDocument.Parse(text).RootElement; }
        catch (JsonException e) { why = $"is not valid JSON: {e.Message}"; return null; }
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "object"
            || !root.TryGetProperty("properties", out var declared) || declared.ValueKind != JsonValueKind.Object
            || declared.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.Object)) return null;

        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in declared.EnumerateObject()) properties[p.Name] = Canonical(p.Value);

        List<string> required = [];
        if (root.TryGetProperty("required", out var names))
        {
            if (names.ValueKind != JsonValueKind.Array || names.EnumerateArray().Any(n => n.ValueKind != JsonValueKind.String)) return null;
            required = [.. names.EnumerateArray().Select(n => n.GetString()!)];
        }
        if (required.FirstOrDefault(n => !properties.ContainsKey(n)) is { } undeclared) { why = $"requires '{undeclared}', which it does not declare"; return null; }
        return (properties, required);
    }

    /// <summary>A property's schema as text that two schemas share when they accept the same values: keys sorted, prose left out.</summary>
    private static string Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", e.EnumerateObject().Where(p => !Prose.Contains(p.Name))
            .OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", e.EnumerateArray().Select(Canonical)) + "]",
        _ => e.GetRawText(),
    };

    /// <summary>The base's sound events. Its faults are not this branch's, so they are dropped.</summary>
    private static List<EventDeclaration> Base(EventFiles? files)
    {
        var ignored = new List<string>();
        return files is null || Messages(files.Spec, ignored) is not { } messages ? []
            : [.. messages.Select(m => Read(m.Name, m.Message, files, ignored, out _)).OfType<EventDeclaration>()];
    }

    private static IEnumerable<string> Breaks(EventDeclaration was, EventDeclaration now)
    {
        foreach (var (name, schema) in was.Properties)
            if (!now.Properties.TryGetValue(name, out var s)) yield return $"'{name}' was removed";
            else if (s != schema) yield return $"'{name}' changed type";
        foreach (var name in now.Required.Except(was.Required)) yield return $"'{name}' is now required";
        foreach (var name in was.Required.Except(now.Required).Where(now.Properties.ContainsKey)) yield return $"'{name}' is no longer required";
    }

    /// <summary>The first hand-written string that is exactly a declared type, for each type. Prose that mentions one is not.</summary>
    private static IEnumerable<string> Literals(List<string> declared, IReadOnlyList<FlagSource> sources)
    {
        var code = sources.Where(s => s.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || s.Path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var type in declared)
            foreach (var s in code)
            {
                var line = Array.FindIndex(s.Text.Split('\n'), l => l.Contains($"\"{type}\"", StringComparison.Ordinal));
                if (line < 0) continue;
                yield return Failed($"'{type}' is written as a string in {s.Path}:{line + 1}; use CloudEventTypes");
                break;
            }
    }

    /// <summary>The next version of a type, as <c>.v2</c> for <c>todo.completed.v1</c>.</summary>
    private static string Next(string type) => $".v{int.Parse(type[(type.LastIndexOf(".v", StringComparison.Ordinal) + 2)..], System.Globalization.CultureInfo.InvariantCulture) + 1}";

    private static string Join(List<string> names) => names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    private static string? Const(Dictionary<object, object?> attributes, string name) => Map(attributes, name).GetValueOrDefault("const") as string;

    private static Dictionary<object, object?> Map(Dictionary<object, object?> parent, string key) => parent.GetValueOrDefault(key) as Dictionary<object, object?> ?? [];

    private static string Failed(string what) => $"check failed: {Manifest} {what}";

    private static string Warning(string what) => $"check warning: {Manifest} {what}";

    /// <summary>Whether <paramref name="type"/> is named as an integration event is: <c>&lt;resource&gt;.&lt;past-tense&gt;.v&lt;n&gt;</c>.</summary>
    public static bool IsType(string type) => VersionedType().IsMatch(type);

    // The template's generator takes exactly these names.
    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)*\.v[1-9][0-9]{0,8}$")]
    private static partial Regex VersionedType();
}
