import { useMemo, useState } from 'react'
import {
  AlertCircle,
  ArrowUpDown,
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
import type { SoundClip, SortMode } from '../types/voxdeck'
import { SoundPadCard } from './SoundPadCard'

export function SoundboardView() {
  const settings = useVoxDeckStore((s) => s.settings)
  const clips = useVoxDeckStore((s) => s.clips)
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
  const t = useT(settings.language)

  const hasVirtualMic = devices.virtualPairs.some((p) => p.renderDevice !== null)

  const filteredClips = useMemo(() => {
    const q = searchQuery.trim().toLowerCase()
    let list = clips.filter((c) => {
      if (selectedFilter === 'favorites' && !c.favorite) return false
      if (selectedFilter !== 'all' && selectedFilter !== 'favorites' && c.categoryId !== selectedFilter)
        return false
      if (q) {
        return (
          c.name.toLowerCase().includes(q) ||
          c.hotkey.toLowerCase().includes(q)
        )
      }
      return true
    })

    list = [...list].sort((a, b) => {
      switch (sortMode) {
        case 'name':
          return a.name.localeCompare(b.name, 'zh-CN')
        case 'plays':
          return b.playCount - a.playCount
        case 'duration':
          return b.durationSec - a.durationSec
        default:
          return new Date(b.createdAtUtc).getTime() - new Date(a.createdAtUtc).getTime()
      }
    })
    return list
  }, [clips, selectedFilter, searchQuery, sortMode])

  return (
    <main
      onClick={() => setCtxMenu(null)}
      className="flex-1 flex flex-col min-w-0 bg-app overflow-hidden relative"
    >
      {/* Non-blocking Driver Onboarding Banner if no virtual cable installed */}
      {!hasVirtualMic && (
        <div className="mx-5 mt-4 p-3.5 rounded-xl border border-amber-500/35 bg-amber-500/10 flex items-center justify-between gap-4">
          <div className="flex items-start gap-3">
            <AlertCircle className="w-5 h-5 text-amber-400 shrink-0 mt-0.5" />
            <div>
              <div className="text-xs font-semibold text-amber-300">{t.noVirtualBannerTitle}</div>
              <div className="text-[11px] text-secondary mt-0.5">{t.noVirtualBannerDesc}</div>
            </div>
          </div>
          <button
            type="button"
            onClick={() => setShowRoutingModal(true)}
            className="px-3.5 py-1.5 rounded-lg bg-amber-500 hover:bg-amber-400 text-slate-950 text-xs font-semibold shrink-0 cursor-pointer"
          >
            {t.oneClickSetup}
          </button>
        </div>
      )}

      {/* Toolbar */}
      <div className="px-5 py-3.5 flex flex-wrap items-center justify-between gap-3 border-b border-subtle shrink-0">
        <div className="relative flex-1 min-w-[200px] max-w-md">
          <Search className="w-4 h-4 text-muted absolute left-3 top-1/2 -translate-y-1/2" />
          <input
            type="text"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            placeholder={t.searchPlaceholder}
            className="w-full pl-9 pr-3 py-1.5 rounded-xl bg-surface border border-subtle focus:border-indigo-500/70 text-xs text-primary outline-none transition-colors"
          />
        </div>

        <div className="flex items-center gap-2">
          <div className="flex items-center gap-1.5 px-2.5 py-1.5 rounded-xl bg-surface border border-subtle text-xs text-secondary">
            <ArrowUpDown className="w-3.5 h-3.5 text-muted" />
            <select
              value={sortMode}
              onChange={(e) => setSortMode(e.target.value as SortMode)}
              className="bg-transparent outline-none text-xs text-primary cursor-pointer"
            >
              <option value="recent" className="bg-slate-900">{t.sortRecent}</option>
              <option value="name" className="bg-slate-900">{t.sortName}</option>
              <option value="plays" className="bg-slate-900">{t.sortPlays}</option>
              <option value="duration" className="bg-slate-900">{t.sortDuration}</option>
            </select>
          </div>

          <div className="flex items-center rounded-xl bg-surface border border-subtle p-0.5">
            <button
              type="button"
              onClick={() => void updateSettings({ viewMode: 'grid' })}
              className={`p-1.5 rounded-lg cursor-pointer ${
                settings.viewMode === 'grid' ? 'bg-indigo-600 text-white' : 'text-secondary hover:text-primary'
              }`}
            >
              <LayoutGrid className="w-3.5 h-3.5" />
            </button>
            <button
              type="button"
              onClick={() => void updateSettings({ viewMode: 'list' })}
              className={`p-1.5 rounded-lg cursor-pointer ${
                settings.viewMode === 'list' ? 'bg-indigo-600 text-white' : 'text-secondary hover:text-primary'
              }`}
            >
              <List className="w-3.5 h-3.5" />
            </button>
          </div>

          <button
            type="button"
            onClick={() => void importClipsDialog()}
            className="px-3 py-1.5 rounded-xl bg-surface border border-strong hover-surface text-xs font-medium text-primary flex items-center gap-1.5 cursor-pointer"
          >
            <Plus className="w-3.5 h-3.5 text-indigo-400" />
            <span>{t.importAudio}</span>
          </button>
        </div>
      </div>

      {/* Soundboard Grid / Empty State */}
      <div className="flex-1 overflow-y-auto p-5">
        {filteredClips.length === 0 ? (
          <div className="h-full min-h-[280px] flex flex-col items-center justify-center text-center max-w-md mx-auto">
            <div className="w-16 h-16 rounded-2xl bg-indigo-500/10 border border-indigo-500/25 flex items-center justify-center mb-4">
              <Upload className="w-7 h-7 text-indigo-400" />
            </div>
            <h3 className="text-base font-semibold text-primary">{t.emptyTitle}</h3>
            <p className="text-xs text-secondary mt-1.5 leading-relaxed">{t.emptySubtitle}</p>
            <div className="mt-5 flex items-center gap-3">
              <button
                type="button"
                onClick={() => void importClipsDialog()}
                className="px-4 py-2 rounded-xl bg-indigo-600 hover:bg-indigo-500 text-white text-xs font-semibold flex items-center gap-2 cursor-pointer"
              >
                <Plus className="w-4 h-4" />
                <span>{t.importAudio}</span>
              </button>
              <button
                type="button"
                onClick={() => void generateDemoClips()}
                className="px-4 py-2 rounded-xl border border-emerald-500/35 bg-emerald-500/10 hover:bg-emerald-500/20 text-emerald-400 text-xs font-semibold flex items-center gap-2 cursor-pointer"
              >
                <Sparkles className="w-4 h-4" />
                <span>{t.generateDemos}</span>
              </button>
            </div>
          </div>
        ) : settings.viewMode === 'grid' ? (
          <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-4 xl:grid-cols-5 gap-3.5">
            {filteredClips.map((clip) => (
              <SoundPadCard
                key={clip.id}
                clip={clip}
                viewMode="grid"
                activeVoice={activeVoices.find((v) => v.clipId === clip.id && !v.isLocalPreviewOnly)}
                onContextMenu={(e, c) => {
                  e.preventDefault()
                  setCtxMenu({ x: e.clientX, y: e.clientY, clip: c })
                }}
              />
            ))}
          </div>
        ) : (
          <div className="space-y-2 max-w-4xl">
            {filteredClips.map((clip) => (
              <SoundPadCard
                key={clip.id}
                clip={clip}
                viewMode="list"
                activeVoice={activeVoices.find((v) => v.clipId === clip.id && !v.isLocalPreviewOnly)}
                onContextMenu={(e, c) => {
                  e.preventDefault()
                  setCtxMenu({ x: e.clientX, y: e.clientY, clip: c })
                }}
              />
            ))}
          </div>
        )}
      </div>

      {/* Context Menu */}
      {ctxMenu && (
        <div
          style={{
            left: Math.min(ctxMenu.x, window.innerWidth - 200),
            top: Math.min(ctxMenu.y, window.innerHeight - 210),
          }}
          className="fixed z-50 w-48 py-1.5 rounded-xl bg-elevated border border-strong shadow-2xl text-xs"
          onClick={(e) => e.stopPropagation()}
        >
          <button
            type="button"
            onClick={() => {
              void playClip(ctxMenu.clip.id, false)
              setCtxMenu(null)
            }}
            className="w-full px-3 py-2 flex items-center gap-2.5 text-primary hover-surface cursor-pointer"
          >
            <Play className="w-3.5 h-3.5 text-indigo-400" />
            <span>{t.playToMic}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              void playClip(ctxMenu.clip.id, true)
              setCtxMenu(null)
            }}
            className="w-full px-3 py-2 flex items-center gap-2.5 text-primary hover-surface cursor-pointer"
          >
            <Headphones className="w-3.5 h-3.5 text-emerald-400" />
            <span>{t.localPreview}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              setEditingClipId(ctxMenu.clip.id)
              setCtxMenu(null)
            }}
            className="w-full px-3 py-2 flex items-center gap-2.5 text-primary hover-surface cursor-pointer"
          >
            <SlidersHorizontal className="w-3.5 h-3.5 text-sky-400" />
            <span>{t.editTrim}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              void duplicateClip(ctxMenu.clip.id)
              setCtxMenu(null)
            }}
            className="w-full px-3 py-2 flex items-center gap-2.5 text-primary hover-surface cursor-pointer"
          >
            <Copy className="w-3.5 h-3.5 text-secondary" />
            <span>{t.duplicate}</span>
          </button>
          <div className="my-1 border-t border-subtle" />
          <button
            type="button"
            onClick={() => {
              void deleteClip(ctxMenu.clip.id)
              setCtxMenu(null)
            }}
            className="w-full px-3 py-2 flex items-center gap-2.5 text-rose-400 hover:bg-rose-500/15 cursor-pointer"
          >
            <Trash2 className="w-3.5 h-3.5" />
            <span>{t.delete}</span>
          </button>
        </div>
      )}
    </main>
  )
}
