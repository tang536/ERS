import Icon, { type IconName } from '@/components/Icon'
import OverflowMenu, { type OverflowItem } from '@/components/OverflowMenu'

export interface RowAction {
  key: string
  label: string
  icon?: IconName
  tone?: 'default' | 'primary' | 'success' | 'danger' | 'warning'
  disabled?: boolean
  onClick: () => void
}

const toneClass = (tone?: string) => {
  switch (tone) {
    case 'primary': return 'btn-sm-primary'
    case 'success': return 'btn-sm-success'
    case 'danger': return 'btn-sm-danger'
    case 'warning': return 'btn-sm-warning'
    default: return 'btn-sm-default'
  }
}

export default function RowActions({ items, menuLabel = '操作' }: { items: RowAction[]; menuLabel?: string }) {
  if (items.length === 0) return <span className="text-muted">—</span>

  if (items.length === 1) {
    const it = items[0]
    return (
      <button
        type="button"
        className={`btn-sm ${toneClass(it.tone)}`}
        disabled={it.disabled}
        onClick={it.onClick}
      >
        {it.icon && <Icon name={it.icon} size={13} />}
        {it.label}
      </button>
    )
  }

  const overflow: OverflowItem[] = items.map(it => ({
    key: it.key,
    label: it.label,
    icon: it.icon,
    tone: it.tone === 'danger' ? 'danger' : 'default',
    disabled: it.disabled,
    onClick: it.onClick,
  }))
  return <OverflowMenu items={overflow} triggerLabel={menuLabel} />
}
