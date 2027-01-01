import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';

/** Why an entry wasn't added, and whether trying again from the same dialog can help. */
export function entryRefusal(err: unknown): { message: string; canRetry: boolean } {
  const code = refusalCodeOf(err);
  return {
    message: code === 'FORBIDDEN' ? "You can't change this ledger any more."
      : code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE,
    canRetry: !code || code === 'RATE_LIMITED' || code === 'CHECK_RECORDED',
  };
}
