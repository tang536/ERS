// 前端入口：挂载路由与 UIProvider；localhost 下不注册 Service Worker，免得缓存干扰热更新。
import React from 'react'
import ReactDOM from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import App from './App'
import { UIProvider } from '@/components/UIProvider'

import { installResponsiveTableLabels } from '@/utils/responsiveTables'
import '@/styles/index.css'
import '@/styles/theme.css'

installResponsiveTableLabels()

const canRegisterSw = window.location.protocol === 'https:'
  || !['localhost', '127.0.0.1'].includes(window.location.hostname)
if ('serviceWorker' in navigator && canRegisterSw) {
  window.addEventListener('load', () => {
    navigator.serviceWorker.register('/sw.js').catch(() => {  })
  })
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <BrowserRouter>
      <UIProvider>
        <App />
      </UIProvider>
    </BrowserRouter>
  </React.StrictMode>
)
