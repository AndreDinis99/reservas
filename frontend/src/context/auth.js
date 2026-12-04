import { createContext, useContext } from 'react'

export const AuthContext = createContext(null)

/** { user, loading, notice (aviso para o ecrã de login), login(username, pin), logout() } */
export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth tem de ser usado dentro de <AuthProvider>.')
  return context
}
