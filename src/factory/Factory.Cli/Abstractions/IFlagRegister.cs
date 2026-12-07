namespace Factory.Cli.Abstractions;

/// <summary>
/// Deploy step 6a (spec 28; contract, "Deploy"): adds the job's flags.json rows to the preview's flag store, with az signed in
/// as the factory. The job's own <c>flags register</c> verb is never run: it would be the job's code holding that credential.
/// </summary>
public interface IFlagRegister
{
    /// <summary>Registers the flags of the job clone at <paramref name="clone"/>; <paramref name="lines"/> gets the <c>## Flags</c> lines.</summary>
    FlagRegisterOutcome Register(string clone, List<string> lines);
}
