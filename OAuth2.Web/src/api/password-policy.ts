export function isValidPassword(password: string): boolean {
  return [...password].length >= 10
    && /[A-Z]/.test(password)
    && /[a-z]/.test(password)
    && /[0-9]/.test(password)
    && /[\p{P}\p{S}]/u.test(password);
}
