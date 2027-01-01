import { dayInZone, formatDateTimeInZone, formatDayAndTimeInZone, formatPlainDate, formatTodayUtc, ordinal, zoneLabel } from './date-format';

// 030 conventions §7.9: "Oct 14, 2026, 9:15 AM EDT" in the community's time zone; plain dates "Oct 14, 2026".
describe('date-format (030 conventions §7.9)', () => {
  it('shows a UTC instant in the community time zone with its abbreviation', () => {
    expect(formatDateTimeInZone('2026-10-14T13:15:00Z', 'America/New_York')).toBe('Oct 14, 2026, 9:15 AM EDT');
    expect(formatDateTimeInZone('2026-10-14T13:15:00Z', 'America/Los_Angeles')).toBe('Oct 14, 2026, 6:15 AM PDT');
    // After the DST change, the abbreviation follows.
    expect(formatDateTimeInZone('2026-11-14T14:15:00Z', 'America/New_York')).toBe('Nov 14, 2026, 9:15 AM EST');
  });

  it('falls back to UTC for a missing or unknown zone', () => {
    expect(formatDateTimeInZone('2026-10-14T13:15:00Z', null)).toBe('Oct 14, 2026, 1:15 PM UTC');
    expect(formatDateTimeInZone('2026-10-14T13:15:00Z', 'Not/AZone')).toBe('Oct 14, 2026, 1:15 PM UTC');
  });

  it('returns an empty string for an unreadable instant', () => {
    expect(formatDateTimeInZone('soon', 'America/New_York')).toBe('');
    expect(formatPlainDate('someday')).toBe('');
  });

  it('shows a plain date without shifting it to another day', () => {
    expect(formatPlainDate('2027-12-31')).toBe('Dec 31, 2027');
    expect(formatPlainDate('2026-10-12T23:59:00Z')).toBe('Oct 12, 2026');
  });

  it("shows today's UTC date", () => {
    expect(formatTodayUtc(new Date('2026-10-12T14:00:00Z'))).toBe('Oct 12, 2026');
  });

  it('040: puts an instant on its day in the given zone', () => {
    expect(dayInZone('2027-02-01T04:30:00Z', 'America/New_York')).toBe('2027-01-31');
    expect(dayInZone('2027-02-01T04:30:00Z', 'Asia/Tokyo')).toBe('2027-02-01');
    expect(formatDayAndTimeInZone('2027-02-01T04:30:00Z', 'America/New_York')).toBe('Sun, Jan 31, 11:30 PM EST');
  });

  it('040: names a zone the way people do', () => {
    expect(zoneLabel('America/New_York')).toBe('Eastern Time (New York)');
    expect(zoneLabel('America/Phoenix')).toBe('Mountain Standard Time (Phoenix)');
    expect(zoneLabel('UTC')).not.toContain('(');
  });
});

describe('ordinal', () => {
  it('writes a day of the month', () => {
    expect([1, 2, 3, 4, 11, 12, 13, 15, 20, 21, 22, 23, 28].map(ordinal).join(' ')).toBe('1st 2nd 3rd 4th 11th 12th 13th 15th 20th 21st 22nd 23rd 28th');
  });
});
