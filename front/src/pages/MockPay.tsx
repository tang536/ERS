import { useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import Icon from '@/components/Icon'
import PayBrandIcon from '@/components/PayBrandIcon'
import { payChannelMeta } from '../utils/payChannels'

const NOTIFY_TIMEOUT_MS = 15_000

export default function MockPay() {
  const [params] = useSearchParams()
  const orderNo = params.get('orderNo') || ''
  const amount = params.get('amount') || '0.00'
  const subject = params.get('subject') || '电动车租赁订单'
  const payType = params.get('payType') || '支付宝'
  const token = params.get('token') || ''
  const ch = payChannelMeta(payType)

  const [processing, setProcessing] = useState(false)
  const [error, setError] = useState('')
  const locked = useRef(false)

  const handleConfirm = async () => {
    if (locked.current || processing) return
    locked.current = true
    setProcessing(true)
    setError('')

    const timer = new AbortController()
    const timeoutId = setTimeout(() => timer.abort(), NOTIFY_TIMEOUT_MS)

    try {
      const base = (import.meta as any).env?.VITE_API_BASE || '/api'
      const body = new URLSearchParams({
        out_trade_no: orderNo,
        trade_status: 'TRADE_SUCCESS',
        trade_no: 'MOCK' + Date.now(),
        total_amount: amount,
        trade_type: 'MOCK',
        _mock_pay_type: payType,
        mock_token: token,
      })
      const resp = await fetch(`${base}/payment/mock/notify`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
        body: body.toString(),
        signal: timer.signal,
      })

      const json = await resp.json().catch(() => null)
      const accepted = json?.data?.accepted === true || (json?.success === true && json?.data?.accepted !== false)
      const msg: string = json?.data?.message || json?.message || ''

      if (accepted) {
        const q = new URLSearchParams({ orderNo, payType })
        if (amount) q.set('total_amount', amount)
        window.location.replace(`/pay-result?${q.toString()}`)
        return
      }
      setError(msg || '支付通知未成功受理，请重试')
    } catch (e: any) {
      setError(e?.name === 'AbortError' ? '支付通知响应超时，请检查网络或稍后重试' : '网络异常，支付通知发送失败')
    } finally {
      clearTimeout(timeoutId)
      setProcessing(false)
      locked.current = false
    }
  }

  return (
    <div className="mock-pay-wrap">
      <div className="mock-pay">
        <div className="mock-pay-head">
          {}
          <span className="mock-pay-logo" style={{ background: ch.color }}>
            <PayBrandIcon brand={ch.brand} icon={ch.icon} mono size={26} />
          </span>
          <div>
            <strong>模拟收银台</strong>
            <small>课设演示环境 · 非真实扣款</small>
          </div>
        </div>

        <div className="mock-pay-amount">¥{amount}</div>
        <div className="mock-pay-subject">{subject}</div>
        <div className="mock-pay-row"><span>订单号</span><strong>{orderNo}</strong></div>
        <div className="mock-pay-row"><span>支付方式</span><strong>{payType}</strong></div>

        {error && <div className="mock-pay-error"><Icon name="warning" size={15} />{error}</div>}

        <button className="mock-pay-btn" style={{ background: ch.color }} onClick={handleConfirm} disabled={processing}>
          {processing ? '处理中…' : '确认支付'}
        </button>
        <p className="mock-pay-tip">
          模拟环境点击即视为付款成功，系统将按与真实支付一致的流程把订单置为「已支付」，
          随后跳转到支付结果页。
        </p>
      </div>
    </div>
  )
}
