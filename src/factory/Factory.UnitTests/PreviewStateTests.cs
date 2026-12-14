using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>A preview's outputs, out of its Terraform state in the <c>previews</c> container.</summary>
public class PreviewStateTests : CommandTestBase
{
    private static readonly string Temp = Path.Combine(Path.GetTempPath(), "preview-state-tmp");
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private IReadOnlyList<string> _args = [];

    private const string State = """
        {"version":4,"outputs":{
          "api_url":{"value":"https://api","type":"string"},
          "qa_password":{"value":"pw","type":"string","sensitive":true},
          "other_secret":{"value":"hush","type":"string","sensitive":true}},"resources":[]}
        """;

    public PreviewStateTests() => DotEnv.Get("TF_STATE_ACCOUNT").Returns("sttf");

    private PreviewState Sut => new(_tools, Files, DotEnv, Options.Create(new FactoryOptions { TempPath = Temp }));

    private void Blob(string text) => _tools.Az(default!).ReturnsForAnyArgs(c =>
    {
        _args = c.Arg<IReadOnlyList<string>>();
        Files.Put(File, text);
        return new ToolResult(0, "");
    });

    private string File => _args[_args.ToList().IndexOf("--file") + 1];

    private string Refusal() => Assert.Throws<FactoryException>(() => Sut.Outputs("o/todo", "j001", [])).Message;

    [Fact]
    public void Reads_the_previews_own_state_file_as_the_az_login_and_leaves_no_copy_of_it()
    {
        Blob(State);

        Assert.Equal("https://api", Sut.Outputs("o/todo", "j001", [])!["API_URL"]);

        Assert.StartsWith("storage blob download --auth-mode login --account-name sttf --container-name previews --name todo/j001.tfstate --file ", string.Join(' ', _args), StringComparison.Ordinal);
        Assert.Null(Files.Text(File));
    }

    [Fact]
    public void Gives_only_the_sensitive_outputs_asked_for()
    {
        Blob(State);

        var outs = Sut.Outputs("o/todo", "j001", ["qa_password"])!;

        Assert.Equal(("pw", null), (outs["qa_password"], outs["other_secret"]));
    }

    [Fact]
    public void A_state_with_no_outputs_is_an_existing_preview_with_none()
    {
        Blob("""{"version":4}""");
        Assert.Empty(Sut.Outputs("o/todo", "j001", [])!);
    }

    [Theory]
    [InlineData("ERROR: The specified blob does not exist.\nErrorCode:BlobNotFound")]
    [InlineData("ERROR: ErrorCode:BlobNotFound")]
    public void No_state_file_is_no_preview(string says)
    {
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(1, says));
        Assert.Null(Sut.Outputs("o/todo", "j001", []));
    }

    // A container or login fault must never read as "no preview": destroy would record it down and leave it running.
    [Theory]
    [InlineData("ERROR: The specified container does not exist. ErrorCode:ContainerNotFound\nmore", "ERROR: The specified container does not exist. ErrorCode:ContainerNotFound")]
    [InlineData("", "az exited 3")]
    public void Any_other_az_failure_is_a_refusal(string says, string why)
    {
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(3, says));
        Assert.Equal($"cannot read Terraform state todo/j001.tfstate: {why}", Refusal());
    }

    [Fact]
    public void A_file_that_is_not_JSON_and_a_missing_account_are_refusals()
    {
        Blob("<html>");
        Assert.Equal("cannot read Terraform state todo/j001.tfstate: it is not JSON", Refusal());
        Assert.Null(Files.Text(File));

        DotEnv.Get("TF_STATE_ACCOUNT").Returns((string?)null);
        Assert.Equal("TF_STATE_ACCOUNT is not set in .env; run factory previews-env", Refusal());
    }
}
