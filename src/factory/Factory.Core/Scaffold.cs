using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>A bootstrap's (and the canary's) scaffold options (contract, "Targets"): factory.ps1's Test-Scaffold.</summary>
public static partial class Scaffold
{
    /// <summary>The last command of an <c>appservice-free</c> scaffold: the factory CLI, which the canary runs in process.</summary>
    public const string HostingCommand = "factory scaffold-hosting appservice-free";
    public const string EntraCommand = "factory scaffold-entra";
    public const string EventsCommand = "factory scaffold-events";

    /// <summary>The <c>db</c> values, in the order the idea session offers them.</summary>
    public static readonly IReadOnlyList<string> Dbs = ["sqlite", "sqlserver", "postgres", "none"];
    private static readonly string[] Uis = ["react", "blazor", "blazor-maui", "none"];

    /// <summary>Null for valid options, or why they are refused. Name, resource, db and ui compare with case.</summary>
    public static string? Error(JsonNode? sc)
    {
        if (sc is not JsonObject o) return "the scaffold options must be a JSON object";
        var name = PsJsonReader.Text(o["name"]);
        var resource = PsJsonReader.Text(o["resource"]);
        if (!Name().IsMatch(name)) return $"scaffold name '{name}' must be lower-case letters and digits, starting with a letter";
        if (!Resource().IsMatch(resource)) return $"scaffold resource '{resource}' must be PascalCase";
        // --resource renames the sample's WidgetsController; as Flag it lands on the feature-flag API's FlagsController.
        if (resource == "Flag") return "scaffold resource 'Flag' is taken by the templates' feature-flag API (FlagsController); name the resource something else";
        if (PsJsonReader.Str(o["db"]) is not { } db || !Dbs.Contains(db, StringComparer.Ordinal)) return $"scaffold db '{PsJsonReader.Text(o["db"])}' must be sqlite, sqlserver, postgres or none";
        if (PsJsonReader.Str(o["ui"]) is not { } ui || !Uis.Contains(ui, StringComparer.Ordinal)) return $"scaffold ui '{PsJsonReader.Text(o["ui"])}' must be react, blazor, blazor-maui or none";
        if (o.ContainsKey("events") && !IsBool(o["events"])) return "scaffold events must be true or false";
        if (PsJsonReader.Truthy(o["events"]) && PsJsonReader.Is(db, "none")) return "scaffold events needs a database for its event store, and db none has none";
        if (o.ContainsKey("auth") && !IsBool(o["auth"])) return "scaffold auth must be true or false";
        if (o.ContainsKey("auth") && PsJsonReader.Truthy(o["auth"]) && PsJsonReader.Is(ui, "none"))
            return "scaffold auth needs a web front end (react, blazor or blazor-maui) for sign-in to redirect back to";
        if (!o.ContainsKey("hosting")) return null;
        if (PsJsonReader.Str(o["hosting"]) is not { } hosting || !ScaffoldHosting.Values.Contains(hosting, StringComparer.Ordinal))
            return $"scaffold hosting '{PsJsonReader.Text(o["hosting"])}' must be containerapps or appservice-free";
        if (hosting != ScaffoldHosting.AppServiceFree) return null;
        // The template's IaC/guards.tf refuses these two; the factory says so before a bootstrap job is made.
        if (PsJsonReader.Is(db, "sqlite")) return "scaffold hosting appservice-free takes db none, postgres or sqlserver: sqlite's file share mounts into Container Apps";
        if (PsJsonReader.Truthy(o["events"])) return "scaffold hosting appservice-free hosts the API alone, and events need containerapps";
        return null;
    }

    /// <summary>
    /// factory.ps1's Scaffold-Commands: the commands that scaffold a project from the templates, in order. A
    /// bootstrap job's builder and the canary run the same ones; auth comes after the front end it reads, and hosting last.
    /// </summary>
    public static IReadOnlyList<string> Commands(JsonObject sc)
    {
        List<string> cmds = [$"dotnet new aspire-base -n {PsJsonReader.Text(sc["name"])} -o . --dbProvider {PsJsonReader.Text(sc["db"])} --resource {PsJsonReader.Text(sc["resource"])}"];
        var ui = PsJsonReader.Str(sc["ui"]);
        if (PsJsonReader.Is(ui, "react")) cmds.Add("aspire-addon add ui-react");
        else if (PsJsonReader.Is(ui, "blazor")) cmds.Add("aspire-addon add ui-blazor --web true --maui false");
        else if (PsJsonReader.Is(ui, "blazor-maui")) cmds.Add("aspire-addon add ui-blazor --web true --maui true");
        if (PsJsonReader.Truthy(sc["events"])) cmds.AddRange(["aspire-addon add events", EventsCommand]);
        if (PsJsonReader.Truthy(sc["auth"])) cmds.AddRange(["aspire-addon add auth", EntraCommand]);
        if (PsJsonReader.Is(PsJsonReader.Str(sc["hosting"]), ScaffoldHosting.AppServiceFree)) cmds.Add(HostingCommand);
        return cmds;
    }

    private static bool IsBool(JsonNode? n) => n is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False;

    [GeneratedRegex("^[a-z][a-z0-9]*$")] private static partial Regex Name();
    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$")] private static partial Regex Resource();
}
