namespace Factory.Store;

/// <summary>
/// host.json (contract, "Host"): the published copy's folder and port, the checkout, branch and commit it was published
/// from, and the environment a process running from that copy inherits.
/// </summary>
public sealed class HostSettings
{
    public string App { get; set; } = "";
    public int Port { get; set; }
    public string Checkout { get; set; } = "";
    public string? Branch { get; set; }
    public string? Commit { get; set; }
    public string? PublishedAt { get; set; }
    public Dictionary<string, string> Environment { get; set; } = [];
}
