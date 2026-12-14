import type { ReactNode } from 'react'
import Icon from '@/components/Icon'
import type { IconName } from '@/components/Icon'

export default function FloatingInput({
  id,
  label,
  icon,
  value,
  onChange,
  type = 'text',
  autoComplete,
  autoFocus,
  error,
  rightSlot,
  maxLength,
  inputMode,
  disabled,
  onKeyDown,
}: {
  id: string
  label: string
  icon?: IconName
  value: string
  onChange: (v: string) => void
  type?: string
  autoComplete?: string
  autoFocus?: boolean
  error?: string
  rightSlot?: ReactNode
  maxLength?: number
  inputMode?: 'text' | 'numeric'
  disabled?: boolean
  onKeyDown?: (e: React.KeyboardEvent<HTMLInputElement>) => void
}) {
  return (
    <div className={`float-field ${value ? 'has-value' : ''} ${error ? 'is-error' : ''}`}>
      <div className="input-affix">
        {icon && <Icon name={icon} size={16} className="input-affix-icon" />}
        <input
          id={id}
          type={type}
          value={value}
          placeholder=" "
          autoComplete={autoComplete}
          autoFocus={autoFocus}
          maxLength={maxLength}
          inputMode={inputMode}
          disabled={disabled}
          aria-invalid={!!error}
          aria-describedby={error ? `${id}-error` : undefined}
          onChange={e => onChange(e.target.value)}
          onKeyDown={onKeyDown}
        />
        {rightSlot}
      </div>
      <label className="float-label" htmlFor={id}>{label}</label>
    </div>
  )
}
