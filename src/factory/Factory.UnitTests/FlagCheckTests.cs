using Factory.Core;

namespace Factory.UnitTests;

/// <summary><c>factory check flags</c>'s rules (contract, "factory commands", spec 28): the manifest against the code's flag reads.</summary>
public class FlagCheckTests
{
    private const string TwoFlags = """[{ "key": "tags-page", "default": false }, { "key": "dark-mode", "default": true }]""";

    private static readonly FlagSource[] UsesBoth =
    [
        new("src/Api/TagsEndpoints.cs", "var on = await client.GetBooleanValueAsync(\"tags-page\", false);\n"),
        new("src/Web/src/Theme.tsx", "const dark = useBooleanFlagValue('dark-mode', true);\n"),
    ];

    private static IReadOnlyList<string> Check(string? manifest, IEnumerable<FlagSource> sources, params string[] args) =>
        FlagCheck.Failures(FlagCheckRequest.Parse(["flags", .. args]), manifest, [.. sources]);

    private static string Refusal(params string[] args) =>
        Assert.Throws<FactoryException>(() => FlagCheckRequest.Parse(args)) is var e && e.ExitCode == 2 ? e.Message : $"exit {e.ExitCode}";

    [Fact]
    public void A_manifest_whose_every_flag_is_read_and_every_read_is_declared_passes()
    {
        Assert.Empty(Check(TwoFlags, UsesBoth));
    }

    [Theory]
    [InlineData("await flags.GetBooleanValueAsync( \"tags-page\", false)")]
    [InlineData("flags.GetBooleanValue(\"tags-page\", false)")]
    [InlineData("client.getBooleanValue('tags-page', false)")]
    [InlineData("useBooleanFlagValue(\"tags-page\", false)")]
    [InlineData("@if (await Flags.IsEnabledAsync(\"tags-page\"))")]
    public void Each_call_in_the_contract_counts_as_a_use(string line)
    {
        Assert.Empty(Check("""[{ "key": "tags-page", "default": false }]""", [new FlagSource("src/a.cs", line)]));
    }

    [Theory]
    [InlineData("src/Api/TagsEndpoints.cs", true)]
    [InlineData("src/Web/Pages/Tags.razor", true)]
    [InlineData("src/web/src/routes/tags.tsx", true)]
    [InlineData("src/web/src/lib/latest.ts", true)]
    [InlineData("src/Api/Contest.cs", true)]
    [InlineData("README.md", false)]
    [InlineData("src/web/node_modules/x/index.ts", false)]
    [InlineData("src/Api/bin/Debug/a.cs", false)]
    [InlineData("tests/Api.Tests/FlagTests.cs", false)]
    [InlineData("src/Test/Helpers.cs", false)]
    [InlineData("src/Api.Tests/Flags.cs", false)]
    [InlineData("src/factory/Factory.UnitTests/Fakes.cs", false)]
    [InlineData("src/Api/FlagClientTests.cs", false)]
    [InlineData("src/web/src/lib/flags.test.ts", false)]
    [InlineData("src/web/src/Toggle.test.tsx", false)]
    [InlineData("src/web/e2e/tags.spec.ts", false)]
    [InlineData("src/web/e2e/tags.spec.tsx", false)]
    public void Tests_build_output_and_other_files_are_not_scanned(string path, bool scanned)
    {
        Assert.Equal(scanned, FlagCheck.IsScanned(path));
    }

    [Fact]
    public void A_key_read_in_code_but_not_in_the_manifest_fails_at_its_first_use()
    {
        var sources = UsesBoth.Append(new FlagSource("src/Web/src/Nav.tsx", "x\ny\nif (useBooleanFlagValue(\"beta-nav\", false)) {}\nuseBooleanFlagValue(\"beta-nav\", false)\n"));

        Assert.Equal(["check failed: flags.json has no 'beta-nav', used in src/Web/src/Nav.tsx:3"], Check(TwoFlags, sources));
    }

    [Fact]
    public void A_manifest_key_read_nowhere_is_an_orphan()
    {
        Assert.Equal(["check failed: flags.json has 'dark-mode', used nowhere"], Check(TwoFlags, UsesBoth.Take(1)));
    }

    [Fact]
    public void A_key_that_is_only_a_string_elsewhere_is_not_a_use()
    {
        Assert.Equal(["check failed: flags.json has 'dark-mode', used nowhere"],
            Check(TwoFlags, [UsesBoth[0], new FlagSource("src/a.cs", "var name = \"dark-mode\";")]));
    }

    [Fact]
    public void A_key_twice_in_the_manifest_fails_once()
    {
        const string twice = """[{ "key": "tags-page", "default": false }, { "key": "tags-page", "default": true }, { "key": "tags-page", "default": true }]""";

        Assert.Equal(["check failed: flags.json has 'tags-page' more than once"], Check(twice, UsesBoth.Take(1)));
    }

    [Fact]
    public void A_flag_with_no_key_or_no_boolean_default_fails_by_its_place_or_key()
    {
        const string bad = """[{ "default": false }, { "key": "", "default": false }, { "key": "tags-page", "default": "no" }, { "key": "dark-mode" }]""";

        Assert.Equal(
            [
                "check failed: flags.json flag 1 has no key",
                "check failed: flags.json flag 2 has no key",
                "check failed: flags.json flag 'tags-page' has no boolean default",
                "check failed: flags.json flag 'dark-mode' has no boolean default",
            ],
            Check(bad, UsesBoth));
    }

    [Theory]
    [InlineData("[{ \"key\": ", "check failed: flags.json is not valid JSON: ")]
    [InlineData("{ \"flags\": [] }", "check failed: flags.json is not an array of flags")]
    [InlineData("[\"tags-page\"]", "check failed: flags.json is not an array of flags")]
    public void A_manifest_that_does_not_parse_fails_once_whatever_the_code_reads(string manifest, string failure)
    {
        var failures = Check(manifest, UsesBoth, "--flag", "tags-page");

        Assert.StartsWith(failure, Assert.Single(failures));
    }

    [Fact]
    public void A_flag_the_gate_names_must_be_in_the_manifest()
    {
        Assert.Equal(["check failed: flags.json has no 'beta-nav', which --flag names"],
            Check(TwoFlags, UsesBoth, "--flag", "tags-page", "--FLAG", "beta-nav"));
    }

    [Fact]
    public void With_no_manifest_it_passes_unless_the_gate_names_a_flag()
    {
        Assert.Empty(Check(null, UsesBoth));
        Assert.Equal(["check failed: flags.json does not exist"], Check(null, UsesBoth, "--flag", "tags-page"));
    }

    [Theory]
    [InlineData(new[] { "flags", "--key", "x" }, "check refused: unknown option '--key'")]
    [InlineData(new[] { "flags", "tags-page" }, "check refused: unexpected argument 'tags-page'")]
    [InlineData(new[] { "flags", "--flag" }, "check refused: --flag needs a value")]
    public void Usage_errors_are_refused_with_exit_2(string[] args, string refusal)
    {
        Assert.Equal(refusal, Refusal(args));
    }

    [Fact]
    public void It_parses_the_flags_the_gate_names()
    {
        Assert.Equal(["a", "b"], FlagCheckRequest.Parse(["FLAGS", "--flag", "a", "--flag", "b"]).Flags);
    }
}
