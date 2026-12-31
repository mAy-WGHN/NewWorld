/** Where the requested days are shown against the absences of the store ("Wer fehlt noch?"). Dates are ISO dates. */
export interface RequestedAbsence {
  employeeId: string;
  employeeName: string;
  from: string;
  to: string;
  /** The main store of the person (where colleagues' absences are looked up); `null` or missing if not known. */
  storeId?: string | null;
}

export type ApprovalStatus = 'requested' | 'supervisorApproved' | 'approved' | 'rejected';
export type ApprovalStep = 'Supervisor' | 'HumanResources';

/** A vacation request as BC keeps it. `id` and `requestedAt` together name it when it is decided. */
export interface VacationRequest {
  id: string;
  requestedAt: string;
  personnelNumber: string;
  name: string;
  workLocation?: string | null;
  supervisorNumber?: string | null;
  supervisorName?: string | null;
  /** Flexible working time: BC does not know the number of days until HR enters it there. */
  flexible: boolean;
  status: ApprovalStatus;
  from: string;
  to: string;
  days: number;
  supervisorApprovedBy?: string | null;
  finalApprovedBy?: string | null;
  rejectedBy?: string | null;
  rejectionReason?: string | null;
  comment?: string | null;
}

export interface VacationApproval {
  request: VacationRequest;
  /** Only if the portal knows the person. */
  employeeId?: string | null;
  storeId?: string | null;
  canDecideAsSupervisor: boolean;
  canDecideAsHumanResources: boolean;
  /** It is this person's turn (HR may decide earlier, without the supervisor). */
  waiting: boolean;
}

export interface VacationApprovals {
  /** The list has the requests of all persons (HR), otherwise only those of the own team. */
  everybody: boolean;
  requests: VacationApproval[];
}

/** One request can be stored in several lines with the same id; the time belongs to it. */
export const approvalKey = (a: VacationApproval): string => `${a.request.id}|${a.request.requestedAt}`;

/** HR decides finally, also when the person is the supervisor at the same time. */
export const stepOf = (a: VacationApproval): ApprovalStep | null =>
  a.canDecideAsHumanResources ? 'HumanResources' : a.canDecideAsSupervisor ? 'Supervisor' : null;

/** HR approves although the supervisor has not released it and is somebody else. */
export const skipsSupervisor = (a: VacationApproval): boolean =>
  a.canDecideAsHumanResources && a.request.status === 'requested' && !a.canDecideAsSupervisor;

export const supervisorLabel = (r: VacationRequest): string => r.supervisorName || r.supervisorNumber || 'kein Vorgesetzter hinterlegt';

/** Where the request stands, with the names of who decided. */
export function stateText(r: VacationRequest): string {
  const by = (name: string | null | undefined): string => (name ? ` von ${name}` : '');
  switch (r.status) {
    case 'requested':
      return r.supervisorName || r.supervisorNumber ? `Wartet auf Freigabe durch ${supervisorLabel(r)}` : 'Wartet auf Freigabe, in BC ist kein Vorgesetzter hinterlegt';
    case 'supervisorApproved':
      return `Freigegeben${by(r.supervisorApprovedBy)}, wartet auf die Personalabteilung`;
    case 'approved':
      return `Genehmigt${by(r.finalApprovedBy)}${r.supervisorApprovedBy ? '' : ' (ohne Freigabe durch Vorgesetzte)'}`;
    case 'rejected':
      return `Abgelehnt${by(r.rejectedBy)}${r.rejectionReason ? `: ${r.rejectionReason}` : ''}`;
  }
}

const REFUSALS: Record<string, string> = {
  AlreadyDecided: 'Dieser Antrag wurde schon entschieden.',
  NotFound: 'Der Antrag wurde in BC nicht gefunden. Vielleicht wurde er geändert.',
  NotResponsible: 'In BC bist du für diese Person nicht als Vorgesetzte oder Vorgesetzter hinterlegt.',
  OwnRequest: 'Über den eigenen Antrag kannst du nicht selbst entscheiden.',
  UnknownPerson: 'BC kennt deine Personalnummer nicht.',
  ReasonRequired: 'Bitte gib einen Grund für die Ablehnung an.',
  Refused: 'BC hat die Entscheidung abgelehnt.',
};

/** Without a known reason it is open whether BC has the decision. */
export const decisionRefusal = (title: string | null | undefined): string =>
  REFUSALS[title ?? ''] ?? 'Unklar, ob die Entscheidung in BC angekommen ist. Lade die Liste neu und prüfe den Stand, bevor du noch einmal entscheidest.';
