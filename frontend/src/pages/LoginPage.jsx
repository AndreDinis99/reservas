import { useState } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router-dom'
import { BrandMark } from '../components/BrandMark.jsx'
import { useAuth } from '../context/auth.js'

export function LoginPage() {
  const { user, loading, notice, login } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const from = location.state?.from ?? '/'

  const [username, setUsername] = useState('')
  const [pin, setPin] = useState('')
  const [error, setError] = useState(null)
  const [fieldErrors, setFieldErrors] = useState({})
  const [submitting, setSubmitting] = useState(false)

  if (loading) return <p className="page-status fullscreen">A carregar…</p>
  if (user) return <Navigate to={from} replace />

  async function handleSubmit(event) {
    event.preventDefault()
    setError(null)
    setFieldErrors({})
    setSubmitting(true)
    try {
      await login(username, pin)
      navigate(from, { replace: true })
    } catch (err) {
      setFieldErrors(err.fieldErrors ?? {})
      setError(err.message)
      setPin('')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <main className="login-page">
      <form className="card login-card" onSubmit={handleSubmit} noValidate>
        <div className="login-head">
          <BrandMark />
          <h1>Reservas</h1>
          <p className="muted">Entra com o teu nome de utilizador e um PIN de 4 dígitos.</p>
        </div>

        <label className="field">
          <span>Nome de utilizador</span>
          <input
            type="text"
            value={username}
            onChange={(e) => setUsername(e.target.value)}
            autoComplete="username"
            autoFocus
            maxLength={50}
            required
          />
          {fieldErrors.username && <small className="field-error">{fieldErrors.username[0]}</small>}
        </label>

        <label className="field">
          <span>PIN</span>
          <input
            type="password"
            inputMode="numeric"
            value={pin}
            onChange={(e) => setPin(e.target.value.replace(/\D/g, '').slice(0, 4))}
            autoComplete="current-password"
            placeholder="••••"
            required
          />
          {fieldErrors.pin && <small className="field-error">{fieldErrors.pin[0]}</small>}
        </label>

        {notice && !error && (
          <div className="alert warning" role="status">
            {notice}
          </div>
        )}

        {error && Object.keys(fieldErrors).length === 0 && (
          <div className="alert error" role="alert">
            {error}
          </div>
        )}

        <button
          type="submit"
          className="button"
          disabled={submitting || !username || pin.length !== 4}
        >
          {submitting ? 'A entrar…' : 'Entrar'}
        </button>

        <p className="hint">
          No primeiro login, a conta só é criada se o teu nome estiver autorizado, e o PIN que
          escreveres fica definido. Se não conseguires entrar, pede ao administrador para adicionar
          o teu nome.
        </p>
      </form>
    </main>
  )
}
