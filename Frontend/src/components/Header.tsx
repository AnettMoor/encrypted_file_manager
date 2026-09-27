import { Link } from 'react-router-dom'
import { useAuth } from '../context/authContext'
import './../styles/head_foot.css'

function Header() {
  const { accessToken, logout } = useAuth()
  const isAuthenticated = Boolean(accessToken)

  return (
    <header className="header">
      <p>Encrypted File Manager</p>

      <nav>
        <Link to="/">Home</Link>
        {isAuthenticated ? (
          <button
            onClick={logout}
            style={{
              background: 'none',
              border: 'none',
              cursor: 'pointer',
              margin: '0 10px',
              fontSize: 'inherit',
              fontFamily: 'inherit',
              color: 'var(--text-h)',
              textDecoration: 'none',
              padding: 0,
            }}
          >
            Logout
          </button>
        ) : (
          <Link to="/login">Login</Link>
        )}
      </nav>
    </header>
  )
}

export default Header