namespace Factory.Cli;

/// <summary>The settings <c>factory previews-env</c> writes, in the order it prints them (contract, "Deploy").</summary>
public static class PreviewsEnv
{
    public static readonly IReadOnlyList<string> Settings =
    [
        "AZURE_GH_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID", "TF_STATE_ACCOUNT", "AZURE_APPLY_CLIENT_ID",
        "TF_PLATFORM", "TF_DEPLOYER_OBJECT_ID", "FACTORY_PLATFORM_SERVER_ID", "ENTRA_APPLY_CLIENT_ID", "FACTORY_ENTRA_TENANT_ID", "FACTORY_ENTRA_SUBDOMAIN", "FACTORY_ENTRA_USER_FLOW_ID",
    ];

    /// <summary>Where the setup is, relative to the factory root.</summary>
    public const string InfraDir = "factory/infra/previews";
}
