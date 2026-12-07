import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import {
  ArrowUpDown,
  AudioLines,
  Check,
  CheckSquare,
  ChevronDown,
  ChevronRight,
  Copy,
  Dices,
  FolderInput,
  Headphones,
  LayoutGrid,
  List,
  ListMusic,
  Loader2,
  Play,
  Plus,
  Repeat,
  Search,
  SlidersHorizontal,
  Sparkles,
  Star,
  Trash2,
  Upload,
  X,
  TriangleAlert,
} from 'lucide-react'
import { useT } from '../i18n/translations'
import { usePresence } from '../lib/usePresence'
import { useSideMicStore } from '../store/useSideMicStore'
import type { PadDensity, PlayMode, SoundClip, SortMode } from '../types/sidemic'
import { Select } from './Select'
import { SoundPadCard } from './SoundPadCard'
import { Collapse } from './ui'
import { CategoryIcon } from '../lib/categoryIcons'

const PAD_DENSITIES: readonly PadDensity[] = ['compact', 'comfortable', 'spacious']

function DensityIcon({ density, list }: { density: PadDensity; list: boolean }) {
  if (list) {
    if (density === 'compact') {
      return (
        <svg viewBox="0 0 14 14" className="w-3.5 h-3.5 fill-current" aria-hidden>
          <rect x="2" y="2" width="10" height="1.4" rx="0.7" />
          <rect x="2" y="4.9" width="10" height="1.4" rx="0.7" />
          <rect x="2" y="7.8" width="10" height="1.4" rx="0.7" />
          <rect x="2" y="10.7" width="10" height="1.4" rx="0.7" />
        </svg>
      )
    }
    if (density === 'spacious') {
      return (
        <svg viewBox="0 0 14 14" className="w-3.5 h-3.5 fill-current" aria-hidden>
          <rect x="2" y="2.75" width="10" height="3" rx="1" />
          <rect x="2" y="8.25" width="10" height="3" rx="1" />
        </svg>
      )
    }
    return (
      <svg viewBox="0 0 14 14" className="w-3.5 h-3.5 fill-current" aria-hidden>
        <rect x="2" y="2.4" width="10" height="1.8" rx="0.8" />
        <rect x="2" y="6.1" width="10" height="1.8" rx="0.8" />
        <rect x="2" y="9.8" width="10" height="1.8" rx="0.8" />
      </svg>
    )
  }

  if (density === 'compact') {
    return (
      <svg viewBox="0 0 14 14" className="w-3.5 h-3.5 fill-current" aria-hidden>
        {[1.5, 5.75, 10].map((y) =>
          [1.5, 5.75, 10].map((x) => <rect key={`${x}-${y}`} x={x} y={y} width="2.5" height="2.5" rx="0.6" />),
        )}
      </svg>
    )
  }
  if (density === 'spacious') {
    return (
      <svg viewBox="0 0 14 14" className="w-3.5 h-3.5 fill-current" aria-hidden>
        <rect x="2" y="2" width="10" height="4.2" rx="1.2" />
        <rect x="2" y="7.8" width="10" height="4.2" rx="1.2" />
      </svg>
    )
  }
  return (
    <svg viewBox="0 0 14 14" className="w-3.5 h-3.5 fill-current" aria-hidden>
      <rect x="2" y="2" width="4.4" height="4.4" rx="1" />
      <rect x="7.6" y="2" width="4.4" height="4.4" rx="1" />
      <rect x="2" y="7.6" width="4.4" height="4.4" rx="1" />
      <rect x="7.6" y="7.6" width="4.4" height="4.4" rx="1" />
    </svg>
  )
}

