export type Room = {
  id: string;
  name: string;
  building: string;
  floor: number;
  capacity: number;
  readerId: string | null;
  isActive: boolean;
  hourlyRate: number;
};

export type Slot = { start: string; end: string };

export type Booking = Slot & {
  id: string;
  roomId: string;
  userId: string;
  status: "Booked" | "CheckedIn" | "Cancelled" | "CheckedOut";
  checkInOpensAt: string;
};

export type UserRole = "Member" | "FacilityManager" | "Admin";

export const roleLabels: Record<UserRole, string> = {
  Member: "Mitglied", FacilityManager: "Facility Manager", Admin: "Admin",
};

export type User = {
  id: string;
  email: string;
  displayName: string;
  role: UserRole;
  cardId: string | null;
  isActive: boolean;
};

export type Session = {
  user: User;
  expiresAt: string;
};

export function normalizeCardId(value: string) {
  const cardId = value.trim().toLowerCase();
  return /^[a-z0-9_-]{1,64}$/.test(cardId) ? cardId : null;
}

const errorMessages: Record<string, string> = {
  invalid_credentials: "E-Mail-Adresse oder Passwort ist falsch.",
  login_locked: "Die Anmeldung ist vorübergehend gesperrt. Versuche es bitte später erneut.",
  login_required: "Deine Sitzung ist abgelaufen. Melde dich erneut an.",
  forbidden: "Du hast für diese Aktion keine Berechtigung.",
  user_email_taken: "Für diese E-Mail-Adresse gibt es bereits ein Konto.",
  booking_overlap: "Dieses Zeitfenster wurde in der Zwischenzeit gebucht. Wähle eine andere Zeit.",
  booking_invalid_state: "Der Status der Buchung hat sich geändert. Die Buchung konnte nicht storniert werden.",
  booking_not_found: "Diese Buchung ist nicht mehr vorhanden.",
  room_inactive: "Dieser Raum kann nicht mehr gebucht werden.",
  room_name_taken: "Dieser Raumname ist bereits vergeben.",
  reader_in_use: "Dieser Leser ist bereits einem anderen Raum zugewiesen.",
  reader_not_found: "Zu dieser Leser-ID wurde kein Raum gefunden.",
  user_not_found: "Dieser Benutzer ist nicht mehr vorhanden.",
  room_not_found: "Dieser Raum ist nicht mehr vorhanden.",
  user_inactive: "Dein Konto ist inaktiv.",
  card_required: "Verknüpfe zuerst deine HSLU-Karte.",
  card_in_use: "Diese Karten-ID ist bereits mit einem Konto verknüpft.",
  invoice_exists: "Für diese Buchung wurde bereits eine Rechnung erstellt.",
  invoice_not_found: "Diese Rechnung ist nicht mehr vorhanden.",
  invoice_invalid_state: "Der Zahlungsstatus der Rechnung hat sich geändert. Lade die Liste neu.",
  booking_not_billable: "Die Buchung kann noch nicht verrechnet werden: Der Raum muss genutzt worden und die Nutzung vorbei sein.",
  room_free_of_charge: "Dieser Raum hat keinen Stundenpreis und wird nicht verrechnet.",
  booking_invoiced: "Die Buchung hat eine Rechnung und kann nicht gelöscht werden.",
};

export class ApiError extends Error {
  constructor(public status: number, code?: string) {
    super(
      (code && errorMessages[code]) ||
      (status >= 500
        ? "Der Server ist gerade nicht erreichbar. Versuche es erneut."
        : status === 400
          ? "Prüfe deine Eingaben und versuche es erneut."
          : "Die Anfrage konnte nicht abgeschlossen werden. Versuche es erneut."),
    );
  }
}

export async function api<T>(path: string, options: RequestInit & { json?: unknown } = {}): Promise<T> {
  const { json, ...init } = options;
  let response: Response;

  try {
    response = await fetch(`/api/v1${path}`, {
      ...init,
      cache: "no-store",
      ...(json === undefined ? {} : {
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(json),
      }),
    });
  } catch (error) {
    if (init.signal?.aborted) throw error;
    throw new ApiError(503);
  }

  if (!response.ok) {
    const problem = await response.json().catch(() => null);
    throw new ApiError(response.status, problem?.code);
  }

  return response.status === 204 ? undefined as T : response.json();
}

export function messageFor(error: unknown) {
  return error instanceof Error ? error.message : "Die Aktion ist fehlgeschlagen. Versuche es erneut.";
}
