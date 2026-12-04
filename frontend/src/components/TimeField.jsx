import { useId, useRef, useState } from 'react'
import {
  MAX_HOURS,
  MAX_MINUTES,
  joinTimeParts,
  padTimePart,
  sanitizeTimePart,
  splitTime,
  stepTimePart,
} from '../utils/dates.js'

/**
 * Campo de hora "HH:mm" com dois campos de texto (horas e minutos). Ao contrário do
 * <input type="time">, comporta-se igual em todos os browsers e nunca mostra horas > 23 nem
 * minutos > 59. `value` é "HH:mm" (ou "" enquanto estiver incompleto); `onChange(valor)` recebe o
 * mesmo formato. `min`/`max` ("HH:mm") só servem para marcar o campo como fora do horário.
 */
export function TimeField({ label, value, onChange, min, max }) {
  const id = useId()
  const labelId = `${id}-label`
  const hoursId = `${id}-hours`
  const hoursRef = useRef(null)
  const minutesRef = useRef(null)

  // As partes escritas ficam em estado local, porque "7" ou "07:" ainda não são uma hora completa.
  const [parts, setParts] = useState(() => splitTime(value))
  const [syncedValue, setSyncedValue] = useState(value)

  // Se a página mudar o valor (botões de duração, reserva feita), atualiza as partes.
  if (value !== syncedValue) {
    setSyncedValue(value)
    setParts(splitTime(value))
  }

  function update(next) {
    setParts(next)
    const joined = joinTimeParts(next.hours, next.minutes)
    setSyncedValue(joined)
    if (joined !== value) onChange(joined)
  }

  function focusMinutes() {
    minutesRef.current?.focus()
    minutesRef.current?.select()
  }

  function changeHours(event) {
    const typed = sanitizeTimePart(event.target.value, MAX_HOURS)
    const inputType = event.nativeEvent.inputType
    const inserting = inputType ? inputType.startsWith('insert') : typed.length > parts.hours.length
    // Hora completa (2 dígitos, ou 3–9 que só pode ser 03–09): passa para os minutos.
    const done = inserting && (typed.length === 2 || Number(typed) > 2)
    update({ ...parts, hours: done ? padTimePart(typed) : typed })
    if (done) focusMinutes()
  }

  function changeMinutes(event) {
    update({ ...parts, minutes: sanitizeTimePart(event.target.value, MAX_MINUTES) })
  }

  // Lê o texto do próprio campo (e não de `parts`): quando o foco salta das horas para os
  // minutos, o blur acontece antes de o React voltar a desenhar e `parts` ainda está desatualizado.
  function padOnBlur(event, field, maxPart) {
    const current = sanitizeTimePart(event.target.value, maxPart)
    const padded = padTimePart(current)
    if (padded !== event.target.value) update({ ...parts, [field]: padded })
  }

  function handleKeyDown(event, field, maxPart, start) {
    if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
      event.preventDefault()
      const delta = event.key === 'ArrowUp' ? 1 : -1
      update({ ...parts, [field]: stepTimePart(parts[field], delta, maxPart, start) })
    } else if (field === 'hours' && (event.key === ':' || event.key === '.')) {
      event.preventDefault()
      focusMinutes()
    } else if (field === 'minutes' && event.key === 'Backspace' && parts.minutes === '') {
      event.preventDefault()
      hoursRef.current?.focus()
    }
  }

  const minHours = splitTime(min).hours
  const outOfRange = value !== '' && ((min && value < min) || (max && value > max))

  return (
    <div className="field">
      <label id={labelId} htmlFor={hoursId}>
        {label}
      </label>
      <div
        className={`time-field${outOfRange ? ' invalid' : ''}`}
        role="group"
        aria-labelledby={labelId}
      >
        <input
          id={hoursId}
          ref={hoursRef}
          type="text"
          inputMode="numeric"
          autoComplete="off"
          maxLength={2}
          placeholder="hh"
          aria-label="Horas"
          aria-invalid={outOfRange ? 'true' : undefined}
          value={parts.hours}
          onChange={changeHours}
          onFocus={(e) => e.target.select()}
          onBlur={(e) => padOnBlur(e, 'hours', MAX_HOURS)}
          onKeyDown={(e) =>
            handleKeyDown(e, 'hours', MAX_HOURS, minHours === '' ? 0 : Number(minHours))
          }
        />
        <span className="time-field-sep" aria-hidden="true">
          :
        </span>
        <input
          ref={minutesRef}
          type="text"
          inputMode="numeric"
          autoComplete="off"
          maxLength={2}
          placeholder="mm"
          aria-label="Minutos"
          aria-invalid={outOfRange ? 'true' : undefined}
          value={parts.minutes}
          onChange={changeMinutes}
          onFocus={(e) => e.target.select()}
          onBlur={(e) => padOnBlur(e, 'minutes', MAX_MINUTES)}
          onKeyDown={(e) => handleKeyDown(e, 'minutes', MAX_MINUTES, 0)}
        />
      </div>
    </div>
  )
}
