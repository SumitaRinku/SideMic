import { errorMessage } from '../api/bridge'
import { useVoxDeckStore } from '../store/useVoxDeckStore'

/**
 * Awaits a bridge call and surfaces failures as a toast instead of leaving an unhandled
 * rejection. Resolves to `undefined` when the call failed.
 */
export function callSafe<T>(promise: Promise<T>): Promise<T | undefined> {
  return promise.catch((e: unknown) => {
    useVoxDeckStore.getState().showToast(errorMessage(e))
    return undefined
  })
}
