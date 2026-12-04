// Os horários são definidos no backend no fuso de Lisboa; mostramos sempre nesse fuso.
export const TIME_ZONE = 'Europe/Lisbon'

const timeFormat = new Intl.DateTimeFormat('pt-PT', {
  timeZone: TIME_ZONE,
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
})

const dateFormat = new Intl.DateTimeFormat('pt-PT', {
  timeZone: TIME_ZONE,
  weekday: 'short',
  day: '2-digit',
  month: 'short',
  year: 'numeric',
})

const dayLabelFormat = new Intl.DateTimeFormat('pt-PT', {
  timeZone: 'UTC',
  weekday: 'long',
  day: 'numeric',
  month: 'long',
})

const isoDateFormat = new Intl.DateTimeFormat('en-CA', {
  timeZone: TIME_ZONE,
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
})

/** "09:30" */
export const formatTime = (iso) => timeFormat.format(new Date(iso))

/** "qui., 04/12/2026" */
export const formatDate = (iso) => dateFormat.format(new Date(iso))

/** Data de hoje em Lisboa, "YYYY-MM-DD". */
export const todayIso = () => isoDateFormat.format(new Date())

/** Soma dias a uma data "YYYY-MM-DD". */
export function addDays(dateIso, days) {
  const d = new Date(`${dateIso}T12:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

/** "quinta-feira, 4 de dezembro" para uma data "YYYY-MM-DD". */
export const formatDayLabel = (dateIso) => dayLabelFormat.format(new Date(`${dateIso}T12:00:00Z`))

/** "1h37", "2h", "30 min" para um número de minutos. */
export function formatMinutes(minutes) {
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  if (h === 0) return `${m} min`
  return m === 0 ? `${h}h` : `${h}h${String(m).padStart(2, '0')}`
}

/** "1h30", "2h", "30 min" */
export const formatDuration = (startIso, endIso) =>
  formatMinutes(Math.round((new Date(endIso) - new Date(startIso)) / 60000))

/** "09:10–10:47" (hora de Lisboa). */
export const formatPeriod = (startIso, endIso) => `${formatTime(startIso)}–${formatTime(endIso)}`

/** "09:10–10:47, 11:00–11:30" para uma lista de { start, end }. */
export const formatPeriods = (periods) =>
  periods.map((p) => formatPeriod(p.start, p.end)).join(', ')

/** Minutos desde a meia-noite para "HH:mm" (aceita também "HH:mm:ss"); null se for inválido. */
export function parseTime(value) {
  const match = /^(\d{2}):(\d{2})(?::\d{2}(?:\.\d+)?)?$/.exec(value ?? '')
  if (!match) return null
  const h = Number(match[1])
  const m = Number(match[2])
  if (h > 23 || m > 59) return null
  return h * 60 + m
}

/** "HH:mm" para um número de minutos desde a meia-noite. */
export const minutesToTime = (minutes) =>
  `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`

// --- Partes de uma hora (campos separados de horas e minutos do TimeField) ---

/** Valor máximo de cada parte de uma hora. */
export const MAX_HOURS = 23
export const MAX_MINUTES = 59

/**
 * Limpa o texto escrito ou colado numa parte da hora: fica só com dígitos (no máximo 2) e, se o
 * número passar do máximo (ex.: minutos "75"), corrige para o máximo ("59").
 */
export function sanitizeTimePart(text, max) {
  const digits = String(text ?? '')
    .replace(/\D/g, '')
    .slice(0, 2)
  if (digits === '') return ''
  return Number(digits) > max ? String(max).padStart(2, '0') : digits
}

/** Completa com zero à esquerda: "7" → "07" ("" continua ""). */
export const padTimePart = (text) => (text === '' ? '' : text.padStart(2, '0'))

/**
 * Soma `delta` a uma parte da hora, em ciclo (minutos: 59 → 00 e 00 → 59). Se estiver vazia,
 * devolve `start` (ex.: a hora de abertura) sem somar.
 */
export function stepTimePart(text, delta, max, start = 0) {
  if (text === '') return padTimePart(String(start))
  const next = (Number(text) + delta + max + 1) % (max + 1)
  return padTimePart(String(next))
}

/** "HH:mm" → { hours, minutes }; valor vazio ou inválido → partes vazias. */
export function splitTime(value) {
  if (parseTime(value) === null) return { hours: '', minutes: '' }
  return { hours: value.slice(0, 2), minutes: value.slice(3, 5) }
}

/** Junta as partes em "HH:mm" (com zeros à esquerda); "" se faltar alguma. */
export function joinTimeParts(hours, minutes) {
  if (hours === '' || minutes === '') return ''
  return `${padTimePart(hours)}:${padTimePart(minutes)}`
}

/** Hora de Lisboa, "HH:mm", de uma data ISO UTC (para inputs type="time"). */
export const utcToLocalTime = (iso) => formatTime(iso)

/** Minutos desde a meia-noite, em hora de Lisboa, de uma data ISO UTC. */
export const localMinutesOfDay = (iso) => parseTime(utcToLocalTime(iso))

/**
 * Converte uma hora de Lisboa ("HH:mm") no dia da disponibilidade para ISO UTC, com segundos e
 * milissegundos a 0. Não depende do fuso do browser: parte de `open` (UTC) e soma a diferença em
 * minutos locais. É válido porque dentro do horário de abertura não há mudança de hora.
 */
export function localTimeToUtcIso(availability, time) {
  const minutes = parseTime(time)
  if (minutes === null) return null
  const openMs = Date.parse(availability.open)
  const utc = new Date(openMs + (minutes - localMinutesOfDay(availability.open)) * 60000)
  utc.setUTCSeconds(0, 0)
  return utc.toISOString()
}
