# Git workflow and public-repo hygiene

- Branch per change from `main`; PR to `main`; never push to `main` directly.
- Conventional Commits: `feat:`, `fix:`, `docs:`, `test:`, `refactor:`, `chore:`, `ci:`.
  Breaking CLI or manifest changes: `!` and a `BREAKING CHANGE:` footer.
- **No Claude attribution anywhere outside `.claude/` and `CLAUDE.md`**: no
  `Co-Authored-By: Claude`, no "Generated with Claude Code" in commits, PR bodies, issues,
  code comments, docs or release notes.
- No names, logos, schemas, table names, models or migrations from commercial or client
  products in code, fixtures, samples, tests, issues or commit messages. Use made-up domains.
- No personal data (emails, names) in fixtures or logs; no internal URLs or hostnames.
- User-visible changes get a line in `CHANGELOG.md` under `## [Unreleased]`.
- Commit only when the user asks. Never rewrite published history (`main`, tags).
