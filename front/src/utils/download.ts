export function downloadBlob(blob: Blob | ArrayBuffer | string, filename: string) {
  const body = blob instanceof Blob ? blob : new Blob([blob as any], { type: 'text/csv;charset=utf-8' })
  const url = window.URL.createObjectURL(body)
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  document.body.appendChild(a)
  a.click()
  document.body.removeChild(a)
  window.URL.revokeObjectURL(url)
}

export function todayStamp(): string {
  const d = new Date()
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}${p(d.getMonth() + 1)}${p(d.getDate())}`
}
