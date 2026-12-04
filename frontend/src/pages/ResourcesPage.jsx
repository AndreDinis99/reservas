import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../api/client.js'

export function ResourcesPage() {
  const [resources, setResources] = useState(null)
  const [error, setError] = useState(null)

  useEffect(() => {
    api
      .getResources()
      .then(setResources)
      .catch((err) => setError(err.message))
  }, [])

  return (
    <>
      <header className="page-header">
        <h1>Recursos</h1>
        <p>Escolhe um recurso para ver os horários disponíveis e reservar.</p>
      </header>

      {error && <div className="alert error">{error}</div>}
      {!resources && !error && <p className="page-status">A carregar…</p>}
      {resources?.length === 0 && (
        <div className="empty-state">
          <p>Não há recursos disponíveis.</p>
        </div>
      )}

      <div className="resource-grid">
        {resources?.map((r) => (
          <article key={r.id} className="card resource-card">
            <div className="resource-card-head">
              <span className="resource-icon" aria-hidden="true">
                <svg
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                >
                  <path d="M12 3l8 4.5v9L12 21l-8-4.5v-9L12 3z" />
                  <path d="M4 7.5l8 4.5 8-4.5M12 12v9" />
                </svg>
              </span>
              <h2>{r.name}</h2>
            </div>
            {r.description && <p>{r.description}</p>}
            <dl className="resource-meta">
              {r.location && (
                <div>
                  <dt>Local</dt>
                  <dd>{r.location}</dd>
                </div>
              )}
              <div>
                <dt>Capacidade</dt>
                <dd>{r.capacity === 1 ? '1 unidade' : `${r.capacity} unidades`}</dd>
              </div>
            </dl>
            <Link to={`/resources/${r.id}`} className="button">
              Ver horários
            </Link>
          </article>
        ))}
      </div>
    </>
  )
}
