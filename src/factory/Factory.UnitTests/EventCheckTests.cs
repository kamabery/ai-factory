using Factory.Core;

namespace Factory.UnitTests;

/// <summary><c>factory check events</c>'s rules (contract, "factory commands", spec 29): the AsyncAPI document, its schemas, its base and the code.</summary>
public class EventCheckTests
{
    private const string Type = "todo.completed.v1";
    private const string Schema = """
        { "type": "object", "required": ["todoId"], "properties": { "todoId": { "type": "string", "format": "uuid" }, "note": { "type": "string" } } }
        """;

    private static readonly FlagSource[] Handles = [new("src/todo.events/Complete.cs", "yield return new TodoCompletedV1(id);\n")];

    private static string Message(string name, string? type = null, string? payload = null) => $"""
            {name}:
              headers:
                properties:
                  type: {"{"} const: {type ?? name} {"}"}
                  source: {"{"} const: /todo.events {"}"}
                  dataschema: {"{"} const: 'urn:schema:todo.events:{name}' {"}"}
              payload:
                $ref: {payload ?? $"./schemas/{name}.json"}
        """;

    private static string Spec(params string[] messages) =>
        "asyncapi: 3.0.0\ncomponents:\n  messages:\n" + string.Join("\n", messages).ReplaceLineEndings("\n") + "\n";

    private static EventFiles Files(string spec, params (string Path, string Text)[] files) =>
        new(spec, p => files.FirstOrDefault(f => f.Path == p).Text);

    private static EventFiles Todo(string schema = Schema) => Files(Spec(Message(Type)), ($"events/schemas/{Type}.json", schema));

    private static EventCheckResult Check(EventFiles? head, EventFiles? @base = null, IReadOnlyList<FlagSource>? sources = null, params string[] args) =>
        EventCheck.Check(EventCheckRequest.Parse(["events", .. args]), head, @base, sources ?? Handles);

    private static void Fails(EventCheckResult r, params string[] whats) =>
        Assert.Equal(whats.Select(w => $"check failed: events/asyncapi.yaml {w}"), r.Failures);

    private static string Refusal(params string[] args) =>
        Assert.Throws<FactoryException>(() => EventCheckRequest.Parse(args)) is var e && e.ExitCode == 2 ? e.Message : $"exit {e.ExitCode}";

