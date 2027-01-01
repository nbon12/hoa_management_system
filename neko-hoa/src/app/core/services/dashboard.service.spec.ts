import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DashboardService } from './dashboard.service';

describe('DashboardService', () => {
  it('040 US2-AS4: shows events on their community day, and the pinned announcement with its time', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const summary = TestBed.inject(DashboardService).getSummary();
    const late = { id: 'e1', title: 'Night owls', eventDate: '2027-02-01T04:30:00Z', location: null, category: 'Social', rsvpEnabled: false, timeZoneId: 'America/New_York' };
    http.expectOne(r => r.url.endsWith('/dashboard')).flush({
      currentBalance: 0, balanceDueDate: '2027-02-01', openViolations: 0, documentCount: 0, newDocumentsThisMonth: 0, recentActivity: [], communityExpenses: [],
      thisWeekEvents: [late], nextEvent: late,
      pinnedAnnouncement: { id: 'a1', title: 'Pool', body: 'Text', category: 'Events', publishedAt: '2027-01-02T13:00:00Z', authorName: 'Rosa Valdez', timeZoneId: 'America/New_York' },
    });

    const s = await summary;

    expect(s.thisWeekEvents.map(e => [e.title, e.date])).toEqual([['Night owls', '2027-01-31']]);
    expect(s.nextEvent).toEqual({ title: 'Night owls', date: '2027-01-31' });
    expect(s.pinnedAnnouncement).toEqual(jasmine.objectContaining({ publishedAt: '2027-01-02T13:00:00Z', timeZoneId: 'America/New_York', authorInitials: 'RV' }));
  });
});
