import { useState } from "react";
import type { FormEvent } from "react";
import { api, messageFor } from "../../../lib/room-api";
import { formatChf } from "../../../lib/billing";
import type { Room } from "../../../lib/room-api";
import { Icon, Notice, useApiData } from "../ui";
import { AdminAction, AdminRecord, AdminResults } from "./admin-shared";
import type { Action } from "./admin-shared";

const loadRoom = (path: string, signal: AbortSignal) => api<Room>(path, { signal });
export const loadRooms = (path: string, signal: AbortSignal) => api<Room[]>(path, { signal });

function editRoom(room?: Room): Action {
  return {
    title: room ? "Raum bearbeiten" : "Raum anlegen",
    label: room ? "Speichern" : "Raum anlegen",
    method: room ? "PUT" : "POST",
    path: room ? `/rooms/${room.id}` : "/rooms",
    success: room ? "Raum gespeichert." : "Raum angelegt.",
    fields: <>
      <label className="field">Raumname<input name="name" required maxLength={100} defaultValue={room?.name} /></label>
      <label className="field">Gebäude<input name="building" required maxLength={100} defaultValue={room?.building} /></label>
      <label className="field">Etage<input name="floor" required type="number" defaultValue={room?.floor ?? 0} /></label>
      <label className="field">Kapazität<input name="capacity" required type="number" min={1} defaultValue={room?.capacity} /></label>
    </>,
    body: (data) => ({
      name: String(data.get("name")).trim(),
      building: String(data.get("building")).trim(),
      floor: Number(data.get("floor")),
      capacity: Number(data.get("capacity")),
    }),
  };
}

export function AdminRooms({ onRoomsChanged, onBookings }: {
  onRoomsChanged: () => void;
  onBookings: (roomId: string) => void;
}) {
  const rooms = useApiData("/rooms?activeOnly=false", loadRooms);
  const [search, setSearch] = useState("");
  const [lookupBusy, setLookupBusy] = useState(false);
  const [lookupError, setLookupError] = useState("");
  const [notice, setNotice] = useState("");
  const [action, setAction] = useState<Action | null>(null);
  const [editPath, setEditPath] = useState<string | null>(null);
  const term = search.trim().toLowerCase();
  const visible = (rooms.data ?? []).filter((room) =>
    [room.name, room.building, room.readerId].some((value) => value?.toLowerCase().includes(term)),
  );

  async function findReader(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const readerId = String(new FormData(event.currentTarget).get("readerId")).trim();
    if (!readerId || lookupBusy) return;
    setLookupBusy(true);
    setLookupError("");
    try {
      const room = await api<Room>(`/rooms/by-reader/${encodeURIComponent(readerId)}`);
      setSearch(room.readerId ?? room.name);
      rooms.reload();
    } catch (error) {
      setLookupError(messageFor(error));
    } finally {
      setLookupBusy(false);
    }
  }

  function onSaved(message: string) {
    setAction(null);
    setEditPath(null);
    setNotice(message);
    rooms.reload();
    onRoomsChanged();
  }

  return (
    <section aria-labelledby="admin-rooms-heading">
      <div className="section-heading admin-heading">
        <h2 id="admin-rooms-heading">Räume</h2>
        <button className="button button-dark" onClick={() => setAction(editRoom())}>Raum anlegen</button>
      </div>
      <div className="admin-toolbar">
        <label className="field">Räume filtern
          <input type="search" value={search} onChange={(event) => setSearch(event.target.value)} placeholder="Raum, Gebäude oder Leser-ID" />
        </label>
        <form className="admin-reader-search" onSubmit={findReader}>
          <label className="field">Leser-ID
            <input name="readerId" required maxLength={64} placeholder="z. B. reader-h2-301" />
          </label>
          <button className="button button-outline" disabled={lookupBusy}>{lookupBusy ? "Suche läuft …" : "Raum zum Leser finden"}</button>
        </form>
      </div>
      {lookupError && <Notice error>{lookupError}</Notice>}
      {notice && <Notice>{notice}</Notice>}
      <AdminResults {...rooms} empty={visible.length === 0 ? "Keine Räume gefunden" : undefined}>
        <ul className="admin-list">
          {visible.map((room) => {
            const path = `/rooms/${room.id}`;
            return (
              <li key={room.id} className="admin-row">
                <span className="room-icon"><Icon name="rooms" /></span>
                <div className="admin-row-info">
                  <h3>{room.name}</h3>
                  <p>{room.building} · Etage {room.floor} · {room.capacity} Plätze</p>
                  <p>{room.readerId ? `Leser ${room.readerId}` : "Kein Leser zugewiesen"}</p>
                  <p>{room.hourlyRate > 0 ? `${formatChf(room.hourlyRate)} pro Stunde` : "Kostenlos (kein Stundenpreis)"}</p>
                </div>
                <span className={room.isActive ? "status-label" : "booking-status"}>{room.isActive ? "Aktiv" : "Inaktiv"}</span>
                <div className="admin-actions">
                  <button className="button button-outline" onClick={() => setEditPath(path)}>Bearbeiten</button>
                  <button className="button button-outline" onClick={() => setAction({
                    title: "NFC-Leser zuweisen", label: "Leser speichern", path: `${path}/reader`, method: "PUT",
                    description: room.name, success: "NFC-Leser zugewiesen.",
                    fields: <label className="field">Leser-ID<input name="readerId" required maxLength={64} defaultValue={room.readerId ?? ""} /></label>,
                    body: (data) => ({ readerId: String(data.get("readerId")).trim() }),
                  })}>{room.readerId ? "Leser ändern" : "Leser zuweisen"}</button>
                  {room.readerId && <button className="button button-outline" onClick={() => setAction({
                    title: "NFC-Leser entfernen?", label: "Leser entfernen", path: `${path}/reader`, method: "DELETE",
                    description: `Ohne Leser ist der Check-in am Terminal von ${room.name} nicht möglich.`, success: "NFC-Leser entfernt.",
                  })}>Leser entfernen</button>}
                  <button className="button button-outline" onClick={() => setAction({
                    title: "Stundenpreis festlegen", label: "Preis speichern", path: `${path}/rate`, method: "PUT",
                    description: `${room.name}. Mit 0 ist der Raum kostenlos. Bereits erstellte Rechnungen behalten ihren Preis.`,
                    success: "Stundenpreis gespeichert.",
                    fields: <label className="field">Preis pro Stunde (CHF)<input name="hourlyRate" required type="number" min={0} max={10000} step="0.05" defaultValue={room.hourlyRate} /></label>,
                    body: (data) => ({ hourlyRate: Number(data.get("hourlyRate")) }),
                  })}>Stundenpreis</button>
                  <button className="button button-outline" onClick={() => onBookings(room.id)}>Buchungen ansehen</button>
                  {room.isActive && <button className="button button-outline" onClick={() => setAction({
                    title: `${room.name} deaktivieren?`, label: "Deaktivieren", path, method: "DELETE",
                    description: "Bestehende Buchungen bleiben erhalten. Der Raum kann danach nicht mehr gebucht werden.",
                    success: "Raum deaktiviert.",
                  })}>Deaktivieren</button>}
                </div>
              </li>
            );
          })}
        </ul>
      </AdminResults>
      {editPath && <AdminRecord path={editPath} load={loadRoom} title="Raum bearbeiten" onClose={() => setEditPath(null)}>
        {(room) => <AdminAction action={editRoom(room)}
          onClose={() => setEditPath(null)} onSaved={onSaved} />}
      </AdminRecord>}
      {action && <AdminAction action={action} onClose={() => setAction(null)} onSaved={onSaved} />}
    </section>
  );
}
