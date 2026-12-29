using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.Store.Abstractions;

/// <summary>Build check 3 (contract, "Template provenance"): which of a round's changes touch template-sourced files.</summary>
public interface ITemplateProvenance
{
    Provenance For(JsonObject board, Job job);

    /// <summary>Which of <paramref name="files"/> a template put in the job's target, whatever round changed them.</summary>
    IReadOnlyList<string> Of(JsonObject board, Job job, IEnumerable<string> files);
}
