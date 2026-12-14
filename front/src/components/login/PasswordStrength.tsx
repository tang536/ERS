export default function PasswordStrength({ password }: { password: string }) {
  const hasLength = password.length >= 8
  const hasLetter = /[A-Za-z]/.test(password)
  const hasDigit = /\d/.test(password)
  const hasMixedCase = /[a-z]/.test(password) && /[A-Z]/.test(password)
  const hasSymbol = /[^A-Za-z0-9]/.test(password)

  const score = (hasLength ? 1 : 0) + (hasLetter ? 1 : 0) + (hasDigit ? 1 : 0)
    + (hasMixedCase ? 1 : 0) + (hasSymbol ? 1 : 0)
  const level = score <= 2 ? 0 : score <= 4 ? 1 : 2
  const label = ['弱', '中', '强'][level]
  const tone = ['weak', 'medium', 'strong'][level]

  return (
    <div className={`pwd-strength is-${tone}`}>
      <div className="pwd-strength-head">
        <span>密码强度</span>
        <strong>{password ? label : '—'}</strong>
      </div>
      <div className="pwd-bars" aria-hidden="true">
        {[0, 1, 2].map(i => (
          <span key={i} className={i <= level && password ? `bar ${tone}` : 'bar'} />
        ))}
      </div>
      <ul className="pwd-rules">
        <li className={hasLength ? 'ok' : ''}>至少 8 位</li>
        <li className={hasLetter ? 'ok' : ''}>包含字母</li>
        <li className={hasDigit ? 'ok' : ''}>包含数字</li>
        <li className={hasMixedCase ? 'ok' : 'optional'}>大小写混合（加分）</li>
        <li className={hasSymbol ? 'ok' : 'optional'}>含符号（加分）</li>
      </ul>
    </div>
  )
}
