import { useState } from "react";
import { api } from "../../../lib/room-api";
import type { Booking } from "../../../lib/room-api";
import { dateKey, dayBounds, formatDate, formatSlot, formatTime } from "../../../lib/room-time";
import { EmptyState, Icon, Modal, Notice, useApiData } from "../ui";
import { loadRooms } from "./admin-rooms";
import { loadUsers } from "./admin-users";
import { AdminAction, AdminRecord, AdminResults } from "./admin-shared";
import type { Action } from "./admin-shared";

const loadBooking = (path: string, signal: AbortSignal) =>
  api<Booking & { checkedInAt: string | null; checkedOutAt: string | null }>(path, { signal });
const loadBookings = (path: string, signal: AbortSignal) => api<Booking[]>(path, { signal });
const statuses: Record<Booking["status"], string> = {
  Booked: "Gebucht", CheckedIn: "Eingecheckt", Cancelled: "Storniert", CheckedOut: "Ausgecheckt",
};

export function AdminBookings({ initialRoom }: { initialRoom: string }) {
  const rooms = useApiData("/rooms?activeOnly=false", loadRooms);
  const users = useApiData("/users", loadUsers);
  const [selectedRoom, setSelectedRoom] = useState(initialRoom);
  const [date, setDate] = useState(() => dateKey());
  const [userId, setUserId] = useState("");
  const [detailsPath, setDetailsPath] = useState<string | null>(null);
  const [activeOnly, setActiveOnly] = useState(false);
  const [action, setAction] = useState<Action | null>(null);
  const [notice, setNotice] = useState("");
  const room = rooms.data?.find((item) => item.id === selectedRoom) ?? rooms.data?.[0];
  const query = new URLSearchParams({ ...dayBounds(date), activeOnly: String(activeOnly) });
  if (userId) query.set("userId", userId);
  const bookings = useApiData(room ? `/rooms/${room.id}/bookings?${query}` : null, loadBookings, true);
  const names = new Map(users.data?.map((user) => [user.id, user.displayName]));

  return (
    <section aria-labelledby="admin-bookings-heading">
      <div className="section-heading admin-heading"><h2 id="admin-bookings-heading">Buchungen</h2></div>
      <AdminResults {...rooms} empty={rooms.data?.length === 0 ? "Keine Räume vorhanden" : undefined}>
        {room && <>
          <div className="admin-toolbar">
            <label className="field">Raum
              <select value={room.id} onChange={(event) => { setSelectedRoom(event.target.value); setNotice(""); }}>
                {rooms.data?.map((item) => <option key={item.id} value={item.id}>{item.name}{item.isActive ? "" : " (inaktiv)"}</option>)}
              </select>
            </label>
            <label className="field">Datum
              <input type="date" required min="0001-01-02" max="9999-12-30" value={date} onChange={(event) => {
                if (event.target.value && event.target.validity.valid) setDate(event.target.value);
              }} />
            </label>
            <label className="field">Benutzer
              <select value={userId} onChange={(event) => setUserId(event.target.value)}>
                <option value="">Alle Benutzer</option>
                {users.data?.map((user) => <option key={user.id} value={user.id}>{user.displayName} · {user.email}</option>)}
              </select>
            </label>
            <label className="admin-checkbox">
              <input type="checkbox" checked={activeOnly} onChange={(event) => setActiveOnly(event.target.checked)} /> Nur offene Buchungen
            </label>
          </div>
          {notice && <Notice>{notice}</Notice>}
          {users.error && <Notice error>Benutzernamen konnten nicht geladen werden. <button className="text-button" onClick={users.reload}>Erneut laden</button></Notice>}
          <AdminResults {...bookings}>
            {bookings.data?.length === 0 && <EmptyState icon="calendar" title="Keine Buchungen an diesem Tag" />}
            <ul className="admin-list">
              {bookings.data?.map((booking) => {
                const path = `/bookings/${booking.id}`;
                const now = Date.now();
                const canCheckIn = booking.status === "Booked" && Date.parse(booking.checkInOpensAt) <= now && now < Date.parse(booking.end);
                const name = names.get(booking.userId) ?? booking.userId;
                const description = `${room.name} · ${name} · ${formatDate(booking.start)} · ${formatSlot(booking)} Uhr`;
                return (
                  <li className="admin-row" key={booking.id}>
                    <span className="room-icon"><Icon name="calendar" /></span>
                    <div className="admin-row-info">
                      <h3>{name}</h3>
                      <p>{formatDate(booking.start)} · {formatSlot(booking)} Uhr</p>
                    </div>
                    <span className={booking.status === "CheckedIn" ? "status-label" : "booking-status"}>{statuses[booking.status]}</span>
                    <div className="admin-actions">
                      <button className="button button-outline" onClick={() => setDetailsPath(path)}>Details</button>
                      {canCheckIn && <button className="button button-outline" onClick={() => setAction({
                        title: "Buchung einchecken?", label: "Einchecken", path: `${path}/check-in`, method: "POST",
                        description, success: "Buchung eingecheckt.",
                      })}>Einchecken</button>}
                      {booking.status === "Booked" && <button className="button button-outline" onClick={() => setAction({
                        title: "Buchung stornieren?", label: "Stornieren", path: `${path}/cancel`, method: "POST",
                        description, success: "Buchung storniert.",
                      })}>Stornieren</button>}
                      {(booking.status === "CheckedIn" || booking.status === "CheckedOut") && <button className="button button-outline" onClick={() => setAction({
                        title: "Rechnung erstellen?", label: "Rechnung erstellen", path: `${path}/invoice`, method: "POST",
                        description: `${description}. Verrechnet wird die tatsächliche Nutzung zum Stundenpreis des Raums; die Nutzung muss beendet sein.`,
                        success: "Rechnung erstellt. Du findest sie unter «Rechnungen».",
                      })}>Rechnung</button>}
                      <button className="button button-outline" onClick={() => setAction({
                        title: "Buchung endgültig löschen?", label: "Endgültig löschen", path, method: "DELETE",
                        description: `${description}. Die Buchung und ihr Check-in-Verlauf werden dauerhaft gelöscht.`, success: "Buchung gelöscht.",
                      })}>Löschen</button>
                    </div>
                  </li>
                );
              })}
            </ul>
          </AdminResults>
        </>}
      </AdminResults>
      {detailsPath && <AdminRecord path={detailsPath} load={loadBooking} title="Buchungsdetails" onClose={() => setDetailsPath(null)}>
        {(booking) => (
          <Modal title="Buchungsdetails" onClose={() => setDetailsPath(null)} busy={false}>
            <div className="stack-form">
              <p>{room?.name} · {names.get(booking.userId) ?? booking.userId}</p>
              <p>{formatDate(booking.start)} · {formatSlot(booking)} Uhr</p>
              <p>Status: {statuses[booking.status]}</p>
              {booking.checkedInAt && <p>Check-in am {formatDate(booking.checkedInAt)} um {formatTime(booking.checkedInAt)} Uhr</p>}
              {booking.checkedOutAt && <p>Check-out am {formatDate(booking.checkedOutAt)} um {formatTime(booking.checkedOutAt)} Uhr</p>}
            </div>
          </Modal>
        )}
      </AdminRecord>}
      {action && <AdminAction action={action} onClose={() => setAction(null)} onSaved={(message) => {
        setAction(null);
        setNotice(message);
        bookings.reload();
      }} />}
    </section>
  );
}
