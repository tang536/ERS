import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))

function proxyErrorHandler(proxy: any) {
  proxy.on('error', (err: Error, _req: unknown, res: any) => {
    if (res && typeof res.writeHead === 'function' && !res.headersSent) {
      res.writeHead(503, { 'Content-Type': 'application/json; charset=utf-8' })
      res.end(JSON.stringify({ code: 503, success: false, message: '网络异常，请稍后再试' }))
    } else if (res && typeof res.end === 'function') {
      try { res.end() } catch {  }
    }
    console.error(`[vite proxy] 反向代理失败：${err.message}`)
  })
}

const CERT_DIR = path.resolve(__dirname, 'certs')
const CERT_FILE = path.join(CERT_DIR, 'dev.crt')
const KEY_FILE = path.join(CERT_DIR, 'dev.key')

function resolveHttps() {
  const wantsHttps = process.env.HTTPS === '1' || process.env.LAN_HOST === '1'
  if (!wantsHttps) return undefined
  if (!fs.existsSync(CERT_FILE) || !fs.existsSync(KEY_FILE)) {
    console.warn('[https] 未找到 certs/dev.crt，已退回 HTTP。运行 npm run cert 生成证书。')
    return undefined
  }
  return {
    key: fs.readFileSync(KEY_FILE),
    cert: fs.readFileSync(CERT_FILE)
  }
}

const https = resolveHttps()

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: { '@': path.resolve(__dirname, 'src') }
  },
  build: {
    chunkSizeWarningLimit: 600,
    rollupOptions: {
      output: {
        manualChunks: (id: string) => {
          const p = id.replace(/\\/g, '/')
          if (!p.includes('/node_modules/')) return
          if (p.includes('/node_modules/echarts/')
              || p.includes('/node_modules/zrender/')) {
            return 'vendor-echarts'
          }
        }
      }
    }
  },
  server: {
    host: process.env.LAN_HOST === '1' ? true : 'localhost',
    port: 5173,
    strictPort: true,
    https,
    proxy: {
      '/api': {
        target: 'http://127.0.0.1:5105',
        changeOrigin: true,
        configure: proxyErrorHandler
      },
      '/uploads': {
        target: 'http://127.0.0.1:5105',
        changeOrigin: true,
        configure: proxyErrorHandler
      }
    }
  }
})
