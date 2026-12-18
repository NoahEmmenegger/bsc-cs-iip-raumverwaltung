import { useEffect, useState } from "react";
import { api, messageFor, normalizeCardId, roleLabels } from "../../../lib/room-api";
import type { User, UserRole } from "../../../lib/room-api";
import { Icon, Modal, Notice, useApiData } from "../ui";
import { AdminAction, AdminRecord, AdminResults } from "./admin-shared";
import type { Action } from "./admin-shared";

const loadUser = (path: string, signal: AbortSignal) => api<User>(path, { signal });
export const loadUsers = (path: string, signal: AbortSignal) => api<User[]>(path, { signal });

function editUser(user?: User, ownAccount = false): Action {
  return {
    title: user ? "Benutzer bearbeiten" : "Benutzer anlegen",
    label: user ? "Speichern" : "Benutzer anlegen",
    path: user ? `/users/${user.id}` : "/users",
    method: user ? "PUT" : "POST",
    description: user ? user.email : "Der Benutzer wird für die NFC-Nutzung angelegt. Die API legt dabei kein Passwort für die Web-Anmeldung fest.",
    success: user ? "Benutzer gespeichert." : "Benutzer angelegt.",
    fields: <>
      {!user && <label className="field">E-Mail-Adresse<input name="email" type="email" required maxLength={254} /></label>}
      <label className="field">Anzeigename<input name="displayName" required maxLength={100} defaultValue={user?.displayName} /></label>
      <label className="field">Rolle
        <select name="role" defaultValue={user?.role ?? "Member"} disabled={ownAccount}>
          {Object.entries(roleLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
        </select>
      </label>
      {!user && <label className="field">Karten-ID (optional)
        <input name="cardId" maxLength={64} />
      </label>}
    </>,
    body: (data) => ({
      displayName: String(data.get("displayName")).trim(),
      role: ownAccount ? user?.role : data.get("role"),
      ...(!user && {
        email: String(data.get("email")).trim(),
        cardId: String(data.get("cardId")).trim() || null,
      }),
    }),
  };
}

const codeExpiryTime = new Intl.DateTimeFormat("de-CH", {
  timeZone: "Europe/Zurich", hour: "2-digit", minute: "2-digit", second: "2-digit",
});

function NfcCodeDialog({ user, onClose }: { user: User; onClose: () => void }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [result, setResult] = useState<{ code: string; expiresAt: string; expiresInSeconds: number } | null>(null);

  useEffect(() => {
    if (!result) return;
    const delay = Math.max(0, Date.parse(result.expiresAt) - Date.now());
    const timer = window.setTimeout(() => setResult(null), delay);
    return () => window.clearTimeout(timer);
  }, [result]);

  async function issueCode() {
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      setResult(await api(`/users/${user.id}/nfc-codes`, { method: "POST" }));
    } catch (error) {
      setError(messageFor(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title="NFC-Einmalcode" onClose={onClose} busy={busy}>
      <div className="stack-form admin-code">
        <p className="muted">{user.displayName} · {user.email}</p>
        {error && <Notice error>{error}</Notice>}
        {result ? (
          <Notice>
            <strong>{result.code}</strong>
            <span>Einmal verwendbar, gültig bis {codeExpiryTime.format(new Date(result.expiresAt))} Uhr (maximal {result.expiresInSeconds} Sekunden).</span>
          </Notice>
        ) : (
          <>
            <p className="muted">Ein neuer Code ersetzt den bisherigen Einmalcode dieses Benutzers.</p>
            <button className="button button-dark" onClick={issueCode} disabled={busy}>{busy ? "Wird erstellt …" : "Einmalcode erstellen"}</button>
          </>
        )}
      </div>
    </Modal>
  );
}

export function AdminUsers({ currentUser, onUserChanged }: { currentUser: User; onUserChanged: () => void }) {
  const [role, setRole] = useState<"" | UserRole>("");
  const [activeOnly, setActiveOnly] = useState(false);
  const [search, setSearch] = useState("");
  const [notice, setNotice] = useState("");
  const [action, setAction] = useState<Action | null>(null);
  const [editPath, setEditPath] = useState<string | null>(null);
  const [codeUser, setCodeUser] = useState<User | null>(null);
  const query = new URLSearchParams({ activeOnly: String(activeOnly) });
  if (role) query.set("role", role);
  const users = useApiData(`/users?${query}`, loadUsers);
  const term = search.trim().toLowerCase();
  const visible = (users.data ?? []).filter((user) =>
    [user.displayName, user.email, user.cardId].some((value) => value?.toLowerCase().includes(term)),
  );

  function onSaved(message: string, path?: string) {
    setAction(null);
    setEditPath(null);
    setNotice(message);
    users.reload();
    if (path === `/users/${currentUser.id}` || path === `/users/${currentUser.id}/card`) onUserChanged();
  }

  return (
    <section aria-labelledby="admin-users-heading">
      <div className="section-heading admin-heading">
        <h2 id="admin-users-heading">Benutzer</h2>
        <button className="button button-dark" onClick={() => setAction(editUser())}>Benutzer anlegen</button>
      </div>
      <div className="admin-toolbar">
        <label className="field">Benutzer filtern
          <input type="search" value={search} onChange={(event) => setSearch(event.target.value)} placeholder="Name, E-Mail oder Karten-ID" />
        </label>
        <label className="field">Rolle
          <select value={role} onChange={(event) => setRole(event.target.value as "" | UserRole)}>
            <option value="">Alle Rollen</option>
            {Object.entries(roleLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </label>
        <label className="admin-checkbox">
          <input type="checkbox" checked={activeOnly} onChange={(event) => setActiveOnly(event.target.checked)} /> Nur aktive Benutzer
        </label>
      </div>
      {notice && <Notice>{notice}</Notice>}
      <AdminResults {...users} empty={visible.length === 0 ? "Keine Benutzer gefunden" : undefined}>
        <ul className="admin-list">
          {visible.map((user) => {
            const path = `/users/${user.id}`;
            const ownAccount = user.id === currentUser.id;
            return (
              <li key={user.id} className="admin-row">
                <span className="room-icon"><Icon name="user" /></span>
                <div className="admin-row-info">
                  <h3>{user.displayName}{ownAccount ? " (du)" : ""}</h3>
                  <p>{user.email} · {roleLabels[user.role]}</p>
                  <p>{user.cardId ? `Karte ${user.cardId}` : "Keine NFC-Karte verknüpft"}</p>
                </div>
                <span className={user.isActive ? "status-label" : "booking-status"}>{user.isActive ? "Aktiv" : "Inaktiv"}</span>
                <div className="admin-actions">
                  <button className="button button-outline" onClick={() => setEditPath(path)}>Bearbeiten</button>
                  <button className="button button-outline" onClick={() => setAction({
                    title: "NFC-Karte zuweisen", label: "Karte speichern", path: `${path}/card`, method: "PUT",
                    description: user.cardId ? "Beim Wechsel der Karte wird die bisherige Terminal-PIN gelöscht." : user.displayName,
                    success: "NFC-Karte gespeichert.",
                    fields: <label className="field">Karten-ID<input name="cardId" required maxLength={64} pattern="[A-Za-z0-9_\\-]+" defaultValue={user.cardId ?? ""} /></label>,
                    body: (data) => ({ cardId: normalizeCardId(String(data.get("cardId"))) }),
                  })}>{user.cardId ? "Karte ändern" : "Karte zuweisen"}</button>
                  {user.cardId && <button className="button button-outline" onClick={() => setAction({
                    title: "NFC-Karte entfernen?", label: "Karte entfernen", path: `${path}/card`, method: "DELETE",
                    description: `Die Karte und die dazugehörige Terminal-PIN von ${user.displayName} werden entfernt.`,
                    success: "NFC-Karte entfernt.",
                  })}>Karte entfernen</button>}
                  {user.isActive && <button className="button button-outline" onClick={() => setCodeUser(user)}>NFC-Einmalcode</button>}
                  {user.isActive && !ownAccount && <button className="button button-outline" onClick={() => setAction({
                    title: `${user.displayName} deaktivieren?`, label: "Deaktivieren", path, method: "DELETE",
                    description: "Der Benutzer kann sich danach nicht mehr anmelden. Bestehende Buchungen bleiben erhalten.",
                    success: "Benutzer deaktiviert.",
                  })}>Deaktivieren</button>}
                </div>
              </li>
            );
          })}
        </ul>
      </AdminResults>
      {editPath && <AdminRecord path={editPath} load={loadUser} title="Benutzer bearbeiten" onClose={() => setEditPath(null)}>
        {(user) => <AdminAction action={editUser(user, user.id === currentUser.id)}
          onClose={() => setEditPath(null)} onSaved={(message) => onSaved(message, editPath)} />}
      </AdminRecord>}
      {action && <AdminAction action={action} onClose={() => setAction(null)} onSaved={(message) => onSaved(message, action.path)} />}
      {codeUser && <NfcCodeDialog user={codeUser} onClose={() => setCodeUser(null)} />}
    </section>
  );
}
