import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import Icon, { type IconName } from '@/components/Icon'

export interface OverflowItem {
  key: string
  label: string
  icon?: IconName
  tone?: 'default' | 'danger'
  disabled?: boolean
  onClick: () => void
}

export default function OverflowMenu({ items, triggerLabel = '更多' }: {
  items: OverflowItem[]
  triggerLabel?: string
}) {
  const [open, setOpen] = useState(false)
  const [above, setAbove] = useState(false)
  const [pos, setPos] = useState<{ top: number; left: number; minWidth: number }>({ top: 0, left: 0, minWidth: 0 })
  const triggerRef = useRef<HTMLButtonElement>(null)
  const listRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!open) return
    const onDoc = (e: MouseEvent) => {
      const t = e.target as Node
      if (triggerRef.current && triggerRef.current.contains(t)) return
      if (listRef.current && listRef.current.contains(t)) return
      setOpen(false)
    }
    document.addEventListener('mousedown', onDoc)
    return () => document.removeEventListener('mousedown', onDoc)
  }, [open])

  const place = useCallback(() => {
    const trigger = triggerRef.current
    if (!trigger) return
    const r = trigger.getBoundingClientRect()
    const menuH = listRef.current ? listRef.current.offsetHeight : 0
    const margin = 8
    const minW = Math.max(r.width, 168)
    const belowFits = window.innerHeight - r.bottom >= menuH + margin
    const aboveFits = r.top >= menuH + margin
    const goAbove = !belowFits && aboveFits
    const left = Math.max(8, r.right - minW)
    if (goAbove) {
      setAbove(true)
      setPos({ top: Math.max(8, r.top - menuH - 6), left, minWidth: minW })
    } else {
      setAbove(false)
      setPos({ top: r.bottom + 6, left, minWidth: minW })
    }
  }, [])

  useLayoutEffect(() => {
    if (open) place()
  }, [open, place])

  useEffect(() => {
    if (!open) return
    const onScrollOrResize = () => place()
    window.addEventListener('scroll', onScrollOrResize, true)
    window.addEventListener('resize', onScrollOrResize)
    return () => {
      window.removeEventListener('scroll', onScrollOrResize, true)
      window.removeEventListener('resize', onScrollOrResize)
    }
  }, [open, place])

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        className={`btn-sm btn-sm-default btn-icon-sm overflow-trigger ${open ? 'is-active' : ''}`}
        onClick={() => setOpen(o => !o)}
        aria-haspopup="menu"
        aria-expanded={open}
      >
        <Icon name="menu" size={15} />
        <span className="btn-label">{triggerLabel}</span>
        <Icon name="chevron-right" size={12} className={`overflow-caret ${above ? 'is-up' : ''}`} />
      </button>
      {open && createPortal(
        <div
          className={`overflow-menu-list ${above ? 'is-above' : ''}`}
          role="menu"
          ref={listRef}
          style={{ position: 'fixed', top: pos.top, left: pos.left, minWidth: pos.minWidth, zIndex: 3000 }}
        >
          {items.map(it => (
            <button
              key={it.key}
              className={`overflow-menu-item ${it.tone === 'danger' ? 'is-danger' : ''}`}
              disabled={it.disabled}
              role="menuitem"
              onClick={() => { setOpen(false); it.onClick() }}
            >
              {it.icon && <Icon name={it.icon} size={14} />}
              <span>{it.label}</span>
            </button>
          ))}
        </div>,
        document.body
      )}
    </>
  )
}
