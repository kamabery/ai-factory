namespace Factory.Runner.Abstractions;

/// <summary>claude-run.ps1's Invoke-ClaudeStream: one headless claude pass with the factory plugin, in a job's work dir.</summary>
public interface IClaudeRunner
{
    /// <summary>
    /// Runs <paramref name="prompt"/> in <paramref name="workDir"/> for job <paramref name="jobId"/>, streaming every output line
    /// to <paramref name="log"/> as it arrives. <paramref name="childEnv"/> is set for claude only (null removes a variable);
    /// <paramref name="resumeSession"/>, when not empty, continues that claude session.
    /// </summary>
    ClaudeRun Run(string jobId, string prompt, string workDir, string log, IReadOnlyDictionary<string, string?> childEnv, string resumeSession);

    /// <summary>
    /// The evaluator agent's pass on a done job (contract, "The factory's evaluation"): in the job's folder, able to write only its
    /// <c>eval.md</c>, and reading <paramref name="ideaDir"/> too.
    /// </summary>
    ClaudeRun Evaluate(string jobId, string prompt, string jobDir, string? ideaDir, string log, IReadOnlyDictionary<string, string?> childEnv);

    /// <summary>
    /// The issue-fixer agent's pass on issue <paramref name="id"/> (contract, "Issues"): in <paramref name="clone"/>, able to read its history, and to write
    /// only <c>proposal.md</c> and <c>spec.md</c> in <paramref name="issueDir"/>.
    /// </summary>
    ClaudeRun Propose(string id, string prompt, string clone, string issueDir, string log, IReadOnlyDictionary<string, string?> childEnv);
}
