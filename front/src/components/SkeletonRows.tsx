interface SkeletonRowsProps {
  cols: number
  rows?: number
}

const WIDTHS = ['72%', '46%', '38%', '62%', '44%', '52%', '36%']

export default function SkeletonRows({ cols, rows = 5 }: SkeletonRowsProps) {
  return (
    <>
      {Array.from({ length: rows }).map((_, r) => (
        <tr key={r} className="skeleton-row" aria-hidden="true">
          {Array.from({ length: cols }).map((_, c) => (
            <td key={c}>
              <span className="skeleton-bar" style={{ width: WIDTHS[(r + c) % WIDTHS.length] }} />
            </td>
          ))}
        </tr>
      ))}
    </>
  )
}
