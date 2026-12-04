import { formatMinutes, formatPeriods, localTimeToUtcIso, utcToLocalTime } from './dates.js'

/** Valor usado no seletor de dia até chegar a primeira resposta de disponibilidade (que traz maxDaysAhead). */
export const DEFAULT_MAX_DAYS_AHEAD = 30

/** Botões rápidos de duração, em minutos. Só aparecem os que cabem nos limites da resposta. */
export const DURATION_PRESETS = [15, 30, 60, 120, 240]

/** [aStart, aEnd) e [bStart, bEnd) intersetam-se (intervalos encostados não contam). Valores em ms. */
export const overlaps = (aStart, aEnd, bStart, bEnd) => aStart < bEnd && bStart < aEnd

const overlapsIso = (startMs, endMs) => (p) => overlaps(startMs, endMs, Date.parse(p.start), Date.parse(p.end))

/**
 * Validação local de uma reserva (o backend continua a ser a autoridade).
 * startTime/endTime: "HH:mm" em hora de Lisboa no dia da disponibilidade.
 * nowMs: instante atual em ms (null para não verificar o passado).
 * Devolve { start, end, minutes, error, incomplete }; start/end em ISO UTC quando as horas são válidas.
 */
export function validateBooking(availability, startTime, endTime, nowMs) {
  const empty = { start: null, end: null, minutes: null, error: null, incomplete: false }
  if (!startTime || !endTime) {
    return { ...empty, incomplete: true, error: 'Indica a hora de início e a hora de fim.' }
  }

  const start = localTimeToUtcIso(availability, startTime)
  const end = localTimeToUtcIso(availability, endTime)
  if (!start || !end) return { ...empty, error: 'Hora inválida. Usa o formato HH:MM.' }

  const startMs = Date.parse(start)
  const endMs = Date.parse(end)
  const minutes = Math.round((endMs - startMs) / 60000)
  const result = { ...empty, start, end, minutes }
  const fail = (error) => ({ ...result, error })

  if (minutes <= 0) return fail('O fim tem de ser depois do início.')
  if (minutes < availability.minDurationMinutes) {
    return fail(`Uma reserva tem de durar pelo menos ${formatMinutes(availability.minDurationMinutes)}.`)
  }
  if (minutes > availability.maxDurationMinutes) {
    return fail(`Uma reserva não pode durar mais de ${formatMinutes(availability.maxDurationMinutes)}.`)
  }
  if (startMs < Date.parse(availability.open) || endMs > Date.parse(availability.close)) {
    return fail(
      `A reserva tem de ser entre as ${utcToLocalTime(availability.open)} e as ${utcToLocalTime(availability.close)}.`,
    )
  }
  if (nowMs !== null && startMs <= nowMs) {
    return fail('Esse horário já começou. Escolhe uma hora de início posterior.')
  }

  const mine = availability.mine.filter(overlapsIso(startMs, endMs))
  if (mine.length > 0) {
    return fail(`Já tens uma reserva que se sobrepõe a este horário (${formatPeriods(mine)}).`)
  }

  const full = availability.busy.filter((p) => p.available === 0).filter(overlapsIso(startMs, endMs))
  if (full.length > 0) {
    return fail(`Não há vagas em parte do horário escolhido: ${formatPeriods(full)}.`)
  }

  return result
}
