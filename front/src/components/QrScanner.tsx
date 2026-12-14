import { useCallback, useEffect, useRef, useState } from 'react'
import jsQR from 'jsqr'
import Icon from '@/components/Icon'

const DECODE_WIDTH = 720

interface QrScannerProps {
  onDetected: (text: string) => void
  onClose: () => void
}

function beep() {
  try {
    const Ctx = (window.AudioContext || (window as any).webkitAudioContext)
    if (!Ctx) return
    const ctx = new Ctx()
    const osc = ctx.createOscillator()
    const gain = ctx.createGain()
    osc.frequency.value = 880
    osc.type = 'sine'
    gain.gain.setValueAtTime(0.18, ctx.currentTime)
    gain.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + 0.09)
    osc.connect(gain).connect(ctx.destination)
    osc.start()
    osc.stop(ctx.currentTime + 0.09)
    osc.onended = () => ctx.close()
  } catch {  }
}

export default function QrScanner({ onDetected, onClose }: QrScannerProps) {
  const videoRef = useRef<HTMLVideoElement>(null)
  const streamRef = useRef<MediaStream | null>(null)
  const timerRef = useRef<number>(0)
  const detectorRef = useRef<BarcodeDetector | null>(null)
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const engineRef = useRef<'native' | 'jsqr'>('jsqr')
  const doneRef = useRef(false)

  const [phase, setPhase] = useState<'starting' | 'scanning' | 'error'>('starting')
  const [error, setError] = useState('')
  const [torchOn, setTorchOn] = useState(false)
  const [hasTorch, setHasTorch] = useState(false)
  const [nonce, setNonce] = useState(0)

  const stopStream = useCallback(() => {
    if (timerRef.current) clearInterval(timerRef.current)
    timerRef.current = 0
    streamRef.current?.getTracks().forEach(t => t.stop())
    streamRef.current = null
  }, [])

  const detectLoop = useCallback(() => {
    if (doneRef.current) return
    const video = videoRef.current
    if (!video || video.readyState < 2 || !video.videoWidth) return

    const hit = (text: string) => {
      if (doneRef.current || !text.trim()) return
      doneRef.current = true
      beep()
      navigator.vibrate?.(50)
      stopStream()
      onDetected(text.trim())
    }

    if (engineRef.current === 'native' && detectorRef.current) {
      detectorRef.current.detect(video).then(results => {
        const h = results.find(r => r.format === 'qr_code' || r.rawValue)
        if (h?.rawValue) hit(h.rawValue)
      }).catch(() => {  })
      return
    }

    const canvas = canvasRef.current
    const ctx = canvas?.getContext('2d', { willReadFrequently: true })
    if (!canvas || !ctx) return
    const vw = video.videoWidth
    const vh = video.videoHeight
    const scale = Math.min(1, DECODE_WIDTH / vw)
    const w = Math.max(1, Math.round(vw * scale))
    const h = Math.max(1, Math.round(vh * scale))
    if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h }
    try {
      ctx.drawImage(video, 0, 0, w, h)
      const frame = ctx.getImageData(0, 0, w, h)
      const res = jsQR(frame.data, w, h, { inversionAttempts: 'dontInvert' })
      if (res?.data) hit(res.data)
    } catch {  }
  }, [onDetected, stopStream])

  useEffect(() => {
    doneRef.current = false
    detectorRef.current = null
    engineRef.current = 'jsqr'
    if (!canvasRef.current) canvasRef.current = document.createElement('canvas')

    if (!window.isSecureContext || !navigator.mediaDevices?.getUserMedia) {
      setPhase('error')
      setError('当前页面不在安全上下文，无法调用摄像头。请通过电脑本机 localhost 访问，或将站点升级为 HTTPS 后再试（手机走 http://局域网IP 时浏览器会禁用摄像头）。')
      return
    }

    let cancelled = false
    setPhase('starting')
    setError('')
    navigator.mediaDevices.getUserMedia({
      audio: false,
      video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } },
    }).then(async stream => {
      if (cancelled) { stream.getTracks().forEach(t => t.stop()); return }
      streamRef.current = stream
      const video = videoRef.current
      if (video) {
        video.srcObject = stream
        try { await video.play() } catch {  }
      }
      const track = stream.getVideoTracks()[0]
      try {
        const caps: any = (track as any).getCapabilities?.()
        if (caps && 'torch' in caps) setHasTorch(true)
      } catch {  }
      if (cancelled) return
      try {
        const BD: any = (window as any).BarcodeDetector
        const fmts: string[] | undefined = BD?.getSupportedFormats ? await BD.getSupportedFormats() : undefined
        if (fmts?.includes('qr_code')) {
          detectorRef.current = new BD({ formats: ['qr_code'] })
          engineRef.current = 'native'
        }
      } catch {  }
      if (cancelled) return
      setPhase('scanning')
      timerRef.current = window.setInterval(detectLoop, 150)
    }).catch((err: any) => {
      if (cancelled) return
      const name = err?.name || ''
      if (name === 'NotAllowedError' || name === 'SecurityError') {
        setError('摄像头权限被拒绝。请点击浏览器地址栏右侧的摄像头图标，允许本站使用摄像头后重试。')
      } else if (name === 'NotFoundError' || name === 'DevicesNotFoundError' || name === 'OverconstrainedError') {
        setError('未检测到可用摄像头，请确认设备已连接摄像头。')
      } else if (name === 'NotReadableError' || name === 'TrackStartError') {
        setError('摄像头被其他程序占用，请关闭其他使用摄像头的软件后重试。')
      } else {
        setError(err?.message || '摄像头启动失败，请重试。')
      }
      setPhase('error')
    })

    return () => {
      cancelled = true
      detectorRef.current = null
    }
  }, [nonce, detectLoop])

  useEffect(() => stopStream, [stopStream])

  const toggleTorch = async () => {
    const track = streamRef.current?.getVideoTracks()[0]
    if (!track) return
    try {
      await track.applyConstraints({ advanced: [{ torch: !torchOn } as any] })
      setTorchOn(v => !v)
    } catch {  }
  }

  return (
    <div className="qr-scanner-overlay">
      <div className="qr-scanner-head">
        <span>扫描二维码</span>
        <button className="qr-scanner-close" onClick={onClose} aria-label="关闭扫描">
          <Icon name="close" size={16} />
        </button>
      </div>

      <div className="qr-scanner-stage">
        <video ref={videoRef} className="qr-scanner-video" playsInline muted autoPlay />
        <div className="qr-scanner-frame" aria-hidden>
          <i className="c c-tl" /><i className="c c-tr" /><i className="c c-bl" /><i className="c c-br" />
          {phase === 'scanning' && <span className="qr-scanner-laser" />}
        </div>
        {phase === 'starting' && <div className="qr-scanner-mask">摄像头启动中…</div>}
      </div>

      <div className="qr-scanner-foot">
        {phase === 'error' ? (
          <>
            <div className="qr-scanner-error"><Icon name="warning" size={14} /> {error}</div>
            <button className="btn-sm btn-sm-primary" onClick={() => setNonce(n => n + 1)}>重试</button>
          </>
        ) : (
          <>
            <div className="qr-scanner-tip">
              {phase === 'scanning' ? '将二维码放入取景框内，识别成功后自动查询' : '正在请求摄像头权限…'}
            </div>
            {hasTorch && (
              <button className={`btn-sm ${torchOn ? 'btn-sm-primary' : 'btn-sm-default'}`} onClick={toggleTorch}>
                <Icon name="info" size={13} /> {torchOn ? '关闭手电筒' : '打开手电筒'}
              </button>
            )}
          </>
        )}
      </div>
    </div>
  )
}
