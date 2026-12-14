import { useCallback, useEffect, useRef, useState } from 'react'
import Icon from '@/components/Icon'
import PayBrandIcon from '@/components/PayBrandIcon'
import CopyText from '@/components/CopyText'
import { useUI } from '@/components/UIProvider'
import { supplementApi } from '@/api'
import { PAY_CHANNEL_META } from '@/utils/payChannels'
import type { PayChannelMeta } from '@/utils/payChannels'
import { qrSvg } from '@/utils/qrcode'
import { openCashier } from '@/utils/payWindow'

const POLL_INTERVAL = 3000
const POLL_MAX = 40

const CASH_META: PayChannelMeta = {
  icon: 'refund',
  color: 'var(--text-muted)',
  tint: 'var(--surface-2)',
  desc: '当场收到现金后点确认，直接落账',
}

export const SUPPLEMENT_CHANNELS = ['现金', '支付宝', '微信', '银行卡']

const SHORT_DESC: Record<string, string> = {
  现金: '当场收现金，确认即落账',
  支付宝: '扫码 / 跳转收银台',
  微信: '扫码付款',
  银行卡: '网关收银台'
}

export function supplementMeta(name: string): PayChannelMeta {
  const base = name === '现金' ? CASH_META : PAY_CHANNEL_META[name] || CASH_META
  return { ...base, desc: SHORT_DESC[name] || base.desc }
}

type Props = {
  settleId: number
  preview?: { orderNo?: string; amount?: number } | null
  onClose: () => void
  onCollected: () => void
}

