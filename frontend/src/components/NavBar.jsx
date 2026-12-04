import { NavLink, useNavigate } from 'react-router-dom'
import { useAuth } from '../context/auth.js'
import { BrandMark } from './BrandMark.jsx'

export function NavBar() {
  const { user, logout } = useAuth()
  const navigate = useNavigate()

  async function handleLogout() {
    try {
      await logout()
    } finally {
      navigate('/login', { replace: true })
    }
  }

  return (
    <header className="navbar">
      <div className="container navbar-inner">
        <NavLink to="/" className="brand">
          <BrandMark />
          Reservas
        </NavLink>
        <nav className="nav-links" aria-label="Principal">
          <NavLink to="/" end>
            Recursos
          </NavLink>
          <NavLink to="/my-reservations">As minhas reservas</NavLink>
        </nav>
        <div className="nav-user">
          <span className="avatar" aria-hidden="true">
            {user?.username?.charAt(0)}
          </span>
          <span className="nav-greeting">
            <span className="nav-hello">Olá, </span>
            <strong>{user?.username}</strong>
          </span>
          <button type="button" className="button secondary small" onClick={handleLogout}>
            Sair
          </button>
        </div>
      </div>
    </header>
  )
}
