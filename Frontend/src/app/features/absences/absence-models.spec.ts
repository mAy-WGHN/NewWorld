import {
  Absence,
  canEnd,
  canMarkElectronic,
  canUpload,
  canWithdraw,
  certificateLabel,
  errorMessage,
  formatDate,
  formatPeriod,
  needsCertificate,
  problemTitle,
  splitSickNotes,
  splitVacation,
  statusLabel,
  typeLabel,
  validateCertificateFile,
  validatePeriod,
} from './absence-models';
import { HttpErrorResponse } from '@angular/common/http';

const absence = (patch: Partial<Absence>): Absence => ({
  id: 'a1',
  employeeId: 'e1',
  type: 'Vacation',
  status: 'Approved',
  from: '2026-12-01',
  to: '2026-12-05',
  certificateStatus: null,
  certifiedThrough: null,
  ...patch,
});

describe('labels', () => {
  it('names types and states in German', () => {
    expect(typeLabel('Sickness')).toBe('Krankmeldung');
    expect(typeLabel('Vacation')).toBe('Urlaub');
    expect(typeLabel(null)).toBe('Abwesenheit');
    expect(statusLabel('Requested')).toBe('Beantragt');
    expect(statusLabel('Approved')).toBe('Genehmigt');
    expect(statusLabel('Rejected')).toBe('Abgelehnt');
    expect(statusLabel('Withdrawn')).toBe('Zurückgezogen');
    expect(statusLabel('Cancelled')).toBe('Storniert');
    expect(statusLabel('Reported')).toBe('Gemeldet');
  });

  it('shows an unknown state as it is rather than hiding it', () => {
    expect(statusLabel('Something')).toBe('Something');
  });

  it('names the certificate states and nothing for non-sick notes', () => {
    expect(certificateLabel('Missing')).toBe('Arbeitsunfähigkeitsbescheinigung fehlt');
    expect(certificateLabel('Submitted')).toBe('Arbeitsunfähigkeitsbescheinigung eingereicht');
    expect(certificateLabel('Verified')).toBe('Arbeitsunfähigkeitsbescheinigung geprüft');
    expect(certificateLabel('Rejected')).toBe('Arbeitsunfähigkeitsbescheinigung abgelehnt');
    expect(certificateLabel('Unknown')).toBe('');
    expect(certificateLabel(null)).toBe('');
  });
});

describe('dates', () => {
  it('formats an ISO date the German way, also across the year and leap day', () => {
    expect(formatDate('2026-11-04')).toBe('04.11.2026');
    expect(formatDate('2028-02-29')).toBe('29.02.2028');
    expect(formatDate('2026-12-31')).toBe('31.12.2026');
    expect(formatDate(null)).toBe('');
  });

  it('formats a period; an open end is shown as open', () => {
    expect(formatPeriod('2026-12-01', '2026-12-05')).toBe('01.12.2026 – 05.12.2026');
    expect(formatPeriod('2026-12-01', '2026-12-01')).toBe('01.12.2026');
    expect(formatPeriod('2026-12-01', null)).toBe('ab 01.12.2026 (offen)');
  });
});

describe('validatePeriod', () => {
  it('needs a start', () => {
    expect(validatePeriod('', '2026-12-05', true)).toBe('Bitte einen Beginn angeben.');
  });

  it('needs an end only where required', () => {
    expect(validatePeriod('2026-12-01', '', true)).toBe('Bitte ein Ende angeben.');
    expect(validatePeriod('2026-12-01', '', false)).toBeNull();
  });

  it('rejects an end before the start, also over a year change', () => {
    expect(validatePeriod('2026-12-31', '2026-12-30', true)).toBe('Das Ende liegt vor dem Beginn.');
    expect(validatePeriod('2026-12-31', '2027-01-02', true)).toBeNull();
  });

  it('accepts a single day', () => {
    expect(validatePeriod('2026-12-01', '2026-12-01', true)).toBeNull();
  });
});