export function SoundboardView() {
  const language = useSideMicStore((s) => s.settings.language)
  const viewMode = useSideMicStore((s) => s.settings.viewMode)
  const padDensity = useSideMicStore((s) => s.settings.padDensity)
  const showPadWaveforms = useSideMicStore((s) => s.settings.showPadWaveforms)
  const clips = useSideMicStore((s) => s.clips)
  const categories = useSideMicStore((s) => s.categories)
  const devices = useSideMicStore((s) => s.devices)
  const selectedFilter = useSideMicStore((s) => s.selectedFilter)
  const searchQuery = useSideMicStore((s) => s.searchQuery)
  const sortMode = useSideMicStore((s) => s.sortMode)
  const modalOpen = useSideMicStore(
    (s) => s.showRoutingModal || s.showSettingsModal || s.showMusicModal || s.showCloseModal || s.showOnboardingWizard
  )

  const setSearchQuery = useSideMicStore((s) => s.setSearchQuery)
  const setSortMode = useSideMicStore((s) => s.setSortMode)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const importClipsDialog = useSideMicStore((s) => s.importClipsDialog)
  const generateDemoClips = useSideMicStore((s) => s.generateDemoClips)
  const playClip = useSideMicStore((s) => s.playClip)
  const updateClip = useSideMicStore((s) => s.updateClip)
  const duplicateClip = useSideMicStore((s) => s.duplicateClip)
  const reorderClips = useSideMicStore((s) => s.reorderClips)
  const deleteClip = useSideMicStore((s) => s.deleteClip)
  const batchUpdateClips = useSideMicStore((s) => s.batchUpdateClips)
  const batchDeleteClips = useSideMicStore((s) => s.batchDeleteClips)
  const normalizeSelectedClips = useSideMicStore((s) => s.normalizeSelectedClips)
  const setEditingClipId = useSideMicStore((s) => s.setEditingClipId)
  const setShowRoutingModal = useSideMicStore((s) => s.setShowRoutingModal)
  const startPlaylist = useSideMicStore((s) => s.startPlaylist)

  const [ctxMenu, setCtxMenu] = useState<{ x: number; y: number; clip: SoundClip } | null>(null)
  const { mounted: ctxMounted, state: ctxState } = usePresence(Boolean(ctxMenu), 120)
  const lastCtxRef = useRef<{ x: number; y: number; clip: SoundClip } | null>(null)
  if (ctxMenu) lastCtxRef.current = ctxMenu
  const shownCtx = ctxMenu ?? lastCtxRef.current
  const [showMoveMenu, setShowMoveMenu] = useState(false)
  const [selectMode, setSelectMode] = useState(false)
  const [selectedIds, setSelectedIds] = useState<Set<string>>(() => new Set())
  const [normalizingSelected, setNormalizingSelected] = useState(false)
  const [confirmBatchDelete, setConfirmBatchDelete] = useState(false)
  const confirmDeleteTimerRef = useRef<number | undefined>(undefined)
  const lastSelectedIdRef = useRef<string | null>(null)
  const lastRandomIdRef = useRef<string | null>(null)
  const searchInputRef = useRef<HTMLInputElement | null>(null)
  const ctxMenuRef = useRef<HTMLDivElement | null>(null)
  const ctxOpenerRef = useRef<HTMLElement | null>(null)
  const [ctxPos, setCtxPos] = useState<{ left: number; top: number } | null>(null)
  const [searchFocused, setSearchFocused] = useState(false)
  const t = useT(language)

  const hasVirtualMic = devices.virtualPairs.some((p) => p.renderDevice !== null)

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f' && !modalOpen) {
        e.preventDefault()
        searchInputRef.current?.focus()
        searchInputRef.current?.select()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [modalOpen])

  const closeCtxMenu = useCallback((restoreFocus: boolean) => {
    setCtxMenu(null)
    if (restoreFocus) ctxOpenerRef.current?.focus({ preventScroll: true })
  }, [])

  useEffect(() => {
    if (!ctxMenu) return
    // Esc is also handled by the modals and the clip editor; only the topmost layer should react.
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !e.defaultPrevented && !modalOpen) {
        e.preventDefault()
        closeCtxMenu(true)
      }
    }
    // Any press outside the menu (sidebar, title bar, dock included) dismisses it, as does losing
    // the window or resizing it, which would leave the menu pointing at nothing.
    const onPointerDown = (e: PointerEvent) => {
      if (ctxMenuRef.current?.contains(e.target as Node)) return
      setCtxMenu(null)
    }
    const dismiss = () => setCtxMenu(null)
    window.addEventListener('keydown', onKey)
    window.addEventListener('pointerdown', onPointerDown, true)
    window.addEventListener('blur', dismiss)
    window.addEventListener('resize', dismiss)
    return () => {
      window.removeEventListener('keydown', onKey)
      window.removeEventListener('pointerdown', onPointerDown, true)
      window.removeEventListener('blur', dismiss)
      window.removeEventListener('resize', dismiss)
    }
  }, [ctxMenu, modalOpen, closeCtxMenu])

  // Opening the menu puts focus on its first item so arrow keys work straight away.
  useEffect(() => {
    if (!ctxMenu) return
    const first = ctxMenuRef.current?.querySelector<HTMLElement>('[role^="menuitem"]')
    first?.focus({ preventScroll: true })
  }, [ctxMenu])

  const handleCtxMenuKeyDown = (e: React.KeyboardEvent) => {
    const items = Array.from(ctxMenuRef.current?.querySelectorAll<HTMLElement>('[role^="menuitem"]') ?? []).filter(
      (el) => el.offsetParent !== null
    )
    if (items.length === 0) return
    const i = items.indexOf(document.activeElement as HTMLElement)
    let next = -1
    if (e.key === 'ArrowDown') next = (i + 1) % items.length
    else if (e.key === 'ArrowUp') next = (i - 1 + items.length) % items.length
    else if (e.key === 'Home') next = 0
    else if (e.key === 'End') next = items.length - 1
    else if (e.key === 'Tab') {
      e.preventDefault()
      closeCtxMenu(true)
      return
    }
    if (next >= 0) {
      e.preventDefault()
      items[next].focus()
    }
  }

  useEffect(() => {
    setSelectedIds(new Set())
    lastSelectedIdRef.current = null
  }, [selectedFilter])

  useEffect(() => {
    if (!selectMode) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !e.defaultPrevented && !modalOpen && !ctxMenu) {
        e.preventDefault()
        setSelectMode(false)
        setSelectedIds(new Set())
        lastSelectedIdRef.current = null
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [selectMode, modalOpen, ctxMenu])

  useEffect(() => {
    window.clearTimeout(confirmDeleteTimerRef.current)
    setConfirmBatchDelete(false)
  }, [selectMode, selectedIds.size])

  useEffect(() => () => window.clearTimeout(confirmDeleteTimerRef.current), [])

  const filteredClips = useMemo(() => {
    const q = searchQuery.trim().toLowerCase()
    const list = clips.filter((c) => {
      if (selectedFilter === 'favorites' && !c.favorite) return false
      if (selectedFilter !== 'all' && selectedFilter !== 'favorites' && c.categoryId !== selectedFilter) return false
      if (q) return c.name.toLowerCase().includes(q) || c.hotkey.toLowerCase().includes(q)
      return true
    })

    return list.sort((a, b) => {
      switch (sortMode) {
        case 'manual':
          return (a.sortOrder ?? 0) - (b.sortOrder ?? 0)
        case 'name':
          return a.name.localeCompare(b.name, 'zh-CN')
        case 'plays':
          return b.playCount - a.playCount
        case 'duration':
          return b.durationSec - a.durationSec
        default:
          return b.createdAtUtc < a.createdAtUtc ? -1 : b.createdAtUtc > a.createdAtUtc ? 1 : 0
      }
    })
  }, [clips, selectedFilter, searchQuery, sortMode])

  useEffect(() => {
    if (filteredClips.length === 0) {
      if (selectMode) setSelectMode(false)
      setSelectedIds((prev) => (prev.size > 0 ? new Set() : prev))
      lastSelectedIdRef.current = null
      return
    }
    const existing = new Set(filteredClips.map((c) => c.id))
    setSelectedIds((prev) => {
      let changed = false
      const next = new Set<string>()
      for (const id of prev) {
        if (existing.has(id)) next.add(id)
        else changed = true
      }
      return changed ? next : prev
    })
  }, [filteredClips, selectMode])

  useLayoutEffect(() => {
    if (!ctxMounted || !shownCtx) {
      setCtxPos(null)
      return
    }
    const el = ctxMenuRef.current
    const w = el?.offsetWidth ?? 216
    const h = el?.offsetHeight ?? (showMoveMenu ? 420 : 350)
    setCtxPos({
      left: Math.max(8, Math.min(shownCtx.x, window.innerWidth - w - 8)),
      top: Math.max(8, Math.min(shownCtx.y, window.innerHeight - h - 8)),
    })
  }, [ctxMounted, shownCtx, showMoveMenu, filteredClips.length, categories.length])

  // In views that mix categories, each sound says which one it is in words too, not only by color.
  const mixedView = selectedFilter === 'all' || selectedFilter === 'favorites'
  const categoryNames = useMemo(() => new Map(categories.map((c) => [c.id, c.name])), [categories])

  // Plays what is on screen, in the order shown (current filter, search and sort).
  const playAll = (startClipId?: string) =>
    void startPlaylist(
      filteredClips.map((c) => c.id),
      selectedFilter === 'all' || selectedFilter === 'favorites' ? null : selectedFilter,
      startClipId
    )

  const playRandom = () => {
    if (filteredClips.length === 0) return
    const candidates =
      filteredClips.length > 1
        ? filteredClips.filter((c) => c.id !== lastRandomIdRef.current)
        : filteredClips
    const picked = candidates[Math.floor(Math.random() * candidates.length)]
    if (!picked) return
    lastRandomIdRef.current = picked.id
    void playClip(picked.id, false)
  }

  const handleReorderDrop = useCallback(
    (draggedId: string, targetId: string) => {
      const visibleIds = filteredClips.map((c) => c.id)
      const from = visibleIds.indexOf(draggedId)
      const to = visibleIds.indexOf(targetId)
      if (from < 0 || to < 0 || from === to) return
      visibleIds.splice(from, 1)
      visibleIds.splice(to, 0, draggedId)
      const visibleSet = new Set(visibleIds)
      const restIds = clips.filter((c) => !visibleSet.has(c.id)).map((c) => c.id)
      if (sortMode !== 'manual') setSortMode('manual')
      void reorderClips([...visibleIds, ...restIds])
    },
    [filteredClips, clips, sortMode, setSortMode, reorderClips],
  )

  const handleContextMenu = useCallback((e: React.MouseEvent, clip: SoundClip) => {
    e.preventDefault()
    setShowMoveMenu(false)
    ctxOpenerRef.current = e.currentTarget as HTMLElement
    // The Menu key and Shift+F10 fire contextmenu with no pointer; anchor to the pad instead.
    const fromKeyboard = (e.nativeEvent as PointerEvent).pointerType === '' || (e.clientX === 0 && e.clientY === 0)
    if (fromKeyboard) {
      const rect = (e.currentTarget as HTMLElement).getBoundingClientRect()
      setCtxMenu({ x: rect.left + 12, y: rect.top + Math.min(rect.height, 40), clip })
    } else {
      setCtxMenu({ x: e.clientX, y: e.clientY, clip })
    }
  }, [])

  const handleToggleSelect = useCallback(
    (clipId: string, shiftKey: boolean) => {
      setSelectMode(true)
      setSelectedIds((prev) => {
        const next = new Set(prev)
        if (shiftKey && lastSelectedIdRef.current) {
          const ids = filteredClips.map((c) => c.id)
          const a = ids.indexOf(lastSelectedIdRef.current)
          const b = ids.indexOf(clipId)
          if (a >= 0 && b >= 0) {
            const [lo, hi] = a <= b ? [a, b] : [b, a]
            for (let i = lo; i <= hi; i++) next.add(ids[i])
            return next
          }
        }
        if (next.has(clipId)) next.delete(clipId)
        else next.add(clipId)
        return next
      })
      lastSelectedIdRef.current = clipId
    },
    [filteredClips],
  )

  const selectedArray = useMemo(() => Array.from(selectedIds), [selectedIds])

  const title =
    selectedFilter === 'all'
      ? t.allSounds
      : selectedFilter === 'favorites'
        ? t.favorites
        : (categories.find((c) => c.id === selectedFilter)?.name ?? t.allSounds)

  // "No sounds yet" is only true for an empty library. An empty category or a search miss is a
  // different situation and needs different copy and a different next action.
  const emptyState: 'library' | 'search' | 'favorites' | 'category' =
    clips.length === 0
      ? 'library'
      : searchQuery.trim() !== ''
        ? 'search'
        : selectedFilter === 'favorites'
          ? 'favorites'
          : 'category'

  const menuItem = 'w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-(length:--fs-12-5) text-primary hover-surface cursor-pointer'

  return (
    <main onClick={() => setCtxMenu(null)} className="flex-1 flex flex-col min-w-0 bg-app overflow-hidden relative">
      {/* Header */}
      <div className="px-4 lg:px-6 pt-4 lg:pt-5 pb-3 flex flex-col shrink-0">
        <Collapse open={!hasVirtualMic}>
          <div className="pb-4">
            <div className="panel pl-3.5 pr-2 py-2 flex items-center justify-between gap-4">
              <div className="flex items-center gap-3 min-w-0">
                <TriangleAlert className="w-4 h-4 text-warning shrink-0" />
                <span className="text-(length:--fs-12-5) text-primary truncate">{t.noVirtualBannerTitle}</span>
              </div>
              <button type="button" onClick={() => setShowRoutingModal(true)} className="btn btn-outline h-7 shrink-0">
                {t.installDriver}
              </button>
            </div>
          </div>
        </Collapse>

        <div className="flex items-end justify-between gap-4 flex-wrap">
          <div className="flex items-baseline gap-2.5 min-w-0">
            <h1 className="text-(length:--fs-20) font-semibold tracking-[-0.015em] text-primary truncate">{title}</h1>
            <span className="text-(length:--fs-12-5) text-muted tnum">
              {t.soundsCount(filteredClips.length)}
            </span>
            {filteredClips.length > 1 && (
              <>
                <button
                  type="button"
                  onClick={() => playAll()}
                  title={t.playAllHint}
                  className="self-center ml-1 h-7 px-2.5 rounded-md flex items-center gap-1.5 text-(length:--fs-12) text-secondary hover:text-primary hover-surface cursor-pointer"
                >
                  <ListMusic className="w-3.5 h-3.5" />
                  <span>{t.playAll}</span>
                </button>
                <button
                  type="button"
                  onClick={playRandom}
                  title={t.playRandomHint}
                  className="self-center h-7 px-2.5 rounded-md flex items-center gap-1.5 text-(length:--fs-12) text-secondary hover:text-primary hover-surface cursor-pointer"
                >
                  <Dices className="w-3.5 h-3.5" />
                  <span>{t.playRandom}</span>
                </button>
              </>
            )}
          </div>

          <div className="flex items-center gap-2">
            <label className="field flex items-center gap-2 w-[180px] lg:w-[240px] cursor-text pr-1.5">
              <Search className="w-3.5 h-3.5 text-muted shrink-0" />
              <input
                ref={searchInputRef}
                type="text"
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.target.value)}
                onFocus={() => setSearchFocused(true)}
                onBlur={() => setSearchFocused(false)}
                onKeyDown={(e) => {
                  if (e.key === 'Escape' && searchQuery) {
                    e.stopPropagation()
                    setSearchQuery('')
                  }
                }}
                placeholder={t.searchPlaceholder}
                className="flex-1 min-w-0 bg-transparent outline-none text-(length:--fs-12-5) text-primary placeholder:text-[var(--text-muted)]"
              />
              {!searchQuery && !searchFocused && (
                <span className="keycap !h-[18px] !text-(length:--fs-10) shrink-0 pointer-events-none" aria-hidden>
                  Ctrl+F
                </span>
              )}
              {searchQuery && (
                <button
                  type="button"
                  onClick={() => setSearchQuery('')}
                  title={t.clearSearch}
                  className="icon-btn w-5 h-5 shrink-0"
                >
                  <X className="w-3 h-3" />
                </button>
              )}
            </label>

            <Select
              value={sortMode}
              onChange={(v) => setSortMode(v as SortMode)}
              leading={<ArrowUpDown className="w-3.5 h-3.5" />}
              className="w-[152px]"
            >
              <option value="recent">{t.sortRecent}</option>
              <option value="manual">{t.sortManual}</option>
              <option value="name">{t.sortName}</option>
              <option value="plays">{t.sortPlays}</option>
              <option value="duration">{t.sortDuration}</option>
            </Select>

            <div className="seg">
              <button
                type="button"
                data-active={viewMode === 'grid'}
                onClick={() => void updateSettings({ viewMode: 'grid' }, true)}
                title={t.viewGrid}
                aria-label={t.viewGrid}
                className="seg-item !px-2"
              >
                <LayoutGrid className="w-3.5 h-3.5" />
              </button>
              <button
                type="button"
                data-active={viewMode === 'list'}
                onClick={() => void updateSettings({ viewMode: 'list' }, true)}
                title={t.viewList}
                aria-label={t.viewList}
                className="seg-item !px-2"
              >
                <List className="w-3.5 h-3.5" />
              </button>
            </div>

            <div className="seg" role="radiogroup" aria-label={t.padDensityLabel}>
              {PAD_DENSITIES.map((d) => {
                const active = padDensity === d
                const label = t.padDensityHint(t.padDensities[d])
                return (
                  <button
                    key={d}
                    type="button"
                    role="radio"
                    aria-checked={active}
                    data-active={active}
                    onClick={() => void updateSettings({ padDensity: d }, true)}
                    title={label}
                    aria-label={label}
                    className="seg-item !px-2"
                  >
                    <DensityIcon density={d} list={viewMode === 'list'} />
                  </button>
                )
              })}
            </div>

            <button
              type="button"
              data-active={showPadWaveforms}
              onClick={() => void updateSettings({ showPadWaveforms: !showPadWaveforms }, true)}
              title={t.toggleWaveforms}
              className="icon-btn w-[30px] h-[30px] border border-strong bg-surface"
            >
              <AudioLines className="w-3.5 h-3.5" />
            </button>

            {filteredClips.length > 0 && (
              <button
                type="button"
                data-active={selectMode}
                onClick={() => {
                  if (selectMode) {
                    setSelectMode(false)
                    setSelectedIds(new Set())
                    lastSelectedIdRef.current = null
                  } else {
                    setSelectMode(true)
                  }
                }}
                title={t.batchSelect}
                aria-label={t.batchSelect}
                className={`icon-btn w-[30px] h-[30px] border ${
                  selectMode ? 'border-[var(--accent)] text-accent bg-[var(--accent-soft)]/30' : 'border-strong bg-surface'
                }`}
              >
                <CheckSquare className="w-3.5 h-3.5" />
              </button>
            )}
          </div>
        </div>

        <Collapse open={selectMode}>
          <div className="pt-4">
          <div className="panel px-3 py-2 flex flex-wrap items-center gap-2">
            <span className="text-(length:--fs-12-5) font-medium text-primary tnum">{t.batchSelected(selectedArray.length)}</span>
            <button
              type="button"
              onClick={() => setSelectedIds(new Set(filteredClips.map((c) => c.id)))}
              className="btn btn-outline h-7 text-(length:--fs-12)"
            >
              {t.batchSelectAll}
            </button>
            {selectedArray.length > 0 && (
              <button
                type="button"
                onClick={() => setSelectedIds(new Set())}
                className="btn btn-ghost h-7 text-(length:--fs-12)"
              >
                {t.batchClear}
              </button>
            )}
            <div className="w-px h-4 bg-[var(--border-subtle)] mx-0.5" />
            {categories.length > 1 && (
              <Select
                size="sm"
                value=""
                onChange={(categoryId) => {
                  if (categoryId && selectedArray.length > 0) {
                    void batchUpdateClips(selectedArray, { categoryId })
                  }
                }}
                className="w-[152px]"
                title={t.batchMoveTo}
              >
                <option value="" disabled>
                  {t.batchMoveTo}
                </option>
                {categories.map((cat) => (
                  <option key={cat.id} value={cat.id}>
                    {cat.name}
                  </option>
                ))}
              </Select>
            )}
            <Select
              size="sm"
              value=""
              onChange={(pm) => {
                if (pm && selectedArray.length > 0) {
                  void batchUpdateClips(selectedArray, { playMode: pm as PlayMode })
                }
              }}
              className="w-[144px]"
              title={t.batchSetPlayMode}
            >
              <option value="" disabled>
                {t.batchSetPlayMode}
              </option>
              {(['Overlap', 'Restart', 'Exclusive', 'Hold'] as PlayMode[]).map((m) => (
                <option key={m} value={m}>
                  {t.playModes[m]}
                </option>
              ))}
            </Select>
            <button
              type="button"
              disabled={selectedArray.length === 0}
              onClick={() => {
                const anyUnlooped = filteredClips.some((c) => selectedIds.has(c.id) && !c.loop)
                void batchUpdateClips(selectedArray, { loop: anyUnlooped })
              }}
              className="btn btn-outline h-7 text-(length:--fs-12) disabled:opacity-40"
            >
              <Repeat className="w-3.5 h-3.5" />
              <span>{filteredClips.some((c) => selectedIds.has(c.id) && !c.loop) ? t.batchLoopOn : t.batchLoopOff}</span>
            </button>
            <button
              type="button"
              disabled={selectedArray.length === 0 || normalizingSelected}
              onClick={() => {
                setNormalizingSelected(true)
                void normalizeSelectedClips(selectedArray).finally(() => setNormalizingSelected(false))
              }}
              className="btn btn-outline h-7 text-(length:--fs-12) disabled:opacity-40"
            >
              {normalizingSelected ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Sparkles className="w-3.5 h-3.5 text-accent" />}
              <span>{t.batchNormalize}</span>
            </button>
            <button
              type="button"
              disabled={selectedArray.length === 0}
              onClick={() => {
                if (!confirmBatchDelete) {
                  setConfirmBatchDelete(true)
                  window.clearTimeout(confirmDeleteTimerRef.current)
                  confirmDeleteTimerRef.current = window.setTimeout(() => setConfirmBatchDelete(false), 3000)
                  return
                }
                window.clearTimeout(confirmDeleteTimerRef.current)
                setConfirmBatchDelete(false)
                void batchDeleteClips(selectedArray).then((n) => {
                  if (n > 0) setSelectedIds(new Set())
                })
              }}
              className={`btn h-7 text-(length:--fs-12) disabled:opacity-40 ${confirmBatchDelete ? 'btn-danger' : 'btn-danger-soft'}`}
            >
              <Trash2 className="w-3.5 h-3.5" />
              <span>{confirmBatchDelete ? t.batchDeleteConfirm(selectedArray.length) : t.batchDelete}</span>
            </button>
            <button
              type="button"
              onClick={() => {
                setSelectMode(false)
                setSelectedIds(new Set())
                lastSelectedIdRef.current = null
              }}
              className="ml-auto btn btn-ghost h-7 text-(length:--fs-12)"
            >
              <X className="w-3.5 h-3.5" />
              <span>{t.batchDone}</span>
            </button>
          </div>
          </div>
        </Collapse>
      </div>

      {/* Pads */}
      <div className="flex-1 overflow-y-auto px-4 lg:px-6 pt-1 pb-6">
        {filteredClips.length === 0 ? (
          <div key="empty" className="h-full min-h-[300px] flex flex-col items-center justify-center text-center max-w-sm mx-auto animate-panel-in">
            {emptyState === 'search' ? (
              <>
                <div className="w-12 h-12 rounded-xl panel flex items-center justify-center mb-4">
                  <Search className="w-5 h-5 text-secondary" />
                </div>
                <h3 className="text-(length:--fs-15) font-semibold text-primary">{t.emptySearchTitle(searchQuery.trim())}</h3>
                <div className="mt-5">
                  <button type="button" onClick={() => setSearchQuery('')} className="btn btn-outline">
                    <X className="w-3.5 h-3.5" />
                    <span>{t.clearSearch}</span>
                  </button>
                </div>
              </>
            ) : emptyState === 'favorites' ? (
              <>
                <div className="w-12 h-12 rounded-xl panel flex items-center justify-center mb-4">
                  <Star className="w-5 h-5 text-secondary" />
                </div>
                <h3 className="text-(length:--fs-15) font-semibold text-primary">{t.emptyFavoritesTitle}</h3>
                <p className="text-(length:--fs-12-5) text-secondary mt-1.5 leading-relaxed">{t.emptyFavoritesSubtitle}</p>
              </>
            ) : emptyState === 'category' ? (
              <>
                <div className="w-12 h-12 rounded-xl panel flex items-center justify-center mb-4">
                  <Upload className="w-5 h-5 text-secondary" />
                </div>
                <h3 className="text-(length:--fs-15) font-semibold text-primary">{t.emptyCategoryTitle(title)}</h3>
                <p className="text-(length:--fs-12-5) text-secondary mt-1.5 leading-relaxed">{t.emptyCategorySubtitle}</p>
                <div className="mt-5">
                  <button type="button" onClick={() => void importClipsDialog()} className="btn btn-primary">
                    <Plus className="w-4 h-4" />
                    <span>{t.importHere}</span>
                  </button>
                </div>
              </>
            ) : (
              <>
                <div className="w-12 h-12 rounded-xl panel flex items-center justify-center mb-4">
                  <Upload className="w-5 h-5 text-secondary" />
                </div>
                <h3 className="text-(length:--fs-15) font-semibold text-primary">{t.emptyTitle}</h3>
                <p className="text-(length:--fs-12-5) text-secondary mt-1.5 leading-relaxed">{t.emptySubtitle}</p>
                <div className="mt-5 flex items-center gap-2">
                  <button type="button" onClick={() => void importClipsDialog()} className="btn btn-primary">
                    <Plus className="w-4 h-4" />
                    <span>{t.importAudio}</span>
                  </button>
                  <button type="button" onClick={() => void generateDemoClips()} className="btn btn-outline">
                    <Sparkles className="w-3.5 h-3.5 text-accent" />
                    <span>{t.generateDemos}</span>
                  </button>
                </div>
              </>
            )}
          </div>
        ) : viewMode === 'grid' ? (
          <div
            key="grid"
            className={`grid animate-panel-in ${
              padDensity === 'compact'
                ? 'grid-cols-[repeat(auto-fill,minmax(144px,1fr))] gap-2'
                : padDensity === 'spacious'
                  ? 'grid-cols-[repeat(auto-fill,minmax(236px,1fr))] gap-3.5'
                  : 'grid-cols-[repeat(auto-fill,minmax(188px,1fr))] gap-3'
            }`}
          >
            {filteredClips.map((clip) => (
              <SoundPadCard
                key={clip.id}
                clip={clip}
                viewMode="grid"
                density={padDensity}
                showWaveform={showPadWaveforms}
                selectMode={selectMode}
                selected={selectedIds.has(clip.id)}
                onToggleSelect={handleToggleSelect}
                onContextMenu={handleContextMenu}
                onReorderDrop={handleReorderDrop}
                categoryName={mixedView ? categoryNames.get(clip.categoryId) : undefined}
              />
            ))}
          </div>
        ) : (
          <div
            key="list"
            className={`flex flex-col animate-panel-in ${
              padDensity === 'compact' ? 'gap-1' : padDensity === 'spacious' ? 'gap-2' : 'gap-1.5'
            }`}
          >
            {filteredClips.map((clip) => (
              <SoundPadCard
                key={clip.id}
                clip={clip}
                viewMode="list"
                density={padDensity}
                showWaveform={showPadWaveforms}
                selectMode={selectMode}
                selected={selectedIds.has(clip.id)}
                onToggleSelect={handleToggleSelect}
                onContextMenu={handleContextMenu}
                onReorderDrop={handleReorderDrop}
                categoryName={mixedView ? categoryNames.get(clip.categoryId) : undefined}
              />
            ))}
          </div>
        )}
      </div>

      {/* Context Menu */}
      {ctxMounted && shownCtx && createPortal(
        <div
          ref={ctxMenuRef}
          role="menu"
          aria-label={shownCtx.clip.name}
          onKeyDown={handleCtxMenuKeyDown}
          data-state={ctxState}
          style={{
            left: ctxPos?.left ?? Math.max(8, Math.min(shownCtx.x, window.innerWidth - 224)),
            top: ctxPos?.top ?? Math.max(8, Math.min(shownCtx.y, window.innerHeight - 360)),
            boxShadow: 'var(--shadow-pop)',
          }}
          className={`select-pop fixed z-50 min-w-[216px] w-auto max-w-[280px] max-h-[calc(100vh-16px)] overflow-y-auto p-1 rounded-[10px] bg-elevated outline-none ${
            ctxState === 'exit' ? 'pointer-events-none' : ''
          }`}
          onClick={(e) => e.stopPropagation()}
        >
          <div className="px-2.5 pt-1.5 pb-1 text-(length:--fs-11) text-muted truncate">{shownCtx.clip.name}</div>
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              void playClip(shownCtx.clip.id, false)
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <Play className="w-3.5 h-3.5 text-secondary" />
            <span>{t.play}</span>
          </button>
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              void playClip(shownCtx.clip.id, true)
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <Headphones className="w-3.5 h-3.5 text-secondary" />
            <span>{t.preview}</span>
          </button>
          {filteredClips.length > 1 && (
            <button
              type="button"
              role="menuitem"
              onClick={() => {
                playAll(shownCtx.clip.id)
                setCtxMenu(null)
              }}
              className={menuItem}
            >
              <ListMusic className="w-3.5 h-3.5 text-secondary" />
              <span>{t.playFromHere}</span>
            </button>
          )}
          <div className="my-1 mx-1 border-t border-subtle" />
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              void updateClip({ ...shownCtx.clip, favorite: !shownCtx.clip.favorite })
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <Star className={`w-3.5 h-3.5 ${shownCtx.clip.favorite ? 'text-warning fill-current' : 'text-secondary'}`} />
            <span>{shownCtx.clip.favorite ? t.favoriteRemove : t.favoriteAdd}</span>
          </button>
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              void updateClip({ ...shownCtx.clip, loop: !shownCtx.clip.loop })
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <Repeat className={`w-3.5 h-3.5 ${shownCtx.clip.loop ? 'text-accent' : 'text-secondary'}`} />
            <span className="flex-1 text-left">{shownCtx.clip.loop ? t.loopOff : t.loopOn}</span>
            {shownCtx.clip.loop && <Check className="w-3.5 h-3.5 text-accent" />}
          </button>
          {categories.length > 1 && (
            <>
              <button
                type="button"
                role="menuitem"
                onClick={() => setShowMoveMenu((v) => !v)}
                className={menuItem}
              >
                <FolderInput className="w-3.5 h-3.5 text-secondary" />
                <span className="flex-1 text-left">{t.moveToCategory}</span>
                {showMoveMenu ? <ChevronDown className="w-3.5 h-3.5 text-muted" /> : <ChevronRight className="w-3.5 h-3.5 text-muted" />}
              </button>
              <Collapse open={showMoveMenu}>
                <div className="pl-2 pr-0.5 py-0.5 max-h-[140px] overflow-y-auto flex flex-col gap-0.5">
                  {categories.map((cat) => {
                    const current = shownCtx.clip.categoryId === cat.id
                    return (
                      <button
                        key={cat.id}
                        type="button"
                        role="menuitemradio"
                        aria-checked={current}
                        onClick={() => {
                          if (!current) {
                            void updateClip({ ...shownCtx.clip, categoryId: cat.id })
                          }
                          setCtxMenu(null)
                        }}
                        className="w-full h-7 px-2 rounded-md flex items-center gap-2 text-(length:--fs-12) text-primary hover-surface cursor-pointer"
                      >
                        <CategoryIcon cat={cat} className="w-3.5 h-3.5 shrink-0" />
                        <span className="flex-1 text-left truncate">{cat.name}</span>
                        {current && <Check className="w-3 h-3 text-accent shrink-0" />}
                      </button>
                    )
                  })}
                </div>
              </Collapse>
            </>
          )}
          <div className="my-1 mx-1 border-t border-subtle" />
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              setEditingClipId(shownCtx.clip.id)
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <SlidersHorizontal className="w-3.5 h-3.5 text-secondary" />
            <span>{t.edit}</span>
          </button>
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              void duplicateClip(shownCtx.clip.id)
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <Copy className="w-3.5 h-3.5 text-secondary" />
            <span>{t.duplicate}</span>
          </button>
          <div className="my-1 mx-1 border-t border-subtle" />
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              void deleteClip(shownCtx.clip.id)
              setCtxMenu(null)
            }}
            className="w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-(length:--fs-12-5) text-danger hover:bg-danger-soft cursor-pointer"
          >
            <Trash2 className="w-3.5 h-3.5" />
            <span>{t.delete}</span>
          </button>
        </div>,
        document.body
      )}
    </main>
  )
}
