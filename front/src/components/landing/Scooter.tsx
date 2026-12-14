import { useEffect, useRef } from 'react'
import Icon, { type IconName } from '@/components/Icon'

export type ScooterVariant = 'customer' | 'staff'

const LAMP = { x: 232, y: 136 }

type Props = {
  variant: ScooterVariant
  side: 'left' | 'right'
  lit: boolean
  onIgnite: () => void
  tag: string
  tagSub: string
  icon: IconName
  hint: string
}

export default function Scooter({ variant, side, lit, onIgnite, tag, tagSub, icon, hint }: Props) {
  const pupilRef = useRef<SVGCircleElement>(null)
  const litRef = useRef(lit)
  litRef.current = lit

  useEffect(() => {
    let raf = 0
    let next = { x: 0, y: 0 }

    const apply = () => {
      raf = 0
      const el = pupilRef.current
      if (!el || litRef.current) return
      el.setAttribute('cx', String(LAMP.x + next.x))
      el.setAttribute('cy', String(LAMP.y + next.y))
    }

    const onMove = (e: MouseEvent) => {
      const el = pupilRef.current
      if (!el || litRef.current) return
      const r = el.getBoundingClientRect()
      if (!r.width) return
      const dx = e.clientX - (r.left + r.width / 2)
      const dy = e.clientY - (r.top + r.height / 2)
      const len = Math.hypot(dx, dy) || 1
      const k = Math.min(4.2, len / 20)
      const flip = side === 'right' ? -1 : 1
      next = { x: (dx / len) * k * flip, y: (dy / len) * k }
      if (!raf) raf = requestAnimationFrame(apply)
    }

    window.addEventListener('mousemove', onMove)
    return () => {
      window.removeEventListener('mousemove', onMove)
      if (raf) cancelAnimationFrame(raf)
    }
  }, [side])

  useEffect(() => {
    const el = pupilRef.current
    if (!el) return
    el.setAttribute('cx', lit ? String(LAMP.x + 3) : String(LAMP.x))
    el.setAttribute('cy', String(LAMP.y))
  }, [lit])

  return (
    <button
      type="button"
      className={`scooter scooter--${variant} ${side === 'right' ? 'is-right' : 'is-left'} ${lit ? 'is-lit' : ''}`}
      onClick={onIgnite}
      aria-pressed={lit}
      aria-label={`${lit ? '收起' : '打开'}${tag}的登录面板`}
    >
      <span className="scooter-mirror">
        <svg className="scooter-svg" viewBox="0 58 320 142" role="img" aria-hidden="true">
          <defs>
            {}
            <radialGradient id={`lampGlow-${variant}`}>
              <stop offset="0%" stopColor="#fca5a5" stopOpacity="0.92" />
              <stop offset="38%" stopColor="#ef4444" stopOpacity="0.42" />
              <stop offset="100%" stopColor="#dc2626" stopOpacity="0" />
            </radialGradient>
            <linearGradient id={`body-${variant}`} x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" style={{ stopColor: 'var(--sc-body-a)' }} />
              <stop offset="100%" style={{ stopColor: 'var(--sc-body-b)' }} />
            </linearGradient>
            <linearGradient id={`shield-${variant}`} x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" style={{ stopColor: 'var(--sc-shield-a)' }} />
              <stop offset="100%" style={{ stopColor: 'var(--sc-shield-b)' }} />
            </linearGradient>
          </defs>

          {}
          <ellipse className="sc-shadow" cx={158} cy={195} rx={112} ry={6} />

          {}
          <circle className="sc-tire" cx={68} cy={167} r={31} />
          <circle className="sc-rim" cx={68} cy={167} r={21} />
          <circle className="sc-hub" cx={68} cy={167} r={9} />
          <circle className="sc-tire" cx={252} cy={167} r={31} />
          <circle className="sc-rim" cx={252} cy={167} r={21} />
          <circle className="sc-hub" cx={252} cy={167} r={9} />

          {}
          <rect className="sc-deck" x={104} y={158} width={100} height={14} rx={7} />

          {}
          <rect
            className="sc-body"
            x={58}
            y={112}
            width={88}
            height={40}
            rx={18}
            fill={`url(#body-${variant})`}
          />

          {}
          {variant === 'staff' && (
            <>
              <rect className="sc-box" x={30} y={64} width={48} height={44} rx={12} />
              <rect className="sc-box-lid" x={30} y={64} width={48} height={15} rx={7.5} />
            </>
          )}

          {}
          <rect className="sc-seat" x={62} y={96} width={86} height={23} rx={9} />
          <rect className="sc-seat-hl" x={74} y={102} width={58} height={5} rx={2.5} />

          {}
          <path
            className="sc-shield"
            d="M 180 160 L 186 126 Q 190 106 210 102 L 242 102 Q 252 106 252 126 L 252 160 Z"
            fill={`url(#shield-${variant})`}
          />

          {}
          <rect className="sc-bar" x={204} y={88} width={54} height={14} rx={7} />

          {}
          <circle className="sc-bloom" cx={LAMP.x} cy={LAMP.y} r={58} fill={`url(#lampGlow-${variant})`} />
          <circle className="sc-lamp-housing" cx={LAMP.x} cy={LAMP.y} r={17} />
          <circle className="sc-lamp-lens" cx={LAMP.x} cy={LAMP.y} r={12.5} />
          <circle ref={pupilRef} className="sc-lamp-pupil" cx={LAMP.x} cy={LAMP.y} r={4.6} />
        </svg>

        {}
        <span className="scooter-beam" />
      </span>

      <span className="scooter-tag">
        <span className="scooter-tag-icon">
          <Icon name={icon} size={14} color="#fff" />
        </span>
        <span className="scooter-tag-text">
          <b>{tag}</b>
          <em>{tagSub}</em>
        </span>
      </span>

      <span className="scooter-hint">
        <Icon name="info" size={13} />
        {hint}
      </span>
    </button>
  )
}
