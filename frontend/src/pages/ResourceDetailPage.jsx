import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { api } from '../api/client.js'
import { DayTimeline } from '../components/DayTimeline.jsx'
import { TimeField } from '../components/TimeField.jsx'
import { useAuth } from '../context/auth.js'
import {
  addDays,
  formatDayLabel,
  formatMinutes,
  formatPeriods,
  formatTime,
  minutesToTime,
  parseTime,
  todayIso,
  utcToLocalTime,
} from '../utils/dates.js'
import { DEFAULT_MAX_DAYS_AHEAD, DURATION_PRESETS, validateBooking } from '../utils/booking.js'

const LAST_MINUTE_OF_DAY = 23 * 60 + 59

export function ResourceDetailPage() {
  const { id } = useParams()
  const { user } = useAuth()
  const today = todayIso()

  const [resource, setResource] = useState(null)
  const [resourceError, setResourceError] = useState(null)

  const [date, setDate] = useState(today)
  const [availability, setAvailability] = useState(null)
  const [availabilityError, setAvailabilityError] = useState(null)
  const [maxDaysAhead, setMaxDaysAhead] = useState(DEFAULT_MAX_DAYS_AHEAD)
  const [reloadKey, setReloadKey] = useState(0)
  const [nowMs, setNowMs] = useState(null)

  const [startTime, setStartTime] = useState('')
  const [endTime, setEndTime] = useState('')
  const [fieldsKey, setFieldsKey] = useState(0)
  const [conflicts, setConflicts] = useState([])
  const [message, setMessage] = useState(null)
  const [submitting, setSubmitting] = useState(false)

  const maxDate = addDays(today, maxDaysAhead)

  useEffect(() => {
    let ignore = false
    api
      .getResource(id)
      .then((r) => !ignore && setResource(r))
      .catch((err) => !ignore && setResourceError(err.message))
    return () => {
      ignore = true
    }
  }, [id])

  useEffect(() => {
    let ignore = false
    api
      .getAvailability(id, date)
      .then((a) => {
        if (ignore) return
        setAvailability(a)
        setAvailabilityError(null)
        setMaxDaysAhead(a.maxDaysAhead)
        setNowMs(Date.now())
      })
      .catch((err) => !ignore && setAvailabilityError(err.message))
    return () => {
      ignore = true
    }
  }, [id, date, reloadKey])

  // Atualiza "agora" de 30 em 30 segundos (parte do dia já passada e validação "já começou").
  useEffect(() => {
    const timer = setInterval(() => setNowMs(Date.now()), 30_000)
    return () => clearInterval(timer)
  }, [])

  function resetFeedback() {
    setConflicts([])
    setMessage(null)
  }

  function changeDate(newDate) {
    if (!newDate) return
    const clamped = newDate < today ? today : newDate > maxDate ? maxDate : newDate
    setDate(clamped)
    setAvailability(null)
    setAvailabilityError(null)
    resetFeedback()
  }

  function changeStart(value) {
    setStartTime(value)
    resetFeedback()
  }

  function changeEnd(value) {
    setEndTime(value)
    resetFeedback()
  }

  function applyDuration(minutes) {
    const start = parseTime(startTime)
    if (start === null) return
    setEndTime(minutesToTime(Math.min(start + minutes, LAST_MINUTE_OF_DAY)))
    resetFeedback()
  }

  function clearForm() {
    setStartTime('')
    setEndTime('')
    // Recria os campos de hora: limpa também o que estiver escrito a meio (ex.: só as horas).
    setFieldsKey((k) => k + 1)
    resetFeedback()
  }

  async function handleSubmit(event) {
    event.preventDefault()
    if (!availability) return

    const now = Date.now()
    setNowMs(now)
    const check = validateBooking(availability, startTime, endTime, now)
    if (check.error) {
      setMessage({ type: 'error', text: check.error })
      return
    }

    setSubmitting(true)
    resetFeedback()
    try {
      const reservation = await api.createReservation(Number(id), check.start, check.end)
      setMessage({
        type: 'success',
        text: `Reserva confirmada para ${formatDayLabel(date)}, das ${formatTime(reservation.start)} às ${formatTime(reservation.end)}.`,
      })
      setStartTime('')
      setEndTime('')
    } catch (err) {
      let text = err.message
      if (err.status === 409) {
        const list = err.problem?.conflicts ?? []
        setConflicts(list)
        if (list.length > 0) text += ` Sem vagas: ${formatPeriods(list)}.`
      }
      setMessage({ type: 'error', text })
    } finally {
      setSubmitting(false)
      setReloadKey((k) => k + 1)
    }
  }

  if (resourceError) {
    return (
      <>
        <div className="alert error">{resourceError}</div>
        <Link to="/" className="back-link">
          ← Voltar aos recursos
        </Link>
      </>
    )
  }

  const validation = availability ? validateBooking(availability, startTime, endTime, nowMs) : null
  const selection =
    validation?.minutes > 0 ? { start: validation.start, end: validation.end } : null

  const startMinutes = parseTime(startTime)
  const endMinutes = parseTime(endTime)
  const durationMinutes =
    startMinutes !== null && endMinutes !== null ? endMinutes - startMinutes : null

  const presets = availability
    ? DURATION_PRESETS.filter(
        (m) => m >= availability.minDurationMinutes && m <= availability.maxDurationMinutes,
      )
    : DURATION_PRESETS
  const minTime = availability ? utcToLocalTime(availability.open) : undefined
  const maxTime = availability ? utcToLocalTime(availability.close) : undefined

  return (
    <>
      <Link to="/" className="back-link">
        ← Recursos
      </Link>

      {resource ? (
        <header className="resource-header">
          <h1>{resource.name}</h1>
          {resource.description && <p>{resource.description}</p>}
          <p className="muted">
            {resource.location && <>{resource.location} · </>}
            {resource.capacity === 1 ? '1 unidade' : `${resource.capacity} unidades`}
          </p>
        </header>
      ) : (
        <p className="page-status">A carregar…</p>
      )}

      <section className="card">
        <div className="day-picker">
          <button
            type="button"
            className="button secondary icon"
            onClick={() => changeDate(addDays(date, -1))}
            disabled={date <= today}
            aria-label="Dia anterior"
          >
            <svg
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="M15 18l-6-6 6-6" />
            </svg>
          </button>
          <input
            type="date"
            value={date}
            min={today}
            max={maxDate}
            onChange={(e) => changeDate(e.target.value)}
            aria-label="Dia"
          />
          <button
            type="button"
            className="button secondary icon"
            onClick={() => changeDate(addDays(date, 1))}
            disabled={date >= maxDate}
            aria-label="Dia seguinte"
          >
            <svg
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="M9 18l6-6-6-6" />
            </svg>
          </button>
          <span className="day-label">{formatDayLabel(date)}</span>
        </div>

        {availabilityError && <div className="alert error">{availabilityError}</div>}
        {!availability && !availabilityError && <p className="page-status">A carregar…</p>}

        {availability && (
          <>
            <DayTimeline
              availability={availability}
              selection={selection}
              conflicts={conflicts}
              nowMs={nowMs}
              username={user?.username}
            />

            <form className="booking-form" onSubmit={handleSubmit} noValidate>
              <h2>Nova reserva</h2>
              <p className="hint">
                Escolhe qualquer hora entre as {minTime} e as {maxTime} (hora de Lisboa), com
                duração entre {formatMinutes(availability.minDurationMinutes)} e{' '}
                {formatMinutes(availability.maxDurationMinutes)}.
              </p>

              <div className="booking-times">
                <TimeField
                  key={`start-${fieldsKey}`}
                  label="Início"
                  min={minTime}
                  max={maxTime}
                  value={startTime}
                  onChange={changeStart}
                />
                <TimeField
                  key={`end-${fieldsKey}`}
                  label="Fim"
                  min={minTime}
                  max={maxTime}
                  value={endTime}
                  onChange={changeEnd}
                />
                <div className="field">
                  <span>Duração</span>
                  <output className="booking-duration" aria-live="polite">
                    {durationMinutes !== null && durationMinutes > 0
                      ? formatMinutes(durationMinutes)
                      : '—'}
                  </output>
                </div>
              </div>

              <div
                className="duration-presets"
                role="group"
                aria-label="Duração rápida (define o fim a partir do início)"
              >
                {presets.map((m) => (
                  <button
                    key={m}
                    type="button"
                    className="button secondary small"
                    onClick={() => applyDuration(m)}
                    disabled={startMinutes === null}
                    aria-pressed={durationMinutes === m ? 'true' : 'false'}
                  >
                    {formatMinutes(m)}
                  </button>
                ))}
              </div>

              {validation?.error && (
                <p className={validation.incomplete ? 'hint' : 'field-error'} role="status">
                  {validation.error}
                </p>
              )}

              <div className="booking-actions">
                <button
                  type="button"
                  className="button secondary"
                  onClick={clearForm}
                  disabled={submitting}
                >
                  Limpar
                </button>
                <button
                  type="submit"
                  className="button"
                  disabled={submitting || Boolean(validation?.error)}
                >
                  {submitting ? 'A reservar…' : 'Reservar'}
                </button>
              </div>
            </form>
          </>
        )}

        {message && (
          <div
            className={`alert ${message.type}`}
            role={message.type === 'error' ? 'alert' : 'status'}
          >
            {message.text}{' '}
            {message.type === 'success' && (
              <Link to="/my-reservations">Ver as minhas reservas</Link>
            )}
          </div>
        )}
      </section>
    </>
  )
}
