import { useState } from 'react'
import reactLogo from './../assets/react.svg'
import './../styles/App.css'

function Login() {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')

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
        <form className="login-form">
          <input type="text" placeholder="Username" value={username} onChange={(e) => setUsername(e.target.value)}/>
          <input type="password" placeholder="Password" value={password} onChange={(e) => setPassword(e.target.value)}/>
          <button type="submit">Log In</button>
        </form>

        <p>
          Don't have an account? <a href="#">Sign up</a>
        </p>
      </div>
    </main>
  )
}

export default Login