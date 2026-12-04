import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../api/client.js'
import { formatDate, formatTime } from '../utils/dates.js'

const TABS = [
  { key: 'upcoming', label: 'Futuras' },
  { key: 'history', label: 'Histórico' },
]

function statusLabel(r, now) {
  if (r.status === 'cancelled') return 'Cancelada'
  if (r.status === 'past') return 'Concluída'
  return new Date(r.start) <= now ? 'A decorrer' : 'Ativa'
}

export function MyReservationsPage() {
  const [tab, setTab] = useState('upcoming')
  const [items, setItems] = useState(null)
  const [error, setError] = useState(null)
  const [message, setMessage] = useState(null)
  const [cancellingId, setCancellingId] = useState(null)
  // Linha que está a pedir confirmação do cancelamento (só uma de cada vez).
  const [confirmingId, setConfirmingId] = useState(null)
  const [reloadKey, setReloadKey] = useState(0)
  const keepButtonRef = useRef(null)
  // Momento em que a lista foi carregada (para "A decorrer" e para desativar o cancelamento).
  const [now, setNow] = useState(() => new Date())

  useEffect(() => {
    let ignore = false
    const history = tab === 'history'
    api
      .getMyReservations(history)
      .then((list) => {
        if (ignore) return
        setItems(history ? list.filter((r) => r.status !== 'active') : list)
        setNow(new Date())
        setError(null)
      })
      .catch((err) => !ignore && setError(err.message))
    return () => {
      ignore = true
    }
  }, [tab, reloadKey])

  // Ao abrir a confirmação, o foco vai para "Não" (a opção segura).
  useEffect(() => {
    if (confirmingId !== null) keepButtonRef.current?.focus()
  }, [confirmingId])

  function changeTab(key) {
    if (key === tab) return
    setTab(key)
    setItems(null)
    setMessage(null)
    setConfirmingId(null)
  }

  // Primeiro clique em "Cancelar": confirma com a hora atual (não a do carregamento)
  // que a reserva ainda não começou e só então abre a confirmação na própria linha.
  function askCancel(r) {
    const current = new Date()
    if (new Date(r.start) <= current) {
      setNow(current)
      setConfirmingId(null)
      setMessage({
        type: 'error',
        text: `A reserva de "${r.resourceName}" já começou e não pode ser cancelada.`,
      })
      setReloadKey((k) => k + 1)
      return
    }
    setMessage(null)
    setConfirmingId(r.id)
  }

  async function handleCancel(r) {
    const when = `${formatDate(r.start)}, ${formatTime(r.start)} – ${formatTime(r.end)}`
    setCancellingId(r.id)
    setMessage(null)
    try {
      await api.cancelReservation(r.id)
      setMessage({ type: 'success', text: `Reserva de "${r.resourceName}" (${when}) cancelada.` })
    } catch (err) {
      setMessage({ type: 'error', text: err.message })
    } finally {
      setCancellingId(null)
      setConfirmingId(null)
      setReloadKey((k) => k + 1)
    }
  }

  return (
    <>
      <header className="page-header">
        <h1>As minhas reservas</h1>
        <p>Consulta as reservas futuras e o histórico, e cancela as que ainda não começaram.</p>
      </header>

      <div className="tabs" role="tablist">
        {TABS.map((t) => (
          <button
            key={t.key}
            type="button"
            role="tab"
            aria-selected={tab === t.key}
            className={`tab${tab === t.key ? ' active' : ''}`}
            onClick={() => changeTab(t.key)}
          >
            {t.label}
          </button>
        ))}
      </div>

      {message && <div className={`alert ${message.type}`}>{message.text}</div>}
      {error && <div className="alert error">{error}</div>}
      {!items && !error && <p className="page-status">A carregar…</p>}

      {items?.length === 0 && (
        <div className="empty-state">
          <p>
            {tab === 'upcoming' ? (
              <>
                Não tens reservas futuras. <Link to="/">Fazer uma reserva</Link>
              </>
            ) : (
              'Ainda não há reservas passadas ou canceladas.'
            )}
          </p>
        </div>
      )}

      {items?.length > 0 && (
        <div className="card table-card">
          <table className="table">
            <thead>
              <tr>
                <th>Recurso</th>
                <th>Data</th>
                <th>Horário</th>
                <th>Estado</th>
                {tab === 'upcoming' && <th aria-label="Ações" />}
              </tr>
            </thead>
            <tbody>
              {items.map((r) => {
                const started = new Date(r.start) <= now
                return (
                  <tr key={r.id}>
                    <td>
                      <Link to={`/resources/${r.resourceId}`}>{r.resourceName}</Link>
                    </td>
                    <td>{formatDate(r.start)}</td>
                    <td>
                      {formatTime(r.start)} – {formatTime(r.end)}
                    </td>
                    <td>
                      <span className={`badge ${r.status}${started ? ' running' : ''}`}>
                        {statusLabel(r, now)}
                      </span>
                    </td>
                    {tab === 'upcoming' && (
                      <td className="actions">
                        {started ? (
                          // Texto visível (e não só um tooltip): funciona também em ecrãs táteis.
                          <span className="muted">Já começou</span>
                        ) : confirmingId === r.id ? (
                          <span
                            className="confirm-inline"
                            role="group"
                            aria-label="Confirmar cancelamento"
                          >
                            <span>Cancelar esta reserva?</span>
                            <button
                              type="button"
                              className="button danger small"
                              onClick={() => handleCancel(r)}
                              disabled={cancellingId === r.id}
                            >
                              {cancellingId === r.id ? 'A cancelar…' : 'Sim, cancelar'}
                            </button>
                            <button
                              type="button"
                              ref={keepButtonRef}
                              className="button secondary small"
                              onClick={() => setConfirmingId(null)}
                              disabled={cancellingId === r.id}
                            >
                              Não
                            </button>
                          </span>
                        ) : (
                          <button
                            type="button"
                            className="button danger small"
                            onClick={() => askCancel(r)}
                            disabled={cancellingId !== null}
                          >
                            Cancelar
                          </button>
                        )}
                      </td>
                    )}
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </>
  )
}
