# Implementation Plan: A Web App That Looks Like a Shop

**Branch**: `032-ui-refresh` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

## Summary

Tailwind CSS 4 through its Vite plugin, and shadcn/ui components on Base UI, copied into `src/components/ui` by the
shadcn CLI. The pages keep their data flow and are rewritten only in what they render.

## Technical Context

**Primary Dependencies**: New, all pinned: `tailwindcss`, `@tailwindcss/vite`, `tw-animate-css`, `@base-ui/react`,
`class-variance-authority`, `cn`, `lucide-react`, `sonner` and `@fontsource-variable/geist` (self-hosted, with
Vietnamese glyphs).

**Testing**: Vitest for the theme and the Category dialogs, and the existing browser journeys.

## Decisions

- **Base UI, not Radix**: it is what shadcn/ui installs by default since July 2026.
- **`shadcn eject`**: the part of its shared CSS that our components use is inlined in `index.css`, so the CLI and its dependencies aren't installed with
  the app. `components.json` stays, so `pnpm dlx shadcn add <component>` still works.
- **Own theme provider (`components/theme.tsx`)**: about 40 lines instead of `next-themes`, which is made for
  server-rendered pages.
- **Native `<select>`**: the lists are plain, and phones show their own picker.
- **No state library**: the shared state is the session, the Cart's count and the theme, which React Context covers.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **I. Ubiquitous Language** | UI text keeps the glossary's terms. | Pass |
| **III. Test-First, Fast and Isolated** | New behaviour (theme, dialogs) has unit tests; journeys updated. | Pass |
| **IV. Secure by Default** | Only the theme is kept in local storage. The session stays in session storage. | Pass |
| **VII. Simplicity and Deliberate Dependencies** | The stack was chosen by the owner. Unused components aren't added. | Pass |
| **Technology Constraints** | Tailwind CSS and shadcn/ui are not in the approved stack. | Amendment 1.8.0 in this change |

II, V and VI aren't affected: no backend change.
