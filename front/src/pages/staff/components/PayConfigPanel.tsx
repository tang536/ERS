import { useEffect, useState, type ReactNode } from 'react'
import { useUI } from '@/components/UIProvider'
import { paymentApi } from '@/api'
import Icon from '@/components/Icon'

const MODE_META: Record<string, { label: string; tone: string; icon: 'success' | 'warning' | 'info'; hint: string }> = {
  生产: {
    label: '生产支付（真实收款）',
    tone: 'status-success',
    icon: 'success',
    hint: '凭证齐全，顾客付款将真实进入你的支付宝商户账户。',
  },
  沙箱: {
    label: '沙箱支付（支付宝测试环境）',
    tone: 'status-warning',
    icon: 'warning',
    hint: '走支付宝沙箱，用沙箱买家账号付款，不产生真实资金。',
  },
  模拟: {
    label: '模拟支付（不联网）',
    tone: 'status-info',
    icon: 'info',
    hint: '生产与沙箱凭证都不完整，自动内退到内置模拟收银台，演示链路仍完整。',
  },
}

interface FormState {
  prodEnabled: boolean
  prodAppId: string
  prodPid: string
  prodPrivateKey: string
  prodAlipayPublicKey: string
  prodGateway: string

  sandboxAppId: string
  sandboxPid: string
  sandboxPrivateKey: string
  sandboxAlipayPublicKey: string
  sandboxGateway: string

  wechatEnabled: boolean
  wechatAppId: string
  wechatMchId: string
  wechatApiV3Key: string
  wechatCertSerial: string
  wechatPrivateKey: string
  wechatNotifyUrl: string
  wechatPlatformKey: string
  wechatPayMode: 'h5' | 'native'

  bankEnabled: boolean
  bankMerchantNo: string
  bankGateway: string
  bankSignKey: string
  bankNotifyUrl: string
  bankRefundUrl: string
  bankQueryUrl: string
  bankBalanceUrl: string

  notifyUrl: string
  returnUrl: string
}

const EMPTY_FORM: FormState = {
  prodEnabled: false,
  prodAppId: '', prodPid: '', prodPrivateKey: '', prodAlipayPublicKey: '', prodGateway: '',
  sandboxAppId: '', sandboxPid: '', sandboxPrivateKey: '', sandboxAlipayPublicKey: '', sandboxGateway: '',
  wechatEnabled: false,
  wechatAppId: '', wechatMchId: '', wechatApiV3Key: '', wechatCertSerial: '', wechatPrivateKey: '', wechatNotifyUrl: '',
  wechatPlatformKey: '', wechatPayMode: 'h5',
  bankEnabled: false,
  bankMerchantNo: '', bankGateway: '', bankSignKey: '', bankNotifyUrl: '', bankRefundUrl: '',
  bankQueryUrl: '', bankBalanceUrl: '',
  notifyUrl: '', returnUrl: '',
}

type SectionKey = 'prod' | 'wechat' | 'bank'
type OpenMap = Record<SectionKey, boolean>
const ALL_CLOSED: OpenMap = { prod: false, wechat: false, bank: false }

const FOCUS_TO_SECTION: Record<string, SectionKey> = { alipay: 'prod', wechat: 'wechat', bank: 'bank' }

function onlyOpen(key?: SectionKey): OpenMap {
  if (!key) return ALL_CLOSED
  return { prod: key === 'prod', wechat: key === 'wechat', bank: key === 'bank' }
}

type ConfigModal = 'alipay' | 'wechat' | 'bank' | null

function CopyBtn({ text, label = '复制' }: { text: string; label?: string }) {
  const [done, setDone] = useState(false)
  const doCopy = async () => {
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(text)
      } else {
        const ta = document.createElement('textarea')
        ta.value = text
        ta.style.position = 'fixed'
        ta.style.opacity = '0'
        document.body.appendChild(ta)
        ta.select()
        document.execCommand('copy')
        document.body.removeChild(ta)
      }
      setDone(true)
      setTimeout(() => setDone(false), 2000)
    } catch {  }
  }
  return (
    <button
      type="button"
      className="icon-btn"
      onClick={doCopy}
      title={done ? '已复制' : label}
      aria-label={done ? '已复制' : label}
    >
      <Icon name={done ? 'success' : 'copy'} size={15} />
    </button>
  )
}

