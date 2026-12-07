import { useId, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { CircleHelp } from 'lucide-react'

const WIDTH = 280
const GAP = 6
const MARGIN = 8

/** Grey question-mark circle that shows a fuller explanation on hover or keyboard focus. */
export function HelpTip({ children }: { children: React.ReactNode }) {
  const [open, setOpen] = useState(false)
  const [pos, setPos] = useState<{ left: number; top?: number; bottom?: number } | null>(null)
  const ref = useRef<HTMLSpanElement | null>(null)
  const id = useId()

  useLayoutEffect(() => {
    if (!open) return
    const r = ref.current?.getBoundingClientRect()
    if (!r) return
    const left = Math.max(MARGIN, Math.min(r.left + r.width / 2 - WIDTH / 2, window.innerWidth - WIDTH - MARGIN))
    if (window.innerHeight - r.bottom > 160) setPos({ left, top: r.bottom + GAP })
    else setPos({ left, bottom: window.innerHeight - r.top + GAP })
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
        aria-describedby={open ? id : undefined}
        onMouseEnter={show}
        onMouseLeave={hide}
        onFocus={show}
        onBlur={hide}
        onKeyDown={(e) => e.key === 'Escape' && hide()}
        className="inline-flex align-[-2px] ml-1.5 text-muted hover:text-secondary focus-visible:text-secondary cursor-help rounded-full outline-none focus-visible:ring-2 focus-visible:ring-[var(--accent)]"
      >
        <CircleHelp className="w-3.5 h-3.5" />
      </span>
      {open &&
        pos &&
        createPortal(
          <div
            id={id}
            role="tooltip"
            style={{ position: 'fixed', left: pos.left, top: pos.top, bottom: pos.bottom, width: WIDTH }}
            className="z-[120] pointer-events-none rounded-lg bg-elevated border border-subtle shadow-lg px-3 py-2 text-(length:--fs-12) leading-relaxed text-secondary"
          >
            {children}
          </div>,
          document.body
        )}
    </>
  )
}
