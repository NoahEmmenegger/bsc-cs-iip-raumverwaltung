import type { Booking, Slot } from "./room-api";

const timeZone = "Europe/Zurich";
const halfHour = 30 * 60 * 1000;
const dayInZurich = new Intl.DateTimeFormat("sv-SE", {
  timeZone, year: "numeric", month: "2-digit", day: "2-digit",
});
const longDate = new Intl.DateTimeFormat("de-CH", {
  timeZone, weekday: "long", day: "numeric", month: "long", year: "numeric",
});
const time = new Intl.DateTimeFormat("de-CH", { timeZone, hour: "2-digit", minute: "2-digit" });
const zurichOffset = new Intl.DateTimeFormat("en", { timeZone, timeZoneName: "longOffset" });

export function dateKey(date = new Date()) {
  return dayInZurich.format(date);
}

export function shiftDate(value: string, days: number) {
  const date = new Date(`${value}T12:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

function midnight(value: string) {
  // Zurich has no offset transitions between local midnight and UTC midnight.
  const guess = new Date(`${value}T00:00:00Z`);
  const offset = zurichOffset.formatToParts(guess).find((part) => part.type === "timeZoneName")!.value;
  return new Date(`${value}T00:00:00${offset.slice(3)}`);
}

export function dayBounds(value: string) {
  return { from: midnight(value).toISOString(), to: midnight(shiftDate(value, 1)).toISOString() };
}

export function futureSlots(from: string, to: string, bookings: Booking[]): Slot[] {
  const occupied = bookings
    .filter((booking) => booking.status !== "Cancelled")
    .map((booking) => ({ start: Date.parse(booking.start), end: Date.parse(booking.end) }));
  const slots: Slot[] = [];

  for (let start = Date.parse(from); start < Date.parse(to); start += halfHour) {
    const end = start + halfHour;
    if (!occupied.some((booking) => booking.start < end && booking.end > start)) {
      slots.push({ start: new Date(start).toISOString(), end: new Date(end).toISOString() });
    }
  }

  return slots;
}

export function contiguousSlots(slots: Slot[], start: string) {
  const range: Slot[] = [];
  let expectedStart = Date.parse(start);
  for (const slot of slots) {
    const slotStart = Date.parse(slot.start);
    if (slotStart < expectedStart) continue;
    if (slotStart !== expectedStart) break;
    range.push(slot);
    expectedStart = Date.parse(slot.end);
  }
  return range;
}

export function formatDate(value: string) {
  return longDate.format(new Date(value.length === 10 ? `${value}T12:00:00Z` : value));
}

export function formatTime(value: string, includeOffset = false) {
  const instant = new Date(value);
  // On the clock-change day, two available slots can have the same wall time.
  return includeOffset ? time.format(instant) + " " + zurichOffset.formatToParts(instant)
    .find((part) => part.type === "timeZoneName")!.value : time.format(instant);
}

export function hasRepeatedHour(date: string) {
  const { from, to } = dayBounds(date);
  return Date.parse(to) - Date.parse(from) > 24 * 60 * 60 * 1000;
}

export function formatSlot(slot: Slot) {
  const repeatedHour = hasRepeatedHour(dateKey(new Date(slot.start)));
  return `${formatTime(slot.start, repeatedHour)}–${formatTime(slot.end, repeatedHour)}`;
}
