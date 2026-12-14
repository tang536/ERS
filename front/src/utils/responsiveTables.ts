// 窄屏表格转卡片：把表头文本写进每个单元格的 data-label，显隐交给 CSS 决定。
const TABLE_SELECTOR = 'table.data-table'
const HEADER_SELECTOR = 'thead tr:last-child > th'

let scheduled = false

function headerLabel(th: HTMLTableCellElement): string {
  const clone = th.cloneNode(true) as HTMLTableCellElement
  clone.querySelectorAll('select, option, input, .th-sort-ico').forEach(el => el.remove())
  return (clone.textContent || '').replace(/\s+/g, ' ').trim()
}

function applyTableLabels(table: HTMLTableElement) {
  const headers = Array.from(table.querySelectorAll<HTMLTableCellElement>(HEADER_SELECTOR))
  if (!headers.length) return

  const labels = headers.map(headerLabel)

  table.querySelectorAll<HTMLTableRowElement>('tbody tr').forEach(row => {
    Array.from(row.cells).forEach((cell, index) => {
      if (cell.colSpan > 1 || cell.rowSpan > 1) return
      const current = cell.getAttribute('data-label')?.trim() || ''
      const headerText = labels[index]?.trim() || ''
      const fallback = headerText || (cell.classList.contains('col-check') ? '选择' : '')
      if (fallback && current !== fallback) cell.setAttribute('data-label', fallback)
    })
  })
}

function scan() {
  document.querySelectorAll<HTMLTableElement>(TABLE_SELECTOR).forEach(applyTableLabels)
}

function scheduleScan() {
  if (scheduled) return
  scheduled = true
  queueMicrotask(() => {
    scheduled = false
    scan()
  })
}

export function installResponsiveTableLabels() {
  if (typeof document === 'undefined' || !document.body) return

  scan()
  const observer = new MutationObserver(scheduleScan)
  observer.observe(document.body, { childList: true, subtree: true })
  window.addEventListener('resize', scheduleScan, { passive: true })
}
