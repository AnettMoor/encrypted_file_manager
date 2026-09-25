// User / Session Types, mirrors App.Domain.Identity.AppUser

/** Current logged-in user profile (decoded from JWT + session) */
export interface UserProfile {
  id: string
  email: string
  firstName: string
  lastName: string
  fullName: string
}