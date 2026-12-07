import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { usePresence } from '../lib/usePresence'
import { useSideMicStore } from '../store/useSideMicStore'

const GAP = 6
const MARGIN = 8

/**
 * Small anchored panel for options that don't need to sit on screen all the time.
 * Renders in a portal with fixed positioning, prefers opening above the trigger (the dock lives at
 * the bottom), and closes on outside press or Esc. While open it counts as an overlay so the native
 * embedded browser steps aside instead of covering it.
 */
export function Popover({
  trigger,
  children,
  width = 280,
  align = 'end',
  onOpenChange,
}: {
  /** Receives the open state and a toggle; must render a single button. */
  trigger: (props: { open: boolean; toggle: () => void; ref: React.Ref<HTMLButtonElement> }) => React.ReactNode
  /** Content, or a function of close() for menus whose items should dismiss the popover. */
  children: React.ReactNode | ((close: () => void) => React.ReactNode)
  width?: number
  align?: 'start' | 'end'
  onOpenChange?: (open: boolean) => void
}) {
  const [open, setOpen] = useState(false)
  const { mounted, state } = usePresence(open, 120)
  const [pos, setPos] = useState<{ left: number; bottom?: number; top?: number; maxHeight: number } | null>(null)
  const triggerRef = useRef<HTMLButtonElement | null>(null)
  const panelRef = useRef<HTMLDivElement | null>(null)
  const pushOverlay = useSideMicStore((s) => s.pushOverlay)
  const popOverlay = useSideMicStore((s) => s.popOverlay)

  useEffect(() => {
    if (!mounted) return
    pushOverlay()
    return () => popOverlay()
  }, [mounted, pushOverlay, popOverlay])

  useLayoutEffect(() => {
    if (!open) return
    const place = () => {
      const r = triggerRef.current?.getBoundingClientRect()
      if (!r) return
      const rawLeft = align === 'end' ? r.right - width : r.left
      const left = Math.max(MARGIN, Math.min(rawLeft, window.innerWidth - width - MARGIN))
      const above = r.top - GAP - MARGIN
      const below = window.innerHeight - r.bottom - GAP - MARGIN
      if (above >= 220 || above >= below) {
        setPos({ left, bottom: window.innerHeight - r.top + GAP, maxHeight: above })
      } else {
        setPos({ left, top: r.bottom + GAP, maxHeight: below })
      }
    }
    place()
    const onScroll = (e: Event) => {
      const t = e.target as Node | null
      if (t && (panelRef.current?.contains(t) || triggerRef.current?.contains(t))) return
      setOpen(false)
    }
    window.addEventListener('resize', place)
    window.addEventListener('scroll', onScroll, true)
    return () => {
      window.removeEventListener('resize', place)
      window.removeEventListener('scroll', onScroll, true)
    }
  }, [open, width, align])

  useEffect(() => {
    onOpenChange?.(open)
  }, [open, onOpenChange])

  useEffect(() => {
    if (!open) return
    const onDown = (e: MouseEvent) => {
      const t = e.target as Node
      if (triggerRef.current?.contains(t) || panelRef.current?.contains(t)) return
      // Dropdowns opened from inside the panel render in their own portal.
      if ((t as Element).closest?.('[role="listbox"]')) return
      setOpen(false)
    }
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || e.defaultPrevented) return
      e.preventDefault()
      e.stopImmediatePropagation()
      setOpen(false)
      triggerRef.current?.focus()
    }
    window.addEventListener('mousedown', onDown, true)
    window.addEventListener('keydown', onKey, true)
    return () => {
      window.removeEventListener('mousedown', onDown, true)
      window.removeEventListener('keydown', onKey, true)
    }
  }, [open])

  return (
    <>
      {trigger({ open, toggle: () => setOpen((v) => !v), ref: triggerRef })}
      {mounted &&
        pos &&
        createPortal(
          <div
            ref={panelRef}
            role="dialog"
            data-state={state}
            data-side={pos.bottom !== undefined ? 'top' : 'bottom'}
            style={{ position: 'fixed', left: pos.left, top: pos.top, bottom: pos.bottom, width, maxHeight: pos.maxHeight }}
            className={`select-pop z-[90] overflow-y-auto rounded-xl bg-elevated p-3 ${
              state === 'exit' ? 'pointer-events-none' : ''
            }`}
          >
            {typeof children === 'function' ? children(() => setOpen(false)) : children}
          </div>,
          document.body
        )}
    </>
  )
}
