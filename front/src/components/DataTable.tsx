import type { ReactNode } from 'react'

export interface DataTableColumn<T> {
  key: string
  label: string
  numeric?: boolean
  className?: string
  render?: (row: T) => ReactNode
}

interface DataTableProps<T> {
  columns: DataTableColumn<T>[]
  rows: T[]
  rowKey: (row: T) => string | number
  ariaLabel: string
}

export default function DataTable<T>({ columns, rows, rowKey, ariaLabel }: DataTableProps<T>) {
  return (
    <div className="table-wrap">
      <table className="data-table" aria-label={ariaLabel}>
        <thead>
          <tr>
            {columns.map(col => (
              <th key={col.key} className={`${col.numeric ? 'num' : ''} ${col.className || ''}`.trim() || undefined}>
                {col.label}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map(row => (
            <tr key={rowKey(row)}>
              {columns.map(col => (
                <td
                  key={col.key}
                  data-label={col.label}
                  className={`${col.numeric ? 'num' : ''} ${col.className || ''}`.trim() || undefined}
                >
                  {col.render ? col.render(row) : ((row as Record<string, unknown>)[col.key] ?? '—') as ReactNode}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
