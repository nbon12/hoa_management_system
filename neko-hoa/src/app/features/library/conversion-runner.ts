import { LibraryDocument, StepOutcome } from '../../core/services/library.service';

const BUSY_PAUSE_MS = 5000;
const ERROR_PAUSE_MS = 10000;
const MAX_ERRORS = 8;

export const wait = (ms: number) => new Promise<void>(resolve => setTimeout(resolve, ms));

/**
 * 033: keeps a document converting while its page is open. Each call converts a few pages; the server
 * holds the lease, so a second tab or the hourly job never repeats work. Stops when the document is
 * finished, or `alive` says the page was left (the hourly job takes over).
 *
 * With `leaveWhenBusy` it doesn't wait: it returns how many milliseconds to leave the document alone, so
 * the caller can continue with another one.
 */
export async function runConversion(opts: {
  step: () => Promise<{ outcome: StepOutcome; document: LibraryDocument }>;
  onUpdate: (document: LibraryDocument) => void;
  alive: () => boolean;
  pause?: (ms: number) => Promise<void>;
  leaveWhenBusy?: boolean;
}): Promise<number | void> {
  const pause = opts.pause ?? wait;
  let errors = 0;
  while (opts.alive()) {
    try {
      const { outcome, document } = await opts.step();
      if (!opts.alive()) return;
      errors = 0;
      opts.onUpdate(document);
      if (outcome === 'Done' || outcome === 'Failed' || outcome === 'NotQueued') return;
      if (outcome === 'Busy') {
        // After a failed step the server names the time of the next try; asking sooner changes nothing.
        const ms = Math.max(BUSY_PAUSE_MS, Date.parse(document.conversionRetryAt ?? '') - Date.now() || 0);
        if (opts.leaveWhenBusy) return ms;
        await pause(ms);
      }
    } catch {
      // Offline, rate limited or the server restarting: wait, then carry on.
      if (++errors >= MAX_ERRORS) return;
      await pause(ERROR_PAUSE_MS);
    }
  }
}
