import { useEffect, useState } from "react";
import { api, messageFor } from "../../lib/room-api";
import type { Booking, Room, Session, Slot } from "../../lib/room-api";
import { contiguousSlots, dateKey, dayBounds, formatDate, formatSlot, formatTime, futureSlots, hasRepeatedHour, shiftDate } from "../../lib/room-time";
import { EmptyState, Icon, Notice, useApiData } from "./ui";

async function loadSlots(path: string, signal: AbortSignal) {
  if (path.endsWith("/free-slots")) {
    const result = await api<{ slots: Slot[] }>(path, { signal });
    return result.slots;
  }

  const params = new URLSearchParams(path.split("?")[1]);
  const bookings = await api<Booking[]>(path, { signal });
  return futureSlots(params.get("from")!, params.get("to")!, bookings);
}

function SlotPanel({ room, date, today, session, onSignIn, onShowBookings }: {
  room: Room;
  date: string;
  today: string;
  session: Session | null;
  onSignIn: () => void;
  onShowBookings: () => void;
}) {
  const path = `/rooms/${room.id}`;
  const slotPath = date === today
    ? `${path}/free-slots`
    : `${path}/bookings?${new URLSearchParams(dayBounds(date))}`;
  const { data: slots, error, loading, reload } = useApiData(slotPath, loadSlots, true);
  const [start, setStart] = useState("");
  const [length, setLength] = useState(1);
  const [bookingError, setBookingError] = useState("");
  const [confirmation, setConfirmation] = useState<Slot | null>(null);
  const [busy, setBusy] = useState(false);
  const range = start ? contiguousSlots(slots ?? [], start) : [];
  const end = range[length - 1]?.end;
  const slot = end ? { start, end } : null;
  const showOffset = hasRepeatedHour(date);

  async function book() {
    if (!slot || busy) return;
    if (!session) {
      onSignIn();
      return;
    }

    setBusy(true);
    setBookingError("");
    try {
      await api<Booking>(`${path}/bookings`, { method: "POST", json: { ...slot, userId: session.user.id } });
      setConfirmation(slot);
      setStart("");
      setLength(1);
    } catch (error) {
      setBookingError(messageFor(error));
    } finally {
      setBusy(false);
      reload();
    }
  }

  return (
    <section className="slot-panel" aria-labelledby="slot-heading">
      <div className="panel-heading">
        <div>
          <span className="eyebrow">Zeitfenster</span>
          <h3 id="slot-heading">{room.name}</h3>
        </div>
        {Boolean(slots?.length) && <span className="status-label"><i />{slots!.length} frei</span>}
      </div>
      {loading && <p className="load-line" role="status">Zeiten werden geladen …</p>}
      {error && <Notice error>{error} <button className="text-button" onClick={reload}>Erneut laden</button></Notice>}
      {slots?.length === 0 && (
        <EmptyState icon="clock" title="Keine freien Zeitfenster">
          <p>Wähle einen anderen Raum oder ein anderes Datum.</p>
        </EmptyState>
      )}
      {Boolean(slots?.length) && (
        <>
          <div className="slot-grid" role="group" aria-label="Startzeit wählen">
            {slots!.map((item) => (
              <button key={item.start} type="button" className="slot-button" aria-pressed={item.start === start}
                disabled={busy} onClick={() => { setStart(item.start); setLength(1); setBookingError(""); }}>
                {formatTime(item.start, showOffset)}
              </button>
            ))}
          </div>
          {start && !slot && <p className="muted slot-note">Die Auswahl ist nicht mehr verfügbar. Wähle eine neue Zeit.</p>}
        </>
      )}
      {bookingError && <Notice error>{bookingError}</Notice>}
      {session && confirmation && (
        <Notice>
          <Icon name="check" size={18} />
          <span><strong>Raum gebucht</strong> · {formatSlot(confirmation)} Uhr</span>
          <button className="text-button" onClick={onShowBookings}>Meine Buchungen</button>
        </Notice>
      )}
      {slot && (
        <div className="field duration-field">
          <label htmlFor="booking-duration">Dauer</label>
          <span className="select-wrap">
            <select id="booking-duration" value={length} disabled={busy} onChange={(event) => setLength(Number(event.target.value))}>
              {range.map((item, index) => <option key={item.end} value={index + 1}>{(index + 1) * 30} Minuten</option>)}
            </select>
            <Icon name="down" size={16} />
          </span>
        </div>
      )}
      <div className="slot-footer">
        <span className="slot-summary"><Icon name="clock" size={17} />{slot ? `${formatSlot(slot)} Uhr` : "Startzeit wählen"}</span>
        <button className="button button-dark" onClick={book} disabled={!slot || busy}>
          {busy ? "Wird gebucht …" : session || !slot ? "Raum buchen" : "Anmelden und buchen"}
        </button>
      </div>
    </section>
  );
}

