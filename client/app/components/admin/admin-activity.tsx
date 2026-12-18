import { useState } from "react";
import { api } from "../../../lib/room-api";
import { actionLabel } from "../../../lib/billing";
import type { ActivityLogEntry } from "../../../lib/billing";
import { formatDate, formatTime } from "../../../lib/room-time";
import { Icon, useApiData } from "../ui";
import { loadUsers } from "./admin-users";
import { AdminResults } from "./admin-shared";

const loadLog = (path: string, signal: AbortSignal) => api<ActivityLogEntry[]>(path, { signal });
const entityTypes = [
  ["", "Alles"], ["Booking", "Buchungen"], ["Invoice", "Rechnungen"], ["Room", "Räume"], ["User", "Benutzer"],
] as const;

export function AdminActivity() {
  const [entityType, setEntityType] = useState("");
  const query = new URLSearchParams({ limit: "200" });
  if (entityType) query.set("entityType", entityType);
  const log = useApiData(`/activity-log?${query}`, loadLog);
  const users = useApiData("/users", loadUsers);
  const names = new Map(users.data?.map((user) => [user.id, user.displayName]));

  return (
    <section aria-labelledby="admin-activity-heading">
      <div className="section-heading admin-heading"><h2 id="admin-activity-heading">Protokoll</h2></div>
      <p className="muted">Jede Änderung an Buchungen, Rechnungen, Räumen und Benutzern wird beim Speichern festgehalten. Einträge können nicht geändert oder gelöscht werden.</p>
      <div className="admin-toolbar">
        <label className="field">Bereich
          <select value={entityType} onChange={(event) => setEntityType(event.target.value)}>
            {entityTypes.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </label>
        <button className="button button-outline" onClick={log.reload}>Aktualisieren</button>
      </div>
      <AdminResults {...log} empty={log.data?.length === 0 ? "Noch keine Einträge" : undefined}>
        <ul className="admin-list">
          {log.data?.map((entry) => (
            <li className="admin-row" key={entry.id}>
              <span className="room-icon"><Icon name="search" /></span>
              <div className="admin-row-info">
                <h3>{actionLabel(entry.action)}</h3>
                <p>{formatDate(entry.occurredAt)} · {formatTime(entry.occurredAt)} Uhr · {entry.actorUserId ? (names.get(entry.actorUserId) ?? entry.actorUserId) : "Terminal / System"}</p>
                {entry.details && <p>{entry.details}</p>}
              </div>
              <span className="booking-status">{entry.entityType}</span>
            </li>
          ))}
        </ul>
      </AdminResults>
    </section>
  );
}
