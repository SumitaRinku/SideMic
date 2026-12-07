import { useCallback, useEffect, useRef, useState } from 'react'
import { Download, FolderInput, FolderOpen, FolderSearch, FolderUp, HardDrive, Loader2, RotateCcw, Trash2, Copy, TriangleAlert } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { formatBytes } from '../lib/format'
import { useSideMicStore } from '../store/useSideMicStore'
import type { LibraryInfo } from '../types/sidemic'
import { Row, Section, StatusNote, Toggle } from './ui'
import { HelpTip } from './HelpTip'

type Busy = 'move' | 'open' | 'reset' | 'relink' | 'consolidate' | 'clean' | 'export' | 'import' | null

/** One problem in the library, with what it means and the single action that fixes it. */
function Issue({
  title,
  hint,
  action,
}: {
  title: string
  hint: string
  action: React.ReactNode
}) {
  return (
    <div className="flex items-center justify-between gap-4 py-2.5 border-t border-subtle first:border-t-0">
      <div className="min-w-0 flex items-start gap-2.5">
        <TriangleAlert className="w-3.5 h-3.5 mt-[3px] text-warning shrink-0" />
        <div className="min-w-0">
          <div className="text-(length:--fs-12-5) text-primary">
            {title}
            <HelpTip>{hint}</HelpTip>
          </div>
        </div>
      </div>
      <div className="shrink-0">{action}</div>
    </div>
  )
}

/**
 * Where the audio library lives, the health of its files, and backup / migration. The library is kept apart from
 * the program's own data so it can sit on another drive or in a synced folder.
 */
