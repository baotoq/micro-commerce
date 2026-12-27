# Agent instructions

The engineering rules are in [the constitution](.specify/memory/constitution.md), the domain vocabulary
is in [CONTEXT.md](CONTEXT.md), and how to run and test the app is in [README.md](README.md).

## Pull requests

A pull request that changes what a user sees MUST show screenshots of the changed UI in its description.

- Take them from the running app (`aspire run`), not from a mockup. Cover every changed screen, and the
  states that matter to the change, such as empty, error or signed out.
- For a change to an existing screen, show before and after.
- If the UI changes again during review, retake the screenshots.
- Commit the images to the branch in the feature's `specs/<NNN-name>/screenshots/`, or in
  `docs/screenshots/<topic>/` when there is no spec. Embed them with a URL pinned to the commit, so they
  still load after the branch is deleted:
  `![Traffic page](https://raw.githubusercontent.com/baotoq/micro-commerce/<commit-sha>/<path>.png)`
- The repository is public: use seeded or made-up data only, with no passwords, tokens or personal data in
  the picture.
- If you can't take a screenshot, say so and why in the description. Don't leave it out silently.
