export type PaymentStatus = "Open" | "Paid" | "Cancelled";

export type Invoice = {
  id: string;
  number: string;
  bookingId: string;
  userId: string;
  roomId: string;
  periodStart: string;
  periodEnd: string;
  billedMinutes: number;
  hourlyRate: number;
  amount: number;
  vatRate: number;
  vatAmount: number;
  currency: string;
  issuedAt: string;
  dueAt: string;
  status: PaymentStatus;
  paidAt: string | null;
};

export type ActivityLogEntry = {
  id: string;
  occurredAt: string;
  actorUserId: string | null;
  action: string;
  entityType: string;
  entityId: string;
  details: string | null;
};

export const paymentLabels: Record<PaymentStatus, string> = {
  Open: "Offen", Paid: "Bezahlt", Cancelled: "Storniert",
};

const money = new Intl.NumberFormat("de-CH", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export function formatChf(value: number) {
  return `CHF ${money.format(value)}`;
}

const actionLabels: Record<string, string> = {
  "booking.created": "Buchung erstellt",
  "booking.checked_in": "Eingecheckt",
  "booking.checked_out": "Ausgecheckt",
  "booking.cancelled": "Buchung storniert",
  "booking.deleted": "Buchung gelöscht",
  "booking.status_changed": "Buchungsstatus geändert",
  "invoice.issued": "Rechnung erstellt",
  "invoice.paid": "Rechnung bezahlt",
  "invoice.reopened": "Zahlung zurückgenommen",
  "invoice.cancelled": "Rechnung storniert",
  "room.created": "Raum angelegt",
  "room.updated": "Raum geändert",
  "room.activated": "Raum aktiviert",
  "room.deactivated": "Raum deaktiviert",
  "room.rate_changed": "Stundenpreis geändert",
  "room.reader_changed": "NFC-Leser geändert",
  "user.created": "Benutzer angelegt",
  "user.activated": "Benutzer aktiviert",
  "user.deactivated": "Benutzer deaktiviert",
  "user.role_changed": "Rolle geändert",
  "user.card_assigned": "Karte verknüpft",
  "user.card_removed": "Karte entfernt",
};

/** The German label of a logged action; an action this client does not know is shown as it is. */
export function actionLabel(action: string) {
  return actionLabels[action] ?? action;
}
