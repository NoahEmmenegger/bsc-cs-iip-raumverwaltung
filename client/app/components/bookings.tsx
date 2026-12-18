import { useState } from "react";
import { api, ApiError, messageFor } from "../../lib/room-api";
import type { Booking, Room, Session } from "../../lib/room-api";
import { formatDate, formatSlot } from "../../lib/room-time";
import { EmptyState, Icon, Modal, Notice, useApiData } from "./ui";

const loadBookings = (path: string, signal: AbortSignal) => api<Booking[]>(path, { signal });

export function BookingList({ rooms, session, onSignIn, onBrowse, onSessionExpired }: {
  rooms: Room[];
  session: Session | null;
  onSignIn: () => void;
  onBrowse: () => void;
  onSessionExpired: () => void;
}) {
  const [history, setHistory] = useState(false);
  const [target, setTarget] = useState<Booking | null>(null);
  const [busy, setBusy] = useState(false);
  const [cancelError, setCancelError] = useState("");
  const [notice, setNotice] = useState("");
  const { data, error, loading, reload } = useApiData(
    session ? `/users/${session.user.id}/bookings` : null,
    loadBookings,
    true,
  );

  const currentTime = Date.now();
  const isUpcoming = (item: Booking) =>
    (item.status === "Booked" || item.status === "CheckedIn") && Date.parse(item.end) > currentTime;
  const bookings = (data ?? []).filter((item) => history !== isUpcoming(item));
  if (history) bookings.reverse();

  function roomName(id: string) {
    return rooms.find((room) => room.id === id)?.name ?? "Raum";
  }

  async function cancel() {
    if (!target || busy) return;
    setBusy(true);
    setCancelError("");
    try {
      await api(`/bookings/${target.id}/cancel`, { method: "POST" });
      setTarget(null);
      setNotice("Buchung storniert.");
    } catch (error) {
      setCancelError(messageFor(error));
      if (error instanceof ApiError && error.status === 401) {
        setTarget(null);
        onSessionExpired();
      }
    } finally {
      reload();
      setBusy(false);
    }
  }

  function status(item: Booking) {
    if (item.status === "Cancelled") return "Storniert";
    if (item.status === "CheckedOut") return "Ausgecheckt";
    if (item.status === "CheckedIn") return "Eingecheckt";
    return isUpcoming(item) ? "Gebucht" : "Abgelaufen";
  }

  return (
    <section className="inner-page">
      <div className="inner-heading">
        <h1>Meine Buchungen</h1>
        <p>Verwalte deine Reservationen und sieh den Check-in-Status.</p>
      </div>
      {!session ? (
        <EmptyState icon="calendar" title="Deine Buchungen ansehen">
          <p>Melde dich an, um deine Reservationen zu sehen.</p>
          <button className="button button-dark" onClick={onSignIn}>Anmelden</button>
        </EmptyState>
      ) : (
        <>
          <div className="booking-tabs" role="group" aria-label="Buchungen filtern">
            <button aria-pressed={!history} onClick={() => setHistory(false)}>Bevorstehend</button>
            <button aria-pressed={history} onClick={() => setHistory(true)}>Vergangen</button>
          </div>
          {notice && <Notice>{notice}</Notice>}
          {loading && <p className="load-line" role="status">Buchungen werden geladen …</p>}
          {error && <Notice error>{error} <button className="text-button" onClick={reload}>Erneut laden</button></Notice>}
          {data && bookings.length === 0 && (
            <EmptyState icon="calendar" title={history ? "Keine vergangenen Buchungen" : "Keine bevorstehenden Buchungen"}>
              {!history && <button className="button button-dark" onClick={onBrowse}>Räume ansehen</button>}
            </EmptyState>
          )}
          {bookings.length > 0 && (
            <ul className="booking-list">
              {bookings.map((item) => (
                <li className="booking-row" key={item.id}>
                  <span className="room-icon"><Icon name="calendar" size={21} /></span>
                  <div className="booking-info">
                    <h2>{roomName(item.roomId)}</h2>
                    <p>{formatDate(item.start)} · {formatSlot(item)} Uhr</p>
                  </div>
                  <span className={`booking-status${item.status === "CheckedIn" ? " checked-in" : ""}`}>{status(item)}</span>
                  {item.status === "Booked" && isUpcoming(item) && (
                    <button className="button button-outline" onClick={() => { setTarget(item); setCancelError(""); }}>Stornieren</button>
                  )}
                </li>
              ))}
            </ul>
          )}
        </>
      )}
      {target && (
        <Modal title="Buchung stornieren?" onClose={() => setTarget(null)} busy={busy}>
          <p className="muted">{roomName(target.roomId)} · {formatDate(target.start)} · {formatSlot(target)} Uhr</p>
          {cancelError && <Notice error>{cancelError}</Notice>}
          <div className="modal-actions">
            <button className="button button-outline" disabled={busy} onClick={() => setTarget(null)}>Buchung behalten</button>
            <button className="button button-dark" disabled={busy} onClick={cancel}>{busy ? "Wird storniert …" : "Stornieren"}</button>
          </div>
        </Modal>
      )}
    </section>
  );
}