function SecretInput({
  value, onChange, placeholder, isSet, rows = 3, field,
}: {
  value: string
  onChange: (v: string) => void
  placeholder?: string
  isSet?: boolean
  rows?: number
  field?: string
}) {
  const [show, setShow] = useState(false)
  const [loading, setLoading] = useState(false)
  const [hint, setHint] = useState('')
  const cleared = value === 'CLEAR'

  const reveal = async () => {
    if (show) { setShow(false); return }
    if (!value && isSet && field) {
      setLoading(true)
      setHint('')
      try {
        const res: any = await paymentApi.secret(field)
        const data = res?.data ?? {}
        if (data.set) {
          setHint(`已保存 · 指纹 ${data.fingerprint || '—'} · ${data.length ?? 0} 字符；出于安全不回显明文`)
        } else {
          setHint(data.message || '服务端没有保存这一项')
        }
        setShow(true)
      } catch (e: any) {
        setHint(e?.message || '读取失败，请检查权限或稍后重试')
      } finally {
        setLoading(false)
      }
      return
    }
    setShow(true)
  }

  return (
    <div className="secret-input">
      <textarea
        className="field-textarea mono"
        rows={rows}
        value={cleared ? '' : value}
        spellCheck={false}
        style={!show && !cleared ? { WebkitTextSecurity: 'disc' } as React.CSSProperties : undefined}
        onChange={e => { setHint(''); onChange(e.target.value) }}
        placeholder={cleared ? '已标记清空，保存后生效' : placeholder}
      />
      <div className="secret-input-foot">
        {}
        <button
          type="button"
          className="eye-toggle"
          onClick={reveal}
          disabled={loading}
          title={show ? '隐藏' : '显示'}
          aria-label={show ? '隐藏' : '显示'}
        >
          {loading
            ? <Icon name="refresh" size={15} className="spin" />
            : <Icon name={show ? 'eye-off' : 'eye'} size={16} />}
        </button>
        {isSet && !cleared && (
          <button type="button" className="icon-btn is-danger" onClick={() => { setShow(false); setHint(''); onChange('CLEAR') }}
            title="清空此项" aria-label="清空此项">
            <Icon name="trash" size={15} />
          </button>
        )}
        {cleared && (
          <button type="button" className="icon-btn" onClick={() => { setHint(''); onChange('') }}
            title="撤销清空" aria-label="撤销清空">
            <Icon name="refresh" size={15} />
          </button>
        )}
        {isSet && !cleared && !hint && <span className="secret-set-tag"><Icon name="shield" size={13} />已保存（留空不修改）</span>}
        {hint && <span className="secret-hint">{hint}</span>}
      </div>
    </div>
  )
}

function PaySection({
  icon, title, note, badge, open, onToggle, action, children,
}: {
  icon: 'vehicles' | 'shield' | 'config' | 'lock' | 'orders' | 'settlements'
  title: string
  note?: string
  badge?: ReactNode
  open: boolean
  onToggle: () => void
  action?: ReactNode
  children: ReactNode
}) {
  return (
    <div className={`pay-section${open ? ' is-open' : ''}`}>
      <div className="pay-section-head">
        {}
        <button
          type="button"
          className="pay-section-toggle"
          onClick={onToggle}
          aria-expanded={open}
          title={open ? '折叠' : '展开'}
        >
          <span className={`pay-section-chevron${open ? ' is-open' : ''}`}>
            <Icon name="chevron-right" size={15} />
          </span>
          <span className="pay-section-title"><Icon name={icon} size={16} chip />{title}</span>
          {note && <span className="pay-section-note">{note}</span>}
          {badge && <span className="pay-section-badge">{badge}</span>}
        </button>
        {}
        {action && <div className="pay-section-action">{action}</div>}
      </div>
      {open && <div className="pay-section-body">{children}</div>}
    </div>
  )
}

const CHECK_TITLE: Record<string, string> = {
  alipay: '支付宝接线自检',
  wechat: '微信支付接线自检',
  bank: '银行卡支付接线自检',
}

