import './../styles/head_foot.css'

function Header() {
  return (
    <header className="header">
      <p>Encrypted File Manager</p>

      <nav>
        <a href="/">Home</a>
        <a href="/login">Login</a>
      </nav>
    </header>
  )
}

export default Header