// 金额展示统一入口：缺失或非法值按 0 处理，固定两位小数。
export function money(v: unknown): string {
  const n = Number(v ?? 0)
  return `¥${Number.isFinite(n) ? n.toFixed(2) : '0.00'}`
}
