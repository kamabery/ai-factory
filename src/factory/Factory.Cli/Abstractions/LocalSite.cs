namespace Factory.Cli.Abstractions;

/// <summary>A target's app running on this machine: its front end, and the local identity provider's user when it has one.</summary>
public sealed record LocalSite(string Url, string? User, string? Password);
