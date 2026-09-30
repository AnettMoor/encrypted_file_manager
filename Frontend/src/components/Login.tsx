import { useState } from 'react'
import { useNavigate, Link } from 'react-router-dom'
import reactLogo from './../assets/react.svg'
import './../styles/App.css'
import { authApi } from './../api/auth'
import { useAuth } from './../context/authContext'

function Login() {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)

  const { setAccessToken } = useAuth()
  const navigate = useNavigate()

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setError(null)
    setLoading(true)
    try {
      const result = await authApi.login(username, password)
      // Refresh token is set as HttpOnly cookie by the server automatically
      // Store JWT access token in auth context (in-memory only — never persisted)
      setAccessToken(result.jwt)
      navigate('/', { replace: true })
    } catch (err: unknown) {
      const message = err instanceof Error ? err.message : 'Login failed'
      setError(message)
    } finally {
      setLoading(false)
    }
  }

  return (
    <main className="login-page">
      <div className="login-header">
        <img src={reactLogo} className="logo" alt="Encrypted File Manager" width="100" height="100"/>

        <h1>Encrypted File Manager</h1>

        <p>
          Welcome! Please log in or create an account.
        </p>
      </div>

      <div className="login-container">
        <form className="login-form" onSubmit={handleSubmit}>
          <input type="text" placeholder="Username" value={username} onChange={(e) => setUsername(e.target.value)}/>
          <input type="password" placeholder="Password" value={password} onChange={(e) => setPassword(e.target.value)}/>
          {error && <p style={{ color: 'red', margin: 0 }}>{error}</p>}
          <button type="submit" disabled={loading}>{loading ? 'Logging in…' : 'Log In'}</button>
        </form>

        <p>
          Don't have an account? <Link to="/signup">Sign up</Link>
        </p>
      </div>
    </main>
  )
}

export default Login
