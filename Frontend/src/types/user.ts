// User / Session Types, mirrors App.Domain.Identity.AppUser

// Current logged-in user profile (decoded from JWT + session)
// Backend uses username/password auth — no email, firstName, or lastName fields.
export interface UserProfile {
  id: string       // ClaimTypes.NameIdentifier (sub)
  username: string // ClaimTypes.Name
}