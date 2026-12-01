import { useCallback, useEffect, useMemo, useState } from 'react'
import {
  ArrowUpDown,
  ChevronDown,
  Copy,
  Headphones,
  LayoutGrid,
  List,
  Play,
  Plus,
  Search,
  SlidersHorizontal,
  Sparkles,
  Trash2,
  Upload,
} from 'lucide-react'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { ActiveVoiceState, SoundClip, SortMode } from '../types/voxdeck'
import { SoundPadCard } from './SoundPadCard'

export function SoundboardView() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const viewMode = useVoxDeckStore((s) => s.settings.viewMode)
  const clips = useVoxDeckStore((s) => s.clips)
  const categories = useVoxDeckStore((s) => s.categories)
  const devices = useVoxDeckStore((s) => s.devices)
  const activeVoices = useVoxDeckStore((s) => s.activeVoices)
  const selectedFilter = useVoxDeckStore((s) => s.selectedFilter)
  const searchQuery = useVoxDeckStore((s) => s.searchQuery)
  const sortMode = useVoxDeckStore((s) => s.sortMode)

  const setSearchQuery = useVoxDeckStore((s) => s.setSearchQuery)
  const setSortMode = useVoxDeckStore((s) => s.setSortMode)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const importClipsDialog = useVoxDeckStore((s) => s.importClipsDialog)
  const generateDemoClips = useVoxDeckStore((s) => s.generateDemoClips)
  const playClip = useVoxDeckStore((s) => s.playClip)
  const duplicateClip = useVoxDeckStore((s) => s.duplicateClip)
  const deleteClip = useVoxDeckStore((s) => s.deleteClip)
  const setEditingClipId = useVoxDeckStore((s) => s.setEditingClipId)
  const setShowRoutingModal = useVoxDeckStore((s) => s.setShowRoutingModal)

  const [ctxMenu, setCtxMenu] = useState<{ x: number; y: number; clip: SoundClip } | null>(null)
  const t = useT(language)

  const hasVirtualMic = devices.virtualPairs.some((p) => p.renderDevice !== null)

  useEffect(() => {
    if (!ctxMenu) return
    const close = (e: KeyboardEvent) => e.key === 'Escape' && setCtxMenu(null)
    window.addEventListener('keydown', close)
    return () => window.removeEventListener('keydown', close)
  }, [ctxMenu])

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

  // One lookup map per tick instead of an O(n·m) find() for every pad.
  const voiceByClip = useMemo(() => {
    const map = new Map<string, ActiveVoiceState>()
    for (const v of activeVoices) {
      if (!v.isLocalPreviewOnly) map.set(v.clipId, v)
    }
    return map
  }, [activeVoices])

  const handleContextMenu = useCallback((e: React.MouseEvent, clip: SoundClip) => {
    e.preventDefault()
    setCtxMenu({ x: e.clientX, y: e.clientY, clip })
  }, [])

  const title =
    selectedFilter === 'all'
      ? t.allSounds
      : selectedFilter === 'favorites'
        ? t.favorites
        : (categories.find((c) => c.id === selectedFilter)?.name ?? t.allSounds)

  const menuItem = 'w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-[12.5px] text-primary hover-surface cursor-pointer'

  return (
    <main onClick={() => setCtxMenu(null)} className="flex-1 flex flex-col min-w-0 bg-app overflow-hidden relative">
      {/* Header */}
      <div className="px-4 lg:px-6 pt-4 lg:pt-5 pb-4 flex flex-col gap-4 shrink-0">
        {!hasVirtualMic && (
          <div className="panel pl-3.5 pr-2 py-2 flex items-center justify-between gap-4">
            <div className="flex items-center gap-3 min-w-0">
              <span className="w-1.5 h-1.5 rounded-full bg-amber-400 shrink-0" />
              <span className="text-[12.5px] text-primary truncate">{t.noVirtualBannerTitle}</span>
            </div>
            <button type="button" onClick={() => setShowRoutingModal(true)} className="btn btn-outline h-7 shrink-0">
              {t.installDriver}
            </button>
          </div>
        )}

        <div className="flex items-end justify-between gap-4 flex-wrap">
          <div className="flex items-baseline gap-2.5 min-w-0">
            <h1 className="text-[18px] font-semibold tracking-tight text-primary truncate">{title}</h1>
            <span className="text-[12.5px] text-muted tnum">
              {t.soundsCount(filteredClips.length)}
            </span>
          </div>

          <div className="flex items-center gap-2">
            <label className="field flex items-center gap-2 w-[180px] lg:w-[240px] cursor-text">
              <Search className="w-3.5 h-3.5 text-muted shrink-0" />
              <input
                type="text"
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.target.value)}
                placeholder={t.searchPlaceholder}
                className="flex-1 min-w-0 bg-transparent outline-none text-[12.5px] text-primary placeholder:text-[var(--text-muted)]"
              />
            </label>

            <label className="field relative flex items-center gap-1.5 pr-7 cursor-pointer">
              <ArrowUpDown className="w-3.5 h-3.5 text-muted shrink-0" />
              <select
                value={sortMode}
                onChange={(e) => setSortMode(e.target.value as SortMode)}
                className="appearance-none bg-transparent outline-none text-[12.5px] text-primary cursor-pointer"
              >
                <option value="recent">{t.sortRecent}</option>
                <option value="name">{t.sortName}</option>
                <option value="plays">{t.sortPlays}</option>
                <option value="duration">{t.sortDuration}</option>
              </select>
              <ChevronDown className="w-3.5 h-3.5 text-muted absolute right-2 pointer-events-none" />
            </label>

            <div className="seg">
              <button
                type="button"
                data-active={viewMode === 'grid'}
                onClick={() => void updateSettings({ viewMode: 'grid' }, true)}
                className="seg-item !px-2"
                
              >
                <LayoutGrid className="w-3.5 h-3.5" />
              </button>
              <button
                type="button"
                data-active={viewMode === 'list'}
                onClick={() => void updateSettings({ viewMode: 'list' }, true)}
                className="seg-item !px-2"
                
              >
                <List className="w-3.5 h-3.5" />
              </button>
            </div>
          </div>
        </div>
      </div>

      {/* Pads */}
      <div className="flex-1 overflow-y-auto px-4 lg:px-6 pb-6">
        {filteredClips.length === 0 ? (
          <div className="h-full min-h-[300px] flex flex-col items-center justify-center text-center max-w-sm mx-auto">
            <div className="w-12 h-12 rounded-xl panel flex items-center justify-center mb-4">
              <Upload className="w-5 h-5 text-secondary" />
            </div>
            <h3 className="text-[15px] font-semibold text-primary">{t.emptyTitle}</h3>
            <p className="text-[12.5px] text-secondary mt-1.5 leading-relaxed">{t.emptySubtitle}</p>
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
          </div>
        ) : viewMode === 'grid' ? (
          <div className="grid grid-cols-[repeat(auto-fill,minmax(188px,1fr))] gap-3">
            {filteredClips.map((clip) => (
              <SoundPadCard
                key={clip.id}
                clip={clip}
                viewMode="grid"
                activeVoice={voiceByClip.get(clip.id)}
                onContextMenu={handleContextMenu}
              />
            ))}
          </div>
        ) : (
          <div className="flex flex-col gap-1.5">
            {filteredClips.map((clip) => (
              <SoundPadCard
                key={clip.id}
                clip={clip}
                viewMode="list"
                activeVoice={voiceByClip.get(clip.id)}
                onContextMenu={handleContextMenu}
              />
            ))}
          </div>
        )}
      </div>

      {/* Context Menu */}
      {ctxMenu && (
        <div
          style={{
            left: Math.min(ctxMenu.x, window.innerWidth - 212),
            top: Math.min(ctxMenu.y, window.innerHeight - 230),
            boxShadow: 'var(--shadow-pop)',
          }}
          className="fixed z-50 w-[200px] p-1 rounded-[10px] bg-elevated"
          onClick={(e) => e.stopPropagation()}
        >
          <div className="px-2.5 pt-1.5 pb-1 text-[11px] text-muted truncate">{ctxMenu.clip.name}</div>
          <button
            type="button"
            onClick={() => {
              void playClip(ctxMenu.clip.id, false)
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <Play className="w-3.5 h-3.5 text-secondary" />
            <span>{t.play}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              void playClip(ctxMenu.clip.id, true)
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <Headphones className="w-3.5 h-3.5 text-secondary" />
            <span>{t.preview}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              setEditingClipId(ctxMenu.clip.id)
              setCtxMenu(null)
            }}
            className={menuItem}
          >
            <SlidersHorizontal className="w-3.5 h-3.5 text-secondary" />
            <span>{t.edit}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              void duplicateClip(ctxMenu.clip.id)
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
            onClick={() => {
              void deleteClip(ctxMenu.clip.id)
              setCtxMenu(null)
            }}
            className="w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-[12.5px] text-rose-400 hover:bg-rose-500/10 cursor-pointer"
          >
            <Trash2 className="w-3.5 h-3.5" />
            <span>{t.delete}</span>
          </button>
        </div>
      )}
    </main>
  )
}
