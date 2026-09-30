import { useState } from 'react'
import { useNavigate, Link } from 'react-router-dom'
import reactLogo from './../assets/react.svg'
import './../styles/App.css'
import { authApi } from './../api/auth'
import { useAuth } from './../context/authContext'

// Mirrors the password policy configured in Program.cs (ASP.NET Identity options).
// Keeps client-side feedback in sync with server-side rules so users see errors instantly.
function validatePassword(pw: string): string[] {
  const errors: string[] = []
  if (pw.length < 12)              errors.push('At least 12 characters required.')
  if (!/[A-Z]/.test(pw))           errors.push('At least one uppercase letter required.')
  if (!/[a-z]/.test(pw))           errors.push('At least one lowercase letter required.')
  if (!/[0-9]/.test(pw))           errors.push('At least one digit required.')
  if (!/[^a-zA-Z0-9]/.test(pw))   errors.push('At least one special character required.')
  if (new Set(pw).size < 6)        errors.push('At least 6 unique characters required.')
  return errors
}

function SignUp() {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [passwordErrors, setPasswordErrors] = useState<string[]>([])
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)

  const { setAccessToken } = useAuth()
  const navigate = useNavigate()

  function handlePasswordChange(value: string) {
    setPassword(value)
    setPasswordErrors(value ? validatePassword(value) : [])
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setError(null)

    const pwErrors = validatePassword(password)
    if (pwErrors.length > 0) {
      setPasswordErrors(pwErrors)
      return
    }

    if (password !== confirmPassword) {
      setError('Passwords do not match.')
      return
    }

    setLoading(true)
    try {
      const result = await authApi.register(username, password)
      // Refresh token is set as HttpOnly cookie by the server automatically
      // Store JWT access token in auth context (in-memory only — never persisted)
      setAccessToken(result.jwt)
      navigate('/', { replace: true })
    } catch (err: unknown) {
      const message = err instanceof Error ? err.message : 'Registration failed.'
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
          Create a new account to get started.
        </p>
      </div>

      <div className="login-container">
        <form className="login-form" onSubmit={handleSubmit}>
        
          <input
            type="text"
            placeholder="Username"
            value={username}
            onChange={(e) => setUsername(e.target.value)}
            required
          />
          <input
            type="password"
            placeholder="Password"
            value={password}
            onChange={(e) => handlePasswordChange(e.target.value)}
            required
          />
          {passwordErrors.length > 0 && (
            <ul style={{ color: 'red', margin: 0, paddingLeft: '1.2em', textAlign: 'left' }}>
              {passwordErrors.map((msg) => (
                <li key={msg} style={{ fontSize: '0.85em' }}>{msg}</li>
              ))}
            </ul>
          )}
          <input
            type="password"
            placeholder="Confirm Password"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            required
          />
          {error && <p style={{ color: 'red', margin: 0 }}>{error}</p>}
          <button type="submit" disabled={loading}>
            {loading ? 'Creating account…' : 'Sign Up'}
          </button>
        </form>

        <p>
          Already have an account? <Link to="/login">Log in</Link>
        </p>
      </div>
    </main>
  )
}

export default SignUp
