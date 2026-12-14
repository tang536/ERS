import { useCallback, useEffect, useRef, useState } from 'react'
import { useUI } from '@/components/UIProvider'
import { memberApi, paymentApi, pointApi } from '@/api'
import { setAuth } from '@/hooks/useAuth'
import Icon from '@/components/Icon'
import PayBrandIcon from '@/components/PayBrandIcon'
import { PAY_CHANNEL_META, PAY_CHANNELS, fetchPublicPayChannels, type PublicPayChannel } from '@/utils/payChannels'
import { openCashier } from '@/utils/payWindow'
import { fmtDT } from '@/utils/datetime'
import type { PointSummary } from '@/types'

interface Option {
  memberLevel: string
  discount: number
  price: number
  rightsDesc?: string | null
  isCurrent: boolean
  canBuy: boolean
}

function discountText(discount: number) {
  return discount >= 1 ? '无折扣' : `${(discount * 10).toFixed(1)} 折`
}

function displayRightsDesc(desc: string | null | undefined, discount: number) {
  const text = (desc || '').trim()
  if (!text) return ''
  const normalized = text.replace(/[。.\s]/g, '')
  if (discount >= 1 && /^(无折扣|不打折|10折|100折)$/.test(normalized)) return ''
  const numeric = normalized.match(/^(\d+)折$/)
  if (numeric && discount < 1) {
    const n = Number(numeric[1])
    if (Math.abs(n - discount * 10) < 0.01 || Math.abs(n - discount * 100) < 0.01) return ''
  }
  return text
}

const CHANNELS = PAY_CHANNELS

const POLL_INTERVAL = 3000
const POLL_MAX = 40

const PENDING_KEY = 'memberpay_pending'

