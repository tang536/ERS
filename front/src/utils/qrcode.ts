import QRCode from 'qrcode'

export type QrLevel = 'L' | 'M' | 'Q' | 'H'

const DEFAULT_LEVEL: QrLevel = 'M'
const DEFAULT_MARGIN = 2

export interface QrOptions {
  size?: number
  margin?: number
  level?: QrLevel
}

export function qrSvg(text: string, opts: QrOptions = {}): Promise<string> {
  return QRCode.toString(text, {
    type: 'svg',
    errorCorrectionLevel: opts.level ?? DEFAULT_LEVEL,
    margin: opts.margin ?? DEFAULT_MARGIN,
    width: opts.size ?? 240,
    color: { dark: '#111827', light: '#ffffff' },
  })
}

export function qrDataUrl(text: string, opts: QrOptions = {}): Promise<string> {
  return QRCode.toDataURL(text, {
    errorCorrectionLevel: opts.level ?? DEFAULT_LEVEL,
    margin: opts.margin ?? DEFAULT_MARGIN,
    width: opts.size ?? 512,
    color: { dark: '#111827', light: '#ffffff' },
  })
}

export function downloadQrPng(dataUrl: string, filename: string) {
  const a = document.createElement('a')
  a.href = dataUrl
  a.download = filename
  document.body.appendChild(a)
  a.click()
  document.body.removeChild(a)
}

export function buildVehicleQrText(vehicleId: number, stored?: string | null): string {
  return stored && stored.trim() ? stored : `ERENTAL:VEHICLE:${vehicleId}`
}
