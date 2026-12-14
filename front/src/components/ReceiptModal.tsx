import { createPortal } from 'react-dom'
import { useUI } from './UIProvider'
import Icon from './Icon'

interface ReceiptModalProps {
  title: string
  content: string
  onClose: () => void
  hint?: string
}

export default function ReceiptModal({ title, content, onClose, hint }: ReceiptModalProps) {
  const { toast } = useUI()

  const handlePrint = () => {
    const prevTitle = document.title
    const orderNo = /订单号[：:]\s*([^\s，,]+)/.exec(content)?.[1]
    document.title = orderNo ? `${title} ${orderNo}` : title

    let timer = 0
    const restore = () => {
      document.title = prevTitle
      window.removeEventListener('afterprint', restore)
      window.clearTimeout(timer)
    }
    window.addEventListener('afterprint', restore)
    timer = window.setTimeout(restore, 5000)

    try {
      window.print()
    } catch {
      restore()
      toast('当前环境不支持直接打印，请截图保存或使用浏览器打印功能', 'warning')
    }
  }

  return createPortal(
    <div className="modal-overlay receipt-overlay" onClick={onClose}>
      <div className="modal receipt-modal" onClick={e => e.stopPropagation()}>
        <div className="modal-header no-print">
          <span>{title}</span>
          <button className="close-btn" onClick={onClose}><Icon name="close" size={15} /></button>
        </div>
        <div className="modal-body">
          <pre className="receipt-sheet">{content}</pre>
          {hint && <div className="receipt-hint no-print"><Icon name="info" size={15} />{hint}</div>}
        </div>
        <div className="modal-footer no-print">
          <button className="btn-sm btn-sm-primary" onClick={handlePrint}>
            <Icon name="print" size={14} color="#fff" />打印小票
          </button>
        </div>
      </div>
    </div>,
    document.body
  )
}
