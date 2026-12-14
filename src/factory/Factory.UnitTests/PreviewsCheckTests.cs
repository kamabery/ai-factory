using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>doctor's <c>previews</c> check (contract, "Secrets, init and doctor"): the setup's settings.</summary>
public class PreviewsCheckTests
{
    private static readonly string[] Settings =
    [
        "AZURE_GH_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID", "TF_STATE_ACCOUNT", "AZURE_APPLY_CLIENT_ID",
        "TF_PLATFORM", "TF_DEPLOYER_OBJECT_ID", "FACTORY_PLATFORM_SERVER_ID", "ENTRA_APPLY_CLIENT_ID", "FACTORY_ENTRA_TENANT_ID",
        "FACTORY_ENTRA_SUBDOMAIN", "FACTORY_ENTRA_USER_FLOW_ID",
    ];

    private const string Fix = "terraform apply in factory/infra/previews, then factory previews-env (docs/DEPLOY.md)";
    private readonly IDotEnv _env = Substitute.For<IDotEnv>();

    public PreviewsCheckTests()
    {
        _env.Get(Arg.Any<string>()).Returns(c => c.Arg<string>() + "-value");
        _env.Get("FACTORY_DEPLOYS").Returns("on");
    }

    private DoctorResult? Check() => new PreviewsCheck(_env).Check();

    [Theory]
    [InlineData(null)]
    [InlineData("off")]
    public void Is_named_previews_and_skipped_while_deploys_are_off(string? setting)
    {
        Assert.Equal("previews", new PreviewsCheck(_env).Name);
        _env.Get("FACTORY_DEPLOYS").Returns(setting);

        Assert.Null(Check());
    }

    [Fact]
    public void Passes_with_every_setting() =>
        Assert.Equal(DoctorResult.Ok(".env has the 12 settings"), Check());

    [Fact]
    public void Names_each_missing_setting()
    {
        _env.Get("TF_STATE_ACCOUNT").Returns((string?)null);
        _env.Get("TF_PLATFORM").Returns((string?)null);

        Assert.Equal(DoctorResult.Fail("missing from .env: TF_STATE_ACCOUNT, TF_PLATFORM", Fix), Check());
    }

    [Fact]
    public void Lists_each_setting_the_contract_names()
    {
        Assert.Equal(Settings, PreviewsEnv.Settings);
    }
}
