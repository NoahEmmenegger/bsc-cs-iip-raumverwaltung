import assert from "node:assert/strict";
import test from "node:test";
import { contiguousSlots, dayBounds, futureSlots, hasRepeatedHour } from "../lib/room-time.ts";

test("Zurich date bounds follow the spring and autumn clock changes", () => {
  const spring = dayBounds("2026-03-29");
  const autumn = dayBounds("2026-10-25");
  assert.equal(futureSlots(spring.from, spring.to, []).length, 46);
  assert.equal(futureSlots(autumn.from, autumn.to, []).length, 50);
  assert.equal(hasRepeatedHour("2026-10-25"), true);
  assert.equal(hasRepeatedHour("2026-03-29"), false);
});

test("free times respect overlap boundaries and stop multi-slot bookings at a gap", () => {
  const from = "2026-11-21T09:00:00.000Z";
  const to = "2026-11-21T11:00:00.000Z";
  const slots = futureSlots(from, to, [
    { start: "2026-11-21T09:30:00Z", end: "2026-11-21T10:00:00Z", status: "Cancelled" },
    { start: "2026-11-21T10:00:00Z", end: "2026-11-21T10:05:00Z", status: "CheckedOut" },
  ]);

  assert.deepEqual(slots.map((slot) => slot.start), [
    from, "2026-11-21T09:30:00.000Z", "2026-11-21T10:30:00.000Z",
  ]);
  assert.equal(contiguousSlots(slots, from).length, 2);
});
