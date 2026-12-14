import { useSyncExternalStore } from 'react'

export type Theme = 'light' | 'dark' | 'pink'
const STORAGE_KEY = 'theme'
const THEME_ORDER: Theme[] = ['light', 'dark', 'pink']

function isTheme(v: string): v is Theme {
  return (THEME_ORDER as string[]).includes(v)
}

function initialTheme(): Theme {
  try {
    const saved = localStorage.getItem(STORAGE_KEY)
    if (saved && isTheme(saved)) return saved
  } catch {  }
  return 'light'
}

let current: Theme = initialTheme()
const listeners = new Set<() => void>()

let available: Theme[] = [...THEME_ORDER]

document.documentElement.dataset.theme = current

function subscribe(l: () => void) {
  listeners.add(l)
  return () => { listeners.delete(l) }
}

export function setThemeOptions(raw: string | null | undefined) {
  const parsed = String(raw ?? '')
    .split(',')
    .map(s => s.trim().toLowerCase())
    .filter((s): s is Theme => isTheme(s))
  const next: Theme[] = parsed.length ? Array.from(new Set(parsed)) : [...THEME_ORDER]
  if (next.length === available.length && next.every((t, i) => t === available[i])) return
  available = next
  if (!available.includes(current)) {
    current = available[0]
    document.documentElement.dataset.theme = current
    try { localStorage.setItem(STORAGE_KEY, current) } catch {  }
  }
  listeners.forEach(l => l())
}

export function setTheme(t: Theme) {
  current = t
  document.documentElement.dataset.theme = t
  try { localStorage.setItem(STORAGE_KEY, t) } catch {  }
  listeners.forEach(l => l())
}

export function toggleTheme() {
  if (available.length < 2) return
  const at = available.indexOf(current)
  setTheme(available[(at + 1) % available.length])
}

export function useTheme() {
  const theme = useSyncExternalStore(subscribe, () => current)
  const currentAvailable = useSyncExternalStore(subscribe, () => available)
  const canToggle = useSyncExternalStore(subscribe, () => available.length > 1)
  return {
    theme,
    isDark: theme === 'dark',
    isPink: theme === 'pink',
    available: currentAvailable,
    canToggle,
    setTheme,
    toggleTheme,
  }
}
