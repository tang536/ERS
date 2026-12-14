import { useEffect, useState } from 'react'
import { orderApi, renewalApi, opsApi } from '@/api'
import type { Order } from '@/types'
import Icon from '@/components/Icon'
import InvoiceModal from './InvoiceModal'
import { fmtDT } from '@/utils/datetime'
import { DamagePanel } from './OpsExtAssets'
interface RenewalRecord {
  renewalId: number
  orderId: number
  renewalDays: number
  renewalFee: number
  oldEndTime: string
  newEndTime: string
  renewalTime: string
}

interface OrderDetailModalProps {
  order: Order
  onClose: () => void
  onPrint?: (orderId: number) => void
}

interface TimelineEvent {
  kind: string
  title: string
  detail?: string | null
  time?: string | null
  amount?: number | null
}

export default function OrderDetailModal({ order, onClose, onPrint }: OrderDetailModalProps) {
  const [renewals, setRenewals] = useState<RenewalRecord[]>([])
  const [timeline, setTimeline] = useState<TimelineEvent[]>([])
  const [loading, setLoading] = useState(true)
  const [contracts, setContracts] = useState<any[]>([])
  const [verifying, setVerifying] = useState<number | null>(null)
  const [verifyError, setVerifyError] = useState('')
  const [invoiceOpen, setInvoiceOpen] = useState(false)

  useEffect(() => {
    let alive = true
    setLoading(true)
    const jobs = [
      renewalApi.list(order.orderId)
        .then((res: any) => { if (alive) setRenewals(Array.isArray(res?.data) ? res.data : []) })
        .catch(() => { if (alive) setRenewals([]) }),
      orderApi.timeline(order.orderId)
        .then((res: any) => { if (alive) setTimeline(Array.isArray(res?.data?.events) ? res.data.events : []) })
        .catch(() => { if (alive) setTimeline([]) }),
      opsApi.contracts(order.orderNo)
        .then((res: any) => { if (alive) setContracts(Array.isArray(res?.data) ? res.data : []) })
        .catch(() => { if (alive) setContracts([]) }),
    ]
    Promise.allSettled(jobs).finally(() => { if (alive) setLoading(false) })
    return () => {
      alive = false
    }
  }, [order.orderId])

  const renewalTotal = renewals.reduce((s, r) => s + Number(r.renewalFee || 0), 0)
  const renewalDays = renewals.reduce((s, r) => s + Number(r.renewalDays || 0), 0)

  const verifyContract = async (contractId: number) => {
    setVerifying(contractId)
    setVerifyError('')
    try {
      const res: any = await opsApi.verifyContract(contractId)
      const valid = !!res?.data?.valid
      setContracts(prev => prev.map(c => c.contractId === contractId ? { ...c, hashValid: valid } : c))
    } catch (e: any) {
      setVerifyError(e?.message || '合同存证校验失败')
    } finally {
      setVerifying(null)
    }
  }

  const statusTone =
    order.orderStatus === '已完结' || order.orderStatus === '已完成'
      ? 'status-success'
      : order.orderStatus === '已取消'
        ? 'status-default'
        : order.orderStatus === '待支付'
          ? 'status-warning'
          : 'status-primary'

  return (
    <>
    <div className="modal-overlay" onClick={onClose}>
      <div className="modal" onClick={e => e.stopPropagation()}>
        <div className="modal-header">
          <h3>
            <Icon name="orders" size={16} /> 订单详情
          </h3>
          <button className="close-btn" onClick={onClose} aria-label="关闭">
            <Icon name="close" size={15} />
          </button>
        </div>

        <div className="modal-body">
          <div className="qr-result-head">
            <div>
              <div className="qr-result-title">{order.orderNo}</div>
              <div className="qr-result-sub">
                {order.customerName || '—'}
                {order.vehicleNo ? ` · ${order.vehicleNo}${order.vehicleBrand ? `（${order.vehicleBrand}）` : ''}` : ''}
              </div>
            </div>
            <span className={`status-tag ${statusTone}`}>{order.orderStatus}</span>
          </div>

          <div className="qr-facts">
            <div>
              <span>起租时间</span>
              <b>{fmtDT(order.leaseStart)}</b>
            </div>
            <div>
              <span>到期时间</span>
              <b>
                {fmtDT(order.leaseEnd)}
                {order.isOverdue ? <span className="text-danger"> 已逾期</span> : null}
              </b>
            </div>
            <div>
              <span>下单时间</span>
              <b>{fmtDT(order.createTime)}</b>
            </div>
            <div>
              <span>支付方式</span>
              <b>{order.payType || '—'}</b>
            </div>
            <div>
              <span>预估租金</span>
              <b>¥{order.totalRent}</b>
            </div>
            <div>
              <span>实际租金</span>
              {}
              <b>{order.actualRent != null ? `¥${order.actualRent}` : '—'}</b>
            </div>
            <div>
              <span>计价快照</span>
              {}
              <b>
                {order.dailyRent != null
                  ? `¥${Number(order.dailyRent).toFixed(2)}/天${Number(order.priceFactor || 1) !== 1 ? ` × ${Number(order.priceFactor).toFixed(2)}` : ''}`
                  : order.actualRent != null ? '历史订单（未记录快照）' : '历史订单（按现价）'}
              </b>
            </div>
            <div>
              <span>押金</span>
              <b>¥{order.deposit}</b>
            </div>
            <div>
              <span>提前还车</span>
              <b>{order.earlyReturnStatus || '未申请'}</b>
            </div>
          </div>

          <div className="qr-orders-title">订单时间线（{timeline.length}）</div>
          {loading ? (
            <div className="loading-line"><Icon name="refresh" size={16} />正在读取时间线…</div>
          ) : timeline.length === 0 ? (
            <div className="field-hint">该订单暂无时间线记录</div>
          ) : (
            <div className="timeline">
              {timeline.map((event, index) => (
                <div className="timeline-item" key={`${event.kind}-${index}`}>
                  <span className={`timeline-dot ${event.kind === 'cancelled' ? 'is-danger' : ''}`} />
                  <div className="timeline-body">
                    <div className="timeline-head">
                      <strong>{event.title}</strong>
                      <span className="cell-time">{event.time ? fmtDT(event.time) : '时间未记录'}</span>
                    </div>
                    {event.detail && <div className="field-hint">{event.detail}</div>}
                    {event.amount != null && (
                      <div className={event.amount < 0 ? 'text-success' : 'text-danger'}>
                        {event.amount < 0 ? '退回' : '收取'} ¥{Math.abs(event.amount).toFixed(2)}
                      </div>
                    )}
                  </div>
                </div>
              ))}
            </div>
          )}

          <div className="qr-orders-title">
            续租记录（{renewals.length}）
            {renewals.length > 0 && (
              <span className="field-hint" style={{ marginLeft: 8, fontWeight: 400 }}>
                共 {renewalDays} 天 · 续租费 ¥{renewalTotal.toFixed(2)}
              </span>
            )}
          </div>

          {loading ? (
            <div className="loading-line">
              <Icon name="refresh" size={16} />
              正在读取续租记录…
            </div>
          ) : renewals.length === 0 ? (
            <div className="field-hint">该订单暂无续租记录</div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>续租时间</th>
                    <th className="num">续租天数</th>
                    <th className="num">续租费</th>
                    <th>原到期</th>
                    <th>新到期</th>
                  </tr>
                </thead>
                <tbody>
                  {renewals.map(r => (
                    <tr key={r.renewalId}>
                      <td className="cell-time">{fmtDT(r.renewalTime)}</td>
                      <td className="num">{r.renewalDays} 天</td>
                      <td className="num">¥{Number(r.renewalFee || 0).toFixed(2)}</td>
                      <td className="cell-time">{fmtDT(r.oldEndTime)}</td>
                      <td className="cell-time">{fmtDT(r.newEndTime)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          {contracts.length > 0 && (
            <>
              <div className="qr-orders-title">合同存证（{contracts.length}）</div>
              <div className="contract-evidence">
                {contracts.map(c => (
                  <div className="contract-row" key={c.contractId}>
                    <div>
                      <strong>{c.contractNo}</strong>
                      <div className="field-hint">
                        版本 {c.version || '—'} · 签署 {c.signTime ? fmtDT(c.signTime) : '未记录'}
                        {c.contentLength ? ` · 正文 ${c.contentLength} 字` : ''}
                      </div>
                      {c.contentHash && <div className="hash-text">SHA-256 {c.contentHash}</div>}
                    </div>
                    <div className="contract-row-side">
                      {c.hashValid
                        ? <span className="badge badge-success">哈希一致</span>
                        : <span className="badge badge-muted">未校验</span>}
                      {c.signatureUrl && <a href={c.signatureUrl} target="_blank" rel="noreferrer">查看签名</a>}
                      <button className="btn-sm btn-sm-default" onClick={() => verifyContract(c.contractId)} disabled={verifying === c.contractId}>
                        {verifying === c.contractId ? '校验中…' : '校验'}
                      </button>
                    </div>
                  </div>
                ))}
                {verifyError && <div className="field-error">{verifyError}</div>}
              </div>
            </>
          )}
          <DamagePanel orderId={order.orderId} />
        </div>

        <div className="modal-footer">
          <button className="btn-sm btn-sm-default" onClick={() => setInvoiceOpen(true)}>
            申请发票
          </button>
          {onPrint && (
            <button
              className="btn-sm btn-sm-primary"
              onClick={() => {
                onClose()
                onPrint(order.orderId)
              }}
            >
              <Icon name="print" size={14} color="#fff" />
              打印小票
            </button>
          )}
        </div>
      </div>
    </div>
    {invoiceOpen && <InvoiceModal order={order} onClose={() => setInvoiceOpen(false)} />}
    </>
  )
}
