import { NotificationGroup, NotificationSettings } from '../app/core/services/notification-settings.service';

// 043: invented settings for stories and tests. The words are the catalogue's (NotificationCatalogue on the server).
const item = (placeId: string, type: string, label: string, description: string, on = true) => ({ type, placeId, label, description, on });

export const LIVES_THERE: NotificationGroup = {
  audience: 'resident', placeId: 'c1', place: 'Willow Bend',
  items: [
    item('c1', 'announcements', 'Announcements', 'News from your community.'),
    item('c1', 'events', 'Events', 'A new event on the calendar.', false),
    item('c1', 'request_received', 'Architectural request received', 'Confirms that we got your request.'),
  ],
  homes: [{ homeId: 'h1', address: '12 Lantern Way', ownerEmail: 'maya@example.com', emailOn: true, textOn: false, phone: null }],
};
export const ON_THE_BOARD: NotificationGroup = {
  audience: 'board', placeId: 'c2', place: 'Harbor Row', homes: [],
  items: [
    item('c2', 'review_due_soon', 'Decision due soon', "An architectural application is close to its due date and isn't decided."),
    item('c2', 'review_ended', 'Application ran out of time', 'Its review period ended without a decision.'),
  ],
};
export const MANAGES: NotificationGroup = {
  audience: 'manager', placeId: 'c1', place: 'Willow Bend', homes: [],
  items: [item('c1', 'violation_replies', 'Replies about violations', 'An owner answered, or says it is fixed.')],
};
export const RUNS_THE_COMPANY: NotificationGroup = {
  audience: 'company', placeId: 'co', place: 'Tidewater Management', homes: [],
  items: [item('co', 'community_added', 'Community added', 'It waits for an administrator to mark it Active.')],
};

const SIGN_IN = { label: 'Sign-in, passwords and invitations', reason: 'They keep your account safe.' };
export const settingsOf = (...groups: NotificationGroup[]): NotificationSettings => ({
  email: 'maya@example.com', groups,
  alwaysOn: [
    ...groups.some(g => g.audience === 'resident') ? [
      { label: 'Receipts, and the amount before auto-pay takes it', reason: 'They are your record of the payment.' },
      { label: 'Violations at your home', reason: 'They ask you to act.' },
      { label: 'Decisions on your architectural requests', reason: "They are the board's official answer." },
      { label: "Changes to an event you're going to", reason: 'So that you know in time.' },
      { label: 'You leave a home, auto-pay ends, or your community leaves NekoHOA', reason: 'Your access or payments change.' },
    ] : [],
    ...groups.some(g => g.audience === 'company') ? [{ label: 'Somebody was made an administrator in recovery mode', reason: 'Check that you expected it.' }] : [],
    SIGN_IN,
  ],
});
