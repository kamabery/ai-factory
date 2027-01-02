using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.IntegrationTests;

/// <summary>
/// The factory plugin (factory/plugin) as Claude Code loads it: it calls the CLI by name (contract, "Implementations"),
/// and its agents follow the rules the contract gives them.
/// </summary>
public sealed class PluginTests
{
    private static string Plugin(params string[] parts) => GitHubStub.RepoFile(["factory", "plugin", .. parts]);

    [Fact]
    public void Both_hooks_run_factory_event_with_the_payload_on_stdin()
    {
        var hooks = JsonNode.Parse(File.ReadAllText(Plugin("hooks", "hooks.json")))!["hooks"]!;

        foreach (var name in new[] { "SubagentStart", "SubagentStop" })
            Assert.Equal(["factory event"], hooks[name]!.AsArray().SelectMany(m => m!["hooks"]!.AsArray()).Select(h => (string?)h!["command"]));
    }

    // J-068: devops and sre were not in the matcher, so they never logged a start and never lit up in the pipeline.
    [Theory, InlineData("SubagentStart"), InlineData("SubagentStop")]
    public void The_hooks_record_every_agent_the_orchestrator_runs(string hook)
    {
        var skill = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));
        var agents = Regex.Matches(skill, "`factory:([a-z-]+)`").Select(m => m.Groups[1].Value).Where(a => File.Exists(Plugin("agents", $"{a}.md"))).Distinct().ToList();
        var matcher = (string)JsonNode.Parse(File.ReadAllText(Plugin("hooks", "hooks.json")))!["hooks"]![hook]![0]!["matcher"]!;

        Assert.Contains("sre", agents);
        Assert.Contains("devops", agents);
        Assert.All(agents, a => Assert.Matches(matcher, $"factory:{a}"));
    }

    // ISS-5: both ran on console apps and on diffs with no UI, to say there was nothing to do.
    [Fact]
    public void The_orchestrator_asks_who_has_nothing_to_look_at_before_it_starts_the_devops_agent_or_a_reviewer()
    {
        var skill = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));
        int At(string text) => skill.IndexOf(text, StringComparison.Ordinal);

        Assert.InRange(At("`F skips <id>`"), At("1. **Build.**"), At("run the **devops** agent in mode `author`"));
        Assert.Contains("unless it printed `skip devops:`", skill);
        Assert.InRange(At("leave out the `ui-reviewer` if `F skips` printed `skip ui-reviewer:`"), At("3. **Review.**"), At("4. `F read-reviews <id>`"));
    }

    // Spec 38: the second UI pass, on the live preview.
    [Fact]
    public void The_ui_reviewer_compares_the_preview_with_the_prototype_before_the_sre_agent_takes_the_database_down()
    {
        var skill = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));
        var stage = skill[skill.IndexOf("5b. **SRE**", StringComparison.Ordinal)..skill.IndexOf("6. **Approve.**", StringComparison.Ordinal)];
        var agent = File.ReadAllText(Plugin("agents", "ui-reviewer.md"));

        Assert.InRange(stage.IndexOf("review-ui-preview.md", StringComparison.Ordinal), 0, stage.IndexOf("**sre** agent", StringComparison.Ordinal));
        Assert.Contains("factory screens <id> -File <job>/round-<n>/screens.json", agent);
        Assert.Contains("review-ui-preview.md", agent);
        // An SRE CHANGES starts a round too, so its builder needs the reason.
        Assert.Contains("`<job>/round-<round-1>/sre.md`", skill);
    }

    // Spec 38: tagtodo's J-061, where a plain init edited the lock file and left the clone dirty.
    [Fact]
    public void The_devops_agent_checks_the_infrastructure_without_editing_the_lock_file()
    {
        var agent = File.ReadAllText(Plugin("agents", "devops.md"));

        Assert.Contains("terraform init -backend=false -lockfile=readonly", agent);
        // Terraform's own words for a lock file out of step with the configuration, as tagtodo's was on main.
        Assert.Contains("Provider dependency changes detected", agent);
    }

    // Spec 27: the SRE stage's agent, as the contract's "Agents" and "The SRE stage" give it.
    [Fact]
    public void The_sre_agent_runs_on_sonnet_reads_through_the_factory_CLI_and_names_only_read_only_az()
    {
        var agent = File.ReadAllText(Plugin("agents", "sre.md"));

        Assert.Contains("name: sre", agent);
        Assert.Contains("model: sonnet", agent);
        foreach (var command in new[] { "factory check telemetry <id> -Read <path>", "factory query telemetry <id> -File <kql>", "factory probe dependency <id>" })
            Assert.Contains(command, agent);
        Assert.All(System.Text.RegularExpressions.Regex.Matches(agent, @"`az [^`]*`").Select(m => m.Value),
            az => Assert.Contains(az, new[] { "`az containerapp show`", "`az containerapp logs show`" }));
        Assert.StartsWith("Verdict: PASS", File.ReadAllText(GitHubStub.RepoFile("factory", "templates", "sre.md")));
    }

    // Spec 36: the factory's own evaluation, judged by an agent that took no part in the job.
    [Fact]
    public void The_approver_knows_the_note_of_a_templates_job() =>
        Assert.Contains("deploy skipped: the templates", File.ReadAllText(Plugin("agents", "approver.md")));

    // Spec 46: the evaluator and the issue-fixer write what the CLI reads.
    [Fact]
    public void The_evaluators_template_and_the_issue_fixers_answers_are_what_the_factory_reads()
    {
        var template = File.ReadAllText(Path.Combine(Plugin(), "..", "templates", "eval.md"));
        var (advice, _) = Factory.Core.IssueAdviceText.Read(template);
        Assert.Equal("template", Assert.Single(advice).Kind);

        var agent = File.ReadAllText(Plugin("agents", "issue-fixer.md"));
        var blocks = Regex.Matches(agent, "```\r?\n(.*?)```", RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();
        Assert.NotNull(Factory.Core.IssueProposalText.Read(blocks[0]).Ask);
        var fix = Factory.Core.IssueProposalText.Read(blocks[1]);
        Assert.All(new[] { fix.Cause, fix.Belongs, fix.Templates, fix.Kind, fix.Person, fix.Size, fix.Cost }, Assert.NotNull);
        Assert.NotEmpty(fix.Unchecked!);
        Assert.Equal(["fixed", "dismissed"], blocks.Skip(2).Select(b => Factory.Core.IssueProposalText.Read(b).Close));
        Assert.DoesNotContain("issue-fixer", File.ReadAllText(Plugin("skills", "factory", "SKILL.md")));
    }

    [Fact]
    public void The_evaluator_runs_on_opus_cannot_run_a_command_and_looks_first_for_checks_nobody_made()
    {
        var agent = File.ReadAllText(Plugin("agents", "evaluator.md"));

        Assert.Contains("name: evaluator", agent);
        Assert.Contains("model: opus", agent);
        Assert.Contains("tools: Read, Grep, Glob, Write", agent);
        foreach (var text in new[] { "eval-facts.json", "merged.diff", "Checks nobody made", "Human feedback" }) Assert.Contains(text, agent);
        Assert.Contains("## Checks nobody made", File.ReadAllText(GitHubStub.RepoFile("factory", "templates", "eval.md")));
        Assert.DoesNotContain("factory:evaluator", File.ReadAllText(Plugin("skills", "factory", "SKILL.md")));
    }

    [Fact]
    public void The_orchestrator_runs_the_sre_agent_after_the_deploy_and_reads_its_verdict()
    {
        var skill = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));

        Assert.Contains("`factory:sre`", skill);
        Assert.Contains("F read-sre <id>", skill);
        Assert.True(skill.IndexOf("5b. **SRE**", StringComparison.Ordinal) < skill.IndexOf("6. **Approve.**", StringComparison.Ordinal));
        Assert.Contains("round-*/sre.md", File.ReadAllText(Plugin("agents", "approver.md")));
    }

    [Fact]
    public void No_agent_skill_hook_or_prompt_calls_PowerShell_scripts()
    {
        var offending = Directory.EnumerateFiles(Plugin(), "*", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f) is var t && (t.Contains(".ps1", StringComparison.Ordinal) || t.Contains("pwsh -NoProfile -File", StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(Plugin(), f)).ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void No_agent_prompt_or_spec_template_writes_a_gate_for_a_shell()
    {
        // Gates run with no shell (contract, "Gate"): the spec-writer and the templates teach programs and factory check.
        var files = Directory.EnumerateFiles(Plugin(), "*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(GitHubStub.RepoFile("factory", "templates"), "*", SearchOption.AllDirectories));
        var offending = files.Where(f => File.ReadAllText(f) is var t && (t.Contains("pwsh", StringComparison.Ordinal) || t.Contains("Set-Location", StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(GitHubStub.RepoFile("factory"), f)).ToList();

        Assert.Empty(offending);
        Assert.Contains("factory check file", File.ReadAllText(Plugin("agents", "spec-writer.md")));
    }

    // ISS-172: fifteen template jobs changed what new apps get, and nothing in them built the pack. dotnet pack runs the staging script.
    [Theory, InlineData("spec-writer"), InlineData("issue-fixer")]
    public void A_spec_for_the_templates_repo_has_a_gate_line_that_builds_the_template_pack(string agent)
    {
        const string command = "dotnet pack packaging/AspireStarter.Templates.csproj -c Release -o artifacts/nupkg";

        foreach (var file in new[] { Plugin("agents", $"{agent}.md"), GitHubStub.RepoFile("docs", "FACTORY-CONTRACT.md") })
            Assert.Contains($"- pack: `{command}`", File.ReadAllText(file));
        Assert.Null(Factory.Core.GateLine.Problem(command));
    }

    // A scaled-to-zero preview answers its first request 500 after about 45 s (J-027, "Backend call failure").
    [Theory, InlineData("approver"), InlineData("devops")]
    public void An_agent_checking_a_preview_retries_so_a_cold_start_is_not_an_escalation(string agent) =>
        Assert.Contains("curl -sf --retry 6 --retry-delay 10 --retry-all-errors", File.ReadAllText(Plugin("agents", $"{agent}.md")));

    // React's Static Web App puts the API's own address behind its auth, so that url answers 401 (J-027).
    [Theory, InlineData("approver"), InlineData("devops")]
    public void An_agent_checks_the_API_through_the_front_end_when_there_is_one(string agent) =>
        Assert.Contains("<front end>/api/openapi/v1.json", File.ReadAllText(Plugin("agents", $"{agent}.md")));

    // Spec 23: a new app decides its Home. The grill asks for it, the brief and the spec template carry it, and the
    // spec-writer (agent and dashboard prompt) puts it in one spec.
    [Fact]
    public void The_grill_brief_spec_template_and_spec_writer_carry_the_home_decision()
    {
        string Template(string name) => File.ReadAllText(GitHubStub.RepoFile("factory", "templates", name));

        Assert.Contains("## Home", Template("brief.md"));
        Assert.Contains("## Home", Template("spec.md"));
        Assert.Contains("- Home: <replace | redirect | keep>: <detail>", Template("spec.md"));
        Assert.Contains("opens on at `/`", File.ReadAllText(Plugin("skills", "grill", "SKILL.md")));
        foreach (var prompt in new[] { Plugin("agents", "spec-writer.md"), Plugin("prompts", "idea-api.md") })
            Assert.Contains("## Home", File.ReadAllText(prompt));
    }

    // Spec 28 (J-049): a Gate command can regenerate a scaffold's file (TanStack's routeTree.gen.ts), and merge refuses
    // the dirty work dir it leaves, so the bootstrap's builder must commit what the gate regenerates.
    [Fact]
    public void The_bootstrap_spec_requires_a_clean_tree_after_the_gate()
    {
        var bootstrap = File.ReadAllText(GitHubStub.RepoFile("factory", "templates", "bootstrap.md"));

        Assert.Contains("`git status --porcelain` prints nothing after every Gate command", bootstrap);
        Assert.Contains("commit any file a Gate command regenerates", bootstrap);
    }

    // Spec 28 step 5i (J-050): a target with auth commits the previews' External tenant at its bootstrap.
    [Fact]
    public void The_bootstrap_spec_says_how_to_run_and_commit_scaffold_entra()
    {
        var bootstrap = File.ReadAllText(GitHubStub.RepoFile("factory", "templates", "bootstrap.md"));

        Assert.Contains("when AC1 lists `factory scaffold-entra`, run it right after `aspire-addon add auth`", bootstrap);
        Assert.Contains("`scaffold: previews' External tenant`", bootstrap);
    }

    // Spec 28: a feature on a repo with flags.json ships behind a flag. The grill asks, the brief and the spec template
    // carry the decision, the spec-writer adds the gate line, the idea skill checks it, the builder guards and tests
    // both states, and the approver checks it was honoured.
    [Fact]
    public void The_grill_templates_and_agents_carry_the_flag_decision()
    {
        string Template(string name) => File.ReadAllText(GitHubStub.RepoFile("factory", "templates", name));

        Assert.Contains("## Flag", Template("brief.md"));
        Assert.Contains("- Flag: <key | none>", Template("spec.md"));
        Assert.Contains("Ship this behind a flag?", File.ReadAllText(Plugin("skills", "grill", "SKILL.md")));
        foreach (var prompt in new[] { Plugin("agents", "spec-writer.md"), Plugin("prompts", "idea-api.md"), Plugin("skills", "idea", "SKILL.md") })
            Assert.Contains("factory check flags --flag <key>", File.ReadAllText(prompt));
        Assert.Contains("- Flag: <key>", File.ReadAllText(Plugin("agents", "builder.md")));
        Assert.Contains("- Flag: <key>", File.ReadAllText(Plugin("agents", "approver.md")));
    }

    // Spec 29: a feature on a repo with events/asyncapi.yaml names its integration events, and the document changes before the code.
    [Fact]
    public void The_grill_templates_and_agents_carry_the_events_decision()
    {
        string Template(string name) => File.ReadAllText(GitHubStub.RepoFile("factory", "templates", name));

        Assert.Contains("## Events", Template("brief.md"));
        Assert.Contains("- Events: <publishes <type>; consumes <type> | none>", Template("spec.md"));
        Assert.Contains("Does this publish or consume integration events?", File.ReadAllText(Plugin("skills", "grill", "SKILL.md")));
        foreach (var prompt in new[] { Plugin("agents", "spec-writer.md"), Plugin("prompts", "idea-api.md"), Plugin("skills", "idea", "SKILL.md") })
            Assert.Contains("factory check events --event <type>", File.ReadAllText(prompt));
        var builder = File.ReadAllText(Plugin("agents", "builder.md"));
        Assert.Contains("- Events:", builder);
        Assert.Contains("before the code", builder);
        Assert.Contains("- Events:", File.ReadAllText(Plugin("agents", "approver.md")));
        Assert.Contains("factory check telemetry <id> -Event <type> -Writes <file>", File.ReadAllText(Plugin("agents", "sre.md")));
        Assert.Contains("when AC1 lists `factory scaffold-events`, run it right after `aspire-addon add events`", Template("bootstrap.md"));
    }

    // ISS-75 (J-067): the scaffold requires sign-in for writes only, so a brief that was silent on reads gave a spec that let
    // one user read another's rows, and no test said otherwise.
    [Fact]
    public void The_grill_asks_who_may_read_a_users_rows_and_the_spec_proves_it_with_two_users()
    {
        var grill = File.ReadAllText(Plugin("skills", "grill", "SKILL.md")).ReplaceLineEndings(" ");
        var writer = File.ReadAllText(Plugin("agents", "spec-writer.md"));
        var start = writer.IndexOf("- **Who may read (repo with sign-in only):**", StringComparison.Ordinal);
        Assert.True(start >= 0, "the spec-writer has no rule for who may read");
        var rule = Regex.Replace(writer[start..writer.IndexOf("\n- **", start + 1, StringComparison.Ordinal)], @"\s+", " ");

        Assert.Contains("Who may read a user's rows: only that user, or everyone?", grill);
        Assert.Contains("who may change them", grill);
        foreach (var text in new[] { "private to their owner", "*Not sure*", "Risks", "two users", "404", "401", "PUT, PATCH and DELETE", "every endpoint that returns or counts",
                     "`oid`, else `sub`", "`ClaimsAuthHandler`", "`WithAnAuthority_ReadsStayAnonymous`", "saved before", "asks the user to sign in", "MAUI" })
            Assert.Contains(text, rule);
        // A fix from the Issues tab writes its own spec.
        var fixer = File.ReadAllText(Plugin("agents", "issue-fixer.md"));
        foreach (var text in new[] { "`IaC/auth.entra-external.tf`", "two users", "under `## Changes`" }) Assert.Contains(text, fixer);
        Assert.Contains("who may read", File.ReadAllText(GitHubStub.RepoFile("factory", "templates", "brief.md")));
    }

    // J-053: its spec's IaC gate line dropped -var-file, so two terraform test runs could never pass and the builder blocked.
    [Fact]
    public void The_spec_writer_copies_the_iac_test_gate_line_with_its_var_file()
    {
        Assert.Contains("terraform -chdir=IaC test -var-file=envs/ephemeral.tfvars", File.ReadAllText(Plugin("agents", "spec-writer.md")));
    }

    // J-051: a feature took over the traced page with a list that had no /{id} route, so the telemetry proof's miss read
    // logged nothing and the preview failed twice. The builder is told to keep that read working.
    [Fact]
    public void The_builder_keeps_the_telemetry_proofs_miss_read_working()
    {
        var builder = File.ReadAllText(Plugin("agents", "builder.md"));

        Assert.Contains("trace_page_path", builder);
        Assert.Contains("<path>/0", builder);
        Assert.Contains("entity scope", builder);
        // Spec 42: the page and its resource are two outputs, and a spec that moves the page lets the builder set them.
        Assert.Contains("trace_resource", builder);
        Assert.Contains("trace_page_path", File.ReadAllText(Plugin("agents", "spec-writer.md")));
        Assert.Contains("trace_resource", File.ReadAllText(Plugin("agents", "spec-writer.md")));
    }

    // Spec 28: on a job behind a flag the SRE agent proves the feature's read evaluated it; spec 27's follow-ups: the
    // agent writes -Read paths Git Bash leaves alone, and queries when the probe looks wrong.
    [Fact]
    public void The_sre_agent_proves_the_flag_evaluation_and_writes_read_paths_without_a_slash()
    {
        var agent = File.ReadAllText(Plugin("agents", "sre.md"));

        foreach (var text in new[] { "- Flag: <key>", "feature_flag.evaluation", "feature_flag.key", "feature_flag.result.value",
                     "-Read notes", "when the probe's result looks wrong" })
            Assert.Contains(text, agent);
        Assert.DoesNotMatch(@"-Read /", agent);
    }

    // Spec 28 step 4, from template B's F1 spike: App Service writes the flag's value as True/False, and logs its own
    // warm-up probe as a 404 on every start.
    [Fact]
    public void The_sre_agent_reads_the_flag_value_without_case_and_ignores_App_Services_warm_up_probe()
    {
        var agent = File.ReadAllText(Plugin("agents", "sre.md"));

        Assert.Contains("value =~ \"true\"", agent);
        Assert.Contains("`True`", agent);
        Assert.Contains("/robots933456.txt", agent);
        Assert.Contains("never an application error", agent);
    }

    // Spec 30, D1/D1b: the factory plugin carries frontend-design for idea sessions, and it is the template workspace's
    // copy, which builds use, to the byte (contract, "Idea sessions", the system prompt).
    [Fact]
    public void The_frontend_design_skill_is_the_template_workspaces_copy()
    {
        var ours = File.ReadAllText(Plugin("skills", "frontend-design", "SKILL.md"));
        Assert.Contains("name: frontend-design", ours);
        Assert.True(File.Exists(Plugin("skills", "frontend-design", "LICENSE.txt")));

        var templates = Environment.GetEnvironmentVariable("FACTORY_TEMPLATES") is { Length: > 0 } t ? t
            : Path.Combine(Path.GetDirectoryName(GitHubStub.RepoFile("factory", "plugin").TrimEnd(Path.DirectorySeparatorChar))!, "..", "..", "template-projects");
        var theirs = Path.Combine(templates, ".claude", "skills", "frontend-design", "SKILL.md");
        Assert.True(File.Exists(theirs), $"the template workspace has no frontend-design skill at {theirs}");
        Assert.Equal(File.ReadAllText(theirs).ReplaceLineEndings(), ours.ReplaceLineEndings());
    }

    // Spec 30 (D7, D8, D11): a spec with a - Design: line is built to the approved prototype or a direction chosen with
    // the template's frontend-design skill, within DESIGN.md §9's Task first; build.md says which under ## Design; the
    // ui-reviewer blocks a build without that section, one that leaves the prototype, and a hero or an added click.
    [Fact]
    public void The_builder_and_ui_reviewer_follow_the_design_line_and_task_first()
    {
        var builder = File.ReadAllText(Plugin("agents", "builder.md"));
        var reviewer = File.ReadAllText(Plugin("agents", "ui-reviewer.md"));
        var orchestrator = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));

        foreach (var text in new[] { "`- Design: prototype I-NNN`", "`- Design: new`", "`<job>/prototype/`", "`/aspire-starter:frontend-design`", "## Design", "§9", "Task first" })
            Assert.Contains(text, builder);
        foreach (var text in new[] { "`- Design:`", "`<job>/prototype/`", "## Design", "§9", "Task first", "hero", "`Verdict: CHANGES`" })
            Assert.Contains(text, reviewer);
        Assert.Contains("## Design", File.ReadAllText(GitHubStub.RepoFile("factory", "templates", "build.md")));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(orchestrator, "`<job>/prototype/` if it exists").Count);   // the builder, the diff review and the local pass
    }

    // Spec 30, D9: the republish skill refreshes frontend-design from anthropics/skills, into both copies, before it
    // stops the host, and publishes nothing while the two copies differ.
    [Fact]
    public void Republish_refreshes_both_frontend_design_copies_from_upstream_first()
    {
        var skill = File.ReadAllText(GitHubStub.RepoFile(".claude", "skills", "republish", "SKILL.md"));

        var refresh = skill.IndexOf("npx --yes skills update frontend-design --project --yes", StringComparison.Ordinal);
        Assert.True(refresh >= 0, "no skills update");
        Assert.True(refresh < skill.IndexOf("`factory host stop`", StringComparison.Ordinal));
        foreach (var text in new[] { "factory/plugin/skills/frontend-design/", ".claude/skills/frontend-design/", "skills-lock.json", "stage.ps1", "The_frontend_design_skill_is_the_template_workspaces_copy" })
            Assert.Contains(text, skill);
    }

    // Spec 30 (Kurt, P1): every prototype has light and dark, as the template's apps do (DESIGN.md §2), with a toggle,
    // and the session ends its prototype turn with submit_prototype, not with text.
    [Fact]
    public void The_prototype_step_asks_for_a_dark_mode_toggle_and_ends_with_submit_prototype()
    {
        var prompt = File.ReadAllText(Plugin("prompts", "idea-api.md")).ReplaceLineEndings(" ");

        foreach (var text in new[] { "light and a dark", "`light-dark()`", "`<html data-theme>`", "toggle" })
            Assert.Contains(text, prompt);
        Assert.Contains("end the turn with `submit_prototype`", prompt);
    }

    // --- the loop towards the intent (spec 43) ----------------------------------------------------

    private static string Template(string name) => File.ReadAllText(GitHubStub.RepoFile("factory", "templates", name));

    [Fact]
    public void The_orchestrator_loops_a_red_gate_and_hands_a_human_decision_over_as_one()
    {
        var skill = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));

        Assert.Contains("`F gate <id> -Loop`", skill);
        Assert.Contains("-Reason decision -File", skill);
        Assert.Contains("-Reason incomplete", skill);
        Assert.Contains("`<job>/pass-<round>.md`", skill);
        Assert.Contains("every `<job>/rework-*.md`", skill[skill.IndexOf("1. **Build.**", StringComparison.Ordinal)..skill.IndexOf("2. `F set-stage", StringComparison.Ordinal)]);   // a rework note holds for each later pass too
        Assert.Contains("`<job>/round-<round-1>/decision.md`", skill);
        Assert.DoesNotContain("round cap", skill);
    }

    /// <summary>Spec 43, part 2: J-068's undo and fast typing broke where only a used app shows it, a deploy later.</summary>
    [Fact]
    public void The_ui_reviewer_uses_the_app_on_this_machine_before_the_deploy()
    {
        var skill = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));
        var local = skill.IndexOf("review-ui-local.md", StringComparison.Ordinal);
        Assert.InRange(local, skill.IndexOf("3. **Review.**", StringComparison.Ordinal), skill.IndexOf("4. `F read-reviews", StringComparison.Ordinal));
        var agent = File.ReadAllText(Plugin("agents", "ui-reviewer.md"));
        Assert.Contains("## Mode `local`", agent);
        Assert.Contains("factory screens <id> -Local -File", agent);
        Assert.Contains("timeout", agent);
        Assert.Contains("`-Read .`", File.ReadAllText(Plugin("agents", "sre.md")));
    }

    /// <summary>Spec 44: the CLI asks for the deep review, once, after every other review passed and before the deploy.</summary>
    [Fact]
    public void The_orchestrator_runs_the_deep_review_when_the_cli_asks_and_the_code_reviewer_checks_its_findings()
    {
        var skill = File.ReadAllText(Plugin("skills", "factory", "SKILL.md"));
        var step = skill[skill.IndexOf("4. `F read-reviews", StringComparison.Ordinal)..skill.IndexOf("5. **Deploy.**", StringComparison.Ordinal)];
        Assert.Contains("`F deep-review <id>`", step);
        Assert.Contains("`timeout`", step);
        Assert.Contains("review-deep.md", File.ReadAllText(Plugin("agents", "code-reviewer.md")));
        Assert.DoesNotContain("F checklist", skill);
        // It runs once, so its findings are followed by its own round, however many rounds started since.
        Assert.Equal(2, skill.Split("`<job>/round-<deepReview.round>/review-deep.md`").Length - 1);
        Assert.DoesNotContain("round-<round-1>/review-deep.md", skill);
    }

    [Fact]
    public void The_evaluator_recommends_checklist_changes_with_a_reason_the_cli_can_read()
    {
        var agent = File.ReadAllText(Plugin("agents", "evaluator.md"));
        Assert.Contains("## Checklist", agent);
        Assert.Contains("Why:", agent);
        Assert.Contains("round-*/review-deep.md", agent);
        Assert.Contains("checklistTaken", agent);

        // The template's own examples are read as it says they are.
        var (advice, skipped) = Factory.Core.ChecklistAdviceText.Read(Template("eval.md"));
        Assert.Empty(skipped);
        Assert.Equal(["add", "add", "reword", "remove"], advice.Select(a => a.Change));
    }

    [Fact]
    public void The_builder_keeps_the_list_of_what_the_intent_still_needs()
    {
        Assert.Contains("## Intent", Template("build.md"));
        var builder = File.ReadAllText(Plugin("agents", "builder.md"));
        Assert.Contains("`## Intent`", builder);
        Assert.Contains("DECISION: ", builder);
    }

    [Theory]
    [InlineData("security-reviewer")]
    [InlineData("code-reviewer")]
    [InlineData("ux-reviewer")]
    [InlineData("ui-reviewer")]
    public void From_pass_2_a_reviewer_rechecks_the_open_items_first(string agent) =>
        Assert.Contains("**From round 2 on**", File.ReadAllText(Plugin("agents", $"{agent}.md")));

    [Fact]
    public void The_approver_sends_missing_evidence_back_and_asks_the_human_only_for_a_decision()
    {
        foreach (var text in new[] { File.ReadAllText(Plugin("agents", "approver.md")), Template("decision.md") })
            Assert.All(["Decision: CHANGES", "## Decision needed", "## Options", "## Recommendation"], x => Assert.Contains(x, text));
    }

    /// <summary>J-068: the diff's review passed two moved things as Notes, and the preview's review blocked on them a deploy later.</summary>
    [Fact]
    public void Both_ui_reviews_block_on_the_same_differences_from_the_prototype()
    {
        var agent = File.ReadAllText(Plugin("agents", "ui-reviewer.md"));

        Assert.Contains("missing, somewhere else, or behaves differently", agent);
        Assert.DoesNotContain("Smaller visual differences from the prototype are Notes", agent);
    }

    [Fact]
    public void A_design_specs_scope_names_the_design_document_and_a_quote_in_a_gate_line_goes_in_the_other_quote()
    {
        foreach (var f in new[] { Plugin("agents", "spec-writer.md"), Plugin("prompts", "idea-api.md") })
            Assert.All(["`docs/DESIGN.md` under Scope: In", "never `\\\"`"], x => Assert.Contains(x, File.ReadAllText(f)));
    }
}
