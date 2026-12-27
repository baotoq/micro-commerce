# Implementation Plan: The Luma Design System

**Branch**: `034-luma` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

## Summary

The components in `src/components/ui` are regenerated in the `base-luma` style, the colours in `index.css` come from
the preset [b2D0wqNxT](https://ui.shadcn.com/create?preset=b2D0wqNxT), and the pages follow with rounder corners,
larger buttons and cards around lists.

## Technical Context

**Primary Dependencies**: None added.

**Testing**: The existing unit tests and browser journeys, one new unit test for the tabs.

## Decisions

- **`shadcn add --overwrite`, not `shadcn apply`**: `apply` also installs the CLI, `next-themes` and an icon set, and
  rewrites `index.css`.
- **Lucide icons stay**: the preset's Hugeicons need two more packages for the same icons.
- **Solid menus, not the preset's translucent ones**: the text of the page showed through them, and the Account ID was
  hard to read.
- **`--brand`**: the preset's dark primary works behind white text, but has a contrast of only 2.2 as a text or line on
  the dark page. Those use `brand`, which is a lighter blue in dark and the primary in light.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **I. Ubiquitous Language** | No UI text changes. | Pass |
| **III. Test-First, Fast and Isolated** | The one new behaviour, keeping the current tab in view, has a unit test. | Pass |
| **VII. Simplicity and Deliberate Dependencies** | No new package. | Pass |

II, IV, V and VI aren't affected.
