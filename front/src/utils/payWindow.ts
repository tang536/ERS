export function openCashier(url: string): boolean {
  if (!url) return false
  let win: Window | null = null
  try {
    win = window.open(url, '_blank', 'width=480,height=680')
  } catch {
    win = null
  }
  if (win) return true
  window.location.assign(url)
  return false
}
