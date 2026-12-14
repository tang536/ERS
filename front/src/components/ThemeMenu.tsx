import Icon from '@/components/Icon'
import { useTheme } from '@/hooks/useTheme'
import type { Theme } from '@/hooks/useTheme'

const META: Record<Theme, { label: string; icon: 'sun' | 'moon' | 'palette' }> = {
  light: { label: '浅色', icon: 'sun' },
  dark: { label: '深色', icon: 'moon' },
  pink: { label: '粉色', icon: 'palette' },
}

export default function ThemeMenu({ variant = 'header' }: { variant?: 'header' | 'landing' }) {
  const { theme, available, canToggle, toggleTheme } = useTheme()

  if (!canToggle) return null
  const current = META[theme]
  const nextTheme = available[(available.indexOf(theme) + 1) % available.length] ?? theme
  const next = META[nextTheme]

  return (
    <div className={`theme-menu theme-menu--${variant}`}>
      <button
        type="button"
        className={variant === 'landing' ? 'landing-theme-btn' : 'header-icon-btn'}
        title={`界面主题：${current.label}，点击切换到${next.label}`}
        aria-label={`界面主题：${current.label}，点击切换到${next.label}`}
        onClick={toggleTheme}
      >
        <Icon name={current.icon} size={variant === 'landing' ? 17 : 19} />
      </button>
    </div>
  )
}
