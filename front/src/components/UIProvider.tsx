import {
  createContext, useContext, useState, useCallback, useRef, useEffect,
  type ReactNode,
} from 'react'
import Icon, { type IconName } from './Icon'
import { useGlobalEscClose } from '@/hooks/useGlobalEsc'

export type ToastType = 'success' | 'error' | 'warning' | 'info'

interface ToastItem {
  id: number
  type: ToastType
  message: string
  duration: number
}

export interface ConfirmConfig {
  title?: string
  message: string
  type?: 'warning' | 'success' | 'error' | 'info' | 'question'
  confirmText?: string
  cancelText?: string
  danger?: boolean
}

export interface PromptConfig {
  title?: string
  message: string
  placeholder?: string
  defaultValue?: string
  confirmText?: string
  inputType?: 'text' | 'number' | 'password'
  validate?: (value: string) => string | null
}

interface UIContextType {
  toast: (message: string, type?: ToastType, duration?: number) => void
  success: (message: string) => void
  error: (message: string) => void
  warning: (message: string) => void
  info: (message: string) => void
  confirm: (config: ConfirmConfig) => Promise<boolean>
  prompt: (config: PromptConfig) => Promise<string | null>
}

const UIContext = createContext<UIContextType | null>(null)

export const useUI = () => {
  const ctx = useContext(UIContext)
  if (!ctx) throw new Error('useUI must be used within UIProvider')
  return ctx
}

let seq = 0

const TOAST_DEDUP_MS = 1500

const TOAST_ICON: Record<ToastType, IconName> = {
  success: 'success',
  error: 'error',
  warning: 'warning',
  info: 'info',
}

const CONFIRM_ICON: Record<string, IconName> = {
  warning: 'warning',
  success: 'success',
  error: 'error',
  info: 'info',
  question: 'question',
}

interface ConfirmState { config: ConfirmConfig; resolve: (v: boolean) => void }
interface PromptState { config: PromptConfig; resolve: (v: string | null) => void }

