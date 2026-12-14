import { useCallback, useEffect, useRef, useState } from 'react'
import { useSearchParams, useNavigate } from 'react-router-dom'
import { paymentApi, memberApi } from '@/api'
import { setAuth } from '@/hooks/useAuth'
import Icon from '@/components/Icon'
import PayBrandIcon from '@/components/PayBrandIcon'
import type { IconName } from '@/components/Icon'
import { DEFAULT_PAY_TYPE, payChannelMeta, tradeNoLabel, resultTip } from '../utils/payChannels'

type PayState = 'checking' | 'paid' | 'pending' | 'failed'

const STATE_META: Record<PayState, { icon: IconName; color: string; bg: string; title: string }> = {
  checking: { icon: 'refresh',  color: 'var(--info)',    bg: 'var(--info-bg)',    title: '正在确认支付结果' },
  paid:     { icon: 'success',  color: 'var(--success)', bg: 'var(--success-bg)', title: '支付成功' },
  pending:  { icon: 'clock',    color: 'var(--warning)', bg: 'var(--warning-bg)', title: '支付结果确认中' },
  failed:   { icon: 'warning',  color: 'var(--danger)',  bg: 'var(--danger-bg)',  title: '支付未完成' },
}

const MAX_POLL = 10

export default function PayResult() {
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const orderNo = params.get('out_trade_no') || params.get('orderNo') || ''
  const tradeNo = params.get('trade_no') || ''
  const totalAmount = params.get('total_amount') || ''
  const payType = params.get('payType') || DEFAULT_PAY_TYPE
  const ch = payChannelMeta(payType)

  const [status, setStatus] = useState<PayState>('checking')
  const [orderInfo, setOrderInfo] = useState<any>(null)
  const [pollCount, setPollCount] = useState(0)
  const [amount, setAmount] = useState(totalAmount)

  const paidRef = useRef(false)
  const pollRef = useRef(0)

  const applyStatus = useCallback(async () => {
    if (paidRef.current) return
    try {
      const res: any = await paymentApi.status(orderNo)
      const d = res.data || {}
      const s = d.orderStatus
      setOrderInfo(d)
      if (d.amount) setAmount((prev) => prev || String(d.amount))
      if (s === '已支付' || s === '租赁中' || s === '已完结') {
        paidRef.current = true
        setStatus('paid')
        if (orderNo.startsWith('HY')) {
          try {
            const center: any = await memberApi.center()
            const raw = localStorage.getItem('user')
            if (raw && center.data?.memberLevel) {
              const u = JSON.parse(raw)
              if (u.memberLevel !== center.data.memberLevel) {
                setAuth({ ...u, memberLevel: center.data.memberLevel })
              }
            }
          } catch {  }
        }
      } else if (s === '已取消') {
        setStatus('failed')
      } else {
        setStatus('pending')
      }
    } catch {
      setStatus('pending')
    }
  }, [orderNo])

  useEffect(() => {
    if (!orderNo) {
      setStatus('failed')
      return
    }
    paidRef.current = false
    pollRef.current = 0
    setStatus('checking')
    setPollCount(0)
    applyStatus()
    const timer = setInterval(() => {
      if (paidRef.current || pollRef.current >= MAX_POLL) { clearInterval(timer); return }
      pollRef.current += 1
      setPollCount(pollRef.current)
      applyStatus()
    }, 3000)
    return () => clearInterval(timer)
  }, [orderNo, applyStatus])

  useEffect(() => {
    const probe = () => {
      if (document.visibilityState !== 'visible' || paidRef.current) return
      applyStatus()
    }
    document.addEventListener('visibilitychange', probe)
    window.addEventListener('pageshow', probe)
    window.addEventListener('focus', probe)
    return () => {
      document.removeEventListener('visibilitychange', probe)
      window.removeEventListener('pageshow', probe)
      window.removeEventListener('focus', probe)
    }
  }, [applyStatus])

  const meta = { ...STATE_META[status] }
  if (status === 'failed' && !orderNo) meta.title = '未获取到订单号'

  const pollStopped = status === 'pending' && pollCount >= MAX_POLL

  const bizType = orderInfo?.bizType
    || (orderNo.startsWith('HY') ? 'member' : orderNo.startsWith('SP-') ? 'supplement' : 'order')
  const isMemberPay = bizType === 'member'
  const isSupplement = bizType === 'supplement'
  const supplementPayId = orderInfo?.payId ? String(orderInfo.payId) : ''
  const subjectLabel = isMemberPay ? '会员购买' : isSupplement ? '补缴单' : '订单'
  const noLabel = isMemberPay ? '交易编号' : isSupplement ? '补缴单号' : '订单编号'

  return (
    <div className="pay-result-wrap">
      <div className="pay-result">
        <div className="pay-result-head">
          <span className="pay-result-logo" style={{ background: ch.color }}>
            <PayBrandIcon brand={ch.brand} icon={ch.icon} mono size={25} />
          </span>
          <div>
            <strong>支付结果</strong>
            <small>{payType === '支付宝' ? '支付宝同步回跳' : `${payType}支付回跳`} · 以实际支付状态为准</small>
          </div>
          {orderNo && <span className={`pay-result-state-chip is-${status}`}>{meta.title}</span>}
        </div>

        {}
        <div className="pay-result-hero">
          <span className="pay-result-hero-icon" style={{ background: meta.bg }}>
            <Icon name={meta.icon} size={30} color={meta.color} className={status === 'checking' ? 'spin' : undefined} />
          </span>
          <h3>{meta.title}</h3>
          <p className="pay-result-hero-sub">
            {status === 'checking' && `正在向系统核对${subjectLabel}状态，请稍候…`}
            {status === 'paid' && (isMemberPay
              ? `会员购买 ${orderNo} 已完成支付，等级已生效`
              : `${subjectLabel} ${orderNo} 已完成支付`)}
            {status === 'pending' && (pollStopped
              ? (isMemberPay
                ? '长时间未确认到结果，可返回会员中心查看'
                : isSupplement
                  ? '长时间未确认到结果，可前往「我的订单 → 待补缴」查看'
                  : '长时间未确认到结果，可前往「我的订单」查看，或返回支付页重新发起')
              : `若您已在${payType}完成付款，系统正在确认回调，页面会自动刷新`)}
            {status === 'failed' && (orderNo ? `${subjectLabel}未完成支付` : '支付回跳未携带交易号，无法确认支付结果')}
          </p>
          {}
          {status === 'pending' && !pollStopped && (
            <div className="pay-result-polling">
              <span className="pay-result-polling-dot" />
              第 {Math.min(pollCount + 1, MAX_POLL)} / {MAX_POLL} 次确认中
            </div>
          )}
        </div>

        {}
        {status === 'paid' && amount && <div className="pay-result-amount">¥{amount}</div>}

        <div className="pay-result-detail">
          <div className="pay-result-row"><span>{noLabel}</span><strong>{orderNo || '—'}</strong></div>
          {(tradeNo || orderInfo?.transactionNo) && (
            <div className="pay-result-row"><span>{tradeNoLabel(payType)}</span><strong>{tradeNo || orderInfo.transactionNo}</strong></div>
          )}
          {amount && <div className="pay-result-row"><span>支付金额</span><strong>¥{amount}</strong></div>}
          {orderInfo?.orderStatus && (
            <div className="pay-result-row"><span>{isMemberPay ? '购买状态' : isSupplement ? '补缴状态' : '订单状态'}</span><strong>{orderInfo.orderStatus}</strong></div>
          )}
        </div>

        <div className="pay-result-actions">
          {status !== 'checking' && (
            <button className="pay-result-btn" onClick={() => navigate(isMemberPay ? '/membership' : '/my-orders')}>
              {isMemberPay ? '返回会员中心' : '查看我的订单'}
            </button>
          )}
          {status === 'paid' && !isMemberPay && !isSupplement && (
            <button className="pay-result-btn is-ghost" onClick={() => navigate('/rent')}>继续租车</button>
          )}
          {}
          {isSupplement && status !== 'paid' && supplementPayId && (
            <button className="pay-result-btn is-ghost" onClick={() => navigate(`/supplement-pay/${supplementPayId}`)}>
              返回补缴单
            </button>
          )}
          {(status === 'pending' || status === 'failed') && !isMemberPay && !isSupplement && orderNo && (
            <button className="pay-result-btn is-ghost" onClick={() => navigate(`/pay/${encodeURIComponent(orderNo)}`)}>
              {status === 'pending' ? '返回支付页' : '重新支付'}
            </button>
          )}
        </div>

        <p className="pay-result-tip">{resultTip(payType)}</p>
      </div>
    </div>
  )
}
