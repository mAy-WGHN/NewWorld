/** One sick note in the HR overview (`GET /api/sick-notes`). Dates are ISO dates, the open end of a sick note is `null`. */
export interface SickNoteOverview {
  absenceId: string;
  employeeId: string;
  employeeName: string;
  storeId: string | null;
  from: string;
  to: string | null;
  certificateStatus: string;
  certifiedThrough: string | null;
  remindersSent: number;
  lastReminderAt: string | null;
  /** `First`, `FollowUp` or `Unknown` (reported before the distinction existed). */
  kind: string;
  /** The person says the AU is an eAU: HR finds it in DATEV. */
  electronicCertificate: boolean;
}

export interface Page<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/** What is known of an uploaded certificate (`GET /api/absences/{id}/certificates`): never the content, never a file name. */
export interface CertificateDocument {
  id: string;
  absenceId: string;
  state: string;
  certifiedFrom: string;
  certifiedTo: string;
  uploadedAt: string;
  uploadedBy: string | null;
  contentType: string;
  length: number;
  rejectionReason: string | null;
  hasContent: boolean;
  canOpen: boolean;
}

/** The filter "eAU" is no certificate status: it asks for the sick notes marked as eAU. */
export const ELECTRONIC_FILTER = 'electronic';

/** AU uploaded or eAU marked: in both cases HR has to decide. */
export const WAITING_FILTER = 'Submitted,ElectronicPending';

/** The filter above the list; `null` is "all". The order is the order of the buttons. */
export const STATUS_FILTERS: readonly { value: string | null; label: string }[] = [
  { value: WAITING_FILTER, label: 'Wartet auf Prüfung' },
  { value: 'Missing', label: 'Arbeitsunfähigkeitsbescheinigung fehlt' },
  { value: 'Rejected', label: 'Abgelehnt' },
  { value: ELECTRONIC_FILTER, label: 'Elektronische Arbeitsunfähigkeitsbescheinigung' },
  { value: 'Verified', label: 'Geprüft' },
  { value: null, label: 'Alle' },
];

const CERTIFICATES: Record<string, string> = {
  Missing: 'Arbeitsunfähigkeitsbescheinigung fehlt',
  Submitted: 'Wartet auf Prüfung',
  Verified: 'Arbeitsunfähigkeitsbescheinigung geprüft',
  Rejected: 'Arbeitsunfähigkeitsbescheinigung abgelehnt',
  ElectronicPending: 'Elektronische Arbeitsunfähigkeitsbescheinigung wartet auf Prüfung',
  ElectronicVerified: 'Elektronische Arbeitsunfähigkeitsbescheinigung bestätigt',
};

export const certificateStatusLabel = (status: string): string => CERTIFICATES[status] ?? status;

/** The fixed reasons HR can give for turning a certificate down (no free text: it must not carry health data). */
export const REJECTION_REASONS: readonly { value: string; label: string }[] = [
  { value: 'Unreadable', label: 'Nicht lesbar' },
  { value: 'WrongPerson', label: 'Falsche Person' },
  { value: 'WrongPeriod', label: 'Falscher Zeitraum' },
  { value: 'NotACertificate', label: 'Keine Arbeitsunfähigkeitsbescheinigung' },
];

export const rejectionLabel = (reason: string | null): string => REJECTION_REASONS.find((r) => r.value === reason)?.label ?? reason ?? '';

/** Whether HR still has to check the eAU the person marked (nothing was uploaded; HR looks it up in DATEV). */
export const isElectronicPending = (note: SickNoteOverview): boolean => note.electronicCertificate && note.certificateStatus === 'ElectronicPending';

/** Whether HR still has to decide on this document. */
export const isOpenForReview = (document: CertificateDocument): boolean => document.state === 'Submitted';

/** `1536` becomes `1,5 KB`. */
export { formatFileSize as formatSize } from '../../shared/wghn/format';
