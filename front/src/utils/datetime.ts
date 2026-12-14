const pad = (n: number) => String(n).padStart(2, '0')

export function toDatetimeInput(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export function toDateInput(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
}

export function nowDatetimeInput(): string {
  return toDatetimeInput(new Date())
}

export function todayInput(): string {
  return toDateInput(new Date())
}

export function shiftDateInput(value: string, days: number): string {
  const d = value ? new Date(`${value}T00:00:00`) : new Date()
  d.setDate(d.getDate() + days)
  return toDateInput(d)
}

export function recentDateRange(days: number): { from: string; to: string } {
  return { from: shiftDateInput(todayInput(), -(days - 1)), to: todayInput() }
}

export function afterDaysDatetimeInput(days: number, from: Date = new Date()): string {
  const d = new Date(from.getTime())
  d.setDate(d.getDate() + days)
  return toDatetimeInput(d)
}

export function toDateInputFrom(value: string | null | undefined): string {
  if (!value) return ''
  return String(value).slice(0, 10)
}

export function fmtDT(value: string | null | undefined): string {
  if (!value) return '—'
  const d = new Date(value)
  if (Number.isNaN(d.getTime())) return '—'
  return `${toDateInput(d)} ${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export function fmtD(value: string | null | undefined): string {
  if (!value) return '—'
  const d = new Date(value)
  if (Number.isNaN(d.getTime())) return '—'
  return toDateInput(d)
}

export function isBeforeNow(value: string | null | undefined): boolean {
  return !!value && value < nowDatetimeInput()
}

export function clampLeaseStart(value: string): string {
  return isBeforeNow(value) ? nowDatetimeInput() : value
}
