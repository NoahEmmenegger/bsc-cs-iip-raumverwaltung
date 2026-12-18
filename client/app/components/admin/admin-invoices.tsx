import { useState } from "react";
import { api } from "../../../lib/room-api";
import { formatChf, paymentLabels } from "../../../lib/billing";
import type { Invoice, PaymentStatus } from "../../../lib/billing";
import { formatDate, formatSlot } from "../../../lib/room-time";
import { Icon, Notice, useApiData } from "../ui";
import { loadRooms } from "./admin-rooms";
import { loadUsers } from "./admin-users";
import { AdminAction, AdminResults } from "./admin-shared";
import type { Action } from "./admin-shared";

const loadInvoices = (path: string, signal: AbortSignal) => api<Invoice[]>(path, { signal });

export function AdminInvoices() {
  const [status, setStatus] = useState<PaymentStatus | "">("");
  const [action, setAction] = useState<Action | null>(null);
  const [notice, setNotice] = useState("");
  const invoices = useApiData(`/invoices${status ? `?status=${status}` : ""}`, loadInvoices);
  const rooms = useApiData("/rooms?activeOnly=false", loadRooms);
  const users = useApiData("/users", loadUsers);
  const roomNames = new Map(rooms.data?.map((room) => [room.id, room.name]));
  const userNames = new Map(users.data?.map((user) => [user.id, user.displayName]));
  const total = (invoices.data ?? []).filter((invoice) => invoice.status === "Open")
    .reduce((sum, invoice) => sum + invoice.amount, 0);

  return (
    <section aria-labelledby="admin-invoices-heading">
      <div className="section-heading admin-heading">
        <h2 id="admin-invoices-heading">Rechnungen</h2>
        <button className="button button-dark" onClick={() => setAction({
          title: "Fällige Rechnungen erstellen?", label: "Rechnungen erstellen", path: "/invoices/issue-due", method: "POST",
          description: "Für alle genutzten und beendeten Buchungen in Räumen mit Stundenpreis, die noch keine Rechnung haben.",
          success: "Fällige Rechnungen wurden erstellt.",
        })}>Fällige Rechnungen erstellen</button>
      </div>
      <div className="admin-toolbar">
        <label className="field">Zahlungsstatus
          <select value={status} onChange={(event) => setStatus(event.target.value as PaymentStatus | "")}>
            <option value="">Alle</option>
            {(Object.keys(paymentLabels) as PaymentStatus[]).map((key) => <option key={key} value={key}>{paymentLabels[key]}</option>)}
          </select>
        </label>
        {invoices.data && <p className="muted">Offener Betrag in dieser Liste: <strong>{formatChf(total)}</strong></p>}
      </div>
      {notice && <Notice>{notice}</Notice>}
      <AdminResults {...invoices} empty={invoices.data?.length === 0 ? "Keine Rechnungen gefunden" : undefined}>
        <ul className="admin-list">
          {invoices.data?.map((invoice) => {
            const path = `/invoices/${invoice.id}`;
            const name = userNames.get(invoice.userId) ?? invoice.userId;
            const description = `${invoice.number} · ${name} · ${formatChf(invoice.amount)}`;
            return (
              <li className="admin-row" key={invoice.id}>
                <span className="room-icon"><Icon name="calendar" /></span>
                <div className="admin-row-info">
                  <h3>{invoice.number} · {formatChf(invoice.amount)}</h3>
                  <p>{name} · {roomNames.get(invoice.roomId) ?? "Raum"}</p>
                  <p>{formatDate(invoice.periodStart)} · {formatSlot({ start: invoice.periodStart, end: invoice.periodEnd })} Uhr · {invoice.billedMinutes} Min. à {formatChf(invoice.hourlyRate)}/Std.</p>
                  <p>{invoice.vatRate > 0 ? `inkl. ${formatChf(invoice.vatAmount)} MWST (${invoice.vatRate} %)` : "ohne MWST"} · {invoice.status === "Open" ? `zahlbar bis ${formatDate(invoice.dueAt)}` : invoice.status === "Paid" && invoice.paidAt ? `bezahlt am ${formatDate(invoice.paidAt)}` : "storniert"}</p>
                </div>
                <span className={invoice.status === "Paid" ? "status-label" : "booking-status"}>{paymentLabels[invoice.status]}</span>
                <div className="admin-actions">
                  <a className="button button-outline" href={`/api/v1${path}/pdf`} target="_blank" rel="noreferrer">PDF</a>
                  {invoice.status === "Open" && <button className="button button-outline" onClick={() => setAction({
                    title: "Als bezahlt verbuchen?", label: "Als bezahlt verbuchen", path: `${path}/pay`, method: "POST",
                    description, success: "Rechnung als bezahlt verbucht.",
                  })}>Als bezahlt</button>}
                  {invoice.status === "Paid" && <button className="button button-outline" onClick={() => setAction({
                    title: "Zahlung zurücknehmen?", label: "Zahlung zurücknehmen", path: `${path}/reopen`, method: "POST",
                    description, success: "Zahlung zurückgenommen, die Rechnung ist wieder offen.",
                  })}>Zahlung zurücknehmen</button>}
                  {invoice.status === "Open" && <button className="button button-outline" onClick={() => setAction({
                    title: "Rechnung stornieren?", label: "Rechnung stornieren", path: `${path}/cancel`, method: "POST",
                    description: `${description}. Die Rechnung bleibt als Beleg erhalten, es wird aber nichts geschuldet.`,
                    success: "Rechnung storniert.",
                  })}>Stornieren</button>}
                </div>
              </li>
            );
          })}
        </ul>
      </AdminResults>
      {action && <AdminAction action={action} onClose={() => setAction(null)} onSaved={(message) => {
        setAction(null);
        setNotice(message);
        invoices.reload();
      }} />}
    </section>
  );
}