export function LibrarySettings() {
  const settings = useSideMicStore((s) => s.settings)
  const clips = useSideMicStore((s) => s.clips)
  const dataDirectory = useSideMicStore((s) => s.dataDirectory)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const showToast = useSideMicStore((s) => s.showToast)
  const setMissingClipIds = useSideMicStore((s) => s.setMissingClipIds)
  const t = useT(settings.language)

  const [info, setInfo] = useState<LibraryInfo | null>(null)
  const [busy, setBusy] = useState<Busy>(null)
  const [includeAudio, setIncludeAudio] = useState(true)
  const [confirmKind, setConfirmKind] = useState<'import' | 'clean' | null>(null)
  const confirmTimer = useRef<number | undefined>(undefined)

  const refresh = useCallback(async () => {
    const next = await callSafe(api.getLibraryInfo())
    if (next) {
      setInfo(next)
      setMissingClipIds(next.missingClipIds ?? [])
    }
  }, [setMissingClipIds])

  // File state follows the sound list: imports, deletes and relinks all change it.
  useEffect(() => {
    void refresh()
  }, [refresh, clips])

  useEffect(() => () => window.clearTimeout(confirmTimer.current), [])

  const run = async <T,>(kind: Exclude<Busy, null>, task: () => Promise<T | undefined>, done?: (r: T) => void) => {
    if (busy) return
    setBusy(kind)
    try {
      const result = await task()
      if (result !== undefined) done?.(result)
    } finally {
      setBusy(null)
      void refresh()
    }
  }

  const armConfirm = (kind: 'import' | 'clean') => {
    setConfirmKind(kind)
    window.clearTimeout(confirmTimer.current)
    confirmTimer.current = window.setTimeout(() => setConfirmKind(null), 3000)
  }

  const spin = (kind: Busy, icon: React.ReactNode) =>
    busy === kind ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : icon

  const handleImport = () => {
    if (confirmKind !== 'import') {
      armConfirm('import')
      return
    }
    setConfirmKind(null)
    window.clearTimeout(confirmTimer.current)
    void run('import', () => callSafe(api.importBackupDialog()), (res) => {
      if (!res.imported) return
      const missing = res.missingCount ?? 0
      showToast(missing > 0 ? t.backupImportedMissing(missing) : t.backupImported)
    })
  }

  const handleClean = () => {
    if (confirmKind !== 'clean') {
      armConfirm('clean')
      return
    }
    setConfirmKind(null)
    window.clearTimeout(confirmTimer.current)
    void run('clean', () => callSafe(api.removeUnusedLibraryFiles()), (res) =>
      showToast(t.libraryCleaned(res.count, formatBytes(res.bytes)))
    )
  }

  const healthy = info && info.missingCount === 0 && info.externalCount === 0 && info.unusedCount === 0

  return (
    <>
      <Section title={t.libraryLocation} help={t.libraryLocationHelp}>

        {info?.locationError && (
          <div className="rounded-lg border border-[var(--warning)]/35 bg-warning-soft px-3 py-2.5 mb-2 flex items-start justify-between gap-3">
            <StatusNote tone="warn">{t.libraryUnreachable(info.locationError)}</StatusNote>
            <button
              type="button"
              disabled={busy !== null}
              onClick={() =>
                void run('reset', () => callSafe(api.resetLibraryLocation()), (res) => res.changed && showToast(t.librarySwitched))
              }
              className="btn btn-outline h-7 shrink-0"
            >
              {t.libraryUseDefaultFromNowOn}
            </button>
          </div>
        )}

        <div className="flex items-center gap-2 pb-1">
          <div className="field flex-1 min-w-0 h-9 flex items-center gap-2.5 !bg-[var(--bg-inset)]" title={info?.directory}>
            <HardDrive className="w-4 h-4 text-muted shrink-0" />
            <span className="flex-1 min-w-0 truncate text-(length:--fs-12-5) text-primary select-text">{info?.directory ?? '…'}</span>
            {info && (
              <span className="chip shrink-0" data-on={!info.isDefault}>
                {info.isDefault ? t.libraryDefaultLocation : t.libraryCustomLocation}
              </span>
            )}
          </div>
          <button
            type="button"
            onClick={() => void callSafe(api.openLibraryFolder())}
            title={t.libraryOpenFolder}
            aria-label={t.libraryOpenFolder}
            className="icon-btn w-9 h-9 border border-strong bg-surface"
          >
            <FolderOpen className="w-4 h-4" />
          </button>
        </div>

        <div className="flex flex-wrap items-center gap-2 pt-2">
          <button
            type="button"
            disabled={busy !== null}
            title={t.libraryMoveHint}
            onClick={() =>
              void run('move', () => callSafe(api.moveLibraryDialog()), (res) => res.changed && showToast(t.libraryMoved))
            }
            className="btn btn-outline"
          >
            {spin('move', <FolderInput className="w-3.5 h-3.5" />)}
            <span>{t.libraryMove}</span>
          </button>
          <button
            type="button"
            disabled={busy !== null}
            title={t.libraryOpenExistingHint}
            onClick={() =>
              void run('open', () => callSafe(api.openLibraryDialog()), (res) => res.changed && showToast(t.librarySwitched))
            }
            className="btn btn-ghost"
          >
            {spin('open', <FolderOpen className="w-3.5 h-3.5" />)}
            <span>{t.libraryOpenExisting}</span>
          </button>
          {info && !info.isDefault && !info.locationError && (
            <button
              type="button"
              disabled={busy !== null}
              title={t.libraryResetHint}
              onClick={() =>
                void run('reset', () => callSafe(api.resetLibraryLocation()), (res) => res.changed && showToast(t.librarySwitched))
              }
              className="btn btn-ghost"
            >
              {spin('reset', <RotateCcw className="w-3.5 h-3.5" />)}
              <span>{t.libraryReset}</span>
            </button>
          )}
        </div>
      </Section>

      <Section title={t.libraryImport}>
        <Row
          label={t.copyOnImport}
          help={t.copyOnImportHelp}
        >
          <Toggle
            checked={settings.copyFilesToLibrary}
            onChange={(copyFilesToLibrary) => void updateSettings({ copyFilesToLibrary }, true)}
          />
        </Row>
      </Section>

      <Section
        title={t.libraryFiles}
        action={info && <span className="text-(length:--fs-11-5) text-muted tnum">{t.libraryStats(info.clipCount, formatBytes(info.libraryBytes))}</span>}
      >
        {!info ? (
          <div className="h-9 flex items-center text-muted">
            <Loader2 className="w-3.5 h-3.5 animate-spin" />
          </div>
        ) : healthy ? (
          <StatusNote tone="ok">{t.libraryAllGood}</StatusNote>
        ) : (
          <div>
            {info.missingCount > 0 && (
              <Issue
                title={t.libraryMissing(info.missingCount)}
                hint={t.libraryMissingHelp}
                action={
                  <button
                    type="button"
                    disabled={busy !== null}
                    onClick={() =>
                      void run('relink', () => callSafe(api.relinkMissingDialog()), (res) => {
                        if (res.stillMissing < 0) return
                        showToast(res.relinked > 0 ? t.libraryRelinked(res.relinked, res.stillMissing) : t.libraryRelinkNone)
                      })
                    }
                    className="btn btn-outline h-7"
                  >
                    {spin('relink', <FolderSearch className="w-3.5 h-3.5" />)}
                    <span>{t.libraryRelink}</span>
                  </button>
                }
              />
            )}
            {info.externalCount > 0 && (
              <Issue
                title={t.libraryExternal(info.externalCount)}
                hint={t.libraryExternalHelp}
                action={
                  <button
                    type="button"
                    disabled={busy !== null}
                    onClick={() =>
                      void run('consolidate', () => callSafe(api.consolidateLibrary()), (res) =>
                        showToast(t.libraryConsolidated(res.changed))
                      )
                    }
                    className="btn btn-outline h-7"
                  >
                    {spin('consolidate', <Copy className="w-3.5 h-3.5" />)}
                    <span>{t.libraryConsolidate}</span>
                  </button>
                }
              />
            )}
            {info.unusedCount > 0 && (
              <Issue
                title={t.libraryUnused(info.unusedCount, formatBytes(info.unusedBytes))}
                hint={t.libraryUnusedHelp}
                action={
                  <button
                    type="button"
                    disabled={busy !== null}
                    onClick={handleClean}
                    className={`btn h-7 ${confirmKind === 'clean' ? 'btn-danger' : 'btn-danger-soft'}`}
                  >
                    {spin('clean', <Trash2 className="w-3.5 h-3.5" />)}
                    <span>{confirmKind === 'clean' ? t.libraryCleanConfirm : t.libraryClean}</span>
                  </button>
                }
              />
            )}
          </div>
        )}
      </Section>

      <Section title={t.backupAndMigrate} help={t.backupHelp}>
        <Row label={t.includeAudio}>
          <Toggle checked={includeAudio} onChange={setIncludeAudio} />
        </Row>
        <div className="flex items-center gap-2 pt-2">
          <button
            type="button"
            disabled={busy !== null}
            onClick={() =>
              void run('export', () => callSafe(api.exportBackupDialog(includeAudio)), (res) =>
                res.exported && showToast(t.backupExported)
              )
            }
            className="btn btn-outline"
          >
            {spin('export', <Download className="w-3.5 h-3.5" />)}
            <span>{t.exportBackup}</span>
          </button>
          <button
            type="button"
            disabled={busy !== null}
            onClick={handleImport}
            className={confirmKind === 'import' ? 'btn btn-danger' : 'btn btn-outline'}
          >
            {spin('import', <FolderUp className="w-3.5 h-3.5" />)}
            <span>{confirmKind === 'import' ? t.importBackupConfirm : t.importBackup}</span>
          </button>
        </div>
      </Section>

      {dataDirectory && (
        <Section title={t.programData}>
          <Row label={<span className="text-secondary">{t.programDataHint}</span>}>
            <span className="text-(length:--fs-12) text-muted truncate max-w-[260px] select-text" title={dataDirectory}>
              {dataDirectory}
            </span>
            <button
              type="button"
              onClick={() => void callSafe(api.openDataFolder())}
              title={t.openDataFolder}
              aria-label={t.openDataFolder}
              className="icon-btn w-7 h-7"
            >
              <FolderOpen className="w-3.5 h-3.5" />
            </button>
          </Row>
        </Section>
      )}
    </>
  )
}
