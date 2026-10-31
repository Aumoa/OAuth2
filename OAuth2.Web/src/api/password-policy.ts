export function isValidPassword(password: string): boolean {
  return password.length >= 10
    && !/[^!-~]/.test(password)
    && /[A-Z]/.test(password)
    && /[a-z]/.test(password)
    && /[0-9]/.test(password)
    && /[^A-Za-z0-9]/.test(password);
}
