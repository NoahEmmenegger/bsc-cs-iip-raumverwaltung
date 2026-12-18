import { useState } from "react";
import type { User } from "../../../lib/room-api";
import { AdminActivity } from "./admin-activity";
import { AdminBookings } from "./admin-bookings";
import { AdminInvoices } from "./admin-invoices";
import { AdminRooms } from "./admin-rooms";
import { AdminUsers } from "./admin-users";

const sections = [
  { id: "rooms", label: "Räume und Leser" },
  { id: "users", label: "Benutzer und Karten" },
  { id: "bookings", label: "Buchungen" },
  { id: "invoices", label: "Rechnungen" },
  { id: "activity", label: "Protokoll" },
] as const;

export function AdminPanel({ user, onRoomsChanged, onUserChanged }: {
  user: User;
  onRoomsChanged: () => void;
  onUserChanged: () => void;
}) {
  const [section, setSection] = useState<(typeof sections)[number]["id"]>("rooms");
  const [bookingRoom, setBookingRoom] = useState("");

  return (
    <section className="inner-page">
      <div className="inner-heading"><h1>Verwaltung</h1></div>
      <div className="booking-tabs admin-tabs" role="group" aria-label="Verwaltungsbereich">
        {sections.map((item) => (
          <button key={item.id} aria-pressed={section === item.id} onClick={() => setSection(item.id)}>{item.label}</button>
        ))}
      </div>
      {section === "rooms" && <AdminRooms onRoomsChanged={onRoomsChanged} onBookings={(roomId) => {
        setBookingRoom(roomId);
        setSection("bookings");
      }} />}
      {section === "users" && <AdminUsers currentUser={user} onUserChanged={onUserChanged} />}
      {section === "bookings" && <AdminBookings initialRoom={bookingRoom} />}
      {section === "invoices" && <AdminInvoices />}
      {section === "activity" && <AdminActivity />}
    </section>
  );
}
