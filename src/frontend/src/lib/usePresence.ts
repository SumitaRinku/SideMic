import { useEffect, useState } from 'react'

/**
 * Keeps an element mounted briefly after `present` becomes false so exit animations can finish.
 * Unmounts immediately when reduced motion is preferred.
 */
export function usePresence(present: boolean, exitMs = 150) {
  const [mounted, setMounted] = useState(present)

  useEffect(() => {
    if (present) {
      setMounted(true)
      return
    }
    const reduced =
      typeof window !== 'undefined' &&
      window.matchMedia?.('(prefers-reduced-motion: reduce)').matches
    if (reduced || exitMs <= 0) {
      setMounted(false)
      return
    }
    const timer = window.setTimeout(() => setMounted(false), exitMs)
    return () => window.clearTimeout(timer)
  }, [present, exitMs])

  return {
    mounted: present || mounted,
    state: present ? ('enter' as const) : ('exit' as const),
  }
}
