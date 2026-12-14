import { useState } from 'react'
import { createPortal } from 'react-dom'
import { authApi } from '@/api'
import { useUI } from '@/components/UIProvider'
import Icon from '@/components/Icon'
import AgreementModal from '@/components/AgreementModal'
import { getAgreement } from '@/utils/agreements'
import type { AgreementDoc } from '@/utils/agreements'
import FloatingInput from './FloatingInput'
import PasswordStrength from './PasswordStrength'

export default function RegisterPanel({
  onBackToLogin,
  onRegistered,
  autoFocus = false,
}: {
  onBackToLogin?: () => void
  onRegistered?: (account: string) => void
  autoFocus?: boolean
}) {
  const { toast } = useUI()

  const [form, setForm] = useState(() => ({
    loginAccount: '',
    password: '',
    confirmPwd: '',
    referralCode: typeof window !== 'undefined'
      ? (new URLSearchParams(window.location.search).get('ref') || '').toUpperCase()
      : '',
  }))
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [agreed, setAgreed] = useState(false)
  const [loading, setLoading] = useState(false)
  const [showPwd, setShowPwd] = useState(false)
  const [doc, setDoc] = useState<AgreementDoc | null>(null)

  const setField = (k: keyof typeof form, v: string) => {
    setForm({ ...form, [k]: v })
    if (errors[k]) setErrors({ ...errors, [k]: '' })
  }

  const validate = () => {
    const e: Record<string, string> = {}
    const acc = form.loginAccount.trim()
    if (!acc) e.loginAccount = '请输入用户名'
    else if (!/^[A-Za-z0-9_\u4e00-\u9fa5]{3,20}$/.test(acc)) e.loginAccount = '用户名为 3-20 位字母、数字、下划线或中文'
    if (!form.password) e.password = '请输入密码'
    else if (form.password.length < 8 || !/[A-Za-z]/.test(form.password) || !/\d/.test(form.password))
      e.password = '密码至少 8 位，且需同时包含字母和数字'
    if (!form.confirmPwd) e.confirmPwd = '请再次输入密码'
    else if (form.password !== form.confirmPwd) e.confirmPwd = '两次输入的密码不一致'
    if (!agreed) e.agreed = '请先阅读并同意用户服务协议'
    setErrors(e)
    return Object.keys(e).length === 0
  }

  const handleSubmit = async () => {
    if (!validate()) return
    const acc = form.loginAccount.trim()
    setLoading(true)
    try {
      await authApi.customerRegister({
        loginAccount: acc,
        password: form.password,
        referralCode: form.referralCode.trim() || undefined,
      })
      toast('注册成功，请使用该用户名登录', 'success')
      onRegistered?.(acc)
    } catch (e: any) {
      toast(e?.message || '注册失败，请稍后重试', 'error')
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="lp lp--register">
      <header className="lp-head">
        <span className="lp-badge lp-badge--customer">
          <Icon name="profile" size={15} color="#fff" />
        </span>
        <div>
          <h2 className="lp-title">顾客注册</h2>
          <p className="lp-sub">注册后享普通会员折扣</p>
        </div>
      </header>

      <div className="form-group">
        <FloatingInput
          id="register-account"
          label="用户名"
          icon="user"
          value={form.loginAccount}
          autoFocus={autoFocus}
          autoComplete="username"
          error={errors.loginAccount}
          onChange={v => setField('loginAccount', v)}
        />
        {errors.loginAccount && <div className="field-error">{errors.loginAccount}</div>}
      </div>

      <div className="form-group">
        <FloatingInput
          id="register-password"
          label="登录密码"
          icon="lock"
          type={showPwd ? 'text' : 'password'}
          value={form.password}
          autoComplete="new-password"
          error={errors.password}
          onChange={v => setField('password', v)}
          rightSlot={(
            <button type="button" className="input-affix-btn" onClick={() => setShowPwd(v => !v)} tabIndex={-1} aria-label="显示或隐藏密码">
              <Icon name={showPwd ? 'eye-off' : 'eye'} size={16} />
            </button>
          )}
        />
        {errors.password && <div className="field-error">{errors.password}</div>}
        <PasswordStrength password={form.password} />
      </div>

      <div className="form-group">
        <FloatingInput
          id="register-confirm"
          label="确认密码"
          icon="lock"
          type="password"
          value={form.confirmPwd}
          autoComplete="new-password"
          error={errors.confirmPwd}
          onChange={v => setField('confirmPwd', v)}
          onKeyDown={e => e.key === 'Enter' && handleSubmit()}
        />
        {errors.confirmPwd && <div className="field-error">{errors.confirmPwd}</div>}
      </div>

      <div className="form-group">
        <FloatingInput
          id="register-referral"
          label="推荐码（选填）"
          icon="coupon"
          value={form.referralCode}
          autoComplete="off"
          onChange={v => setField('referralCode', v.toUpperCase())}
        />
        <div className="field-hint">好友分享的推荐码，注册后自动绑定邀请关系</div>
      </div>

      <label className="agree-row">
        <input
          type="checkbox"
          checked={agreed}
          onChange={e => {
            setAgreed(e.target.checked)
            if (errors.agreed) setErrors({ ...errors, agreed: '' })
          }}
        />
        <span>
          我已阅读并同意
          <button type="button" className="link-btn" onClick={() => setDoc(getAgreement('service')!)}>《用户服务协议》</button>与
          <button type="button" className="link-btn" onClick={() => setDoc(getAgreement('privacy')!)}>《个人信息保护说明》</button>
        </span>
      </label>
      {errors.agreed && <div className="field-error">{errors.agreed}</div>}

      <button className="btn-primary" onClick={handleSubmit} disabled={loading}>
        {loading ? '注册中…' : '注 册'}
      </button>

      <div className="lp-foot">
        <span className="lp-muted">注册仅需用户名与密码</span>
        {onBackToLogin && (
          <button type="button" className="lp-switch" onClick={onBackToLogin}>
            已有账号，去登录
            <Icon name="chevron-right" size={14} />
          </button>
        )}
      </div>

      {}
      {doc && createPortal(<AgreementModal doc={doc} onClose={() => setDoc(null)} />, document.body)}
    </div>
  )
}