    [Fact]
    public void A_sound_document_whose_event_the_code_uses_passes()
    {
        var r = Check(Todo(), Todo(), null, "--event", Type);

        Assert.Empty(r.Failures);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void With_no_document_only_a_named_event_fails()
    {
        Assert.Empty(Check(null).Failures);
        Fails(Check(null, args: ["--event", Type]), "does not exist");
    }

    [Fact]
    public void Unreadable_yaml_fails_once()
    {
        Assert.StartsWith("check failed: events/asyncapi.yaml is not valid YAML: ", Assert.Single(Check(Files("a: [1\nb: }"), args: ["--event", Type]).Failures));
    }

    [Theory]
    [InlineData("asyncapi: 2.6.0\n")]
    [InlineData("openapi: 3.0.0\n")]
    [InlineData("- a\n")]
    [InlineData("")]
    public void Anything_but_an_asyncapi_3_document_fails_once(string spec)
    {
        Fails(Check(Files(spec), args: ["--event", Type]), "is not an AsyncAPI 3 document");
    }

    [Theory]
    [InlineData("todo.completed")]
    [InlineData("todo.completed.v0")]
    [InlineData("Todo.Completed.v1")]
    [InlineData("v1")]
    public void A_message_not_named_with_its_version_fails(string name)
    {
        var r = Check(Files(Spec(Message(name)), ($"events/schemas/{name}.json", Schema)));

        Assert.Contains($"check failed: events/asyncapi.yaml message '{name}' is not named <resource>.<past-tense>.v<n>", r.Failures);
    }

    [Fact]
    public void A_message_missing_cloudevents_attributes_names_them()
    {
        Fails(Check(Files($"asyncapi: 3.0.0\ncomponents:\n  messages:\n    {Type}:\n      headers:\n        properties:\n          source: {{ const: /x }}\n      payload:\n        $ref: ./s.json\n",
                ("events/s.json", Schema))),
            $"message '{Type}' has no type and dataschema consts in headers.properties");
    }

    [Fact]
    public void A_message_whose_type_is_not_its_name_fails_and_a_type_declared_twice_fails()
    {
        var spec = Spec(Message(Type), Message("todo.closed.v1", Type, $"./schemas/{Type}.json"));

        Fails(Check(Files(spec, ($"events/schemas/{Type}.json", Schema))), $"message 'todo.closed.v1' has the type '{Type}'", $"declares the type '{Type}' more than once");
    }

    [Fact]
    public void A_missing_payload_or_schema_file_fails()
    {
        var noPayload = Message(Type).Split("payload:")[0];

        Fails(Check(Files(Spec(noPayload))), $"message '{Type}' has no payload $ref");
        Fails(Check(Files(Spec(Message(Type)))), $"message '{Type}': events/schemas/{Type}.json does not exist");
        Fails(Check(Files(Spec(Message(Type, payload: "../../secret.json")), ("secret.json", Schema))), $"message '{Type}': events/../../secret.json does not exist");
    }

    [Fact]
    public void A_schema_that_is_not_an_object_with_its_required_properties_fails()
    {
        Assert.StartsWith($"check failed: events/asyncapi.yaml message '{Type}': events/schemas/{Type}.json is not valid JSON: ", Assert.Single(Check(Todo("{")).Failures));
        foreach (var bad in new[] { "[]", """{ "type": "string" }""", """{ "type": "object" }""", """{ "type": "object", "properties": { "a": 1 } }""", """{ "type": "object", "properties": {}, "required": "a" }""" })
            Fails(Check(Todo(bad)), $"message '{Type}': events/schemas/{Type}.json is not an object schema with properties");
        Fails(Check(Todo("""{ "type": "object", "required": ["id"], "properties": { "a": { "type": "string" } } }""")),
            $"message '{Type}': events/schemas/{Type}.json requires 'id', which it does not declare");
    }

    [Theory]
    [InlineData("""{ "type": "object", "required": ["todoId"], "properties": { "todoId": { "type": "string", "format": "uuid" } } }""", "'note' was removed")]
    [InlineData("""{ "type": "object", "required": ["todoId"], "properties": { "todoId": { "type": "string" }, "note": { "type": "string" } } }""", "'todoId' changed type")]
    [InlineData("""{ "type": "object", "required": ["todoId", "note"], "properties": { "todoId": { "type": "string", "format": "uuid" }, "note": { "type": "string" } } }""", "'note' is now required")]
    [InlineData("""{ "type": "object", "required": ["todoId", "by"], "properties": { "todoId": { "type": "string", "format": "uuid" }, "note": { "type": "string" }, "by": { "type": "string" } } }""", "'by' is now required")]
    [InlineData("""{ "type": "object", "properties": { "todoId": { "type": "string", "format": "uuid" }, "note": { "type": "string" } } }""", "'todoId' is no longer required")]
    public void A_breaking_change_to_an_existing_event_fails(string schema, string change)
    {
        Fails(Check(Todo(schema), Todo()), $"breaks '{Type}': {change}; a breaking change is a new .v2 message");
    }

    [Fact]
    public void A_new_optional_property_new_prose_and_another_key_order_pass()
    {
        const string wider = """
            { "type": "object", "title": "New", "required": ["todoId"], "properties": { "by": { "type": "string" },
              "note": { "description": "Why", "type": "string" }, "todoId": { "format": "uuid", "type": "string", "examples": ["x"] } } }
            """;

        Assert.Empty(Check(Todo(wider), Todo()).Failures);
    }

    [Fact]
    public void A_new_version_beside_the_old_one_passes_and_a_retired_event_only_warns()
    {
        var v2 = Files(Spec(Message(Type), Message("todo.completed.v2")), ($"events/schemas/{Type}.json", Schema),
            ("events/schemas/todo.completed.v2.json", """{ "type": "object", "required": ["id"], "properties": { "id": { "type": "string" } } }"""));
        FlagSource[] both = [.. Handles, new("src/b.cs", "new TodoCompletedV2(id)")];

        var beside = Check(v2, Todo(), both);
        var retired = Check(Todo(), v2);

        Assert.Equal((0, 0), (beside.Failures.Count, beside.Warnings.Count));
        Assert.Empty(retired.Failures);
        Assert.Equal(["check warning: events/asyncapi.yaml no longer has 'todo.completed.v2'; nothing may still consume it"], retired.Warnings);
    }

    [Fact]
    public void A_base_that_cannot_be_read_is_not_compared()
    {
        Assert.Empty(Check(Todo(), Files("a: [1\nb: }")).Failures);
        Assert.Empty(Check(Todo(), Files(Spec(Message(Type)))).Failures);
        Assert.Empty(Check(Todo(), Todo("{")).Failures);
    }

    [Fact]
    public void A_type_written_as_a_string_fails_and_prose_that_mentions_one_passes()
    {
        FlagSource[] sources =
        [
            .. Handles,
            new("src/a.cs", "// \"x\"\nif (e.Type == \"todo.completed.v1\") { }\n"),
            new("src/b.cs", "[EndpointSummary(\"Completes it; publishes todo.completed.v1\")]\n"),
            new("src/c.ts", "const t = 'todo.completed.v1';\n"),
        ];

        Fails(Check(Todo(), sources: sources), $"'{Type}' is written as a string in src/a.cs:2; use CloudEventTypes");
    }

    [Fact]
    public void An_event_no_code_uses_only_warns()
    {
        var r = Check(Todo(), sources: [new FlagSource("src/a.cs", "class TodoCompletedV10 { }")]);

        Assert.Empty(r.Failures);
        Assert.Equal([$"check warning: events/asyncapi.yaml has '{Type}', published and consumed nowhere"], r.Warnings);
    }

    [Fact]
    public void An_event_the_gate_names_must_be_declared()
    {
        Fails(Check(Todo(), args: ["--event", Type, "--event", "todo.closed.v1"]), "has no 'todo.closed.v1', which --event names");
    }

    [Fact]
    public void A_usage_error_is_refused()
    {
        Assert.Equal("check refused: --event needs a value", Refusal("events", "--event"));
        Assert.Equal("check refused: unknown option '--flag'", Refusal("events", "--flag", "x"));
        Assert.Equal("check refused: unexpected argument 'x'", Refusal("events", "x"));
    }
}
