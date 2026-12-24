using Factory.Core;

namespace Factory.Store.Abstractions;

/// <summary>The deploy canary (contract, "Canary"), its fingerprint, state and settings.</summary>
public interface ICanary
{
    /// <summary>Whether canary.json says <c>retry</c>: a failure the human queued again (<c>canary -Retry</c>).</summary>
    bool RetryQueued();

    /// <summary>A SHA-256 over the three <see cref="Inputs"/>, so <c>canary</c> knows a pass for all of them.</summary>
    string Fingerprint();

    /// <summary>What a canary proves, hashed: <c>infra</c>, <c>templates</c> and <c>deploy</c> (contract, "Canary", "Inputs").</summary>
    IReadOnlyDictionary<string, string> Inputs();

    /// <summary>The factory package version running, as canary.json's <c>version</c> records it.</summary>
    string Version { get; }

    /// <summary>The canary's repo: FACTORY_CANARY_REPO, else &lt;GITHUB_OWNER&gt;/factory-canary; refuses with neither.</summary>
    string Repo();

    /// <summary>
    /// The canary's scaffold: FACTORY_CANARY_SCAFFOLD, else a react front end with sign-in, plus, with auth, the External
    /// ID ids from .env under <c>entra</c>; refuses invalid options, or auth without the ids (canary 15).
    /// </summary>
    System.Text.Json.Nodes.JsonObject Options();
}