export default function Membership() {
  const { toast } = useUI()
  const [data, setData] = useState<{ memberLevel: string; memberDiscount: number; options: Option[]; history: any[] } | null>(null)
  const [loading, setLoading] = useState(true)
  const [buying, setBuying] = useState<string | null>(null)
  const [buyTarget, setBuyTarget] = useState<Option | null>(null)
  const [channel, setChannel] = useState('支付宝')
  const [channelStatus, setChannelStatus] = useState<Record<string, PublicPayChannel>>({})
  const [payingTradeNo, setPayingTradeNo] = useState<string | null>(null)
  const [points, setPoints] = useState<PointSummary | null>(null)
  const [upgradeOpen, setUpgradeOpen] = useState(false)
  const [historyOpen, setHistoryOpen] = useState(false)
  const [pointsOpen, setPointsOpen] = useState(false)
  const timerRef = useRef<number>(0)

  const load = useCallback(async () => {
    setLoading(true)
    try {
      const res: any = await memberApi.center()
      setData(res.data)
      const raw = localStorage.getItem('user')
      if (raw && res.data?.memberLevel) {
        const u = JSON.parse(raw)
        if (u.memberLevel !== res.data.memberLevel) {
          setAuth({ ...u, memberLevel: res.data.memberLevel })
        }
      }
    } catch (e: any) {
      toast(e?.message || '会员信息加载失败', 'error')
    } finally {
      setLoading(false)
    }
  }, [toast])

  useEffect(() => { load() }, [load])
  useEffect(() => { fetchPublicPayChannels().then(setChannelStatus) }, [])
  useEffect(() => {
    pointApi.summary()
      .then((res: any) => setPoints(res.data || null))
      .catch(() => setPoints(null))
  }, [])
  useEffect(() => () => window.clearInterval(timerRef.current), [])

  const pendingCheckedRef = useRef(false)

  const checkPendingPurchase = useCallback(async () => {
    let tradeNo = ''
    try { tradeNo = sessionStorage.getItem(PENDING_KEY) || '' } catch { return }
    if (!tradeNo) return
    try {
      const res: any = await paymentApi.status(tradeNo)
      const d = res.data || {}
      if (d.paid) {
        try { sessionStorage.removeItem(PENDING_KEY) } catch {  }
        toast('支付成功，会员已升级生效', 'success')
        load()
      } else if (d.orderStatus === '已过期') {
        try { sessionStorage.removeItem(PENDING_KEY) } catch {  }
        toast('购买已超时未支付，请重新发起', 'warning')
      }
    } catch {  }
  }, [toast, load])

  useEffect(() => {
    if (pendingCheckedRef.current) return
    pendingCheckedRef.current = true
    checkPendingPurchase()
  }, [checkPendingPurchase])

  useEffect(() => {
    const probe = () => {
      if (document.visibilityState !== 'visible') return
      checkPendingPurchase()
    }
    document.addEventListener('visibilitychange', probe)
    window.addEventListener('pageshow', probe)
    window.addEventListener('focus', probe)
    return () => {
      document.removeEventListener('visibilitychange', probe)
      window.removeEventListener('pageshow', probe)
      window.removeEventListener('focus', probe)
    }
  }, [checkPendingPurchase])

  const startPolling = useCallback((tradeNo: string) => {
    window.clearInterval(timerRef.current)
    let count = 0
    timerRef.current = window.setInterval(async () => {
      count++
      try {
        const res: any = await paymentApi.status(tradeNo)
        const d = res.data || {}
        if (d.paid) {
          window.clearInterval(timerRef.current)
          setPayingTradeNo(null)
          toast('支付成功，会员已升级生效', 'success')
          load()
        } else if (d.orderStatus === '已过期') {
          window.clearInterval(timerRef.current)
          setPayingTradeNo(null)
          toast('购买已超时未支付，请重新发起', 'warning')
        } else if (count >= POLL_MAX) {
          window.clearInterval(timerRef.current)
          setPayingTradeNo(null)
          toast('暂未确认到支付结果，若已付款请稍后刷新本页', 'warning')
        }
      } catch {  }
    }, POLL_INTERVAL)
  }, [toast, load])

  const openBuy = (o: Option) => {
    setChannel('支付宝')
    setBuyTarget(o)
  }

  const confirmBuy = async () => {
    const o = buyTarget
    if (!o) return
    setBuyTarget(null)
    setBuying(o.memberLevel)
    try {
      const res: any = await memberApi.createPay({ memberLevel: o.memberLevel, payType: channel })
      const { orderNo, payUrl, realPay } = res.data

      if (realPay) {
        try { sessionStorage.setItem(PENDING_KEY, orderNo) } catch {  }
        window.location.href = payUrl
        return
      }
      if (!payUrl) {
        toast('未获取到收银台地址，请稍后重试；若持续失败请联系管理员检查支付配置', 'error')
        return
      }
      setPayingTradeNo(orderNo)
      startPolling(orderNo)
      const opened = openCashier(payUrl)
      toast(opened ? '已打开模拟收银台，请在弹出窗口完成支付' : '已进入模拟收银台，请完成支付', 'info')
    } catch (e: any) {
      toast(e?.message || '发起支付失败', 'error')
    } finally {
      setBuying(null)
    }
  }

  if (loading) return <div className="loading-line"><Icon name="refresh" size={18} />会员信息加载中…</div>
  if (!data) return <div className="empty"><Icon name="empty" size={40} chip /><div>暂无会员信息</div></div>

  return (
    <div>
      <div className="page-heading-row">
        <h3 className="page-heading"><Icon name="profile" size={18} chip />会员中心</h3>
        <div className="page-heading-actions">
          <button className="btn-sm btn-sm-default" onClick={() => setHistoryOpen(true)}>
            <Icon name="orders" size={14} />购买记录
          </button>
          {points && (
            <button className="btn-sm btn-sm-default" onClick={() => setPointsOpen(true)}>
              <Icon name="points" size={14} />积分流水
            </button>
          )}
          <button className="btn-sm btn-sm-primary" onClick={() => setUpgradeOpen(true)}>
            <Icon name="profile" size={14} color="#fff" />升级会员
          </button>
        </div>
      </div>

      <div className="card member-current-card">
        <div className="member-current-line">
          <div>
            <span>当前会员</span>
            <strong>{data.memberLevel}</strong>
          </div>
          <div>
            <span>当前折扣</span>
            <strong>{discountText(data.memberDiscount)}</strong>
          </div>
        </div>
      </div>

      {points && (
        <div className="card">
          <div className="card-title">
            <Icon name="settlements" size={16} chip />我的积分
            <span className="card-title-count">当前 {points.balance} 分</span>
          </div>
          <div className="member-points-row">
            <div><span>积分余额</span><strong>{points.balance}</strong></div>
            <div><span>下一单最多可抵</span><strong>{points.maxRedeem} 分</strong></div>
          </div>
        </div>
      )}

      {payingTradeNo && (
        <div className="callout callout-info">
          <Icon name="refresh" size={18} chip />
          <span>交易 {payingTradeNo} 正在确认中，请在弹出窗口完成支付；付款成功后本页会自动刷新等级。</span>
        </div>
      )}

      {upgradeOpen && (
        <div className="modal-overlay" onClick={() => setUpgradeOpen(false)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>升级会员</span>
              <button className="close-btn" onClick={() => setUpgradeOpen(false)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="member-grid">
                {data.options.map(o => (
                  <div key={o.memberLevel} className={`member-card ${o.isCurrent ? 'current' : ''}`}>
                    <div className="member-level">
                      {o.memberLevel}
                      {o.isCurrent && <span className="status-tag status-success">当前</span>}
                    </div>
                    <div className="member-discount">{discountText(o.discount)}</div>
                    {displayRightsDesc(o.rightsDesc, o.discount) && (
                      <div className="member-desc">{displayRightsDesc(o.rightsDesc, o.discount)}</div>
                    )}
                    <div className="member-price">{o.isCurrent ? '已拥有' : `¥${o.price}`}</div>
                    {o.canBuy ? (
                      <button
                        className="btn-sm btn-sm-primary"
                        onClick={() => { setUpgradeOpen(false); openBuy(o) }}
                        disabled={buying !== null || payingTradeNo !== null}
                      >
                        {buying === o.memberLevel ? '发起支付中…' : '立即购买'}
                      </button>
                    ) : (
                      <button className="btn-sm btn-sm-default" disabled>
                        {o.isCurrent ? '使用中' : '不可购买'}
                      </button>
                    )}
                  </div>
                ))}
              </div>
            </div>
          </div>
        </div>
      )}

      {historyOpen && (
        <div className="modal-overlay" onClick={() => setHistoryOpen(false)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>购买记录</span>
              <button className="close-btn" onClick={() => setHistoryOpen(false)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              {(data.history || []).length === 0 ? (
                <div className="empty"><Icon name="empty" size={36} chip /><div>暂无购买记录</div></div>
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <thead><tr><th>操作内容</th><th>时间</th></tr></thead>
                    <tbody>
                      {data.history.map((h, i) => (
                        <tr key={i}>
                          <td>{h.action}</td>
                          <td className="cell-time">{fmtDT(h.logTime)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      {pointsOpen && points && (
        <div className="modal-overlay" onClick={() => setPointsOpen(false)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>积分流水</span>
              <button className="close-btn" onClick={() => setPointsOpen(false)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              {points.logs.length === 0 ? (
                <div className="empty"><Icon name="empty" size={36} chip /><div>暂无积分流水，完成租车结算后自动获得积分</div></div>
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <thead>
                      <tr><th>时间</th><th>来源</th><th className="num">变动</th><th className="num">余额</th><th>说明</th></tr>
                    </thead>
                    <tbody>
                      {points.logs.map((l, i) => (
                        <tr key={i}>
                          <td className="cell-time">{fmtDT(l.createTime)}</td>
                          <td>{l.source}</td>
                          <td className="num" style={{ color: l.changeAmount < 0 ? 'var(--danger-text, #C0392B)' : 'var(--success-text, #15803d)' }}>
                            {l.changeAmount > 0 ? '+' : ''}{l.changeAmount}
                          </td>
                          <td className="num">{l.balance}</td>
                          <td>{l.remark || '—'}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      {}
      {buyTarget && (
        <div className="modal-overlay" onClick={() => setBuyTarget(null)}>
          <div className="modal" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>购买{buyTarget.memberLevel}</span>
              <button className="close-btn" onClick={() => setBuyTarget(null)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <p className="field-hint" style={{ marginTop: 0 }}>
                应付 ¥{buyTarget.price}，享受 {(buyTarget.discount * 10).toFixed(1)} 折租车优惠，付款成功后立即生效。请选择支付方式：
              </p>
              <div className="pay-methods">
                {CHANNELS.map(ch => {
                  const meta = PAY_CHANNEL_META[ch]
                  const active = channel === ch
                  const status = channelStatus[ch]
                  return (
                    <div key={ch} className={`pay-method ${active ? 'active' : ''}`} style={{ cursor: 'pointer' }}
                      onClick={() => setChannel(ch)}>
                      <span className="pay-method-icon" style={{ background: meta.tint }}>
                        <PayBrandIcon brand={meta.brand} icon={meta.icon} color={meta.color} size={24} />
                      </span>
                      <div className="pay-method-text">
                        <strong>{ch}
                          {status && (
                            <span className={`status-tag ${status.real ? 'status-success' : 'status-warning'}`} style={{ marginLeft: 8 }}>
                              {status.status}
                            </span>
                          )}
                        </strong>
                        <small>{status?.detail || meta.desc}</small>
                      </div>
                      <span className={`pay-radio ${active ? 'on' : ''}`} />
                    </div>
                  )
                })}
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => setBuyTarget(null)}>取消</button>
              <button className="btn-sm btn-sm-primary" onClick={confirmBuy}>
                确认支付 ¥{buyTarget.price}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
