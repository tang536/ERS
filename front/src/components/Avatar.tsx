import { useEffect, useState } from 'react'

interface AvatarProps {
  name?: string
  version?: number
  className?: string
  src?: string
  onOpen?: (src: string) => void
  onLoaded?: () => void
}

function withVersion(url: string, version: number): string {
  return `${url}${url.includes('?') ? '&' : '?'}v=${version}`
}

export default function Avatar({
  name, version = 0, className = '', src, onOpen, onLoaded,
}: AvatarProps) {
  const [broken, setBroken] = useState(false)

  useEffect(() => {
    setBroken(false)
  }, [version, src])

  const initial = ((name ?? '').trim().charAt(0) || 'U').toUpperCase()
  const explicit = src?.trim()
  const url = explicit ? withVersion(explicit, version) : ''
  const showImg = !!url && !broken
  const openable = showImg && !!onOpen

  const open = () => {
    if (openable && url) onOpen?.(url)
  }

  return (
    <div
      className={`avatar-box ${className} ${openable ? 'is-zoomable' : ''}`.trim()}
      onClick={openable ? open : undefined}
      onKeyDown={openable ? e => {
        if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); open() }
      } : undefined}
      role={openable ? 'button' : undefined}
      tabIndex={openable ? 0 : undefined}
      aria-label={openable ? '查看头像大图' : undefined}
      title={openable ? '点击查看头像大图' : undefined}
    >
      <span className="avatar-initial" aria-label="默认头像" aria-hidden={showImg || undefined}>
        {initial}
      </span>
      {showImg && (
        <img className="avatar-img" src={url} alt="头像" onLoad={onLoaded} onError={() => setBroken(true)} />
      )}
    </div>
  )
}
