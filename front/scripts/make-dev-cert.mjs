#!/usr/bin/env node
import { execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { networkInterfaces, hostname } from 'node:os'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const CERT_DIR = path.resolve(__dirname, '..', 'certs')
const CA_KEY = path.join(CERT_DIR, 'ca.key')
const CA_CRT = path.join(CERT_DIR, 'ca.crt')
const SRV_KEY = path.join(CERT_DIR, 'dev.key')
const SRV_CRT = path.join(CERT_DIR, 'dev.crt')
const SRV_CSR = path.join(CERT_DIR, 'dev.csr')
const EXT_FILE = path.join(CERT_DIR, 'dev.ext')

const force = process.argv.includes('--force')

function resolveOpenssl() {
  const candidates = [
    'openssl',
    'C:\\Program Files\\Git\\usr\\bin\\openssl.exe',
    'C:\\Program Files\\Git\\bin\\openssl.exe',
    'C:\\Program Files (x86)\\Git\\usr\\bin\\openssl.exe'
  ]
  for (const exe of candidates) {
    try {
      execFileSync(exe, ['version'], { stdio: 'pipe' })
      return exe
    } catch {
    }
  }
  return null
}

function lanAddresses() {
  const out = []
  for (const list of Object.values(networkInterfaces())) {
    for (const nic of list ?? []) {
      if (nic.family === 'IPv4' && !nic.internal) out.push(nic.address)
    }
  }
  return [...new Set(out)]
}

function main() {
  const openssl = resolveOpenssl()
  if (!openssl) {
    console.error('[FAIL] 找不到 openssl。请安装 Git for Windows（自带 openssl）后重试。')
    process.exit(1)
  }
  if (!force && existsSync(SRV_CRT) && existsSync(SRV_KEY)) {
    console.log('[SKIP] 证书已存在，跳过生成（换网络导致 IP 变化时用 --force 重签）')
    console.log(`       ${SRV_CRT}`)
    return
  }

  mkdirSync(CERT_DIR, { recursive: true })

  const ips = lanAddresses()
  const lanIp = ips[0] ?? '127.0.0.1'
  const san = [
    'DNS:localhost',
    `DNS:${hostname().toLowerCase()}`,
    'IP:127.0.0.1',
    'IP:::1',
    ...ips.map(ip => `IP:${ip}`)
  ].join(',')

  if (force || !existsSync(CA_CRT) || !existsSync(CA_KEY)) {
    execFileSync(openssl, [
      'req', '-x509', '-nodes', '-newkey', 'rsa:2048', '-days', '3650',
      '-keyout', CA_KEY, '-out', CA_CRT,
      '-subj', '/C=CN/O=ERental Local Dev/CN=ERental Local Dev CA',
      '-addext', 'basicConstraints=critical,CA:TRUE,pathlen:0',
      '-addext', 'keyUsage=critical,keyCertSign,cRLSign'
    ], { stdio: 'pipe' })
    console.log('[OK] 根 CA 已生成：certs/ca.crt')
  }

  execFileSync(openssl, [
    'req', '-newkey', 'rsa:2048', '-nodes',
    '-keyout', SRV_KEY, '-out', SRV_CSR,
    '-subj', `/C=CN/O=ERental Local Dev/CN=${lanIp}`
  ], { stdio: 'pipe' })

  writeFileSync(EXT_FILE, [
    'basicConstraints=CA:FALSE',
    'keyUsage=critical,digitalSignature,keyEncipherment',
    'extendedKeyUsage=serverAuth',
    `subjectAltName=${san}`,
    ''
  ].join('\n'), 'utf8')

  execFileSync(openssl, [
    'x509', '-req', '-in', SRV_CSR,
    '-CA', CA_CRT, '-CAkey', CA_KEY, '-CAcreateserial',
    '-out', SRV_CRT, '-days', '825', '-sha256', '-extfile', EXT_FILE
  ], { stdio: 'pipe' })

  if (existsSync(SRV_CSR)) rmSync(SRV_CSR)

  const text = execFileSync(openssl, ['x509', '-in', SRV_CRT, '-noout', '-text'], { encoding: 'utf8' })
  const sanLine = /X509v3 Subject Alternative Name:\s*\n\s*(.+)/.exec(text)?.[1]?.trim() ?? '（未找到）'

  console.log('[OK] 服务器证书已生成：certs/dev.crt')
  console.log(`[OK] 覆盖地址：${sanLine}`)
  console.log('')
  console.log('手机首次访问会提示「不安全」，两种处理：')
  console.log('  · 一次性：点「高级 → 继续前往」')
  console.log(`  · 永久：把 certs/ca.crt 传到手机安装为受信任证书`)
  console.log('')
  console.log(`局域网访问地址：https://${lanIp}:5173`)
}

main()
