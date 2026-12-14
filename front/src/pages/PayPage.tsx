import { useCallback, useEffect, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { orderApi, paymentApi, printApi } from '@/api'
import { useUI } from '@/components/UIProvider'
import Icon from '@/components/Icon'
import PayBrandIcon from '@/components/PayBrandIcon'
import ReceiptModal from '@/components/ReceiptModal'
import { PAY_CHANNEL_META, PAY_CHANNELS, DEFAULT_PAY_TYPE, fetchPublicPayChannels, type PublicPayChannel } from '../utils/payChannels'
import { qrSvg } from '../utils/qrcode'
import { fmtDT } from '../utils/datetime'
import { openCashier } from '../utils/payWindow'

const POLL_INTERVAL = 3000
const POLL_MAX = 30

const RECHECK_THROTTLE = 1500

export default function PayPage() {
  const { orderNo = '' } = useParams()
  const { toast, confirm } = useUI()
  const navigate = useNavigate()

  const [order, setOrder] = useState<any>(null)
  const [loading, setLoading] = useState(true)
  const [payType, setPayType] = useState(DEFAULT_PAY_TYPE)
  const [channelStatus, setChannelStatus] = useState<Record<string, PublicPayChannel>>({})
  const [paying, setPaying] = useState(false)
  const [paid, setPaid] = useState(false)
  const [receipt, setReceipt] = useState<string | null>(null)
  const [pollCount, setPollCount] = useState(0)
  const [qrHtml, setQrHtml] = useState('')
  const [now, setNow] = useState(Date.now())

  const timerRef = useRef<number>(0)
  const paidRef = useRef(false)
  const orderRef = useRef<any>(null)
  const lastCheckRef = useRef(0)
  const cancelNotifiedRef = useRef(false)

  useEffect(() => { orderRef.current = order }, [order])

  useEffect(() => { fetchPublicPayChannels().then(setChannelStatus) }, [])

  const applyPaid = useCallback(async (data: any) => {
    if (paidRef.current) return
    paidRef.current = true
    setPaid(true)
    window.clearInterval(timerRef.current)
    toast('支付成功，祝您用车愉快', 'success')
    setOrder((o: any) => (o ? { ...o, orderStatus: data.orderStatus } : o))
    const orderId = data.orderId ?? orderRef.current?.orderId
    if (orderId) {
      try {
        const r: any = await printApi.orderReceipt(orderId)
        setReceipt(r.content)
      } catch {  }
    }
  }, [toast])

  const checkPayment = useCallback(async () => {
    if (paidRef.current) return
    lastCheckRef.current = Date.now()
    try {
      const res: any = await paymentApi.status(orderNo)
      const d = res.data || {}
      if (d.paid) { await applyPaid(d); return }
      if (d.orderStatus === '已取消' && !cancelNotifiedRef.current) {
        cancelNotifiedRef.current = true
        setOrder((o: any) => (o ? { ...o, orderStatus: '已取消' } : o))
        toast('订单已超时取消，车辆已释放，如需租车请重新下单', 'warning')
      }
    } catch {  }
  }, [orderNo, applyPaid, toast])

  const loadOrder = useCallback(async () => {
    try {
      const res: any = await orderApi.list(undefined, orderNo)
      const found = (res.data || []).find((o: any) => o.orderNo === orderNo)
      if (!found) { toast('订单不存在', 'error'); navigate('/my-orders'); return }
      setOrder(found)
      if (PAY_CHANNELS.includes(found.payType)) setPayType(found.payType)
      if (found.orderStatus === '已支付' || found.orderStatus === '租赁中' || found.orderStatus === '已完结') {
        paidRef.current = true
        setPaid(true)
      }
    } catch (e: any) {
      toast(e?.message || '订单加载失败', 'error')
    } finally {
      setLoading(false)
    }
  }, [orderNo, toast, navigate])

  useEffect(() => { loadOrder().then(() => checkPayment()) }, [loadOrder, checkPayment])

  useEffect(() => {
    if (paid || order?.orderStatus !== '待支付') return
    const t = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(t)
  }, [paid, order?.orderStatus])

  const payRemain = order?.payDeadline
    ? Math.max(0, Math.floor((new Date(order.payDeadline).getTime() - now) / 1000))
    : null
  const fmtRemain = (sec: number) => `${Math.floor(sec / 60)}:${String(sec % 60).padStart(2, '0')}`

  const startPolling = useCallback(() => {
    window.clearInterval(timerRef.current)
    setPollCount(0)
    timerRef.current = window.setInterval(async () => {
      if (paidRef.current) { window.clearInterval(timerRef.current); return }
      setPollCount(c => c + 1)
      try {
        const res: any = await paymentApi.status(orderNo)
        if (res.data?.paid) await applyPaid(res.data)
      } catch {  }
    }, POLL_INTERVAL)
  }, [orderNo, applyPaid])

  useEffect(() => {
    const probe = () => {
      if (document.visibilityState !== 'visible') return
      if (paidRef.current) return
      if (Date.now() - lastCheckRef.current < RECHECK_THROTTLE) return
      checkPayment()
    }
    document.addEventListener('visibilitychange', probe)
    window.addEventListener('focus', probe)
    window.addEventListener('pageshow', probe)
    return () => {
      document.removeEventListener('visibilitychange', probe)
      window.removeEventListener('focus', probe)
      window.removeEventListener('pageshow', probe)
    }
  }, [checkPayment])

  useEffect(() => () => window.clearInterval(timerRef.current), [])

  useEffect(() => {
    if (!paid && pollCount >= POLL_MAX) {
      window.clearInterval(timerRef.current)
      toast('暂未查询到支付结果。若已付款请稍后刷新，未付款可重新发起支付', 'warning')
    }
  }, [pollCount, paid, toast])

  const handlePay = async () => {
    if (!order) return
    setPaying(true)
    try {
      const res: any = await paymentApi.create({ orderNo: order.orderNo, payType })
      const { payUrl, realPay, qrCode } = res.data

      if (qrCode) {
        setQrHtml(await qrSvg(qrCode, { size: 240 }))
        startPolling()
        toast('请用微信扫描二维码完成支付', 'info')
      } else if (realPay) {
        startPolling()
        window.location.href = payUrl
      } else {
        if (!payUrl) {
          toast('未获取到收银台地址，请稍后重试；若持续失败请联系管理员检查支付配置', 'error')
          return
        }
        startPolling()
        const opened = openCashier(payUrl)
        toast(opened ? '已打开模拟收银台，请在弹出窗口完成支付' : '已进入模拟收银台，请完成支付', 'info')
      }
    } catch (e: any) {
      toast(e?.message || '发起支付失败', 'error')
    } finally {
      setPaying(false)
    }
  }

  const handleCancelOrder = async () => {
    if (!order) return
    const ok = await confirm({
      title: '取消订单',
      message: `确定取消订单 ${order.orderNo} 吗？取消后车辆将立即释放给其他顾客，如需租车可重新下单。`,
      type: 'question',
      confirmText: '取消订单',
      cancelText: '再想想',
    })
    if (!ok) return
    try {
      const res: any = await orderApi.cancelPending(order.orderId)
      toast(res?.message || '订单已取消，车辆已释放', 'success')
      navigate('/my-orders')
    } catch (e: any) { toast(e?.message || '取消失败', 'error') }
  }

  const handleCancel = () => {
    if (!paid) {
      toast('订单仍为待支付，可在「我的订单」中继续支付或取消；超时未支付将自动释放车辆', 'warning')
    }
    navigate('/my-orders')
  }

  if (loading) return <div className="loading-line"><Icon name="refresh" size={18} />正在加载订单…</div>
  if (!order) return null

  return (
    <div>
      <div className="card">
        <div className="card-title"><Icon name="settlements" size={18} chip />订单支付</div>

        {}
        <div className="pay-order">
          <div className="pay-order-row"><span>订单号</span><strong>{order.orderNo}</strong></div>
          <div className="pay-order-row"><span>车辆</span><strong>{order.vehicleNo}</strong></div>
          <div className="pay-order-row"><span>租期</span><strong>{fmtDT(order.leaseStart)} 起</strong></div>
          <div className="pay-order-row"><span>状态</span>
            <strong className={paid ? 'pay-ok' : 'pay-pending'}>{paid ? '已支付' : '待支付'}</strong>
          </div>
          <div className="pay-amount">
            <span>应付合计（含押金）</span>
            <strong>¥{Number(order.totalRent + order.deposit).toFixed(2)}</strong>
          </div>
        </div>

        {!paid && payRemain !== null && (
          <div className={`callout ${payRemain > 0 ? 'callout-warning' : 'callout-danger'}`} style={{ marginTop: 16 }}>
            <Icon name={payRemain > 0 ? 'clock' : 'warning'} size={18} chip />
            <div>
              {payRemain > 0 ? (
                <>
                  <strong>请在 {fmtRemain(payRemain)} 内完成支付</strong>
                  <p>超过 15 分钟未支付，订单将自动取消并释放车辆，届时需重新下单。</p>
                </>
              ) : (
                <>
                  <strong>支付时间已结束</strong>
                  <p>该订单即将被系统自动取消并释放车辆，请返回「我的订单」重新下单。</p>
                </>
              )}
            </div>
            {payRemain <= 0 && (
              <button className="btn-sm btn-sm-default" onClick={() => navigate('/my-orders')}>返回我的订单</button>
            )}
          </div>
        )}

        {paid ? (
          <div className="callout callout-info" style={{ marginTop: 16 }}>
            <Icon name="success" size={18} chip />
            <div>
              <strong>支付已完成</strong>
              <p>车辆已为您锁定，请到店出示订单号或小票取车。</p>
            </div>
            <button className="btn-sm btn-sm-primary" onClick={() => navigate('/my-orders')}>查看我的订单</button>
          </div>
        ) : (
          <>
            {}
            <div className="pay-methods">
              {Object.entries(PAY_CHANNEL_META).map(([name, meta]) => {
                const channel = channelStatus[name]
                return (
                <div
                  key={name}
                  className={`pay-method ${payType === name ? 'active' : ''}`}
                  onClick={() => { setPayType(name); setQrHtml('') }}
                >
                  <span className="pay-method-icon" style={{ background: meta.tint }}>
                    <PayBrandIcon brand={meta.brand} icon={meta.icon} color={meta.color} size={24} />
                  </span>
                  <div className="pay-method-text">
                    <strong>{name}
                      {channel && (
                        <span className={`status-tag ${channel.real ? 'status-success' : 'status-warning'}`} style={{ marginLeft: 8 }}>
                          {channel.status}
                        </span>
                      )}
                    </strong>
                    <small>{channel?.detail || meta.desc}</small>
                  </div>
                  <span className={`pay-radio ${payType === name ? 'on' : ''}`} />
                </div>
              )})}
            </div>

            {qrHtml && (
              <div className="pay-qr">
                <div className="pay-qr-code" dangerouslySetInnerHTML={{ __html: qrHtml }} />
                <div className="pay-qr-tip">
                  <strong>请用微信「扫一扫」完成付款</strong>
                  <p>付款后本页会自动更新为已支付，无需手动刷新；二维码有效期与订单待支付时限一致。</p>
                </div>
              </div>
            )}

            <div className="form-actions" style={{ marginTop: 16 }}>
              <button className="btn-sm btn-sm-primary" onClick={handlePay} disabled={paying || (payRemain !== null && payRemain <= 0)}>
                {paying ? '正在发起支付…' : `支付 ¥${Number(order.totalRent + order.deposit).toFixed(2)}`}
              </button>
              <button className="btn-sm btn-sm-default" onClick={handleCancelOrder}>取消订单</button>
              <button className="btn-sm btn-sm-default" onClick={handleCancel}>稍后支付</button>
            </div>
            <p className="field-hint">
              支付成功后订单生效；付款后状态未更新可刷新「我的订单」。
            </p>
          </>
        )}
      </div>

      {receipt !== null && (
        <ReceiptModal
          title="租赁订单小票"
          content={receipt}
          onClose={() => setReceipt(null)}
          hint="请妥善保管小票，还车时凭此办理押金退还。"
        />
      )}
    </div>
  )
}
