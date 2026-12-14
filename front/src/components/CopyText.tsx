import { useEffect, useRef, useState } from 'react'
import Icon from './Icon'

interface CopyTextProps {
  text: string
  copy?: string
  label?: string
  className?: string
}

export default function CopyText({ text, copy, label = '复制', className = '' }: CopyTextProps) {
  const [done, setDone] = useState(false)
  const timer = useRef<number>(0)

  useEffect(() => () => window.clearTimeout(timer.current), [])

  const writeClipboard = async (value: string) => {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(value)
      return
    }
    const ta = document.createElement('textarea')
    ta.value = value
    ta.setAttribute('readonly', '')
    ta.style.position = 'fixed'
    ta.style.top = '-9999px'
    document.body.appendChild(ta)
    ta.select()
    document.execCommand('copy')
    document.body.removeChild(ta)
  }

  const handleCopy = async () => {
    try {
      await writeClipboard(copy ?? text)
      setDone(true)
      window.clearTimeout(timer.current)
      timer.current = window.setTimeout(() => setDone(false), 1200)
    } catch {
    }
  }

  return (
    <button
      type="button"
      className={`copy-text ${done ? 'is-done' : ''} ${className}`}
      onClick={handleCopy}
      title={done ? '已复制到剪贴板' : `${label}：${text}`}
    >
      <span className="copy-text-value">{text}</span>
      <Icon name={done ? 'success' : 'copy'} size={12} className="copy-text-icon" />
    </button>
  )
}
