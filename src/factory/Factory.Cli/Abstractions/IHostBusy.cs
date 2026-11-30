namespace Factory.Cli.Abstractions;

/// <summary>What keeps the factory host from stopping (contract, "Host", Busy), or null.</summary>
public interface IHostBusy
{
    string? Holder();
}
