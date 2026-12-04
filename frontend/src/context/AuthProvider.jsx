import { useCallback, useEffect, useMemo, useState } from 'react'
import { api, setUnauthorizedHandler } from '../api/client.js'
import { AuthContext } from './auth.js'

export function AuthProvider({ children }) {
  const [user, setUser] = useState(null)
  const [loading, setLoading] = useState(true)
  // Aviso a mostrar no ecrã de login (ex.: a sessão terminou). Não é um erro do formulário.
  const [notice, setNotice] = useState(null)

  useEffect(() => {
    let ignore = false

    // Um 401 num pedido normal significa que a sessão terminou (expirou ou houve logout
    // noutro separador/dispositivo). Limpar o utilizador faz o ProtectedRoute mandar para o login.
    setUnauthorizedHandler(() => {
      setUser(null)
      setNotice('A sessão terminou. Entra novamente.')
    })

    api
      .me()
      .then((me) => {
        if (!ignore) setUser(me)
      })
      .catch((err) => {
        if (ignore) return
        setUser(null)
        // 401 é só "ainda não há sessão"; outro erro (ex.: servidor desligado) tem de se ver.
        if (err.status !== 401) setNotice(err.message)
      })
      .finally(() => {
        if (!ignore) setLoading(false)
      })

    return () => {
      ignore = true
      setUnauthorizedHandler(null)
    }
  }, [])

  const login = useCallback(async (username, pin) => {
    const result = await api.login(username, pin)
    setNotice(null)
    setUser({ id: result.id, username: result.username })
    return result
  }, [])

  const logout = useCallback(async () => {
    try {
      await api.logout()
      setNotice(null)
    } catch (err) {
      // 401: a sessão já tinha terminado (ex.: logout noutro dispositivo), que é o que se queria.
      // Outro erro: o servidor pode não ter terminado a sessão, por isso avisamos no login.
      setNotice(
        err.status === 401
          ? null
          : `Não foi possível terminar a sessão no servidor: ${err.message}`,
      )
    } finally {
      setUser(null)
    }
  }, [])

  const value = useMemo(
    () => ({ user, loading, notice, login, logout }),
    [user, loading, notice, login, logout],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
