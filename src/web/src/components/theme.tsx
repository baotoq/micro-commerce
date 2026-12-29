import { useEffect, useSyncExternalStore } from 'react'
import { MoonIcon, SunIcon } from 'lucide-react'
import { create } from 'zustand'
import { persist } from 'zustand/middleware'
import { Button } from '@/components/ui/button'

type Theme = 'light' | 'dark'

/** The visitor's own choice, kept in local storage; null until they make one. */
export const useThemeChoice = create<{ chosen: Theme | null; choose: (theme: Theme) => void }>()(
  persist((set) => ({ chosen: null, choose: (chosen) => set({ chosen }) }), {
    name: 'theme',
    partialize: ({ chosen }) => ({ chosen }),
  }),
)

const systemDark = () => window.matchMedia('(prefers-color-scheme: dark)')

function followSystem(onChange: () => void) {
  const query = systemDark()
  query.addEventListener('change', onChange)
  return () => query.removeEventListener('change', onChange)
}

/** Light or dark: the visitor's choice, or what the system asks for until they make one. */
export function useTheme(): Theme {
  const system = useSyncExternalStore<Theme>(followSystem, () => (systemDark().matches ? 'dark' : 'light'))
  return useThemeChoice((state) => state.chosen) ?? system
}

/** `--background` of each theme, for the browser's own bars. */
const barColour: Record<Theme, string> = { light: '#ffffff', dark: '#0a0a0a' }

/** Puts the theme on the page. Call it once, at the root. */
export function useApplyTheme() {
  const theme = useTheme()
  useEffect(() => {
    document.documentElement.classList.toggle('dark', theme === 'dark')
    document.documentElement.style.colorScheme = theme
    for (const bar of document.querySelectorAll<HTMLMetaElement>('meta[name=theme-color]')) bar.content = barColour[theme]
  }, [theme])
}

export function ThemeToggle() {
  const theme = useTheme()
  const choose = useThemeChoice((state) => state.choose)
  return (
    <Button
      variant="ghost"
      size="icon"
      aria-label={theme === 'dark' ? 'Use light theme' : 'Use dark theme'}
      onClick={() => choose(theme === 'dark' ? 'light' : 'dark')}
    >
      {theme === 'dark' ? <SunIcon /> : <MoonIcon />}
    </Button>
  )
}
