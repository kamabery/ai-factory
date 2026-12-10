namespace Factory.Store.Abstractions;

/// <summary>A preview's Terraform state (contract, "Deploy", "A preview's outputs"): read only, never written by the factory.</summary>
public interface IPreviewState
{
    /// <summary>
    /// The outputs of <paramref name="target"/>'s preview <paramref name="environment"/> by name, or null when it has no
    /// state file, so does not exist. A sensitive output is null unless <paramref name="sensitive"/> names it. Throws a
    /// one-line <see cref="Core.FactoryException"/> when the state cannot be read.
    /// </summary>
    IReadOnlyDictionary<string, string?>? Outputs(string target, string environment, IReadOnlyCollection<string> sensitive);
}
