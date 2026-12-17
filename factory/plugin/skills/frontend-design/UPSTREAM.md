# Upstream

`SKILL.md` and `LICENSE.txt` are `skills/frontend-design` from https://github.com/anthropics/skills, unchanged, as
the template workspace's `.claude/skills/frontend-design` is (spec 30, D1).

- Commit: recorded in `skills-lock.json` at the repo root.
- Tracked upstream (spec 30, D9): the `republish` skill refreshes this copy and the template workspace's together. A
  test (`PluginTests`) fails when the two `SKILL.md` files differ. Don't edit them here.
- This copy is the one an idea session's system prompt carries; builds load `/aspire-starter:frontend-design`.
