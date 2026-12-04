// Cliente simples para a API. Todas as datas vêm e vão em ISO UTC.

export class ApiError extends Error {
  constructor(status, problem) {
    super(messageFrom(status, problem))
    this.name = 'ApiError'
    this.status = status
    this.problem = problem
  }

  /** Erros de validação por campo ({ username: ['...'] }), se existirem. */
  get fieldErrors() {
    return this.problem?.errors ?? {}
  }
}

function messageFrom(status, problem) {
  if (problem?.detail) return problem.detail
  const firstFieldError = problem?.errors && Object.values(problem.errors).flat()[0]
  if (firstFieldError) return firstFieldError
  if (status === 0) return 'Não foi possível contactar o servidor.'
  if (status === 401) return 'A sessão terminou. Entra novamente.'
  if (status === 403) return 'Não tens permissão para esta ação.'
  if (status === 404) return 'Não encontrado.'
  return problem?.title ?? 'Ocorreu um erro inesperado.'
}

const AUTH_PATHS = ['/api/auth/login', '/api/auth/me', '/api/auth/logout']

let unauthorizedHandler = null

/** Função chamada quando a API responde 401 (sessão inexistente ou expirada). */
export function setUnauthorizedHandler(handler) {
  unauthorizedHandler = handler
}

async function request(method, path, body) {
  let response
  try {
    response = await fetch(path, {
      method,
      credentials: 'same-origin',
      headers: body !== undefined ? { 'Content-Type': 'application/json' } : undefined,
      body: body !== undefined ? JSON.stringify(body) : undefined,
    })
  } catch {
    throw new ApiError(0, null)
  }

  const isJson = response.headers.get('content-type')?.includes('json')
  const data = isJson ? await response.json() : null

  if (!response.ok) {
    // Um 401 num pedido normal significa que a sessão terminou (expirou ou houve logout
    // noutro separador/dispositivo). Nos pedidos de autenticação não: no login é um PIN
    // errado, no "me" do arranque é só não haver sessão e no logout a sessão já tinha acabado.
    if (response.status === 401 && !AUTH_PATHS.includes(path)) unauthorizedHandler?.()
    throw new ApiError(response.status, data)
  }

  return data
}

export const api = {
  login: (username, pin) => request('POST', '/api/auth/login', { username, pin }),
  logout: () => request('POST', '/api/auth/logout'),
  me: () => request('GET', '/api/auth/me'),

  getResources: () => request('GET', '/api/resources'),
  getResource: (id) => request('GET', `/api/resources/${id}`),
  /** Disponibilidade de um recurso num dia ("YYYY-MM-DD", hora de Lisboa): horário, limites, busy e mine. */
  getAvailability: (id, date) =>
    request('GET', `/api/resources/${id}/availability?date=${encodeURIComponent(date)}`),

  createReservation: (resourceId, start, end) =>
    request('POST', '/api/reservations', { resourceId, start, end }),
  getMyReservations: (includePast = false) =>
    request('GET', `/api/reservations/mine${includePast ? '?includePast=true' : ''}`),
  cancelReservation: (id) => request('DELETE', `/api/reservations/${id}`),
}
