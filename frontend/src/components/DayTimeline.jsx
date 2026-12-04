import { formatPeriod, formatPeriods, localMinutesOfDay, utcToLocalTime } from '../utils/dates.js'

function describeBusy(period, capacity) {
  if (period.available === 0) return 'cheio'
  return `${period.available} de ${capacity} livres`
}

/**
 * Linha do tempo de um dia, de `open` a `close`.
 * availability: resposta de /availability.
 * selection: { start, end } em ISO UTC, ou null.
 * conflicts: períodos { start, end } devolvidos num 409.
 * nowMs: instante atual (ms) para esbater o que já passou, ou null.
 * username: nome do utilizador autenticado, escrito na faixa das suas reservas.
 */
export function DayTimeline({ availability, selection, conflicts, nowMs, username }) {
  const { open, close, capacity, busy, mine } = availability
  const openMs = Date.parse(open)
  const closeMs = Date.parse(close)
  const span = closeMs - openMs

  // Posição (left/width, em %) de um período, recortado a [open, close). Null se ficar vazio.
  function place(startMs, endMs) {
    const from = Math.max(startMs, openMs)
    const to = Math.min(endMs, closeMs)
    if (to <= from || span <= 0) return null
    return { left: `${((from - openMs) / span) * 100}%`, width: `${((to - from) / span) * 100}%` }
  }

  const placeIso = (p) => place(Date.parse(p.start), Date.parse(p.end))

  // Marcas de hora em hora (em minutos locais; dentro do horário não há mudança de hora).
  const openMin = localMinutesOfDay(open)
  const closeMin = localMinutesOfDay(close)
  const hours = []
  for (let h = Math.ceil(openMin / 60); h * 60 <= closeMin && closeMin > openMin; h++) {
    hours.push({ h, left: `${((h * 60 - openMin) / (closeMin - openMin)) * 100}%` })
  }

  const past = nowMs !== null && nowMs > openMs ? place(openMs, nowMs) : null
  const selectionStyle = selection ? placeIso(selection) : null
  const openLabel = utcToLocalTime(open)
  const closeLabel = utcToLocalTime(close)

  return (
    <div className="timeline">
      <div
        className="timeline-track"
        role="img"
        aria-label={`Ocupação do dia entre as ${openLabel} e as ${closeLabel}. O detalhe está na lista abaixo.`}
      >
        {hours.map(({ h, left }) => (
          <span key={h} className="timeline-tick" style={{ left }} />
        ))}

        {busy.map((p) => {
          const style = placeIso(p)
          if (!style) return null
          const label = `${formatPeriod(p.start, p.end)} · ${describeBusy(p, capacity)}`
          return (
            <span
              key={p.start}
              className={`timeline-busy ${p.available === 0 ? 'full' : 'partial'}`}
              style={style}
              title={label}
            />
          )
        })}

        {mine.map((p) => {
          const style = placeIso(p)
          if (!style) return null
          const label = username
            ? `Reserva de ${username}: ${formatPeriod(p.start, p.end)}`
            : `Tua reserva: ${formatPeriod(p.start, p.end)}`
          return (
            <span key={p.id} className="timeline-mine" style={style} title={label}>
              {username}
            </span>
          )
        })}

        {past && <span className="timeline-past" style={past} title="Já passou" />}

        {selectionStyle && (
          <span
            className="timeline-selection"
            style={selectionStyle}
            title={`Seleção: ${formatPeriod(selection.start, selection.end)}`}
          />
        )}

        {conflicts.map((p) => {
          const style = placeIso(p)
          if (!style) return null
          return (
            <span
              key={p.start}
              className="timeline-conflict"
              style={style}
              title={`Sem vagas: ${formatPeriod(p.start, p.end)}`}
            />
          )
        })}
      </div>

      <div className="timeline-hours" aria-hidden="true">
        {hours.map(({ h, left }) => (
          <span key={h} className={`timeline-hour${h % 2 === 1 ? ' odd' : ''}`} style={{ left }}>
            {h}h
          </span>
        ))}
      </div>

      <ul className="legend">
        <li><span className="swatch free" /> Livre</li>
        <li><span className="swatch partial" /> Com vagas</li>
        <li><span className="swatch full" /> Cheio</li>
        <li><span className="swatch mine" /> Tua reserva</li>
        <li><span className="swatch selected" /> Seleção</li>
        {conflicts.length > 0 && <li><span className="swatch conflict" /> Sem vagas no pedido</li>}
        {past && <li><span className="swatch past" /> Já passou</li>}
      </ul>

      <h3 className="timeline-list-title">Períodos ocupados</h3>
      {busy.length === 0 ? (
        <p className="muted">Todo o horário ({openLabel}–{closeLabel}) está livre.</p>
      ) : (
        <ul className="timeline-list">
          {busy.map((p) => (
            <li key={p.start} className={p.available === 0 ? 'full' : 'partial'}>
              {formatPeriod(p.start, p.end)} · {describeBusy(p, capacity)}
            </li>
          ))}
        </ul>
      )}
      {mine.length > 0 && (
        <p className="hint">
          As tuas reservas neste dia{username && <> ({username})</>}: {formatPeriods(mine)}.
        </p>
      )}
    </div>
  )
}
