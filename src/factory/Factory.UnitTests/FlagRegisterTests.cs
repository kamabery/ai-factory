using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>
/// Deploy step 6a (contract, "Deploy", spec 28): the factory adds a preview's flag rows with az, signed in as itself, and
/// never runs the job's own code to do it.
/// </summary>
public class FlagRegisterTests
{
    private static readonly string Clone = Path.Combine(Path.GetTempPath(), "flag-clone");
    private static readonly string Manifest = Path.Combine(Clone, "flags.json");
    private static readonly string Tfvars = Path.Combine(Clone, "IaC", "envs", "ephemeral.tfvars");
    private const string Store = """
        flags_table = {
          storage_account_id = "/subscriptions/s-1/resourceGroups/rg-flags/providers/Microsoft.Storage/storageAccounts/stflags01"
          name               = "todo"
        }
        """;

    private readonly MemoryFiles _files = new();
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly List<string> _lines = [];

    public FlagRegisterTests() => _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(0, ""));

    private FlagRegisterOutcome Register() => new FlagRegister(_files, _tools).Register(Clone, _lines);

    [Fact]
    public void A_clone_without_flags_json_has_nothing_to_register_and_no_note()
    {
        _files.Put(Tfvars, Store);

        var r = Register();

        Assert.Equal(FlagRegisterOutcome.Skipped("no flags.json"), r);
        Assert.Null(r.Note);
        Assert.Equal(["flags: skipped: no flags.json"], _lines);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("flags_table = null\n")]
    public void Flags_without_a_store_skip_with_a_note_and_never_fail(string? tfvars)
    {
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false }]""");
        if (tfvars is not null) _files.Put(Tfvars, tfvars);

        var r = Register();

        Assert.Equal("skipped", r.Status);
        Assert.Equal("flags register skipped: no flag store (no flags_table in IaC/envs/ephemeral.tfvars)", r.Note);
        Assert.Equal(["flags: skipped: no flags_table in IaC/envs/ephemeral.tfvars"], _lines);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }

    [Fact]
    public void Each_row_is_inserted_with_az_as_the_factory_preview_on_and_the_default_elsewhere()
    {
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false }]""");
        _files.Put(Tfvars, Store);
        var calls = new List<string>();
        _tools.Az(default!).ReturnsForAnyArgs(c => { calls.Add(string.Join(' ', c.Arg<IReadOnlyList<string>>())); return new ToolResult(0, ""); });

        var r = Register();

        Assert.Equal(FlagRegisterOutcome.Pass, r);
        Assert.Null(r.Note);
        Assert.Equal(
            [
                Insert("preview", "true"), Insert("dev", "false"), Insert("staging", "false"), Insert("prod", "false"),
            ], calls);
        Assert.Equal(
            [
                "flags: added preview/tags-page = true", "flags: added dev/tags-page = false", "flags: added staging/tags-page = false",
                "flags: added prod/tags-page = false", "flags: 4 added, 0 kept in todo",
            ], _lines);
    }

    private static string Insert(string env, string value) =>
        "storage entity insert --auth-mode login --account-name stflags01 --table-name todo "
        + $"--entity PartitionKey={env} RowKey=tags-page Enabled={value} Enabled@odata.type=Edm.Boolean --if-exists fail --only-show-errors --output none";

    [Fact]
    public void A_row_that_exists_is_kept_on_the_az_clis_own_reply()
    {
        // What az storage entity insert really prints for an existing row (J-051, read live): no ErrorCode line.
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false }]""");
        _files.Put(Tfvars, Store);
        _tools.Az(Arg.Is<IReadOnlyList<string>>(a => a.Contains("PartitionKey=dev")))
            .Returns(new ToolResult(1, "ERROR: The specified entity already exists."));

        var r = Register();

        Assert.Equal(FlagRegisterOutcome.Pass, r);
        Assert.Contains("flags: kept dev/tags-page", _lines);
        Assert.Equal("flags: 3 added, 1 kept in todo", _lines[^1]);
    }

    [Fact]
    public void A_row_that_exists_is_kept_as_it_is()
    {
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false }]""");
        _files.Put(Tfvars, Store);
        _tools.Az(Arg.Is<IReadOnlyList<string>>(a => a.Contains("PartitionKey=dev")))
            .Returns(new ToolResult(1, "ERROR: The specified entity already exists.\nErrorCode:EntityAlreadyExists"));

        var r = Register();

        Assert.Equal(FlagRegisterOutcome.Pass, r);
        Assert.Contains("flags: kept dev/tags-page", _lines);
        Assert.Equal("flags: 3 added, 1 kept in todo", _lines[^1]);
    }

    [Fact]
    public void A_description_is_inserted_with_the_row_and_merged_alone_into_a_kept_row()
    {
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false, "description": "Tags page, with filters" }]""");
        _files.Put(Tfvars, Store);
        var calls = new List<IReadOnlyList<string>>();
        _tools.Az(default!).ReturnsForAnyArgs(c =>
        {
            var a = c.Arg<IReadOnlyList<string>>();
            calls.Add(a);
            return a.Contains("insert") && a.Contains("PartitionKey=dev")
                ? new ToolResult(1, "ERROR: The specified entity already exists.\nErrorCode:EntityAlreadyExists")
                : new ToolResult(0, "");
        });

        Assert.Equal(FlagRegisterOutcome.Pass, Register());

        Assert.Contains("Description=Tags page, with filters", calls[0]);
        Assert.Equal(
            "storage entity merge --auth-mode login --account-name stflags01 --table-name todo "
            + "--entity PartitionKey=dev RowKey=tags-page Description=Tags page, with filters --only-show-errors --output none",
            string.Join(' ', calls.Single(a => a.Contains("merge"))));
        Assert.DoesNotContain(calls.Single(a => a.Contains("merge")), x => x.StartsWith("Enabled", StringComparison.Ordinal));
        Assert.Contains("flags: kept dev/tags-page, description updated", _lines);
    }

    [Fact]
    public void Without_a_description_a_kept_row_is_not_touched()
    {
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false }]""");
        _files.Put(Tfvars, Store);
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(1, "ErrorCode:EntityAlreadyExists"));

        Assert.Equal(FlagRegisterOutcome.Pass, Register());

        _tools.DidNotReceive().Az(Arg.Is<IReadOnlyList<string>>(a => a.Contains("merge")));
        _tools.DidNotReceive().Az(Arg.Is<IReadOnlyList<string>>(a => a.Any(x => x.StartsWith("Description=", StringComparison.Ordinal))));
    }

    [Fact]
    public void A_failed_description_merge_fails_the_attempt()
    {
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false, "description": "Tags" }]""");
        _files.Put(Tfvars, Store);
        _tools.Az(default!).ReturnsForAnyArgs(c => c.Arg<IReadOnlyList<string>>().Contains("merge")
            ? new ToolResult(1, "ERROR: AuthorizationPermissionMismatch")
            : new ToolResult(1, "ErrorCode:EntityAlreadyExists"));

        Assert.Equal(FlagRegisterOutcome.Failed("az storage entity merge preview/tags-page failed: ERROR: AuthorizationPermissionMismatch"), Register());
    }

    [Fact]
    public void Any_other_az_error_fails_with_its_first_line_and_stops()
    {
        _files.Put(Manifest, """[{ "key": "tags-page", "default": false }]""");
        _files.Put(Tfvars, Store);
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(1, "ERROR: AuthorizationPermissionMismatch\nmore"));

        var r = Register();

        Assert.Equal(FlagRegisterOutcome.Failed("az storage entity insert preview/tags-page failed: ERROR: AuthorizationPermissionMismatch"), r);
        _tools.ReceivedWithAnyArgs(1).Az(default!);
    }

    [Fact]
    public void A_manifest_that_does_not_parse_fails_before_any_az()
    {
        _files.Put(Manifest, "not json");
        _files.Put(Tfvars, Store);

        var r = Register();

        Assert.Equal("failed", r.Status);
        Assert.StartsWith("flags.json is not valid JSON", r.Reason);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }
}
