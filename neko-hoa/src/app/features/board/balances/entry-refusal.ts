import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';

/** Why an entry wasn't added, and whether trying again from the same dialog can help. */
export function entryRefusal(err: unknown): { message: string; canRetry: boolean } {
  // After a server error nobody knows whether the entry was added. Trying again with the same id adds it once.
  const code = (err as { status?: number } | null)?.status! >= 500 ? undefined : refusalCodeOf(err);
  return {
    message: code === 'FORBIDDEN' ? "You can't change this ledger any more."
      : code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE,
    canRetry: !code || code === 'RATE_LIMITED' || code === 'CHECK_RECORDED',
  };
}