describe('which actions a row offers', () => {
  it('lets a person withdraw vacation that is requested or approved', () => {
    expect(canWithdraw(absence({ status: 'Requested' }))).toBe(true);
    expect(canWithdraw(absence({ status: 'Approved' }))).toBe(true);
    expect(canWithdraw(absence({ status: 'Rejected' }))).toBe(false);
    expect(canWithdraw(absence({ status: 'Withdrawn' }))).toBe(false);
    expect(canWithdraw(absence({ type: 'Sickness', status: 'Reported' }))).toBe(false);
  });

  it('lets a person end an open sick note only', () => {
    expect(canEnd(absence({ type: 'Sickness', status: 'Reported', to: null }))).toBe(true);
    expect(canEnd(absence({ type: 'Sickness', status: 'Reported', to: '2026-12-05' }))).toBe(false);
    expect(canEnd(absence({ type: 'Vacation', to: null }))).toBe(false);
  });

  it('lets a person upload a certificate for a reported sick note', () => {
    expect(canUpload(absence({ type: 'Sickness', status: 'Reported' }))).toBe(true);
    expect(canUpload(absence({ type: 'Sickness', status: 'Cancelled' }))).toBe(false);
    expect(canUpload(absence({ type: 'Vacation', status: 'Approved' }))).toBe(false);
  });
});

describe('errors', () => {
  it('explains the errors of the service in plain words', () => {
    expect(errorMessage('InsufficientBalance')).toContain('Urlaubstage');
    expect(errorMessage('Overlap')).toContain('überschneidet');
    expect(errorMessage('InvalidPeriod')).toContain('Zeitraum');
    expect(errorMessage('AfterExit')).toContain('Austritt');
    expect(errorMessage('NoApprover')).toContain('Genehmigung');
    expect(errorMessage('WaitingPeriod')).toContain('Wartezeit');
    expect(errorMessage('FileTooLarge')).toContain('groß');
    expect(errorMessage('UnsupportedFileType')).toContain('PDF');
  });

  it('falls back to a general message for unknown errors', () => {
    expect(errorMessage('SomethingNew')).toBe('Das hat nicht geklappt. Bitte erneut versuchen.');
    expect(errorMessage(undefined)).toBe('Das hat nicht geklappt. Bitte erneut versuchen.');
  });

  it('reads the title of a problem answer', () => {
    const error = new HttpErrorResponse({ status: 422, error: { title: 'Overlap' } });
    expect(problemTitle(error)).toBe('Overlap');
    expect(problemTitle(new HttpErrorResponse({ status: 500 }))).toBeUndefined();
    expect(problemTitle(new Error('x'))).toBeUndefined();
  });
});

describe('needsCertificate', () => {
  const sickNote = (patch: Partial<Absence>) => absence({ type: 'Sickness', status: 'Reported', to: null, certificateStatus: 'Missing', ...patch });

  it('needs an AU where none was handed in or HR turned it down', () => {
    expect(needsCertificate(sickNote({ certificateStatus: 'Missing' }))).toBe(true);
    expect(needsCertificate(sickNote({ certificateStatus: 'Rejected' }))).toBe(true);
  });

  it('needs nothing more once an AU is handed in or checked', () => {
    expect(needsCertificate(sickNote({ certificateStatus: 'Submitted' }))).toBe(false);
    expect(needsCertificate(sickNote({ certificateStatus: 'Verified' }))).toBe(false);
  });

  it('only applies to active sick notes', () => {
    expect(needsCertificate(sickNote({ status: 'Cancelled' }))).toBe(false);
    expect(needsCertificate(absence({ type: 'Vacation', certificateStatus: 'Missing' }))).toBe(false);
    expect(needsCertificate(sickNote({ certificateStatus: null }))).toBe(false);
  });
});

describe('splitSickNotes', () => {
  const sick = (id: string, from: string, certificateStatus: string, status = 'Reported'): Absence =>
    absence({ id, type: 'Sickness', status, from, to: null, certificateStatus });

  it('keeps only sick notes', () => {
    const { attention, others } = splitSickNotes([absence({ id: 'v' }), sick('s', '2026-11-02', 'Verified')]);

    expect([...attention, ...others].map((a) => a.id)).toEqual(['s']);
  });

  it('puts the ones that need an AU first, apart from the rest, each note once', () => {
    const { attention, others } = splitSickNotes([
      sick('verified-new', '2026-11-20', 'Verified'),
      sick('missing-old', '2026-10-01', 'Missing'),
      sick('rejected', '2026-10-15', 'Rejected'),
      sick('submitted', '2026-11-05', 'Submitted'),
    ]);

    expect(attention.map((a) => a.id)).toEqual(['rejected', 'missing-old']);
    expect(others.map((a) => a.id)).toEqual(['verified-new', 'submitted']);
  });

  it('sorts newest first, also across the year change', () => {
    const { others } = splitSickNotes([sick('a', '2026-12-30', 'Verified'), sick('c', '2027-01-03', 'Verified'), sick('b', '2026-01-05', 'Verified')]);

    expect(others.map((a) => a.id)).toEqual(['c', 'a', 'b']);
  });

  it('has nothing to highlight when no AU is missing', () => {
    expect(splitSickNotes([sick('a', '2026-11-01', 'Verified')]).attention).toEqual([]);
    expect(splitSickNotes([])).toEqual({ attention: [], others: [] });
  });
});

