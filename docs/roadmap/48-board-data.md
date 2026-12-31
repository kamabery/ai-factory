# 48: Where the board keeps its data, and whether it survives

**Status:** drafted 2026-12-30, not grilled. **Depends on:** nothing. **Order:** to decide; proposed before 35, since the cloud release picks a store too.

## Why

Kurt, 2026-12-30: "examine how the board manages data. I think a lot of it is just markdown files that may or may not make it to github so we need
something more durable."

The issues, the evaluations and the idea sessions are now worth keeping for their own sake, and nobody has checked what it takes to lose them.

## What is true today (read 2026-12-30)

- **None of it goes to GitHub, on purpose.** `.factory-runs/` is gitignored, because a tracked backlog once blocked an approved merge (CLAUDE.md).
- **It is not only on this machine.** The local board runs with `FACTORY_STATE=azure`: every `factory` command pushes what changed to an Azure Blob container,
  which is the record, and the folder is its cache ([State backends](../FACTORY-CONTRACT.md#state-backends)). `issues.json`, evaluations, ideas, sessions and jobs are in it.
- **It is about 570 files, 35 MB:** JSON for the board, issues, checklist and sessions; Markdown for specs, reviews and evaluations; JSONL for events and
  transcripts; and screenshots.
- **A database backend exists** (`sqlite`, `sql`; spec 13), for the board and the events only. This board does not use it.

## The gaps

1. **One copy.** One storage account, in one region (LRS), in one subscription. Blob versioning is on. The Terraform sets no soft delete for blobs or the
   container, no lock against deletion, and no second copy.
2. **No restore has been tried.** `docs/STATE.md` has steps for one bad `board.json`, and none for losing the container or the account.
3. **Only `board.json` is checked against another writer.** For the rest, `issues.json` included, the last writer wins, so a second machine could overwrite an entry
   without a word.
4. **The size cap deletes.** At 1 GB, far off today, it removes finished jobs' logs, then their folders, then old sessions. That fits logs, not specs and reviews.
5. **Writes have been cut off.** Eleven `events.jsonl.*.tmp` files, about 1 MB each, were left between 2026-12-14 and 2026-12-18. Whether an event was lost is not known.
6. **Nothing tells the person when a push fails** other than a line in a command's output. To confirm.
7. **`.env` is on this machine only,** and the board cannot run without it. It holds secrets, so it belongs in a vault, not with the rest.

## To find out first

- Each kind of file: who writes it, who reads it, whether it could be made again, and what losing it would cost.
- Whether the container holds everything the folder does, compared by content and not by the cache's own list.
- What left the `.tmp` files, and whether `events.jsonl` is whole.
- What a full restore to an empty folder takes, done once for real, in a copy.

## Directions

| | What | For | Against |
| --- | --- | --- | --- |
| A | **Keep files in Blob, and make them safe:** soft delete, a lock, a second copy, a checked write for `issues.json`, and a rehearsed restore | Small; closes gaps 1 to 4 | Still files: no queries, no history of one entry |
| B | **Move what is really data into a database** (board, events, issues, checklist, evaluations' ratings); documents and pictures stay in Blob | Transactions, queries, one entry's history; the cloud board needs `sql` anyway | More work; Azure SQL costs something each month, and SQLite is a file that needs its own backup |
| C | **Commit the documents worth reading to GitHub,** in a repo of their own: specs, reviews, evaluations | Readable, diffable, a second copy at another provider | A push per job, and a private repo; not for JSON that changes all day |

**Recommended:** A first, since it is small and covers the loss that matters; then decide B with the cloud release. C only if the documents are wanted on GitHub for reading.
Not in this repo in any case: factory state must never dirty the release checkout.

## Questions to grill

| | Question | Recommended |
| --- | --- | --- |
| Q1 | What would hurt to lose? | Issues, evaluations, ideas and specs. Not logs, transcripts or pictures of finished jobs |
| Q2 | How much work may a failure cost? | At most the command that was running |
| Q3 | Where does the second copy live? | Another storage account in another region, written daily |
| Q4 | Do the issues and the checklist go into the database? | Yes, with B, not before |
| Q5 | Should specs and evaluations be readable on GitHub? | Only if the person would read them there |
| Q6 | What may it cost a month? | To set; the state costs under $1 a month today (`docs/STATE.md`) |

## Done when

- The table of files, writers and value is in the contract.
- A restore from the second copy to an empty folder has been done, timed and written down, and the board works on it.
- A failed push shows on the board.
- Two writers to `issues.json` cannot lose each other's change: a test, red then green.
