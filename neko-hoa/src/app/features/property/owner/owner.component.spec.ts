import { TestBed } from '@angular/core/testing';
import { OwnerComponent } from './owner.component';
import { PropertyService } from '../../../core/services/property.service';
import { Owner } from '../../../core/models';

// 019-C FR-C6: saving sends only edited fields, and a pending email change is confirmed with its code.
describe('OwnerComponent', () => {
  const owner: Owner = {
    firstName: 'Jane', lastName: 'Resident', ownerName2: null, memberSince: '2005-06-01',
    accountNumber: 'SAKURA-001', communityName: 'Sakura Heights HOA', propertyAddress: '1 Sakura Drive',
    votingRights: true, email: 'resident@nekohoa.dev', phone: '408 555 0101 (legacy)',
    mailingToProperty: true, paperlessStatements: true, smsReminders: false, pendingEmail: null,
  };
  let svc: jasmine.SpyObj<PropertyService>;

  beforeEach(async () => {
    svc = jasmine.createSpyObj<PropertyService>('PropertyService',
      ['getProperty', 'getOwner', 'getAddressHistory', 'updateOwner', 'confirmOwnerEmail']);
    svc.getProperty.and.resolveTo(null as any);
    svc.getOwner.and.resolveTo({ ...owner });
    svc.getAddressHistory.and.resolveTo([]);
    await TestBed.configureTestingModule({
      imports: [OwnerComponent],
      providers: [{ provide: PropertyService, useValue: svc }],
    }).compileComponents();
  });

  async function create() {
    const fixture = TestBed.createComponent(OwnerComponent);
    await fixture.componentInstance.ngOnInit();
    return fixture.componentInstance;
  }

  it('save() sends only the fields that changed, not an untouched legacy phone', async () => {
    const cmp = await create();
    svc.updateOwner.and.resolveTo({ ...owner, firstName: 'Janet' });

    cmp.setField('firstName', 'Janet');
    await cmp.save();

    expect(svc.updateOwner).toHaveBeenCalledOnceWith({ firstName: 'Janet' });
  });

  it('confirmEmail() posts the pending address with the typed code and applies the result', async () => {
    svc.getOwner.and.resolveTo({ ...owner, pendingEmail: 'new@nekohoa.dev' });
    const cmp = await create();
    svc.confirmOwnerEmail.and.resolveTo({ ...owner, email: 'new@nekohoa.dev', pendingEmail: null });

    cmp.emailCode = '123456';
    cmp.emailPassword = 'Password1!';
    await cmp.confirmEmail();

    expect(svc.confirmOwnerEmail).toHaveBeenCalledOnceWith('new@nekohoa.dev', '123456', 'Password1!');
    expect(cmp.emailPassword).toBe('');
    expect(cmp.form.email).toBe('new@nekohoa.dev');
    expect(cmp.form.pendingEmail).toBeNull();
  });

  it('confirmEmail() shows the server message when the code is refused', async () => {
    svc.getOwner.and.resolveTo({ ...owner, pendingEmail: 'new@nekohoa.dev' });
    const cmp = await create();
    svc.confirmOwnerEmail.and.rejectWith({ error: { message: 'The code is invalid or has expired.' } });

    cmp.emailCode = '000000';
    await cmp.confirmEmail();

    expect(cmp.confirmError()).toBe('The code is invalid or has expired.');
    expect(cmp.form.email).toBe('resident@nekohoa.dev');
  });
});