describe('splitVacation', () => {
  const vac = (id: string, from: string, status: string): Absence => absence({ id, type: 'Vacation', status, from, to: from });

  it('keeps only vacation', () => {
    const { pending, others } = splitVacation([absence({ id: 's', type: 'Sickness', status: 'Reported' }), vac('v', '2026-12-21', 'Approved')]);

    expect([...pending, ...others].map((a) => a.id)).toEqual(['v']);
  });

  it('puts requests that wait for a decision first, apart from the rest, each only once', () => {
    const { pending, others } = splitVacation([
      vac('approved', '2026-12-21', 'Approved'),
      vac('requested-late', '2027-03-01', 'Requested'),
      vac('rejected', '2026-08-03', 'Rejected'),
      vac('requested-early', '2026-12-28', 'Requested'),
      vac('withdrawn', '2026-07-01', 'Withdrawn'),
    ]);

    expect(pending.map((a) => a.id)).toEqual(['requested-late', 'requested-early']);
    expect(others.map((a) => a.id)).toEqual(['approved', 'rejected', 'withdrawn']);
  });

  it('sorts newest first across the year change', () => {
    const { others } = splitVacation([vac('a', '2026-12-30', 'Approved'), vac('b', '2027-01-04', 'Approved'), vac('c', '2026-02-01', 'Approved')]);

    expect(others.map((a) => a.id)).toEqual(['b', 'a', 'c']);
  });

  it('has nothing waiting when everything is decided', () => {
    expect(splitVacation([vac('a', '2026-12-21', 'Approved')]).pending).toEqual([]);
    expect(splitVacation([])).toEqual({ pending: [], others: [] });
  });
});

describe('validateCertificateFile', () => {
  const file = (name: string, type: string, size = 10) => new File([new Uint8Array(size)], name, { type });

  it('accepts PDF, JPEG and PNG', () => {
    expect(validateCertificateFile(file('au.pdf', 'application/pdf'))).toBeNull();
    expect(validateCertificateFile(file('au.jpg', 'image/jpeg'))).toBeNull();
    expect(validateCertificateFile(file('au.JPEG', 'image/jpeg'))).toBeNull();
    expect(validateCertificateFile(file('au.png', 'image/png'))).toBeNull();
  });

  it('knows a file by its ending if the system gives no type', () => {
    expect(validateCertificateFile(file('au.pdf', ''))).toBeNull();
    expect(validateCertificateFile(file('au.docx', ''))).not.toBeNull();
  });

  it('refuses everything else, also a wrong ending on a right type', () => {
    expect(validateCertificateFile(file('au.docx', 'application/msword'))).toBe('Erlaubt sind nur PDF, JPEG und PNG.');
    expect(validateCertificateFile(file('au.gif', 'image/gif'))).not.toBeNull();
    expect(validateCertificateFile(file('au.exe', 'application/pdf'))).not.toBeNull();
    expect(validateCertificateFile(file('au', 'application/pdf'))).not.toBeNull();
  });

  it('refuses an empty file and one over 10 MB', () => {
    expect(validateCertificateFile(file('au.pdf', 'application/pdf', 0))).toContain('leer oder zu groß');
    expect(validateCertificateFile(file('au.pdf', 'application/pdf', 10 * 1024 * 1024 + 1))).toContain('leer oder zu groß');
    expect(validateCertificateFile(file('au.pdf', 'application/pdf', 10 * 1024 * 1024))).toBeNull();
  });
});

describe('electronic certificate (eAU)', () => {
  const sickNote = (patch: Partial<Absence>) => absence({ type: 'Sickness', status: 'Reported', to: null, electronicCertificate: true, certificateStatus: 'ElectronicPending', ...patch });

  it('names the states of the eAU', () => {
    expect(certificateLabel('ElectronicPending')).toBe('Elektronische Arbeitsunfähigkeitsbescheinigung wartet auf Prüfung');
    expect(certificateLabel('ElectronicVerified')).toBe('Elektronische Arbeitsunfähigkeitsbescheinigung bestätigt');
  });

  it('needs no AU from the person while HR checks the eAU, but can be marked and unmarked until HR confirmed it', () => {
    expect(needsCertificate(sickNote({}))).toBe(false);
    expect(canMarkElectronic(sickNote({}))).toBe(true);
    expect(canMarkElectronic(sickNote({ certificateStatus: 'ElectronicVerified' }))).toBe(false);
  });
});
