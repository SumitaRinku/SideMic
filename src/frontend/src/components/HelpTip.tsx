import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { CircleHelp } from 'lucide-react'
import { useSideMicStore } from '../store/useSideMicStore'
import { useT } from '../i18n/translations'

const WIDTH = 280
const GAP = 6
const MARGIN = 8

/** Grey question-mark circle that shows a fuller explanation on hover, click, or keyboard focus. */
export function HelpTip({ children }: { children: React.ReactNode }) {
  const language = useSideMicStore((s) => s.settings.language)
  const t = useT(language)
  const [open, setOpen] = useState(false)
  const [pos, setPos] = useState<{ left: number; top?: number; bottom?: number } | null>(null)
  const ref = useRef<HTMLSpanElement | null>(null)
  const tipRef = useRef<HTMLDivElement | null>(null)
  const id = useId()

  useLayoutEffect(() => {
    if (!open) return
    const r = ref.current?.getBoundingClientRect()
    if (!r) return
    const tipHeight = tipRef.current?.offsetHeight ?? 160
    const left = Math.max(MARGIN, Math.min(r.left + r.width / 2 - WIDTH / 2, window.innerWidth - WIDTH - MARGIN))
    const spaceBelow = window.innerHeight - r.bottom - MARGIN
    const spaceAbove = r.top - MARGIN
    if (spaceBelow >= tipHeight + GAP || spaceBelow >= spaceAbove) {
      setPos({ left, top: r.bottom + GAP })
    } else {
      setPos({ left, bottom: window.innerHeight - r.top + GAP })
    }
  }, [open, children])

  useEffect(() => {
    if (!open) return
    const hideOnScroll = () => {
      setOpen(false)
      setPos(null)
    }
    window.addEventListener('scroll', hideOnScroll, true)
    return () => window.removeEventListener('scroll', hideOnScroll, true)
  }, [open])

  const show = () => setOpen(true)
  const hide = () => {
    setOpen(false)
    setPos(null)
  }

  return (
    <>
      <span
        ref={ref}
        tabIndex={0}
        role="button"
        aria-label={t.helpTipLabel}
        aria-expanded={open}
        aria-describedby={open ? id : undefined}
        onMouseEnter={show}
        onMouseLeave={hide}
        onFocus={show}
        onBlur={hide}
        onClick={(e) => {
          e.stopPropagation()
          setOpen((v) => !v)
        }}
        onKeyDown={(e) => {
          if (e.key === 'Escape' && open) {
            e.preventDefault()
            e.stopPropagation()
            hide()
          } else if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault()
            setOpen((v) => !v)
          }
        }}
        className="inline-flex align-[-2px] ml-1.5 text-muted hover:text-secondary focus-visible:text-secondary cursor-help rounded-full outline-none focus-visible:ring-2 focus-visible:ring-[var(--accent)]"
      >
        <CircleHelp className="w-3.5 h-3.5" />
      </span>
      {open &&
        createPortal(
          <div
            ref={tipRef}
            id={id}
            role="tooltip"
            style={{
              position: 'fixed',
              left: pos?.left ?? -9999,
              top: pos?.top,
              bottom: pos?.bottom,
              width: WIDTH,
              visibility: pos ? 'visible' : 'hidden',
            }}
            className="z-[120] pointer-events-none rounded-lg bg-elevated border border-subtle shadow-lg px-3 py-2 text-(length:--fs-12) leading-relaxed text-secondary"
          >
            {children}
          </div>,
          document.body
        )}
    </>
  )
}
