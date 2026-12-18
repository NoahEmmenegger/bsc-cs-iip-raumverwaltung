import assert from "node:assert/strict";
import test from "node:test";
import { actionLabel, formatChf, paymentLabels } from "../lib/billing.ts";

test("amounts are shown in CHF with two decimals", () => {
  assert.match(formatChf(30), /^CHF 30[.,]00$/);
  assert.match(formatChf(2.9), /^CHF 2[.,]90$/);
  assert.match(formatChf(1234.5), /^CHF 1.?234[.,]50$/);
});

test("every payment status has a German label", () => {
  assert.deepEqual(Object.keys(paymentLabels).sort(), ["Cancelled", "Open", "Paid"]);
});

test("known actions are translated and unknown ones are kept", () => {
  assert.equal(actionLabel("invoice.paid"), "Rechnung bezahlt");
  assert.equal(actionLabel("something.new"), "something.new");
});
