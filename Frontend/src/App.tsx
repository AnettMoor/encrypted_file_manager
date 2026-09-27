import { Navigate, Route, Routes } from 'react-router-dom'
import Header from './components/Header'
import Login from './components/Login'
import SignUp from './components/SignUp'
import MainView from './components/MainView'
import { useAuth } from './context/authContext'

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
          element={isAuthenticated ? <MainView /> : <Navigate to="/login" replace />}
        />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </div>
  )
}

export default App