export function RoomExplorer({ rooms, roomsError, roomsLoading, reloadRooms, session, onSignIn, onShowBookings }: {
  rooms: Room[];
  roomsError: string;
  roomsLoading: boolean;
  reloadRooms: () => void;
  session: Session | null;
  onSignIn: () => void;
  onShowBookings: () => void;
}) {
  const [today, setToday] = useState("");
  const [chosenDate, setChosenDate] = useState("");
  const [search, setSearch] = useState("");
  const [building, setBuilding] = useState("");
  const [roomId, setRoomId] = useState("");
  const date = chosenDate > today ? chosenDate : today;

  useEffect(() => {
    const refresh = () => setToday(dateKey());
    refresh();
    const timer = window.setInterval(refresh, 30_000);
    document.addEventListener("visibilitychange", refresh);
    return () => {
      window.clearInterval(timer);
      document.removeEventListener("visibilitychange", refresh);
    };
  }, []);

  const activeRooms = rooms.filter((room) => room.isActive);
  const buildings = [...new Set(activeRooms.map((room) => room.building))].sort((a, b) => a.localeCompare(b, "de-CH"));
  const query = search.trim().toLocaleLowerCase("de-CH");
  const matches = activeRooms.filter((room) =>
    (!building || room.building === building) &&
    `${room.name} ${room.building}`.toLocaleLowerCase("de-CH").includes(query));
  const room = matches.find((item) => item.id === roomId) ?? matches[0];

  return (
    <section className="explorer" id="raeume" aria-labelledby="rooms-heading">
      <div className="section-heading">
        <div>
          <h2 id="rooms-heading">Räume finden</h2>
          <p>Wähle einen Raum und eine freie Zeit.</p>
        </div>
        <div className="date-control">
          <button className="icon-button" aria-label="Vorheriger Tag" disabled={!today || date === today}
            onClick={() => setChosenDate(shiftDate(date, -1))}><Icon name="left" size={17} /></button>
          <label className="date-field">
            <Icon name="calendar" size={17} />
            <span>{date === today ? "Heute" : formatDate(date)}</span>
            <input type="date" aria-label="Buchungsdatum" min={today} value={date} disabled={!today}
              onChange={(event) => { if (event.target.value >= today) setChosenDate(event.target.value); }} />
          </label>
          <button className="icon-button" aria-label="Nächster Tag" disabled={!today}
            onClick={() => setChosenDate(shiftDate(date, 1))}><Icon name="right" size={17} /></button>
        </div>
      </div>

      <div className="room-layout">
        <div className="room-directory">
          <div className="room-filters">
            <label className="search-field">
              <Icon name="search" size={18} />
              <input type="search" placeholder="Raum suchen" aria-label="Raum suchen" value={search}
                onChange={(event) => setSearch(event.target.value)} />
            </label>
            <label className="select-wrap building-filter">
              <select aria-label="Gebäude filtern" value={building} onChange={(event) => setBuilding(event.target.value)}>
                <option value="">Alle Gebäude</option>
                {buildings.map((item) => <option key={item}>{item}</option>)}
              </select>
              <Icon name="down" size={16} />
            </label>
          </div>
          <div className="directory-heading">
            <span className="eyebrow">Raumübersicht</span>
            {!roomsLoading && !roomsError && <span>{matches.length} {matches.length === 1 ? "Raum" : "Räume"}</span>}
          </div>
          {roomsLoading && <p className="load-line" role="status">Räume werden geladen …</p>}
          {roomsError && <Notice error>{roomsError} <button className="text-button" onClick={reloadRooms}>Erneut laden</button></Notice>}
          {!roomsLoading && !roomsError && matches.length === 0 && (
            <EmptyState icon="rooms" title={activeRooms.length ? "Keine passenden Räume" : "Keine buchbaren Räume"}>
              {activeRooms.length > 0 && <button className="text-button" onClick={() => { setSearch(""); setBuilding(""); }}>Filter zurücksetzen</button>}
            </EmptyState>
          )}
          {matches.length > 0 && (
            <ul className="room-list">
              {matches.map((item) => (
                <li key={item.id}>
                  <button type="button" className="room-row" aria-pressed={item.id === room?.id} onClick={() => setRoomId(item.id)}>
                    <span className="room-icon"><Icon name="door" size={21} /></span>
                    <span className="room-details">
                      <strong>{item.name}</strong>
                      <span><Icon name="place" size={15} />{item.building} · {item.floor === 0 ? "EG" : `Etage ${item.floor}`}</span>
                    </span>
                    <span className="room-capacity" title={`${item.capacity} Plätze`}><Icon name="users" size={17} />{item.capacity}<span className="sr-only"> Plätze</span></span>
                    <Icon name="right" size={17} />
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
        {room && today ? <SlotPanel key={`${room.id}:${date}`} room={room} date={date} today={today} session={session}
          onSignIn={onSignIn} onShowBookings={onShowBookings} /> : (
          <div className="slot-panel slot-placeholder">
            <EmptyState icon="calendar" title="Zeitfenster anzeigen"><p>Wähle einen Raum aus der Übersicht.</p></EmptyState>
          </div>
        )}
      </div>
    </section>
  );
}