function CheckModal({ channel, check, onClose }: { channel: string; check: any; onClose: () => void }) {
  const accepted = !!check.signatureAccepted
  const isMock = check.mode === '模拟'
  const skipped = check.enabled === false && !!check.channelName
  const ok = accepted || isMock || skipped
  const verdict = accepted ? '接线正常' : skipped ? '未启用 / 未配置' : isMock ? '模拟模式' : '签名未通过'

  return (
    <div className="modal-overlay" onClick={onClose}>
      <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
        <div className="modal-header">
          <span>{CHECK_TITLE[channel] || '接线自检'}</span>
          <button className="close-btn" onClick={onClose}><Icon name="close" size={15} /></button>
        </div>
        <div className="modal-body">
          <div className={`callout ${ok ? 'callout-info' : 'callout-warning'}`}>
            <Icon name={ok ? 'info' : 'warning'} size={18} chip />
            <div className="callout-body">
              <div className="check-head">
                <strong>{verdict}</strong>
                {check.mode && <><span className="check-head-sep">·</span><span>{check.mode}模式</span></>}
                {check.channelName && <><span className="check-head-sep">·</span><span>{check.channelName}</span></>}
                {check.appId && <><span className="check-head-sep">·</span><span className="mono small">AppId {check.appId}</span></>}
                {check.merchantId && <><span className="check-head-sep">·</span><span className="mono small">{check.merchantId}</span></>}
                {!accepted && channel === 'alipay' && check.mode && check.mode !== '模拟' && (
                  <><span className="check-head-sep">·</span><span className="check-verdict">沙箱后台登记的应用公钥 ≠ 本地私钥</span></>
                )}
                {!accepted && channel === 'wechat' && check.enabled && check.configured && (
                  <><span className="check-head-sep">·</span><span className="check-verdict">签名或证书序列号不配对</span></>
                )}
                {!accepted && channel === 'bank' && check.enabled && check.configured && (
                  <><span className="check-head-sep">·</span><span className="check-verdict">签名密钥不配对或报文构造不符</span></>
                )}
                {!isMock && channel === 'alipay' && check.configured === false && (
                  <><span className="check-head-sep">·</span><span className="check-verdict">凭证不可用：私钥无法解析，实际支付会失败</span></>
                )}
              </div>

              {}
              {check.keyFormat && (
                <div className="check-diag">
                  <div className="check-diag-row">
                    <span className="check-diag-key">签名格式</span>
                    <span className="check-diag-val mono">{check.keyFormat}</span>
                  </div>
                </div>
              )}

              {}
              {check.expectedAppPublicKey && !accepted && check.mode !== '模拟' && (
                <div className="check-diag">
                  <div className="check-diag-row">
                    <span className="check-diag-key">本地私钥格式</span>
                    <span className="check-diag-val mono">{check.privateKeyFormat || '—'}</span>
                  </div>
                  <div className="check-diag-row">
                    <span className="check-diag-key">本地公钥指纹</span>
                    <span className="check-diag-val mono strong-val">{check.expectedAppPublicKeyFingerprint || '—'}</span>
                  </div>
                  <div className="check-diag-row">
                    <span className="check-diag-key">需要去后台登记</span>
                    <span className="check-diag-val">下方这串「应用公钥」（不是「支付宝公钥」）</span>
                  </div>
                </div>
              )}

              {check.message && <div className="check-msg">{check.message}</div>}

              {}
              {check.expectedAppPublicKey && (
                <div className="check-key-box">
                  <div className="check-key-title">
                    <Icon name={accepted ? 'success' : 'warning'} size={14} />
                    {accepted ? '当前私钥对应的应用公钥（已配对成功，可复制留档）' : '沙箱后台登记的应用公钥，应等于这一把'}
                  </div>
                  <div className="check-key-bar">
                    <span className="mono small">
                      {check.expectedAppPublicKey.length} 字符
                      {check.expectedAppPublicKeyFingerprint && ` · 指纹 ${check.expectedAppPublicKeyFingerprint}`}
                    </span>
                    <CopyBtn text={check.expectedAppPublicKey} label="复制应用公钥" />
                  </div>
                  <textarea
                    className="field-textarea mono check-key-text"
                    rows={4}
                    readOnly
                    value={check.expectedAppPublicKey}
                    onFocus={e => e.currentTarget.select()}
                  />
                  {!accepted && (
                    <ol className="check-steps">
                      <li>点上方「复制应用公钥」（<strong>别手工选中</strong>，392 字符极易漏字）</li>
                      <li>沙箱后台 →「接口加签方式」→ 选<strong>「自定义密钥」</strong></li>
                      <li>只粘进 <strong>「应用公钥」</strong>那一栏（<strong>不要</strong>动「支付宝公钥」）→ 保存</li>
                      <li>回本页重新点「一键连接自检」，直到显示「接线正常」</li>
                    </ol>
                  )}
                </div>
              )}

              {check.rawResponse && (
                <details className="check-raw-details">
                  <summary>查看原始响应</summary>
                  <code>{check.rawResponse}</code>
                </details>
              )}
            </div>
          </div>
        </div>
      </div>
    </div>
  )
}

