import { useEffect, useState } from 'react'
import { Navigate } from 'react-router-dom'
import { useAuth, homePathOf } from '@/hooks/useAuth'
import Landing from '../pages/Landing'
import Icon from './Icon'

export default function Login() {
  const { user } = useAuth()
  const [notice, setNotice] = useState('')
  useEffect(() => {
    const msg = sessionStorage.getItem('authNotice')
    if (msg) {
      setNotice(msg)
      sessionStorage.removeItem('authNotice')
    }
  }, [])

  if (user) return <Navigate to={homePathOf(user)} replace />
  return (
    <>
      {notice && (
        <div className="auth-notice" role="alert">
          <Icon name="info" size={16} />
          <span>{notice}</span>
          <button className="auth-notice-close" onClick={() => setNotice('')} aria-label="关闭提示">
            <Icon name="close" size={13} />
          </button>
        </div>
      )}
      <Landing />
    </>
  )
}
