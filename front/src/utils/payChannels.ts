import type { IconName } from '@/components/Icon'
import type { PayBrand } from '@/components/PayBrandIcon'
import { paymentApi } from '@/api'

export interface PublicPayChannel {
  key: string
  name: string
  real: boolean
  status: string
  detail: string
}

export async function fetchPublicPayChannels(): Promise<Record<string, PublicPayChannel>> {
  try {
    const res: any = await paymentApi.publicChannels()
    const items: PublicPayChannel[] = res?.data?.items || []
    return Object.fromEntries(items.map(item => [item.name, item]))
  } catch {
    return {}
  }
}

export interface PayChannelMeta {
  brand?: PayBrand
  icon: IconName
  color: string
  tint: string
  desc: string
}

export const PAY_CHANNEL_META: Record<string, PayChannelMeta> = {
  支付宝: {
    brand: 'alipay',
    icon: 'settlements',
    color: '#1677FF',
    tint: '#EAF3FF',
    desc: '跳转支付宝沙箱收银台（真实对接）',
  },
  微信: {
    brand: 'wechat',
    icon: 'qrcode',
    color: '#07C160',
    tint: '#E7F8EF',
    desc: '微信支付（扫码或 H5，按支付配置下发；凭证齐全后走正式通道）',
  },
  银行卡: {
    brand: 'unionpay',
    icon: 'print',
    color: '#E21836',
    tint: '#FFF0F2',
    desc: '储蓄卡 / 信用卡（配置网关凭证后走正式通道）',
  },
}

export const PAY_CHANNELS = Object.keys(PAY_CHANNEL_META)

export const DEFAULT_PAY_TYPE = '支付宝'

export function payChannelMeta(payType?: string | null) {
  return PAY_CHANNEL_META[payType || ''] || PAY_CHANNEL_META[DEFAULT_PAY_TYPE]
}

export function tradeNoLabel(payType?: string | null) {
  return payType === '支付宝' ? '支付宝交易号' : '交易流水号'
}

export function resultTip(payType?: string | null) {
  return payType === '支付宝'
    ? '本页为支付宝同步回跳页，仅作结果确认：入账以异步回调验签与主动查单为准，页面状态即订单真实状态。'
    : payType === '银行卡'
      ? '本页为银行卡支付回跳页，仅作结果确认：入账以收银网关回调验签与主动查单为准，页面状态即订单真实状态。'
      : `本页为${payType}支付回跳页，仅作结果确认：入账以渠道回调验签与主动查单为准，页面状态即订单真实状态。`
}
