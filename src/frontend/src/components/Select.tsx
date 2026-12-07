import { Children, isValidElement, useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { Check, ChevronDown } from 'lucide-react'
import { usePresence } from '../lib/usePresence'
import { useSideMicStore } from '../store/useSideMicStore'

interface OptionItem {
  value: string
  label: React.ReactNode
  text: string
  disabled: boolean
  group?: string
}

function nodeText(node: React.ReactNode): string {
  if (node === null || node === undefined || typeof node === 'boolean') return ''
  if (typeof node === 'string' || typeof node === 'number') return String(node)
  if (Array.isArray(node)) return node.map(nodeText).join('')
  if (isValidElement<{ children?: React.ReactNode }>(node)) return nodeText(node.props.children)
  return ''
}

/** Reads `<option>` and `<optgroup label>` children so call sites stay plain JSX. */
function readOptions(children: React.ReactNode, group?: string): OptionItem[] {
  const out: OptionItem[] = []
  Children.forEach(children, (child) => {
    if (!isValidElement<{ value?: string | number; label?: string; children?: React.ReactNode; disabled?: boolean }>(child)) return
    if (child.type === 'optgroup') {
      out.push(...readOptions(child.props.children, child.props.label))
      return
    }
    if (child.type !== 'option') return
    const { value, children: label, disabled } = child.props
    out.push({ value: String(value ?? ''), label, text: nodeText(label), disabled: Boolean(disabled), group })
  })
  return out
}

const MAX_LIST_HEIGHT = 288
const GAP = 4

/**
 * Styled replacement for the native `<select>`, whose popup can't be themed.
 * The list renders in a portal with fixed positioning so modal/drawer overflow never clips it,
 * flips above the trigger when there's no room below, and supports the usual keyboard controls.
 */
export function Select({
  value,
  onChange,
  children,
  className = '',
  leading,
  size = 'md',
  title,
}: {
  value: string
  onChange: (v: string) => void
  children: React.ReactNode
  className?: string
  /** Icon shown before the selected label. */
  leading?: React.ReactNode
  size?: 'sm' | 'md'
  title?: string
}) {
  const options = useMemo(() => readOptions(children), [children])
  const selectedIndex = options.findIndex((o) => o.value === value)
  const selected = selectedIndex >= 0 ? options[selectedIndex] : undefined

  const [open, setOpen] = useState(false)
  const { mounted, state } = usePresence(open, 120)
  const [activeIndex, setActiveIndex] = useState(selectedIndex)
  const [pos, setPos] = useState<{ left: number; top: number; width: number; maxHeight: number; above: boolean } | null>(null)
  const triggerRef = useRef<HTMLButtonElement | null>(null)
  const listRef = useRef<HTMLDivElement | null>(null)
  const typeahead = useRef({ text: '', at: 0 })
  const listId = useId()
  const pushOverlay = useSideMicStore((s) => s.pushOverlay)
  const popOverlay = useSideMicStore((s) => s.popOverlay)

  // The embedded browser is a native layer on top of the page; it hides while a list is open.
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
      const below = window.innerHeight - r.bottom - GAP - 8
      const aboveSpace = r.top - GAP - 8
      const wanted = Math.min(MAX_LIST_HEIGHT, options.length * 32 + 10)
      const above = below < wanted && aboveSpace > below
      const maxHeight = Math.max(96, Math.min(MAX_LIST_HEIGHT, above ? aboveSpace : below))
      const width = Math.max(r.width, 140)
      const left = Math.min(r.left, window.innerWidth - width - 8)
      setPos({ left, top: above ? r.top - GAP : r.bottom + GAP, width, maxHeight, above })
    }
    place()
    window.addEventListener('resize', place)
    return () => window.removeEventListener('resize', place)
  }, [open, options.length])

  // Close on outside press or when something scrolls under the list.
  useEffect(() => {
    if (!open) return
    const onDown = (e: MouseEvent) => {
      const t = e.target as Node
      if (triggerRef.current?.contains(t) || listRef.current?.contains(t)) return
      setOpen(false)
    }
    const onScroll = (e: Event) => {
      if (listRef.current?.contains(e.target as Node)) return
      setOpen(false)
    }
    const onBlur = () => setOpen(false)
    window.addEventListener('mousedown', onDown, true)
    window.addEventListener('scroll', onScroll, true)
    window.addEventListener('blur', onBlur)
    return () => {
      window.removeEventListener('mousedown', onDown, true)
      window.removeEventListener('scroll', onScroll, true)
      window.removeEventListener('blur', onBlur)
    }
  }, [open])

  useEffect(() => {
    if (!open || activeIndex < 0) return
    listRef.current?.querySelector<HTMLElement>(`[data-index="${activeIndex}"]`)?.scrollIntoView({ block: 'nearest' })
  }, [open, activeIndex, pos])

  const openList = () => {
    setActiveIndex(selectedIndex >= 0 ? selectedIndex : options.findIndex((o) => !o.disabled))
    setOpen(true)
  }

  const commit = (index: number) => {
    const opt = options[index]
    if (!opt || opt.disabled) return
    setOpen(false)
    triggerRef.current?.focus()
    if (opt.value !== value) onChange(opt.value)
  }

  const move = (from: number, step: number) => {
    if (options.length === 0) return from
    let i = from
    for (let n = 0; n < options.length; n++) {
      i = (i + step + options.length) % options.length
      if (!options[i].disabled) return i
    }
    return from
  }

  const onKeyDown = (e: React.KeyboardEvent) => {
    if (!open) {
      if (['ArrowDown', 'ArrowUp', 'Enter', ' '].includes(e.key)) {
        e.preventDefault()
        openList()
      }
      return
    }
    switch (e.key) {
      case 'ArrowDown':
        e.preventDefault()
        setActiveIndex((i) => move(i, 1))
        break
      case 'ArrowUp':
        e.preventDefault()
        setActiveIndex((i) => move(i < 0 ? 0 : i, -1))
        break
      case 'Home':
        e.preventDefault()
        setActiveIndex(move(-1, 1))
        break
      case 'End':
        e.preventDefault()
        setActiveIndex(move(options.length, -1))
        break
      case 'Enter':
      case ' ':
        e.preventDefault()
        commit(activeIndex)
        break
      case 'Escape':
        e.preventDefault()
        e.stopPropagation()
        setOpen(false)
        break
      case 'Tab':
        setOpen(false)
        break
      default:
        if (e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) {
          const now = Date.now()
          const ta = typeahead.current
          ta.text = now - ta.at > 700 ? e.key.toLowerCase() : ta.text + e.key.toLowerCase()
          ta.at = now
          const hit = options.findIndex((o) => !o.disabled && o.text.toLowerCase().startsWith(ta.text))
          if (hit >= 0) setActiveIndex(hit)
        }
    }
  }

  const sizeClass = size === 'sm' ? 'h-7 text-(length:--fs-12) pl-2 pr-1.5' : 'h-[30px] text-(length:--fs-12-5) pl-2.5 pr-2'

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        role="combobox"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? listId : undefined}
        title={title ?? selected?.text}
        onClick={() => (open ? setOpen(false) : openList())}
        onKeyDown={onKeyDown}
        className={`field select-trigger ${sizeClass} inline-flex items-center gap-1.5 cursor-pointer text-left ${className}`}
        data-open={open}
      >
        {leading && <span className="text-muted shrink-0 flex">{leading}</span>}
        <span className="flex-1 min-w-0 truncate">{selected?.label ?? '—'}</span>
        <ChevronDown className={`w-3.5 h-3.5 text-muted shrink-0 transition-transform duration-150 ${open ? 'rotate-180' : ''}`} />
      </button>

      {mounted &&
        pos &&
        createPortal(
          <div
            ref={listRef}
            id={listId}
            role="listbox"
            data-state={state}
            data-side={pos.above ? 'top' : 'bottom'}
            onKeyDown={onKeyDown}
            style={{
              position: 'fixed',
              left: pos.left,
              width: pos.width,
              maxHeight: pos.maxHeight,
              ...(pos.above ? { bottom: window.innerHeight - pos.top } : { top: pos.top }),
            }}
            className={`select-pop z-[100] overflow-y-auto p-1 rounded-lg bg-elevated ${pos.above ? 'origin-bottom' : 'origin-top'} ${
              state === 'exit' ? 'pointer-events-none' : ''
            }`}
          >
            {options.map((opt, i) => {
              const isSelected = opt.value === value
              const isActive = i === activeIndex
              const showGroupHeader = opt.group && opt.group !== options[i - 1]?.group
              return (
                <div key={`${opt.group ?? ''}-${opt.value}-${i}`}>
                  {showGroupHeader && (
                    <div className={`px-2.5 py-1 text-(length:--fs-10-5) font-medium uppercase tracking-wider text-muted ${i > 0 ? 'mt-1 pt-1.5 border-t border-subtle' : ''}`}>
                      {opt.group}
                    </div>
                  )}
                  <div
                    role="option"
                    aria-selected={isSelected}
                    aria-disabled={opt.disabled || undefined}
                    data-index={i}
                    onMouseEnter={() => !opt.disabled && setActiveIndex(i)}
                    onMouseDown={(e) => e.preventDefault()}
                    onClick={() => commit(i)}
                    className={`min-h-8 pl-2.5 pr-2 py-1.5 rounded-md flex items-center gap-2 text-(length:--fs-12-5) select-none ${
                      opt.disabled
                        ? 'text-muted opacity-50 cursor-default'
                        : `cursor-pointer ${isActive ? 'bg-[var(--bg-hover)] text-primary' : 'text-secondary'}`
                    } ${isSelected ? '!text-accent font-medium' : ''}`}
                  >
                    <span className="flex-1 min-w-0 truncate" title={opt.text}>
                      {opt.label}
                    </span>
                    {isSelected && <Check className="w-3.5 h-3.5 shrink-0" />}
                  </div>
                </div>
              )
            })}
          </div>,
          document.body
        )}
    </>
  )
}
