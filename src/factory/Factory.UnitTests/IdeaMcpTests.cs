using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

public class IdeaMcpTests : CommandTestBase
{
    public IdeaMcpTests() => Paths.ScriptsDir.Returns(FactoryPaths.FindScripts(AppContext.BaseDirectory)!);

    private readonly IFactoryStore _store = Substitute.For<IFactoryStore>();

    private string SessionFile => Path.Combine(Home, "sessions", "S-001", "session.json");

    private List<JsonObject> Talk(params string[] requests)
    {
        var stdout = new StringWriter();
        Assert.Equal(0, new IdeaMcpCommand(new IdeaFiles(Paths, Files), _store, [_edit]).Run(["S-001"], new StringReader(string.Join("\n", requests)), stdout, new StringWriter()));
        return [.. stdout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!.AsObject())];
    }

    private readonly ICommand _edit = Substitute.For<ICommand>();

    /// <summary>Spec 40, U1: a spec left as Not yet is a backlog job, and Claude can still change it.</summary>
    [Fact]
    public void Revising_a_spec_left_as_not_yet_edits_its_job_and_a_refusal_changes_nothing()
    {
        const string session = """{"id":"S-001","target":"a/b","idea":"I-001","specs":[{"k":1,"title":"a","decision":"backlog","job":"J-012"}]}""";
        Files.Put(SessionFile, session);
        var spec = Path.Combine(Home, "ideas", "I-001", "spec-1.md");
        var board = new FakeSession(JsonNode.Parse("""{"jobs":[{"id":"J-012","stage":"backlog"}],"ideas":[]}""")!.AsObject());
        _store.Open().Returns(board);
        _edit.Name.Returns("edit-spec");
        string? sent = null;
        _edit.Run(Arg.Any<CommandArgs>(), board).Returns(
            _ => throw new FactoryException("edit-spec refused"),
            c => { sent = $"{c.Arg<CommandArgs>().Arg(1)} {Files.Text(c.Arg<CommandArgs>().Named("File"))!.Trim()}"; return CommandResult.Ok(); });
        var revise = Call(1, "revise_spec", """{"k":1,"markdown":"# Spec: Better"}""");

        Assert.Equal("edit-spec refused", (string?)Talk(revise)[0]["result"]!["content"]![0]!["text"]);
        Assert.Null(Files.Text(spec));
        Assert.Equal("spec 1 revised", (string?)Talk(revise)[0]["result"]!["content"]![0]!["text"]);

        Assert.Equal("J-012 # Spec: Better", sent);
        Assert.Equal("# Spec: Better", Files.Text(spec)!.Trim());
        Assert.Equal("Better", (string?)JsonNode.Parse(Files.Text(SessionFile)!)!["specs"]![0]!["title"]);
    }

    private static string Call(int id, string name, string args) =>
        $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"tools/call","params":{"name":"{{{name}}}","arguments":{{{args}}}}}""";

    [Fact]
    public void Answers_initialize_and_lists_the_eleven_tools_and_ignores_notifications()
    {
        var r = Talk("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":"p","method":"ping"}""");

        Assert.Equal(3, r.Count);
        Assert.Equal(("2025-06-18", "factory"), ((string?)r[0]["result"]!["protocolVersion"], (string?)r[0]["result"]!["serverInfo"]!["name"]));
        Assert.Equal(["read_file", "list_dir", "grep", "submit_specs", "revise_spec", "write_prototype", "ask_questions", "propose_scaffold", "submit_brief", "submit_product", "submit_prototype"],
            r[1]["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!));
        Assert.All(r[1]["result"]!["tools"]!.AsArray(), t => Assert.Equal("object", (string?)t!["inputSchema"]!["type"]));
        Assert.Equal("p", (string?)r[2]["id"]);
    }

    [Fact]
    public void Propose_scaffold_offers_the_db_and_hosting_values_the_scaffold_check_accepts()
    {
        var r = Talk("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");

        var tool = r[0]["result"]!["tools"]!.AsArray().Single(t => (string?)t!["name"] == "propose_scaffold")!;
        Assert.Equal(["sqlite", "sqlserver", "postgres", "none"],
            tool["inputSchema"]!["properties"]!["db"]!["enum"]!.AsArray().Select(v => (string)v!));
        Assert.Equal(["containerapps", "appservice-free"],
            tool["inputSchema"]!["properties"]!["hosting"]!["enum"]!.AsArray().Select(v => (string)v!));
    }

    [Fact]
    public void An_unknown_method_and_a_bad_line_are_errors()
    {
        var r = Talk("""{"jsonrpc":"2.0","id":1,"method":"resources/list"}""", "{not json");

        Assert.Equal((-32601, -32700), ((int)r[0]["error"]!["code"]!, (int)r[1]["error"]!["code"]!));
    }

    [Fact]
    public void A_valid_ui_call_is_recorded_pending_and_every_call_after_it_in_the_turn_is_refused()
    {
        Files.Put(SessionFile, """{"id":"S-001","target":"a/b","pending":null}""");

        var r = Talk(Call(1, "submit_brief", $$"""{"markdown":{{Json(Brief)}}}"""), Call(2, "list_dir", "{}"));

        Assert.Equal((false, IdeaTools.Shown), ((bool)r[0]["result"]!["isError"]!, (string?)r[0]["result"]!["content"]![0]!["text"]));
        Assert.Equal((true, "your turn ended with submit_brief: stop now and wait for the human's answer"),
            ((bool)r[1]["result"]!["isError"]!, (string?)r[1]["result"]!["content"]![0]!["text"]));
        var s = JsonNode.Parse(Files.Text(SessionFile)!)!;
        Assert.Equal(Brief, (string?)s["pending"]!["input"]!["markdown"]);
        Assert.Equal("submit_brief", (string?)s["pending"]!["name"]);
    }

    [Theory]
    [InlineData("ask_questions", """{"questions":[]}""", "ask 1 to 4 questions")]
    [InlineData("ask_questions", """{"questions":[{"question":"q","options":[{"label":"a"}]}]}""", "every question needs text and at least 2 options")]
    [InlineData("submit_brief", "{}", "markdown is required")]
    [InlineData("propose_scaffold", """{"name":"t","resource":"T","db":"sqlite"}""", "ui is required")]
    [InlineData("propose_scaffold", """{"name":"t","resource":"T","db":"sqlite","ui":"react","repo":"Bad Name"}""", "repo is required: there is no target yet, so name a new lower-case GitHub repo")]
    public void A_malformed_ui_call_is_an_error_the_model_can_fix_and_records_nothing(string tool, string args, string error)
    {
        Files.Put(SessionFile, """{"id":"S-001","target":null,"pending":null}""");

        var r = Talk(Call(1, tool, args), Call(2, "submit_brief", $$"""{"markdown":{{Json(Brief)}}}"""));

        Assert.Equal((true, error), ((bool)r[0]["result"]!["isError"]!, (string?)r[0]["result"]!["content"]![0]!["text"]));
        Assert.False((bool)r[1]["result"]!["isError"]!);
    }

    private const string Product = "# Product: Todo\n## Home\n- Home: redirect: /todos\n## Prototype\n- Prototype: no - the template's list\n## Features\n### Add a todo\nType it in.\n";

    private const string Brief = "# Brief: x\n## Prototype\n- Prototype: no - no new screen\n";

    // Spec 30: a brief or a product without its Prototype decision is a tool error the model fixes.
    [Theory]
    [InlineData("""{"id":"S-001","target":"a/b"}""", "submit_brief", "# Brief: x\n", "the brief needs '## Prototype' with '- Prototype: yes - <why>' or '- Prototype: no - <why>'")]
    [InlineData("""{"id":"S-001","target":"a/b","kind":"repo"}""", "submit_product", "# Product: Todo\n## Home\n- Home: redirect: /todos\n## Features\n### Add a todo\nx\n", "the product needs '## Prototype' with '- Prototype: yes - <why>' or '- Prototype: no - <why>'")]
    public void A_brief_or_product_with_no_prototype_decision_is_an_error(string session, string tool, string markdown, string error)
    {
        Files.Put(SessionFile, session);

        var r = Talk(Call(1, tool, $$"""{"markdown":{{Json(markdown)}}}"""));

        Assert.Equal((true, error), ((bool)r[0]["result"]!["isError"]!, (string?)r[0]["result"]!["content"]![0]!["text"]));
    }

    [Fact]
    public void A_repo_session_submits_a_product_and_not_a_brief()
    {
        Files.Put(SessionFile, """{"id":"S-001","target":"a/b","kind":"repo","pending":null}""");

        var r = Talk(Call(1, "submit_brief", $$"""{"markdown":{{Json(Brief)}}}"""), Call(2, "submit_product", $$"""{"markdown":{{Json(Product)}}}"""));

        Assert.Equal((true, "this is a New repo session: call submit_product with the product document, not submit_brief"),
            ((bool)r[0]["result"]!["isError"]!, (string?)r[0]["result"]!["content"]![0]!["text"]));
        Assert.False((bool)r[1]["result"]!["isError"]!);
        Assert.Equal("submit_product", (string?)JsonNode.Parse(Files.Text(SessionFile)!)!["pending"]!["name"]);
    }

    private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    [Theory]
    [InlineData("""{"id":"S-001","target":"a/b","kind":"repo"}""", "# Product: Todo\n## Home\n- Home: redirect: /todos\n## Features\n", "product refused: list 1 to 10 features, each a ### heading under ## Features (it has 0)")]
    [InlineData("""{"id":"S-001","target":"a/b"}""", "# Product: Todo", "submit_product is only for a New repo session; call submit_brief")]
    public void A_product_the_rules_refuse_or_out_of_place_is_an_error(string session, string markdown, string error)
    {
        Files.Put(SessionFile, session);

        var r = Talk(Call(1, "submit_product", $$"""{"markdown":{{Json(markdown)}}}"""));

        Assert.Equal((true, error), ((bool)r[0]["result"]!["isError"]!, (string?)r[0]["result"]!["content"]![0]!["text"]));
    }

    private const string EpicMd = "# Epic: Goodbye modes\n## Features\n### Bye\nx\n### Wave\ny\n";

    [Theory]
    [InlineData("""{"id":"S-001","target":"a/b"}""", EpicMd, null)]
    [InlineData("""{"id":"S-001","target":"a/b"}""", "# Epic: X\n## Features\n### Only\nx\n", "epic refused: list 2 to 10 features, each a ### heading under ## Features (it has 1)")]
    [InlineData("""{"id":"S-001","target":"a/b","from":"I-004","feature":"Bye"}""", EpicMd, "this session is a feature of I-004, which is never promoted to an epic: keep it as one feature")]
    [InlineData("""{"id":"S-001","target":null,"newTarget":true}""", EpicMd, "an epic is only for an existing repo")]
    public void A_brief_may_carry_an_epic_on_an_existing_repo_only(string session, string epic, string? error)
    {
        Files.Put(SessionFile, session);

        var r = Talk(Call(1, "submit_brief", $$"""{"markdown":{{Json(Brief)}},"epic":{{Json(epic)}}}"""));

        Assert.Equal((error is not null, error ?? IdeaTools.Shown), ((bool)r[0]["result"]!["isError"]!, (string?)r[0]["result"]!["content"]![0]!["text"]));
    }

    [Fact]
    public void An_unknown_tool_or_a_missing_session_is_an_error_result()
    {
        Assert.Equal("no session S-001", (string?)Talk(Call(1, "list_dir", "{}"))[0]["result"]!["content"]![0]!["text"]);

        Files.Put(SessionFile, """{"id":"S-001"}""");
        Assert.Equal("unknown tool 'rm_rf'", (string?)Talk(Call(1, "rm_rf", "{}"))[0]["result"]!["content"]![0]!["text"]);
    }

    [Fact]
    public void Without_a_session_argument_it_refuses_to_start()
    {
        var err = new StringWriter();
        Assert.Equal(2, new IdeaMcpCommand(new IdeaFiles(Paths, Files), _store, [_edit]).Run([], TextReader.Null, new StringWriter(), err));
        Assert.Contains("usage: idea-mcp <session>", err.ToString());
    }
    // Spec 30: write_prototype asks the board whether the idea's prototype is approved, and stops once it is.
    [Theory]
    [InlineData(null, false)]
    [InlineData("approved", true)]
    public void Write_prototype_follows_the_boards_approval(string? prototype, bool refused)
    {
        Files.Put(SessionFile, """{"id":"S-001","target":"a/b","idea":"I-001"}""");
        Files.Put(Path.Combine(Home, "ideas", "I-001", "brief.md"), "# Brief: x\n## Prototype\n- Prototype: yes - a new screen\n");
        var board = FakeSession.With();
        board.Board["ideas"]!.AsArray().Add(new JsonObject { ["id"] = "I-001", ["status"] = "drafting", ["prototype"] = prototype });
        _store.Open().Returns(board);

        var r = Talk(Call(1, "write_prototype", """{"files":[{"path":"index.html","content":"<h1>x</h1>"}]}"""));

        Assert.Equal(refused, (bool)r[0]["result"]!["isError"]!);
        Assert.Equal(!refused, Files.Text(Path.Combine(Home, "ideas", "I-001", "prototype", "index.html")) is not null);
    }
}
