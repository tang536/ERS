import { useEffect } from 'react'

export function useGlobalEscClose() {
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || e.defaultPrevented) return

      const overlays = Array.from(document.querySelectorAll<HTMLElement>('.modal-overlay'))
        .filter(el => el.getBoundingClientRect().width > 0)
      if (overlays.length === 0) return

      e.preventDefault()
      overlays[overlays.length - 1].click()
    }

    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [])
}
