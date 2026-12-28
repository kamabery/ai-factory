/** When a usage limit resets, in the human's time. */
export const resetTime = (at: string) => new Date(at).toLocaleString([], { weekday: 'short', hour: 'numeric', minute: '2-digit' })

/** What each flag reason means for the human, shown above the flag's own detail in the job modal (contract, "Blocked"). */
export const FLAG_MEANS: Record<string, string> = {
  escalated: 'the factory stopped short of the gate and needs your decision before this goes further.',
  decision: 'the factory needs your decision: only you can settle this. Answer it in a Rework note, or merge or discard.',
  'max-rounds': 'the job used all its passes and its intent is still not met. What is open, and what was tried, is below. A Rework gives it all its passes again.',
  'gate-failed': 'a gate command exited non-zero; gate.log has the output.',
  'merge-blocked': 'the merge was refused.',
  environment: 'the devops agent judged the environment or the factory at fault, which cannot be fixed by an agent. Fix the cause, then Retry deploy.',
  'deploy-fix-rounds': 'two deploy-fix rounds did not get the change deployed; the diagnosis is below. Rework it, or discard it.',
  'deploy-failed': 'the preview did not deploy in five attempts; deploy-<n>.log has the run log, and the preview is left up for you to look at.',
  'canary-failed': 'the factory\'s own test deployment (the canary) failed too, so the fault is the factory\'s or Azure\'s, not this job\'s; no deploy attempt was used. Its log has the run. Fix the cause, then Retry deploy.',
  'out-of-scope': 'the build changed the paths below, which match none of the Scope: In globs in the spec, and its passes ran out. Rework with a line "Scope +: <glob>, <glob>" to keep them (the spec is widened), or with a note asking the builder to remove them.',
  'spec-stale': 'a job from the same idea merged after this spec was written, and the builder found the spec no longer holds against main (its reasons are below). Rework with its proposed "Scope +: <glob>" line and AC wording, or discard.',
  'usage-limit': 'claude stopped on a usage limit (the subscription limit, or a Foundry quota), not on a decision, and the queue waits. Once the limit has reset, Resume continues the same claude session in the stage it stopped in; nothing is re-run.',
  'github-permission': "GitHub refused the deploy because the GitHub App lacks the permission named below. Add it in the App's settings and accept it on the installation, then run factory redeploy <id>; no deploy attempt was used.",
}
