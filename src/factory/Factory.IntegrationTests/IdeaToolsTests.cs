using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Store;
using Microsoft.Extensions.Options;

namespace Factory.IntegrationTests;

/// <summary>The idea tools on a real disk: the fence, the read tools, and the spec tools' files.</summary>
public sealed class IdeaToolsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly IdeaFiles _files;
    private readonly string _target;

    public IdeaToolsTests()
    {
        var paths = new FactoryPaths(Options.Create(new FactoryOptions { Home = _dir["state"], Scripts = FactoryPaths.FindScripts(AppContext.BaseDirectory) }),
            new GitClient(new ProcessRunner()));
        _files = new IdeaFiles(paths, new FileStore());
        _target = Directory.CreateDirectory(_dir["target"]).FullName;
        Directory.CreateDirectory(Path.Combine(_target, "docs"));
        Directory.CreateDirectory(Path.Combine(_target, "node_modules"));
        File.WriteAllText(Path.Combine(_target, "README.md"), "the readme");
        File.WriteAllText(Path.Combine(_target, "docs", "DESIGN.md"), "# Design\nUse the Button component.");
        File.WriteAllText(Path.Combine(_target, "node_modules", "x.js"), "Button");
        File.WriteAllText(_dir["outside.txt"], "secret");
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":null,"specs":[]}""");
    }

    public void Dispose() => _dir.Dispose();

    private void Session(string json) =>
        _files.SaveSession("S-001", JsonNode.Parse(json.Replace("CHECKOUT", _target.Replace("\\", "\\\\")))!.AsObject());

    private bool _approved;
    private string _ideas = "[]";

    private JsonObject Board() => JsonNode.Parse(_approved ? """{"jobs":[],"ideas":[{"id":"I-001","prototype":"approved"}]}""" : $$"""{"jobs":[],"ideas":{{_ideas}}}""")!.AsObject();

    private ToolAnswer Call(string name, string input) => new IdeaTools(_files, "S-001", Board).Call(name, JsonNode.Parse(input)!.AsObject());

    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    [Fact]
    public void Reads_inside_the_target_and_the_templates_and_nothing_else()
    {
        Assert.Equal(new ToolAnswer("the readme"), Call("read_file", """{"path":"README.md"}"""));
        Assert.Contains("# Spec:", Call("read_file", $$"""{"path":{{Json(Path.Combine(_files.TemplatesDir, "spec.md"))}}}""").Text);
        List<string> outside = [Json("../outside.txt"), Json(_dir["outside.txt"])];
        // Only Windows reads a backslash as a separator; elsewhere `..\outside.txt` names a file inside the target.
        if (OperatingSystem.IsWindows()) outside.Add(Json(@"..\outside.txt"));
        foreach (var bad in outside)
        {
            var r = Call("read_file", $$"""{"path":{{bad}}}""");
            Assert.True(r.IsError);
            Assert.DoesNotContain("secret", r.Text);
            Assert.Contains("is outside the target and factory/templates", r.Text);
        }
    }

    [Fact]
    public void A_missing_or_large_file_is_an_error()
    {
        File.WriteAllText(Path.Combine(_target, "big.txt"), new string('x', 257 * 1024));

        Assert.Equal(new ToolAnswer("no file 'nope.md'", true), Call("read_file", """{"path":"nope.md"}"""));
        Assert.Equal(new ToolAnswer("'big.txt' is larger than 256 KB; use grep", true), Call("read_file", """{"path":"big.txt"}"""));
    }

    [Fact]
    public void List_dir_shows_folders_first_and_skips_node_modules_and_the_like()
    {
        Assert.Equal(new ToolAnswer("docs/\nREADME.md"), Call("list_dir", "{}"));
        Assert.Equal(new ToolAnswer("no folder 'nope'", true), Call("list_dir", """{"path":"nope"}"""));
    }

    [Fact]
    public void Grep_ignores_case_skips_node_modules_filters_by_glob_and_caps_its_hits()
    {
        Assert.Equal(new ToolAnswer("docs/DESIGN.md:2: Use the Button component."), Call("grep", """{"pattern":"button"}"""));
        Assert.Equal(new ToolAnswer("no matches"), Call("grep", """{"pattern":"button","glob":"*.txt"}"""));
        File.WriteAllLines(Path.Combine(_target, "many.txt"), Enumerable.Repeat("hit", 250));
        var many = Call("grep", """{"pattern":"hit","glob":"many.*"}""").Text.Split('\n');
        Assert.Equal(201, many.Length);
        Assert.Equal("(more matches not shown; narrow the search)", many[^1]);
    }

    [Fact]
    public void Submit_specs_waits_for_the_brief_then_writes_each_spec_and_the_sessions_list()
    {
        var spec = Json("# Spec: Add a todo\n\nbody");
        Assert.Equal(new ToolAnswer("the brief is not confirmed yet; submit_specs comes after the human confirms it", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{spec}}}]}"""));

        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","specs":[]}""");
        Assert.Equal(new ToolAnswer("submit 1 to 5 specs", true), Call("submit_specs", """{"specs":[]}"""));
        Assert.Equal(new ToolAnswer("spec 1 has no '# Spec: <title>' line", true), Call("submit_specs", """{"specs":[{"k":1,"markdown":"no title"}]}"""));
        // Cloud J-005: a path after other words is refused here, so the model rewrites the line before anything is built.
        var vague = Json("# Spec: Pantry\n## Scope\n- In:\n  - `a/vite.config.ts` and `a/vitest.config.ts`\n");
        Assert.Equal(new ToolAnswer("Pantry's Scope line names `a/vitest.config.ts` after other words, so the scope check would miss it: give it its own sub-bullet, or comma-join it at the start of the line", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{vague}}}]}"""));

        Assert.Equal(new ToolAnswer("wrote 2 spec(s); the human now decides each one in the panel"),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{spec}}},{"k":2,"markdown":{{Json("# Spec: Check off\n")}}}]}"""));
        Assert.Equal("# Spec: Add a todo\n\nbody" + Environment.NewLine, File.ReadAllText(_dir[Path.Combine("state", "ideas", "I-001", "spec-1.md")]));
        Assert.Equal("""[{"k":1,"title":"Add a todo","decision":null,"job":null},{"k":2,"title":"Check off","decision":null,"job":null}]""",
            _files.Session("S-001")!["specs"]!.ToJsonString());
    }

    [Fact]
    public void Once_a_spec_is_decided_submit_specs_is_refused_and_only_an_undecided_spec_can_be_revised()
    {
        Session("""{"id":"S-001","checkout":"CHECKOUT","idea":"I-001","specs":[{"k":1,"title":"a","decision":"approved"},{"k":2,"title":"b","decision":null}]}""");

        Assert.Equal(new ToolAnswer("the human has started deciding specs; use revise_spec", true), Call("submit_specs", """{"specs":[{"k":1,"markdown":"# Spec: x"}]}"""));
        Assert.Equal(new ToolAnswer("spec 1 is already decided (approved)", true), Call("revise_spec", """{"k":1,"markdown":"# Spec: x"}"""));
        Assert.Equal(new ToolAnswer("there is no spec 3", true), Call("revise_spec", """{"k":3,"markdown":"# Spec: x"}"""));
        Assert.Equal(new ToolAnswer("the new markdown has no '# Spec: <title>' line", true), Call("revise_spec", """{"k":2,"markdown":"x"}"""));
        Assert.Equal(new ToolAnswer("B's Scope line names `README.md` after other words, so the scope check would miss it: give it its own sub-bullet, or comma-join it at the start of the line", true),
            Call("revise_spec", $$"""{"k":2,"markdown":{{Json("# Spec: B\n## Scope\n- In:\n  - `a.cs` and `README.md`\n")}}}"""));
        Assert.Equal(new ToolAnswer("spec 2 revised"), Call("revise_spec", """{"k":2,"markdown":"# Spec: Better b"}"""));
        Assert.Equal("Better b", (string?)_files.Session("S-001")!["specs"]![1]!["title"]);
        Assert.StartsWith("# Spec: Better b", File.ReadAllText(_dir[Path.Combine("state", "ideas", "I-001", "spec-2.md")]));
    }

    // Spec 23: booklist and pantry shipped the starter Home because no spec decided it. A new app's spec set
    // (the session scaffolded its target) needs one spec with a Home decision; an existing repo's does not.
    private const string NoHome = "this idea scaffolded a new app, so one spec must decide Home: add '## Home' with '- Home: replace|redirect|keep: <detail>', from the brief's Home";

    [Fact]
    public void A_new_apps_spec_set_with_no_home_decision_is_refused()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":{"name":"b","resource":"Book"},"specs":[]}""");
        var books = Json("# Spec: Books\n## Scope\n- In:\n  - `src/**`\n");
        var home = Json("# Spec: Front door\n## Home\n- Home: redirect: /books\n");

        Assert.Equal(new ToolAnswer(NoHome, true), Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{books}}}]}"""));
        Assert.Equal(new ToolAnswer(NoHome, true), Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Json("# Spec: Books\n## Home\n- Home: tbd\n")}}}]}"""));
        Assert.Equal(new ToolAnswer("wrote 2 spec(s); the human now decides each one in the panel"),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{books}}},{"k":2,"markdown":{{home}}}]}"""));

        // Revising away the only Home decision is refused too; revising the other spec is not.
        Assert.Equal(new ToolAnswer(NoHome, true), Call("revise_spec", $$"""{"k":2,"markdown":{{Json("# Spec: Front door\n")}}}"""));
        Assert.Equal(new ToolAnswer("spec 1 revised"), Call("revise_spec", $$"""{"k":1,"markdown":{{Json("# Spec: More books\n")}}}"""));
    }

    [Fact]
    public void An_existing_repos_specs_need_no_home_decision()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");

        Assert.Equal(new ToolAnswer("wrote 1 spec(s); the human now decides each one in the panel"),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Json("# Spec: Books\n")}}}]}"""));
    }

    // Spec 22: a New repo idea decides Home in its PRODUCT.md, and its first feature's specs carry it.
    [Fact]
    public void A_repos_first_feature_must_decide_home_as_its_product_says()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-002","from":"I-001","feature":"Books","home":"- Home: redirect: /books","specs":[]}""");

        Assert.Equal(new ToolAnswer("this is the app's first feature, so one spec must decide Home: add '## Home' with '- Home: redirect: /books', as docs/PRODUCT.md says", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Json("# Spec: Books\n")}}}]}"""));
        Assert.False(Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Json("# Spec: Books\n## Home\n- Home: redirect: /books\n")}}}]}""").IsError);
    }

    [Fact]
    public void A_repos_later_feature_needs_no_home_decision()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-003","from":"I-001","feature":"Loans","home":null,"specs":[]}""");

        Assert.False(Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Json("# Spec: Loans\n")}}}]}""").IsError);
    }

    [Fact]
    public void With_no_clone_yet_only_the_templates_can_be_read()
    {
        Session("""{"id":"S-001","target":null,"checkout":null}""");

        Assert.Contains("brief.md", Call("list_dir", "{}").Text);
        Assert.True(Call("read_file", """{"path":"README.md"}""").IsError);
    }

    // Spec 28: a repo with flags.json ships features dark, so every spec decides its flag, and a key has its gate line.
    private const string NoGate = "spec 2 ships behind 'tags-page', so its ## Gate needs a 'factory check flags --flag tags-page' line";

    [Fact]
    public void Every_spec_on_a_flagged_repo_decides_its_flag_and_a_key_has_its_gate_line()
    {
        File.WriteAllText(Path.Combine(_target, "flags.json"), "[]");
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");
        var none = Json("# Spec: Fix\n## Flag\n- Flag: none\n");
        var noGate = Json("# Spec: Tags\n## Gate\n- test: `dotnet test`\n## Flag\n- Flag: tags-page\n");
        var tags = Json("# Spec: Tags\n## Gate\n- test: `dotnet test`\n- flags: `factory check flags --flag tags-page`\n## Flag\n- Flag: tags-page\n");

        Assert.Equal(new ToolAnswer("spec 2 has no flag decision: this repo has flags.json, so add '## Flag' with '- Flag: <key>' or '- Flag: none'", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{none}}},{"k":2,"markdown":{{Json("# Spec: Tags\n")}}}]}"""));
        Assert.Equal(new ToolAnswer(NoGate, true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{none}}},{"k":2,"markdown":{{noGate}}}]}"""));
        Assert.Equal(new ToolAnswer("wrote 2 spec(s); the human now decides each one in the panel"),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{none}}},{"k":2,"markdown":{{tags}}}]}"""));

        // revise_spec holds the revised spec to the same rule.
        Assert.Equal(new ToolAnswer(NoGate, true), Call("revise_spec", $$"""{"k":2,"markdown":{{noGate}}}"""));
        Assert.Equal(new ToolAnswer("spec 2 revised"), Call("revise_spec", $$"""{"k":2,"markdown":{{none}}}"""));
    }

    [Fact]
    public void A_repo_with_no_flags_json_needs_no_flag_decision()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");

        Assert.Equal(new ToolAnswer("wrote 1 spec(s); the human now decides each one in the panel"),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Json("# Spec: Tags\n")}}}]}"""));
    }

    // Spec 29: a repo with events/asyncapi.yaml names each feature's integration events, and its gate checks they are declared.
    [Fact]
    public void Every_spec_on_an_events_repo_names_its_events_and_the_gate_checks_each()
    {
        Directory.CreateDirectory(Path.Combine(_target, "events"));
        File.WriteAllText(Path.Combine(_target, "events", "asyncapi.yaml"), "asyncapi: 3.0.0");
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");
        const string line = "## Events\n- Events: publishes b.done.v1; consumes a.done.v1\n";
        var none = Json("# Spec: Fix\n## Events\n- Events: none\n");
        var half = Json($"# Spec: B\n## Gate\n- events: `factory check events --event b.done.v1`\n{line}");
        var both = Json($"# Spec: B\n## Gate\n- events: `factory check events --event b.done.v1 --event a.done.v1`\n{line}");
        const string missing = "spec 2 names a.done.v1, so its ## Gate needs a 'factory check events --event a.done.v1' line";

        Assert.Equal(new ToolAnswer("spec 2 has no events decision: this repo has events/asyncapi.yaml, so add '## Events' with '- Events: publishes <type>; consumes <type>' or '- Events: none'", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{none}}},{"k":2,"markdown":{{Json("# Spec: B\n")}}}]}"""));
        Assert.Equal(new ToolAnswer("spec 2 names b.done.v1, a.done.v1, so its ## Gate needs a 'factory check events --event b.done.v1 --event a.done.v1' line", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{none}}},{"k":2,"markdown":{{Json($"# Spec: B\n{line}")}}}]}"""));
        Assert.Equal(new ToolAnswer(missing, true), Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{none}}},{"k":2,"markdown":{{half}}}]}"""));
        Assert.Equal(new ToolAnswer("wrote 2 spec(s); the human now decides each one in the panel"),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{none}}},{"k":2,"markdown":{{both}}}]}"""));

        Assert.Equal(new ToolAnswer(missing, true), Call("revise_spec", $$"""{"k":2,"markdown":{{half}}}"""));
        Assert.Equal(new ToolAnswer("spec 2 revised"), Call("revise_spec", $$"""{"k":2,"markdown":{{none}}}"""));
    }
    // Spec 30: the prototype phase writes self-contained screens into the idea's state, then shows them.
    private string Prototype => _dir["state/ideas/I-001/prototype"];

    private void Brief(string decision) =>
        File.WriteAllText(Directory.CreateDirectory(_dir["state/ideas/I-001"]).FullName + "/brief.md", $"# Brief: x\n## Prototype\n- Prototype: {decision} - why\n");

    private const string Screens = """{"files":[{"path":"index.html","content":"<h1>Books</h1>"},{"path":"css/app.css","content":"h1{}"}]}""";

    [Fact]
    public void Write_prototype_replaces_the_ideas_prototype_while_its_brief_says_yes_and_it_is_not_approved()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","specs":[]}""");
        Brief("yes");
        Directory.CreateDirectory(Path.Combine(Prototype, "old"));
        File.WriteAllText(Path.Combine(Prototype, "old", "gone.html"), "stale");

        Assert.Equal(new ToolAnswer("wrote 2 prototype file(s); call submit_prototype to show them"), Call("write_prototype", Screens));

        Assert.Equal(["css/app.css", "index.html"], Directory.GetFiles(Prototype, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Prototype, f).Replace('\\', '/')).Order());
        Assert.Equal("<h1>Books</h1>", File.ReadAllText(Path.Combine(Prototype, "index.html")));
    }

    [Fact]
    public void A_product_says_yes_for_a_repo_idea()
    {
        Session("""{"id":"S-001","target":"a/b","kind":"repo","idea":"I-001","specs":[]}""");
        File.WriteAllText(Directory.CreateDirectory(_dir["state/ideas/I-001"]).FullName + "/product.md", "# Product: x\n## Prototype\n- Prototype: yes - a new app\n");

        Assert.False(Call("write_prototype", Screens).IsError);
    }

    [Fact]
    public void Write_prototype_is_refused_outside_the_prototype_phase_and_for_a_bad_upload()
    {
        const string phase = "write_prototype is only for the prototype phase: after the human confirms a brief or product that says '- Prototype: yes', and until they approve the prototype";
        Assert.Equal(new ToolAnswer(phase, true), Call("write_prototype", Screens));
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","specs":[]}""");
        Brief("no");
        Assert.Equal(new ToolAnswer(phase, true), Call("write_prototype", Screens));
        Brief("yes");
        _approved = true;
        Assert.Equal(new ToolAnswer(phase, true), Call("write_prototype", Screens));
        _approved = false;

        Assert.Equal(new ToolAnswer("'../x.html' must be a relative path inside the prototype ending in .html, .css, .js, .svg or .json", true),
            Call("write_prototype", """{"files":[{"path":"../x.html","content":"x"}]}"""));
        Assert.False(Directory.Exists(Prototype));
    }

    [Fact]
    public void Submit_prototype_needs_an_index_html_and_then_ends_the_turn()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","specs":[]}""");
        Brief("yes");
        var tools = new IdeaTools(_files, "S-001", Board);

        Assert.Equal(new ToolAnswer("there is no prototype to show: write ideas/I-001/prototype/index.html with write_prototype first", true),
            tools.Call("submit_prototype", Obj("""{"summary":"two screens"}""")));
        tools.Call("write_prototype", Obj("""{"files":[{"path":"index.html","content":"<h1>x</h1>"}]}"""));
        Assert.Equal(new ToolAnswer(IdeaTools.Shown), tools.Call("submit_prototype", Obj("""{"summary":"two screens"}""")));
        Assert.Equal("submit_prototype", (string?)_files.Session("S-001")!["pending"]!["name"]);
    }
    // Spec 30: once the idea's prototype is approved, the spec set builds to it; a - Design: line is one of two forms.
    [Fact]
    public void An_approved_prototype_needs_a_spec_built_to_it_and_a_design_line_is_one_of_two_forms()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");
        _approved = true;
        var plain = Json("# Spec: Api\n");
        var built = Json("# Spec: Loans\n## Design\n- Design: prototype I-001\n");
        const string need = "this idea's prototype is approved, so the spec that builds its screens needs '## Design' with '- Design: prototype I-001'";

        Assert.Equal(new ToolAnswer(need, true), Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{plain}}}]}"""));
        Assert.Equal(new ToolAnswer("spec 2 has a '- Design:' line that is neither 'prototype I-NNN' nor 'new'", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{built}}},{"k":2,"markdown":{{Json("# Spec: B\n## Design\n- Design: pretty\n")}}}]}"""));
        Assert.Equal(new ToolAnswer("wrote 2 spec(s); the human now decides each one in the panel"),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{built}}},{"k":2,"markdown":{{plain}}}]}"""));

        Assert.Equal(new ToolAnswer(need, true), Call("revise_spec", $$"""{"k":1,"markdown":{{plain}}}"""));
        Assert.Equal(new ToolAnswer("spec 2 revised"), Call("revise_spec", $$"""{"k":2,"markdown":{{Json("# Spec: B\n## Design\n- Design: new\n")}}}"""));
    }

    /// <summary>Spec 43: J-069's session wrote a gate line only approve refused, so the human got the error.</summary>
    [Fact]
    public void A_gate_line_approve_would_refuse_is_answered_as_a_tool_error()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");
        var bad = Json("# Spec: A\n## Gate\n- outputs: `factory check file a.tf --contains \"\\\"Tasks\\\"\"`\n");
        var good = Json("# Spec: A\n## Gate\n- outputs: `factory check file a.tf --contains '\"Tasks\"'`\n");

        var refused = Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{bad}}}]}""");
        Assert.True(refused.IsError);
        Assert.StartsWith("spec 1's gate runs with no shell: outputs: `\\\"` is a shell escape", refused.Text);
        Assert.False(Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{good}}}]}""").IsError);
        Assert.True(Call("revise_spec", $$"""{"k":1,"markdown":{{bad}}}""").IsError);
    }

    /// <summary>Spec 43: J-068's build recorded its design in docs/DESIGN.md, as told, and was stopped for it.</summary>
    [Fact]
    public void A_design_spec_has_the_design_document_in_scope()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");
        static string Spec(string glob) => Json($"# Spec: A\n## Design\n- Design: new\n## Scope\n- In:\n  - `src/**`\n  - `{glob}`\n");

        Assert.Equal(new ToolAnswer("spec 1 has a '- Design:' line, so its Scope: In needs `docs/DESIGN.md`: the build records its direction there", true),
            Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Spec("tests/**")}}}]}"""));
        Assert.False(Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Spec("docs/**")}}}]}""").IsError);
        Assert.True(Call("revise_spec", $$"""{"k":1,"markdown":{{Spec("tests/**")}}}""").IsError);
    }

    [Fact]
    public void Without_an_approved_prototype_a_spec_set_needs_no_design_line()
    {
        Session("""{"id":"S-001","target":"a/b","checkout":"CHECKOUT","idea":"I-001","scaffold":null,"specs":[]}""");
        _ideas = """[{"id":"I-001"}]""";

        Assert.False(Call("submit_specs", $$"""{"specs":[{"k":1,"markdown":{{Json("# Spec: Api\n")}}}]}""").IsError);
    }
}
