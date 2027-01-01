import { ViolationDetail } from '../../../core/services/violations.service';

/** What to say about the owner's email after a manager did something. The newest entry is the one it belongs to. */
export function emailOutcome(violation: ViolationDetail): string {
  switch (violation.entries.find(e => e.email)?.email) {
    case 'sent': return 'The owner was emailed.';
    case 'waiting': return 'The owner is being emailed.';
    case 'failed': return "The email to the owner couldn't be delivered.";
    default: return "The owner wasn't emailed, because this home has no owner email.";
  }
}