export default function SupplementCollectModal({ settleId, preview, onClose, onCollected }: Props) {
  const { toast } = useUI()
  const [bill, setBill] = useState<any>(null)
  const [loading, setLoading] = useState(true)
  const [channel, setChannel] = useState('现金')
  const [busy, setBusy] = useState(false)
  const [paid, setPaid] = useState(false)
  const [qrHtml, setQrHtml] = useState('')
  const [pay, setPay] = useState<any>(null)
  const [elapsed, setElapsed] = useState(0)

  const timerRef = useRef(0)
  const tickRef = useRef(0)
  const paidRef = useRef(false)

  const loadStatus = useCallback(async (silent = false) => {
    if (!silent) setLoading(true)
    try {
      const res: any = await supplementApi.statusBySettle(settleId)
      const d = res.data
      if (d) {
        setBill(d)
        if (d.collected) {
          paidRef.current = true
          setPaid(true)
        }
      }
    } catch (e: any) {
      if (!silent) toast(e?.message || '补缴状态加载失败', 'error')
    } finally {
      if (!silent) setLoading(false)
    }
  }, [settleId, toast])

  useEffect(() => { loadStatus() }, [loadStatus])

  useEffect(() => () => {
    window.clearInterval(timerRef.current)
    window.clearInterval(tickRef.current)
  }, [])

  const stopPolling = () => {
    window.clearInterval(timerRef.current)
    window.clearInterval(tickRef.current)
    timerRef.current = 0
    tickRef.current = 0
  }

  const startPolling = useCallback(() => {
    stopPolling()
    setElapsed(0)
    let count = 0
    tickRef.current = window.setInterval(() => setElapsed(e => e + 1), 1000)
    timerRef.current = window.setInterval(async () => {
      if (paidRef.current) { stopPolling(); return }
      count += 1
      if (count > POLL_MAX) {
        stopPolling()
        toast('暂未查询到付款结果。若顾客已付，请稍后点「重新查询」', 'warning')
        return
      }
      try {
        const res: any = await supplementApi.statusBySettle(settleId)
        const d = res.data
        if (d?.collected) {
          paidRef.current = true
          setPaid(true)
          setBill(d)
          stopPolling()
          toast('补缴款已到账，该结算单已收清', 'success')
          onCollected()
        }
      } catch {  }
    }, POLL_INTERVAL)
  }, [settleId, toast, onCollected])

  const amount = Number(bill?.amount ?? preview?.amount ?? 0)
  const unpaid = Number(bill?.amount ?? 0) - Number(bill?.paidAmount ?? 0)
  const orderNo = bill?.orderNo || preview?.orderNo || ''

  const handleCollect = async () => {
    setBusy(true)
    try {
      const res: any = await supplementApi.collect(settleId, channel)
      const d = res.data
      toast(res?.message || d?.message || '已发起收款', 'success')
      if (d?.paid) {
        paidRef.current = true
        setPaid(true)
        onCollected()
        await loadStatus(true)
        return
      }
      setPay(d)
      if (d?.qrCode) setQrHtml(await qrSvg(d.qrCode, { size: 220 }))
      else setQrHtml('')
      if (!d?.qrCode && d?.payUrl) openCashier(d.payUrl)
      startPolling()
    } catch (e: any) {
      toast(e?.message || '发起收款失败', 'error')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="modal-overlay" onClick={onClose}>
      <div className="modal" onClick={e => e.stopPropagation()}>
        <div className="modal-header">
          <span>补缴收款{orderNo ? ` · ${orderNo}` : ''}</span>
          <button className="close-btn" onClick={onClose}><Icon name="close" size={15} /></button>
        </div>

        <div className="modal-body">
          {loading ? (
            <div className="loading-line"><Icon name="refresh" size={16} />正在读取补缴状态…</div>
          ) : (
            <>
              <div className={`collect-amount${paid ? ' is-paid' : ''}`}>
                <div className="collect-amount-label">
                  {paid ? '已收清' : '待收补缴'}
                </div>
                <div className="collect-amount-num">¥{(paid ? amount : Math.max(0, unpaid)).toFixed(2)}</div>
                <div className="collect-amount-sub">
                  {bill?.customerName && <span>{bill.customerName}</span>}
                  {bill?.vehicleNo && <span>{bill.vehicleNo}</span>}
                  {overdueHint(bill) && <span className="text-danger">{overdueHint(bill)}</span>}
                </div>
              </div>

              {paid ? (
                <div className="callout callout-success" style={{ marginTop: 14 }}>
                  <Icon name="success" size={18} chip />
                  <div>
                    <strong>补缴款已收清</strong>
                    <p>
                      {bill?.channel ? `收款方式：${bill.channel}；` : ''}
                      该结算单不再出现在「待收款」入口里。
                    </p>
                  </div>
                </div>
              ) : (
                <>
                  <div className="pay-methods is-grid" style={{ marginTop: 12 }}>
                    {SUPPLEMENT_CHANNELS.map(name => {
                      const meta = supplementMeta(name)
                      return (
                        <div
                          key={name}
                          className={`pay-method ${channel === name ? 'active' : ''}`}
                          onClick={() => { setChannel(name); setPay(null); setQrHtml('') }}
                        >
                          <span className="pay-method-icon" style={{ background: meta.tint }}>
                            <PayBrandIcon brand={meta.brand} icon={meta.icon} color={meta.color} size={22} />
                          </span>
                          <div className="pay-method-text">
                            <strong>{name}</strong>
                            <small>{meta.desc}</small>
                          </div>
                          <span className={`pay-radio ${channel === name ? 'on' : ''}`} />
                        </div>
                      )
                    })}
                  </div>

                  {qrHtml && (
                    <div className="pay-qr">
                      <div className="pay-qr-code" dangerouslySetInnerHTML={{ __html: qrHtml }} />
                      <div className="pay-qr-tip">
                        <strong>请顾客用{channel}扫码付款 ¥{Number(pay?.amount ?? unpaid).toFixed(2)}</strong>
                        <p>付款到账后本弹窗会自动变成「已收清」，无需手动刷新。</p>
                      </div>
                    </div>
                  )}

                  {pay?.payUrl && !qrHtml && (
                    <div className="collect-link">
                      <span>收银台地址</span>
                      <CopyText text={pay.payUrl} label="复制收银台链接" />
                      <button className="btn-sm btn-sm-default" onClick={() => openCashier(pay.payUrl)}>
                        <Icon name="rent" size={13} />打开收银台
                      </button>
                    </div>
                  )}

                  <div className="field-hint" style={{ marginTop: 10 }}>
                    <Icon name="info" size={14} />
                    {channel === '现金'
                      ? '收到顾客现金后点下方按钮确认；确认即落一条已支付补缴记录，报表与对账同步计入。'
                      : `点下方按钮生成${channel}收款码/收银台；顾客付款期间本弹窗会自动查单，到账即收清。`}
                  </div>

                  <div className="form-actions" style={{ marginTop: 14 }}>
                    <button className="btn-sm btn-sm-primary" onClick={handleCollect} disabled={busy}>
                      {busy
                        ? <><Icon name="refresh" size={13} color="#fff" />处理中…</>
                        : channel === '现金'
                          ? `确认已收现金 ¥${Math.max(0, unpaid).toFixed(2)}`
                          : `发起${channel}收款 ¥${Math.max(0, unpaid).toFixed(2)}`}
                    </button>
                    {pay && (
                      <button className="btn-sm btn-sm-default" onClick={() => { loadStatus(true); if (!paidRef.current) startPolling() }}>
                        <Icon name="refresh" size={13} />重新查询
                      </button>
                    )}
                  </div>

                  {pay && !paid && (
                    <div className="collect-poll">
                      <span className="collect-dot" />
                      正在等待付款结果（已等待 {elapsed} 秒）…
                    </div>
                  )}
                </>
              )}
            </>
          )}
        </div>

        {!paid && (
          <div className="modal-footer">
            <button className="btn-sm btn-sm-default" onClick={onClose}>稍后收款</button>
            <span className="collect-footer-tip">关掉后仍可从「待收款」入口继续收</span>
          </div>
        )}
      </div>
    </div>
  )
}

function overdueHint(bill: any): string {
  if (!bill) return ''
  const h = Number(bill.overdueHours || 0)
  if (h <= 0) return ''
  return `已逾期 ${h} 小时`
}