export function UIProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<ToastItem[]>([])
  const [confirmState, setConfirmState] = useState<ConfirmState | null>(null)
  const [promptState, setPromptState] = useState<PromptState | null>(null)
  const [promptValue, setPromptValue] = useState('')
  const [promptError, setPromptError] = useState('')
  const timers = useRef<Record<number, number>>({})
  const recentToasts = useRef<Record<string, number>>({})

  const promptInputRef = useRef<HTMLInputElement>(null)

  useGlobalEscClose()

  const closeToast = useCallback((id: number) => {
    if (timers.current[id]) {
      window.clearTimeout(timers.current[id])
      delete timers.current[id]
    }
    setToasts(prev => prev.filter(t => t.id !== id))
  }, [])

  const toast = useCallback((message: string, type: ToastType = 'info', duration = 3000) => {
    const key = `${type}::${message}`
    const now = Date.now()
    const last = recentToasts.current[key]
    if (last && now - last < TOAST_DEDUP_MS) return
    recentToasts.current[key] = now
    for (const k of Object.keys(recentToasts.current)) {
      if (now - recentToasts.current[k] >= TOAST_DEDUP_MS) delete recentToasts.current[k]
    }

    const id = ++seq
    setToasts(prev => {
      const next = [...prev, { id, type, message, duration }]
      return next.length > 5 ? next.slice(next.length - 5) : next
    })
    timers.current[id] = window.setTimeout(() => closeToast(id), duration)
  }, [closeToast])

  const success = useCallback((m: string) => toast(m, 'success'), [toast])
  const error = useCallback((m: string) => toast(m, 'error'), [toast])
  const warning = useCallback((m: string) => toast(m, 'warning'), [toast])
  const info = useCallback((m: string) => toast(m, 'info'), [toast])

  const confirm = useCallback((config: ConfirmConfig) => {
    return new Promise<boolean>(resolve => setConfirmState({ config, resolve }))
  }, [])

  const prompt = useCallback((config: PromptConfig) => {
    setPromptValue(config.defaultValue || '')
    setPromptError('')
    return new Promise<string | null>(resolve => setPromptState({ config, resolve }))
  }, [])

  const closeConfirm = (ok: boolean) => {
    confirmState?.resolve(ok)
    setConfirmState(null)
  }

  const closePrompt = (ok: boolean) => {
    if (!promptState) return
    if (!ok) {
      promptState.resolve(null)
      setPromptState(null)
      setPromptError('')
      return
    }
    const err = promptState.config.validate ? promptState.config.validate(promptValue) : null
    if (err) { setPromptError(err); return }
    promptState.resolve(promptValue)
    setPromptState(null)
    setPromptError('')
  }

  const cfg = confirmState?.config
  const pcfg = promptState?.config

  useEffect(() => {
    if (pcfg && promptInputRef.current) {
      promptInputRef.current.focus({ preventScroll: true })
    }
  }, [pcfg])

  return (
    <UIContext.Provider value={{ toast, success, error, warning, info, confirm, prompt }}>
      {children}

      {}
      <div className="toast-container">
        {toasts.map(t => (
          <div key={t.id} className={`toast toast-${t.type}`} role="alert" onClick={() => closeToast(t.id)}>
            <span className="toast-bar" style={{ animationDuration: `${t.duration}ms` }} />
            <span className="toast-icon-wrap">
              <Icon name={TOAST_ICON[t.type]} size={18} chip />
            </span>
            <span className="toast-text">{t.message}</span>
            <button
              className="toast-close"
              aria-label="关闭"
              onClick={e => { e.stopPropagation(); closeToast(t.id) }}
            >
              <Icon name="close" size={12} />
            </button>
          </div>
        ))}
      </div>

      {}
      {cfg && (
        <div className="modal-overlay" onClick={() => closeConfirm(false)}>
          <div className="modal confirm-modal" onClick={e => e.stopPropagation()}>
            <div className="confirm-body">
              <span className={`confirm-icon confirm-icon-${cfg.type || 'question'}`}>
                <Icon name={CONFIRM_ICON[cfg.type || 'question']} size={30} chip />
              </span>
              <div className="confirm-title">{cfg.title || '操作确认'}</div>
              <div className="confirm-message">{cfg.message}</div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => closeConfirm(false)}>
                {cfg.cancelText || '取消'}
              </button>
              <button
                className={`btn-sm ${cfg.danger ? 'btn-sm-danger' : 'btn-sm-primary'}`}
                onClick={() => closeConfirm(true)}
              >
                {cfg.confirmText || '确认'}
              </button>
            </div>
          </div>
        </div>
      )}

      {}
      {pcfg && (
        <div className="modal-overlay" onClick={() => closePrompt(false)}>
          <div className="modal prompt-modal" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>{pcfg.title || '请输入'}</span>
              <button className="close-btn" onClick={() => closePrompt(false)}>
                <Icon name="close" size={15} />
              </button>
            </div>
            <div className="prompt-body">
              <div className="prompt-message">{pcfg.message}</div>
              <input
                ref={promptInputRef}
                type={pcfg.inputType || 'text'}
                className={promptError ? 'has-error' : ''}
                placeholder={pcfg.placeholder || '请输入'}
                value={promptValue}
                onChange={e => { setPromptValue(e.target.value); if (promptError) setPromptError('') }}
                onKeyDown={e => {
                  if (e.key === 'Enter') closePrompt(true)
                  if (e.key === 'Escape') closePrompt(false)
                }}
              />
              {promptError && <div className="field-error">{promptError}</div>}
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => closePrompt(false)}>取消</button>
              <button className="btn-sm btn-sm-primary" onClick={() => closePrompt(true)}>
                {pcfg.confirmText || '确认'}
              </button>
            </div>
          </div>
        </div>
      )}
    </UIContext.Provider>
  )
}
