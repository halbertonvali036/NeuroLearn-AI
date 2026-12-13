export type RoleAccount = { roles: string[] }

const administrativeRoles = ['Administrator', 'SuperAdmin'] as const

/**
 * Roles come from the API's account payload, which is built from the Identity
 * role store server-side. Nothing in the browser can grant a role.
 */
export const hasAdministrativeRole = (account: Pick<RoleAccount, 'roles'>) =>
  administrativeRoles.some((role) => account.roles.includes(role))

export const isTeacher = (account: Pick<RoleAccount, 'roles'>) => account.roles.includes('Teacher')

/** The trusted landing area for an authenticated account. */
export const homePathFor = (account: Pick<RoleAccount, 'roles'>) =>
  hasAdministrativeRole(account) ? '/admin' : isTeacher(account) ? '/app/teacher' : '/app'

/** Administrative route prefixes, including the workspace-nested alias. */
export const isAdministrativePath = (pathname: string) => {
  const path = pathname.replace(/\/+$/, '') || '/'
  return path === '/admin' || path.startsWith('/admin/') || path === '/app/admin' || path.startsWith('/app/admin/')
}
