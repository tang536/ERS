import Icon from '@/components/Icon'

function pageNumbers(current: number, total: number): (number | '…')[] {
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1)
  const pages = new Set<number>([1, total, current])
  for (const d of [-1, 1]) {
    const p = current + d
    if (p >= 1 && p <= total) pages.add(p)
  }
  const sorted = [...pages].sort((a, b) => a - b)
  const out: (number | '…')[] = []
  let prev = 0
  for (const p of sorted) {
    if (prev && p - prev > 1) out.push('…')
    out.push(p)
    prev = p
  }
  return out
}

export default function Pagination({
  total, page, pageSize, onChange, onPageSizeChange, pageSizes = [10, 20, 50, 100],
}: {
  total: number
  page: number
  pageSize: number
  onChange: (page: number) => void
  onPageSizeChange?: (pageSize: number) => void
  pageSizes?: number[]
}) {
  const pageCount = Math.max(1, Math.ceil(total / pageSize))
  if (total === 0) return null
  const from = (page - 1) * pageSize + 1
  const to = Math.min(total, page * pageSize)
  const go = (p: number) => onChange(Math.min(pageCount, Math.max(1, p)))

  return (
    <div className="pagination">
      <span className="pagination-total">
        共 {total} 条 · 第 {from}–{to} 条
      </span>
      <div className="pagination-pages">
        <button
          className="pagination-btn"
          onClick={() => go(page - 1)}
          disabled={page <= 1}
          aria-label="上一页"
        >
          <Icon name="chevron-left" size={14} />
        </button>
        {pageNumbers(page, pageCount).map((p, i) =>
          p === '…' ? (
            <span key={`gap-${i}`} className="pagination-gap">…</span>
          ) : (
            <button
              key={p}
              className={`pagination-btn ${p === page ? 'is-active' : ''}`}
              onClick={() => go(p)}
              aria-current={p === page ? 'page' : undefined}
            >
              {p}
            </button>
          )
        )}
        <button
          className="pagination-btn"
          onClick={() => go(page + 1)}
          disabled={page >= pageCount}
          aria-label="下一页"
        >
          <Icon name="chevron-right" size={14} />
        </button>
        {onPageSizeChange && (
          <label className="pagination-size">
            <select
              value={pageSize}
              onChange={e => onPageSizeChange(Number(e.target.value))}
              aria-label="每页条数"
            >
              {pageSizes.map(n => <option key={n} value={n}>{n} 条/页</option>)}
            </select>
          </label>
        )}
      </div>
    </div>
  )
}
