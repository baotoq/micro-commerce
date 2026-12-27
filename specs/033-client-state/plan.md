# Implementation Plan: Pages That Remember

**Branch**: `033-client-state` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

## Summary

TanStack Query owns everything the API returned. Zustand owns what only the browser knows: the theme and the
Delivery Address being typed. The pages' own `fetch` effects and the three React Contexts are removed.

## Technical Context

**Primary Dependencies**: New, both pinned: `@tanstack/react-query` and `zustand`.

**Testing**: Vitest renders with a cache of its own per test and without retries (`src/test`). The browser journeys
run unchanged.

## Decisions

- **One owner per value**: nothing from the API is copied into a store. The header's count is read from the Cart.
- **Queries live in each area's `queries.ts`**, so a key is written once.
- **Always stale, except the Categories (5 minutes)**: prices and stock move, so a page never trusts what it holds.
- **Forms read once per opening (`forForm`)**: a read in the background would bring a newer version below the edits,
  and saving would then overwrite someone else's change instead of reporting the conflict.
- **No Account in the query keys**: signing in and out both leave the page for Keycloak, which empties the cache.
- **The Delivery Address is in memory only**: it is personal data.
- **Live offers and images with a token keep their own hooks**: one is a stream, the other owns object URLs that must
  be revoked.
- **The theme's stored format changes**, so a visitor who had chosen one chooses it once more.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **III. Test-First, Fast and Isolated** | Retries, the kept address, the count, the deadline and the form's version have unit tests. | Pass |
| **IV. Secure by Default** | Only the theme is in local storage. Tokens are in no query key. | Pass |
| **VII. Simplicity and Deliberate Dependencies** | Both were asked for by the owner. They replace hand-written code in 14 files. | Pass |
| **Technology Constraints** | Neither is in the approved stack. | Amendment 1.9.0 in this change |

I, II, V and VI aren't affected.