export default function PayConfigPanel({ focusChannel }: { focusChannel?: string }) {
  const { toast, confirm } = useUI()
  const [loading, setLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [checking, setChecking] = useState(false)

  const [view, setView] = useState<any>(null)
  const [channels, setChannels] = useState<any[]>([])
  const [form, setForm] = useState<FormState>(EMPTY_FORM)
  const [check, setCheck] = useState<any>(null)
  const [wechatCheck, setWechatCheck] = useState<any>(null)
  const [bankCheck, setBankCheck] = useState<any>(null)
  const [checkingWechat, setCheckingWechat] = useState(false)
  const [checkingBank, setCheckingBank] = useState(false)
  const [checkChannel, setCheckChannel] = useState<'alipay' | 'wechat' | 'bank' | null>(null)
  const [open, setOpen] = useState<OpenMap>(() => onlyOpen(FOCUS_TO_SECTION[focusChannel || '']))
  const [modal, setModal] = useState<ConfigModal>(null)

  useEffect(() => {
    const key = FOCUS_TO_SECTION[focusChannel || '']
    if (key) setOpen(onlyOpen(key))
  }, [focusChannel])

  const toggle = (key: SectionKey) => setOpen(prev => ({ ...prev, [key]: !prev[key] }))

  const set = <K extends keyof FormState>(key: K, v: FormState[K]) =>
    setForm(prev => ({ ...prev, [key]: v }))

  const load = async () => {
    setLoading(true)
    try {
      const res: any = await paymentApi.getConfig()
      const d = res?.data || {}
      setView(d)
      setForm({
        prodEnabled: !!d.prodEnabled,
        prodAppId: d.prodAppId || '',
        prodPid: d.prodPid || '',
        prodPrivateKey: '',
        prodAlipayPublicKey: '',
        prodGateway: d.prodGateway || '',
        sandboxAppId: d.sandboxAppId || '',
        sandboxPid: d.sandboxPid || '',
        sandboxPrivateKey: '',
        sandboxAlipayPublicKey: '',
        sandboxGateway: d.sandboxGateway || '',
        wechatEnabled: !!d.wechatEnabled,
        wechatAppId: d.wechatAppId || '',
        wechatMchId: d.wechatMchId || '',
        wechatApiV3Key: '',
        wechatCertSerial: '',
        wechatPrivateKey: '',
        wechatNotifyUrl: d.wechatNotifyUrl || '',
        wechatPlatformKey: '',
        wechatPayMode: d.wechatPayMode === 'native' ? 'native' : 'h5',
        bankEnabled: !!d.bankEnabled,
        bankMerchantNo: d.bankMerchantNo || '',
        bankGateway: d.bankGateway || '',
        bankSignKey: '',
        bankNotifyUrl: d.bankNotifyUrl || '',
        bankRefundUrl: d.bankRefundUrl || '',
        bankQueryUrl: d.bankQueryUrl || '',
        bankBalanceUrl: d.bankBalanceUrl || '',
        notifyUrl: d.notifyUrlAuto ? '' : (d.notifyUrl || ''),
        returnUrl: d.returnUrlAuto ? '' : (d.returnUrl || ''),
      })
    } catch (e: any) {
      toast(e?.message || '支付配置加载失败', 'error')
    } finally {
      setLoading(false)
    }

    try {
      const c: any = await paymentApi.channels()
      setChannels(c?.data?.items || [])
    } catch {
      setChannels([])
    }
  }

  useEffect(() => { load() }, [])

  const handleSave = async () => {
    if (form.prodEnabled) {
      const usable = (raw: string, isSet?: boolean) => {
        const v = raw.trim()
        return v === 'CLEAR' ? false : !!v || !!isSet
      }
      const prodReady =
        !!form.prodAppId.trim() &&
        usable(form.prodPrivateKey, view?.prodPrivateKeySet) &&
        usable(form.prodAlipayPublicKey, view?.prodAlipayPublicKeySet)
      if (!prodReady) {
        const go = await confirm({
          title: '生产凭证不完整',
          message: '生产支付开关已打开，但 AppId / 应用私钥 / 支付宝公钥 尚未齐全，系统会自动降级到下一级支付。确定继续保存吗？',
          type: 'question',
          confirmText: '仍然保存',
        })
        if (!go) return
      }
    }

    setSaving(true)
    try {
      const payload: Record<string, unknown> = {
        prodEnabled: form.prodEnabled,
        prodAppId: form.prodAppId.trim(),
        prodPid: form.prodPid.trim(),
        prodGateway: form.prodGateway.trim(),
        sandboxAppId: form.sandboxAppId.trim(),
        sandboxPid: form.sandboxPid.trim(),
        sandboxGateway: form.sandboxGateway.trim(),
        wechatEnabled: form.wechatEnabled,
        wechatAppId: form.wechatAppId.trim(),
        wechatMchId: form.wechatMchId.trim(),
        wechatCertSerial: form.wechatCertSerial.trim(),
        wechatNotifyUrl: form.wechatNotifyUrl.trim(),
        wechatPayMode: form.wechatPayMode,
        bankEnabled: form.bankEnabled,
        bankMerchantNo: form.bankMerchantNo.trim(),
        bankGateway: form.bankGateway.trim(),
        bankNotifyUrl: form.bankNotifyUrl.trim(),
        bankRefundUrl: form.bankRefundUrl.trim(),
        bankQueryUrl: form.bankQueryUrl.trim(),
        bankBalanceUrl: form.bankBalanceUrl.trim(),
        notifyUrl: form.notifyUrl.trim(),
        returnUrl: form.returnUrl.trim(),
      }
      const secretFields = [
        'prodPrivateKey', 'prodAlipayPublicKey',
        'sandboxPrivateKey', 'sandboxAlipayPublicKey',
        'wechatApiV3Key', 'wechatPrivateKey', 'wechatPlatformKey',
        'bankSignKey',
      ] as const
      for (const f of secretFields) {
        const v = (form[f] || '').trim()
        if (v) payload[f] = v
      }

      const res: any = await paymentApi.saveConfig(payload)
      toast(res?.message || '支付凭证已保存', 'success')
      await load()
      setCheck(null)
      setWechatCheck(null)
      setBankCheck(null)
      setCheckChannel(null)
      setModal(null)
    } catch (e: any) {
      toast(e?.message || '保存失败', 'error')
    } finally {
      setSaving(false)
    }
  }

  const handleSelfCheck = async () => {
    setChecking(true)
    try {
      const res: any = await paymentApi.selfCheck()
      setCheck(res?.data || null)
      setCheckChannel('alipay')
      if (res?.data?.mode) await load()
    } catch (e: any) {
      toast(e?.message || '自检失败', 'error')
    } finally {
      setChecking(false)
    }
  }

  const handleWechatCheck = async () => {
    setCheckingWechat(true)
    try {
      const res: any = await paymentApi.selfCheckWechat()
      setWechatCheck(res?.data || null)
      setCheckChannel('wechat')
    } catch (e: any) {
      toast(e?.message || '微信自检失败', 'error')
    } finally {
      setCheckingWechat(false)
    }
  }

  const handleBankCheck = async () => {
    setCheckingBank(true)
    try {
      const res: any = await paymentApi.selfCheckBank()
      setBankCheck(res?.data || null)
      setCheckChannel('bank')
    } catch (e: any) {
      toast(e?.message || '银行卡自检失败', 'error')
    } finally {
      setCheckingBank(false)
    }
  }

  const mode = view?.mode || '模拟'

  if (loading) {
    return <div className="loading-line"><Icon name="refresh" size={18} />支付配置加载中…</div>
  }

  const ReadRow = ({ label, value, mono = true }: { label: string; value?: string; mono?: boolean }) => (
    <div className="pay-read-row">
      <span className="pay-read-key">{label}</span>
      <span className={`pay-read-val${mono ? ' mono' : ''}${value ? '' : ' is-empty'}`}>{value || '未填写'}</span>
    </div>
  )

  const SecretRow = ({ label, isSet }: { label: string; isSet?: boolean }) => (
    <div className="pay-read-row">
      <span className="pay-read-key">{label}</span>
      <span className={`pay-read-val${isSet ? '' : ' is-empty'}`}>
        {isSet ? <span className="status-tag status-success"><Icon name="shield" size={12} />已保存</span> : '未填写'}
      </span>
    </div>
  )

  return (
    <>
      {}
      {
}
      {channels.length > 0 && (
        <div className="callout callout-info">
          <Icon name="shield" size={18} chip />
          <span>
            {channels.map((c: any, i: number) => (
              <span key={c.key}>
                {i > 0 && <span style={{ opacity: 0.35, margin: '0 10px' }}>·</span>}
                <b>{c.name}</b>
                <span
                  className={`status-tag ${c.enabled ? 'status-success' : c.configured ? 'status-warning' : 'status-default'}`}
                  style={{ marginLeft: 6 }}
                  title={c.detail}
                >
                  {c.status}
                </span>
              </span>
            ))}
          </span>
        </div>
      )}

      {}
      {checkChannel === 'alipay' && check && (
        <CheckModal channel="alipay" check={check} onClose={() => setCheckChannel(null)} />
      )}
      {checkChannel === 'wechat' && wechatCheck && (
        <CheckModal channel="wechat" check={wechatCheck} onClose={() => setCheckChannel(null)} />
      )}
      {checkChannel === 'bank' && bankCheck && (
        <CheckModal channel="bank" check={bankCheck} onClose={() => setCheckChannel(null)} />
      )}

      <div className="callout callout-info">
        <Icon name="info" size={18} chip />
        <span>
          支付宝按「凭证齐全度」自动选级：生产齐 → 生产；否则沙箱齐 → 沙箱；都没有 → 模拟收银台。
          密钥留空表示保持原值。微信与银行卡为正式通道：上线后填入真实参数即可生效，未上线期间支付统一走模拟收银台。
        </span>
      </div>

      {}
      {
}
      <PaySection
        icon="vehicles"
        title="支付宝"
        note="已接入真实通道"
        badge={mode === '生产'
          ? <span className="status-tag status-success">生产已启用</span>
          : form.prodEnabled
            ? <span className="status-tag status-warning">开关已开 · 已降级</span>
            : <span className="status-tag status-default">生产未启用</span>}
        open={open.prod}
        onToggle={() => toggle('prod')}
        action={
          <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={handleSelfCheck} disabled={checking} title="一键连接自检">
            <Icon name={checking ? 'refresh' : 'shield'} size={14} />
            <span className="btn-label">{checking ? '检测中…' : '一键自检'}</span>
          </button>
        }
      >
        <div className="pay-sub-head">
          <span className="pay-sub-title"><Icon name="config" size={14} />生产环境参数</span>
          <button className="btn-sm btn-sm-default" onClick={() => setModal('alipay')}>
            <Icon name="config" size={13} />修改配置
          </button>
        </div>
        <div className="pay-read-grid">
          <ReadRow label="AppId" value={form.prodAppId} />
          <ReadRow label="会员 ID（PID）" value={form.prodPid} />
          <ReadRow label="网关地址" value={form.prodGateway} />
          <SecretRow label="应用私钥" isSet={view?.prodPrivateKeySet} />
          <SecretRow label="支付宝公钥" isSet={view?.prodAlipayPublicKeySet} />
        </div>

        <div className="pay-sub-head">
          <span className="pay-sub-title"><Icon name="shield" size={14} />沙箱环境参数</span>
        </div>
        <div className="pay-read-grid">
          <ReadRow label="沙箱 AppId" value={form.sandboxAppId} />
          <ReadRow label="沙箱会员 ID（PID）" value={form.sandboxPid} />
          <ReadRow label="沙箱网关地址" value={form.sandboxGateway} />
          <SecretRow label="沙箱应用私钥" isSet={view?.sandboxPrivateKeySet} />
          <SecretRow label="沙箱支付宝公钥" isSet={view?.sandboxAlipayPublicKeySet} />
        </div>

        <div className="pay-sub-head">
          <span className="pay-sub-title"><Icon name="orders" size={14} />回调地址</span>
        </div>
        <div className="pay-read-grid">
          {}
          <ReadRow label="异步通知 notify_url" value={form.notifyUrl || (view?.notifyUrlAuto ? `自动 · ${view?.notifyUrl || '跟随当前访问地址'}` : '')} />
          <ReadRow label="同步跳转 return_url" value={form.returnUrl || (view?.returnUrlAuto ? `自动 · ${view?.returnUrl || '跟随当前访问地址'}` : '')} />
        </div>
      </PaySection>

      {}
      <PaySection
        icon="orders"
        title="微信支付"
        note="正式通道 · 待上线"
        badge={<span className="status-tag status-default">待上线</span>}
        open={open.wechat}
        onToggle={() => toggle('wechat')}
        action={
          <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={handleWechatCheck} disabled={checkingWechat} title="微信支付一键自检">
            <Icon name={checkingWechat ? 'refresh' : 'shield'} size={14} />
            <span className="btn-label">{checkingWechat ? '检测中…' : '一键自检'}</span>
          </button>
        }
      >
        <div className="pay-sub-head">
          <span className="pay-sub-title"><Icon name="orders" size={14} />商户参数</span>
          <button className="btn-sm btn-sm-default" onClick={() => setModal('wechat')}>
            <Icon name="config" size={13} />修改配置
          </button>
        </div>
        <div className="pay-read-grid">
          <ReadRow label="AppId" value={form.wechatAppId} />
          <ReadRow label="商户号 MchId" value={form.wechatMchId} />
          <ReadRow label="证书序列号" value={form.wechatCertSerial} />
          <ReadRow label="下单方式" value={form.wechatPayMode === 'native' ? 'Native 扫码' : 'H5 跳转'} />
          <ReadRow label="通知地址 notify_url" value={form.wechatNotifyUrl} />
          <SecretRow label="APIv3 密钥" isSet={view?.wechatApiV3KeySet} />
          <SecretRow label="商户 API 私钥" isSet={view?.wechatPrivateKeySet} />
          <SecretRow label="微信支付公钥" isSet={!!view?.wechatPlatformKeyMasked} />
        </div>
      </PaySection>

      {}
      <PaySection
        icon="lock"
        title="银行卡支付"
        note="正式通道 · 待上线"
        badge={<span className="status-tag status-default">待上线</span>}
        open={open.bank}
        onToggle={() => toggle('bank')}
        action={
          <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={handleBankCheck} disabled={checkingBank} title="银行卡支付一键自检">
            <Icon name={checkingBank ? 'refresh' : 'shield'} size={14} />
            <span className="btn-label">{checkingBank ? '检测中…' : '一键自检'}</span>
          </button>
        }
      >
        <div className="pay-sub-head">
          <span className="pay-sub-title"><Icon name="lock" size={14} />收单参数</span>
          <button className="btn-sm btn-sm-default" onClick={() => setModal('bank')}>
            <Icon name="config" size={13} />修改配置
          </button>
        </div>
        <div className="pay-read-grid">
          <ReadRow label="商户号" value={form.bankMerchantNo} />
          <ReadRow label="收单网关地址" value={form.bankGateway} />
          <ReadRow label="退款地址" value={form.bankRefundUrl || '（留空：按网关自动推导）'} />
          <ReadRow label="查单地址" value={form.bankQueryUrl || '（留空：按网关自动推导）'} />
          <ReadRow label="余额地址" value={form.bankBalanceUrl || '（留空：按网关自动推导）'} />
          <ReadRow label="通知地址 notify_url" value={form.bankNotifyUrl} />
          <SecretRow label="签名密钥" isSet={view?.bankSignKeySet} />
        </div>
      </PaySection>

      {}
      {modal === 'alipay' && (
        <div className="modal-overlay" onClick={() => setModal(null)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>支付宝配置</span>
              <button className="close-btn" onClick={() => setModal(null)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              {}
              <div className="pay-group-title"><Icon name="config" size={14} />生产环境参数</div>
              <div className="pay-switch-row">
                <label className="switch-line">
                  <input type="checkbox" checked={form.prodEnabled} onChange={e => set('prodEnabled', e.target.checked)} />
                  <span>启用生产支付</span>
                </label>
              </div>
              <div className="form-grid">
                <div className="field">
                  <label className="field-label">AppId</label>
                  <input className="field-input mono" value={form.prodAppId} onChange={e => set('prodAppId', e.target.value)} placeholder="支付宝开放平台分配的应用 AppId" />
                </div>
                <div className="field">
                  <label className="field-label">支付宝会员 ID（PID）<span className="field-label-hint">16 位数字，查账户余额必填</span></label>
                  <input className="field-input mono" value={form.prodPid} onChange={e => set('prodPid', e.target.value)} placeholder="2088xxxxxxxxxxxx" />
                </div>
                <div className="field field-full">
                  <label className="field-label">网关地址（留空用默认）</label>
                  <input className="field-input mono" value={form.prodGateway} onChange={e => set('prodGateway', e.target.value)} placeholder="https://openapi.alipay.com/gateway.do" />
                </div>
                <div className="field field-full">
                  <label className="field-label">应用私钥（PKCS#8 或 PKCS#1 均可）</label>
                  <SecretInput value={form.prodPrivateKey} onChange={v => set('prodPrivateKey', v)} isSet={!!view?.prodPrivateKeySet} field="prodPrivateKey"
                    placeholder={view?.prodPrivateKeyMasked ? `已保存：${view.prodPrivateKeyMasked}（留空保持不变）` : '-----BEGIN PRIVATE KEY----- 开头的整段私钥'} />
                </div>
                <div className="field field-full">
                  <label className="field-label">支付宝公钥</label>
                  <SecretInput value={form.prodAlipayPublicKey} onChange={v => set('prodAlipayPublicKey', v)} isSet={!!view?.prodAlipayPublicKeySet} field="prodAlipayPublicKey"
                    placeholder={view?.prodAlipayPublicKeyMasked ? `已保存：${view.prodAlipayPublicKeyMasked}（留空保持不变）` : '支付宝后台「接口加签方式 → 支付宝公钥」的整段公钥'} />
                </div>
              </div>

              {}
              <div className="pay-group-title"><Icon name="shield" size={14} />沙箱环境参数</div>
              <div className="form-grid">
                <div className="field">
                  <label className="field-label">沙箱 AppId</label>
                  <input className="field-input mono" value={form.sandboxAppId} onChange={e => set('sandboxAppId', e.target.value)} placeholder="支付宝沙箱应用 AppId" />
                </div>
                <div className="field">
                  <label className="field-label">沙箱会员 ID（PID）</label>
                  <input className="field-input mono" value={form.sandboxPid} onChange={e => set('sandboxPid', e.target.value)} placeholder="2088xxxxxxxxxxxx" />
                </div>
                <div className="field field-full">
                  <label className="field-label">沙箱网关地址（留空用默认）</label>
                  <input className="field-input mono" value={form.sandboxGateway} onChange={e => set('sandboxGateway', e.target.value)} placeholder="https://openapi-sandbox.dl.alipaydev.com/gateway.do" />
                </div>
                <div className="field field-full">
                  <label className="field-label">沙箱应用私钥<span className="field-label-hint">你方持有，用于签名；填错会导致 invalid-signature</span></label>
                  <SecretInput value={form.sandboxPrivateKey} onChange={v => set('sandboxPrivateKey', v)} isSet={!!view?.sandboxPrivateKeySet} field="sandboxPrivateKey"
                    placeholder={view?.sandboxPrivateKeyMasked ? `已保存：${view.sandboxPrivateKeyMasked}（留空保持不变）` : '-----BEGIN PRIVATE KEY----- 开头的整段私钥'} />
                </div>
                <div className="field field-full">
                  <label className="field-label">沙箱支付宝公钥<span className="field-label-hint">平台生成，用于回调验签；<strong>不是</strong>你的应用公钥</span></label>
                  <SecretInput value={form.sandboxAlipayPublicKey} onChange={v => set('sandboxAlipayPublicKey', v)} isSet={!!view?.sandboxAlipayPublicKeySet} field="sandboxAlipayPublicKey"
                    placeholder={view?.sandboxAlipayPublicKeyMasked ? `已保存：${view.sandboxAlipayPublicKeyMasked}（留空保持不变）` : '沙箱后台「接口加签方式 → 支付宝公钥」的整段公钥'} />
                </div>
              </div>

              {}
              <div className="pay-group-title"><Icon name="orders" size={14} />回调地址</div>
              <p className="field-hint" style={{ margin: '0 0 10px' }}>
                留空即自动跟随用户当前访问的地址（推荐）：从哪个地址打开系统，付完款就回哪个地址，
                通知也推到同一个入口。手工写死 IP 后换网络、换设备或走公网反代时会失效——
                典型症状是「付完款跳到另一个 IP」或「钱付了订单迟迟不变已支付」。
              </p>
              <div className="form-grid">
                <div className="field">
                  <label className="field-label">异步通知地址 notify_url<span className="field-label-hint">留空自动生成</span></label>
                  <input className="field-input mono" value={form.notifyUrl} onChange={e => set('notifyUrl', e.target.value)}
                    placeholder={view?.notifyUrlAuto ? `自动：${view?.notifyUrl || '跟随当前访问地址'}` : 'https://你的域名/api/payment/alipay/notify'} />
                </div>
                <div className="field">
                  <label className="field-label">同步跳转地址 return_url<span className="field-label-hint">留空自动生成</span></label>
                  <input className="field-input mono" value={form.returnUrl} onChange={e => set('returnUrl', e.target.value)}
                    placeholder={view?.returnUrlAuto ? `自动：${view?.returnUrl || '跟随当前访问地址'}` : '支付完成后的回跳页面'} />
                </div>
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => setModal(null)}>退出</button>
              <button className="btn-sm btn-sm-primary" onClick={handleSave} disabled={saving}>
                <Icon name={saving ? 'refresh' : 'save'} size={14} />{saving ? '保存中…' : '保存支付凭证'}
              </button>
            </div>
          </div>
        </div>
      )}

      {modal === 'wechat' && (
        <div className="modal-overlay" onClick={() => setModal(null)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>微信支付配置</span>
              <button className="close-btn" onClick={() => setModal(null)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="pay-switch-row">
                <label className="switch-line">
                  <input type="checkbox" checked={form.wechatEnabled} onChange={e => set('wechatEnabled', e.target.checked)} />
                  <span>启用微信支付</span>
                </label>
              </div>
              <div className="form-grid">
                <div className="field">
                  <label className="field-label">下单方式<span className="field-label-hint">决定调用哪个微信下单接口</span></label>
                  <select className="field-input" value={form.wechatPayMode}
                    onChange={e => set('wechatPayMode', e.target.value as 'h5' | 'native')}>
                    <option value="native">Native 扫码（页面出二维码，个体工商户可开通）</option>
                    <option value="h5">H5 跳转（限企业主体，需 ICP 备案域名）</option>
                  </select>
                </div>
                <div className="field">
                  <label className="field-label">AppId<span className="field-label-hint">公众号 / 小程序 / APP 的 AppId</span></label>
                  <input className="field-input mono" value={form.wechatAppId} onChange={e => set('wechatAppId', e.target.value)} placeholder="wx0123456789abcdef" />
                </div>
                <div className="field">
                  <label className="field-label">商户号 MchId</label>
                  <input className="field-input mono" value={form.wechatMchId} onChange={e => set('wechatMchId', e.target.value)} placeholder="1600000000" />
                </div>
                <div className="field">
                  <label className="field-label">商户证书序列号</label>
                  <input className="field-input mono" value={form.wechatCertSerial} onChange={e => set('wechatCertSerial', e.target.value)}
                    placeholder={view?.wechatCertSerialMasked ? `已保存：${view.wechatCertSerialMasked}` : '40 位十六进制'} />
                </div>
                <div className="field">
                  <label className="field-label">异步通知地址 notify_url</label>
                  <input className="field-input mono" value={form.wechatNotifyUrl} onChange={e => set('wechatNotifyUrl', e.target.value)} placeholder="/api/payment/wechat/notify" />
                </div>
                <div className="field field-full">
                  <label className="field-label">APIv3 密钥<span className="field-label-hint">32 位，回调解密 resource 用</span></label>
                  <SecretInput value={form.wechatApiV3Key} onChange={v => set('wechatApiV3Key', v)} isSet={!!view?.wechatApiV3KeySet} field="wechatApiV3Key" rows={2}
                    placeholder={view?.wechatApiV3KeyMasked ? `已保存：${view.wechatApiV3KeyMasked}（留空保持不变）` : '32 位 APIv3 密钥'} />
                </div>
                <div className="field field-full">
                  <label className="field-label">商户 API 私钥<span className="field-label-hint">apiclient_key.pem 内容，用于 V3 请求签名</span></label>
                  <SecretInput value={form.wechatPrivateKey} onChange={v => set('wechatPrivateKey', v)} isSet={!!view?.wechatPrivateKeySet} field="wechatPrivateKey"
                    placeholder={view?.wechatPrivateKeyMasked ? `已保存：${view.wechatPrivateKeyMasked}（留空保持不变）` : '-----BEGIN PRIVATE KEY----- 开头的整段私钥'} />
                </div>
                <div className="field field-full">
                  <label className="field-label">微信支付公钥<span className="field-label-hint">仅用于回调验签，漏填会「能付款、不入账」</span></label>
                  <SecretInput value={form.wechatPlatformKey} onChange={v => set('wechatPlatformKey', v)} isSet={!!view?.wechatPlatformKeyMasked} field="wechatPlatformKey"
                    placeholder={view?.wechatPlatformKeyMasked ? `已保存：${view.wechatPlatformKeyMasked}（留空保持不变）` : '-----BEGIN PUBLIC KEY----- 开头的整段公钥'} />
                </div>
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => setModal(null)}>退出</button>
              <button className="btn-sm btn-sm-primary" onClick={handleSave} disabled={saving}>
                <Icon name={saving ? 'refresh' : 'save'} size={14} />{saving ? '保存中…' : '保存支付凭证'}
              </button>
            </div>
          </div>
        </div>
      )}

      {modal === 'bank' && (
        <div className="modal-overlay" onClick={() => setModal(null)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>银行卡支付配置</span>
              <button className="close-btn" onClick={() => setModal(null)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="pay-switch-row">
                <label className="switch-line">
                  <input type="checkbox" checked={form.bankEnabled} onChange={e => set('bankEnabled', e.target.checked)} />
                  <span>启用银行卡支付</span>
                </label>
              </div>
              <div className="form-grid">
                <div className="field">
                  <label className="field-label">商户号</label>
                  <input className="field-input mono" value={form.bankMerchantNo} onChange={e => set('bankMerchantNo', e.target.value)} placeholder="收单机构分配的商户号" />
                </div>
                <div className="field">
                  <label className="field-label">收单网关地址</label>
                  <input className="field-input mono" value={form.bankGateway} onChange={e => set('bankGateway', e.target.value)} placeholder="https://（机构网关地址）" />
                </div>
                <div className="field field-full">
                  <label className="field-label">签名密钥<span className="field-label-hint">机构下发的密钥 / 证书</span></label>
                  <SecretInput value={form.bankSignKey} onChange={v => set('bankSignKey', v)} isSet={!!view?.bankSignKeySet} field="bankSignKey" rows={2}
                    placeholder={view?.bankSignKeyMasked ? `已保存：${view.bankSignKeyMasked}（留空保持不变）` : '机构下发的签名密钥'} />
                </div>
                <div className="field field-full">
                  <label className="field-label">退款地址<span className="field-label-hint">非必填，留空按网关推导（/pay → /refund）</span></label>
                  <input className="field-input mono" value={form.bankRefundUrl} onChange={e => set('bankRefundUrl', e.target.value)} placeholder="https://（机构退款接口地址，留空自动推导）" />
                </div>
                <div className="field">
                  <label className="field-label">查单地址<span className="field-label-hint">留空按网关推导（/pay → /query）</span></label>
                  <input className="field-input mono" value={form.bankQueryUrl} onChange={e => set('bankQueryUrl', e.target.value)} placeholder="https://（机构订单查询地址）" />
                </div>
                <div className="field">
                  <label className="field-label">余额地址<span className="field-label-hint">留空按网关推导（/pay → /balance）</span></label>
                  <input className="field-input mono" value={form.bankBalanceUrl} onChange={e => set('bankBalanceUrl', e.target.value)} placeholder="https://（机构账户余额地址）" />
                </div>
                <div className="field field-full">
                  <label className="field-label">异步通知地址 notify_url</label>
                  <input className="field-input mono" value={form.bankNotifyUrl} onChange={e => set('bankNotifyUrl', e.target.value)} placeholder="/api/payment/bank/notify" />
                </div>
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => setModal(null)}>退出</button>
              <button className="btn-sm btn-sm-primary" onClick={handleSave} disabled={saving}>
                <Icon name={saving ? 'refresh' : 'save'} size={14} />{saving ? '保存中…' : '保存支付凭证'}
              </button>
            </div>
          </div>
        </div>
      )}
    </>
  )
}
