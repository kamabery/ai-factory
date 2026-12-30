using System.Text.Json.Nodes;

namespace Factory.Store.Abstractions;

/// <summary>One command's hold on the board, from its lock to its push. Dispose releases the lock.</summary>
public interface IBoardSession : IDisposable
{
    /// <summary>The board as read under the lock; a new object after <see cref="Unlocked"/>.</summary>
    JsonObject Board { get; }

    /// <summary>Writes the board: atomically to board.json, and in azure to the container under the lease.</summary>
    void Save();

    /// <summary>Appends one events.jsonl line, <c>ts</c> already first; in azure also to this month's blob.</summary>
    void AddEvent(JsonObject e);

    /// <summary>
    /// Runs a long step (a clone, a gate) with the board lock released, so a dashboard move does not wait it out, then
    /// takes the lock back, waiting as long as it takes, and reads the board again: callers re-fetch their job after. A shared
    /// file saved before it is <see cref="Share"/>d first, or another machine's change to it in between is lost.
    /// </summary>
    void Unlocked(Action work);

    /// <summary>
    /// With shared files (azure, or sql with FACTORY_BLOB_URL), uploads the one file at <paramref name="path"/> (relative
    /// to FACTORY_HOME, '/' separators) now, not only at <see cref="Close"/>; nothing otherwise. A failed upload is
    /// ignored: Close pushes it again (contract, "Canary", "Phases").
    /// </summary>
    void Share(string path);

    /// <summary>
    /// How every command ends, still under the lock: in azure, push what changed and hold the container to its
    /// cap. Returns the stderr lines a failed push leaves (the command's own result stands).
    /// </summary>
    IReadOnlyList<string> Close();
}
