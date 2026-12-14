export type SortDir = 'asc' | 'desc'

export default function SortTh({
  label, active, dir, onClick, className = '',
}: {
  label: string
  active: boolean
  dir: SortDir
  onClick: () => void
  className?: string
}) {
  return (
    <th className={`th-sort ${className}`} aria-sort={active ? (dir === 'asc' ? 'ascending' : 'descending') : 'none'}>
      <button
        type="button"
        className={`th-sort-btn ${active ? 'is-active' : ''}`}
        onClick={onClick}
        title={`按${label}排序`}
      >
        <span>{label}</span>
        <span className="th-sort-ico" aria-hidden="true">{active ? (dir === 'asc' ? '↑' : '↓') : '⇅'}</span>
      </button>
    </th>
  )
}
