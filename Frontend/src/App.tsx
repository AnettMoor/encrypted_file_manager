import { Navigate, Route, Routes } from 'react-router-dom'
import Header from './components/Header'
import Login from './components/Login'
import SignUp from './components/SignUp'
import { useAuth } from './context/authContext'

/** Placeholder until the real dashboard/files page is built */
function Dashboard() {
  const { logout } = useAuth()
  return (
    <main style={{ padding: '2rem' }}>
      <h1>Dashboard</h1>
      <p>You are logged in.</p>
      <button onClick={logout}>Log out</button>
    </main>
  )
}

function App() {
  const { accessToken } = useAuth()
  const isAuthenticated = Boolean(accessToken)

  return (
    <div className="App">
      <Header />
      <Routes>
        <Route
          path="/login"
          element={isAuthenticated ? <Navigate to="/" replace /> : <Login />}
        />
        <Route
          path="/signup"
          element={isAuthenticated ? <Navigate to="/" replace /> : <SignUp />}
        />
        <Route
          path="/"
          element={isAuthenticated ? <Dashboard /> : <Navigate to="/login" replace />}
        />
        {/* Catch-all — redirect to root so routing logic above decides */}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </div>
  )
}

export default App
