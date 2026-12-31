# Agent instructions

The engineering rules are in [the constitution](.specify/memory/constitution.md), the domain vocabulary
is in [CONTEXT.md](CONTEXT.md), how to run the app is in [docs/running.md](docs/running.md), and how to change and test it
is in [docs/development.md](docs/development.md).

In a cloud session, run `.claude/hooks/session-start.sh` before the first build or test: it installs what is missing and starts Docker.
Run it again when a lockfile changed or Docker stopped. Don't install tools by hand; add a missing one to `.devcontainer/install.sh`, which the dev container shares.

## Pull requests

A pull request stays a draft until it needs nothing but a review.

- Before pushing, run the static analysis for what you changed ([Development](docs/development.md#static-analysis)) and the tests.
  Fix what it finds. Don't add to the lists of old findings, and don't silence a rule without a comment that says why.
- Open the pull request as a draft. Wait until every check on its last commit has finished, SonarCloud included.
- Read SonarCloud's findings, also when its quality gate passed: a passed gate can still leave issues. Fix the new ones
  in the same pull request. If one is wrong, say so in the description.
- Only then mark it ready and ask for a review. If you push again, wait for the checks again before you ask for a merge.

SonarCloud's open issues for a pull request, without signing in:
`https://sonarcloud.io/api/issues/search?componentKeys=baotoq_micro-commerce&resolved=false&pullRequest=<number>`

### Screenshots

A pull request that changes what a user sees MUST show screenshots of the changed UI in its description.

- Take them from the running app (`aspire run`), not from a mockup. Cover every changed screen, and the
  states that matter to the change, such as empty, error or signed out.
- For a change to an existing screen, show before and after.
- If the UI changes again during review, retake the screenshots.
- Commit the images to the branch in the feature's `specs/<NNN-name>/screenshots/`, or in
  `docs/screenshots/<topic>/` when there is no spec. Embed them with a URL pinned to the commit, so they
  still load after the branch is deleted:
  `![Cart page](https://raw.githubusercontent.com/baotoq/micro-commerce/<commit-sha>/<path>.png)`
- The repository is public: use seeded or made-up data only, with no passwords, tokens or personal data in
  the picture.
- If you can't take a screenshot, say so and why in the description. Don't leave it out silently.
