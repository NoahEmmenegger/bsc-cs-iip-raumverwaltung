import { useState } from "react";
import type { FormEvent } from "react";
import { api, ApiError, messageFor, normalizeCardId } from "../../lib/room-api";
import type { Session } from "../../lib/room-api";
import { EmptyState, Icon, Modal, Notice } from "./ui";

export function AuthDialog({ onClose, onSuccess, initialRegister = false }: {
  onClose: () => void;
  onSuccess: (session: Session) => void;
  initialRegister?: boolean;
}) {
  const [register, setRegister] = useState(initialRegister);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const form = new FormData(event.currentTarget);
    const credentials = { email: String(form.get("email")).trim(), password: form.get("password") };
    const json = register ? { ...credentials, displayName: String(form.get("displayName")).trim() } : credentials;

    setBusy(true);
    setError("");
    try {
      onSuccess(await api<Session>(register ? "/auth/register" : "/auth/login", { method: "POST", json }));
    } catch (error) {
      setError(messageFor(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title={register ? "Konto erstellen" : "Anmelden"} onClose={onClose} busy={busy}>
      <p className="muted">Mit deinem Konto kannst du Räume buchen und deine HSLU-Karte verknüpfen.</p>
      <form className="stack-form" onSubmit={submit}>
        <fieldset disabled={busy}>
          {register && <label className="field">Name<input name="displayName" autoComplete="name" maxLength={100} required /></label>}
          <label className="field">E-Mail-Adresse<input name="email" type="email" autoComplete="email" maxLength={254} required /></label>
          <label className="field">
            Passwort
            <input key={String(register)} name="password" type="password" autoComplete={register ? "new-password" : "current-password"}
              minLength={register ? 8 : undefined} maxLength={128} required />
            {register && <small>Mindestens 8 Zeichen.</small>}
          </label>
        </fieldset>
        {error && <Notice error>{error}</Notice>}
        <button type="submit" className="button button-dark" disabled={busy}>
          {busy ? "Bitte warten …" : register ? "Konto erstellen" : "Anmelden"}
        </button>
      </form>
      <div className="modal-foot">
        {register ? "Du hast bereits ein Konto?" : "Du hast noch kein Konto?"}{" "}
        <button className="text-button" disabled={busy} onClick={() => { setRegister(!register); setError(""); }}>
          {register ? "Anmelden" : "Registrieren"}
        </button>
      </div>
    </Modal>
  );
}

export function AccessGuide({ compact = false }: { compact?: boolean }) {
  return (
    <section className={`access-guide${compact ? " guide-compact" : ""}`} aria-labelledby="guide-title">
      <h2 className="eyebrow" id="guide-title">So funktioniert der Zutritt</h2>
      <ol className="guide-grid">
        <li><Icon name="calendar" /><h3>Raum buchen</h3><p>Reserviere online einen Raum und ein Zeitfenster.</p></li>
        <li><Icon name="card" /><h3>Einchecken</h3><p>Halte deine HSLU-Karte ans Raumterminal und gib deine PIN ein.</p></li>
        <li><Icon name="logout" /><h3>Auschecken</h3><p>Checke am Terminal aus, um die restliche Zeit freizugeben.</p></li>
      </ol>
    </section>
  );
}

export function AccessPanel({ session, onSignIn, onCardChanged, onSessionExpired }: {
  session: Session | null;
  onSignIn: () => void;
  onCardChanged: (cardId: string) => void;
  onSessionExpired: () => void;
}) {
  const [busy, setBusy] = useState<"card" | "pin" | null>(null);
  const [cardStatus, setCardStatus] = useState({ message: "", error: false });
  const [pinStatus, setPinStatus] = useState({ message: "", error: false });
  const user = session?.user;

  async function assignCard(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!user || busy) return;
    const cardId = normalizeCardId(String(new FormData(event.currentTarget).get("cardId") ?? ""));
    if (!cardId) {
      setCardStatus({ message: "Verwende Buchstaben, Ziffern, Bindestriche oder Unterstriche.", error: true });
      return;
    }
    setBusy("card");
    setCardStatus({ message: "", error: false });
    try {
      await api(`/users/${user.id}/card`, { method: "PUT", json: { cardId } });
      onCardChanged(cardId);
      if (user.cardId !== cardId) setPinStatus({ message: "", error: false });
      setCardStatus({ message: "HSLU-Karte verknüpft.", error: false });
    } catch (error) {
      setCardStatus({ message: messageFor(error), error: true });
      if (error instanceof ApiError && error.status === 401) onSessionExpired();
    } finally {
      setBusy(null);
    }
  }

  async function savePin(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!user?.cardId || busy) return;
    const form = event.currentTarget;
    const data = new FormData(form);
    const pin = String(data.get("pin"));
    if (pin !== data.get("pinRepeat")) {
      setPinStatus({ message: "Die beiden PIN-Eingaben stimmen nicht überein.", error: true });
      return;
    }

    setBusy("pin");
    setPinStatus({ message: "", error: false });
    try {
      if (!window.crypto?.subtle) throw new Error("Öffne die App über HTTPS oder localhost, um deine PIN zu speichern.");
      const bytes = new TextEncoder().encode(`${user.cardId}:${pin}`);
      const digest = await window.crypto.subtle.digest("SHA-256", bytes);
      const pinHash = Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, "0")).join("");
      await api(`/users/${user.id}/pin`, { method: "PUT", json: { pinHash } });
      form.reset();
      setPinStatus({ message: "PIN gespeichert. Du kannst sie am Raumterminal verwenden.", error: false });
    } catch (error) {
      setPinStatus({ message: messageFor(error), error: true });
      if (error instanceof ApiError && error.status === 401) onSessionExpired();
    } finally {
      setBusy(null);
    }
  }

  return (
    <section className="inner-page">
      <div className="inner-heading">
        <h1>NFC &amp; PIN</h1>
        <p>Richte deine HSLU-Karte für den Zutritt am Raumterminal ein.</p>
      </div>
      {user ? (
        <div className="access-panels">
          <article className="settings-panel">
            <span className="empty-icon"><Icon name="card" size={23} /></span>
            <h2>HSLU-Karte</h2>
            <p>{user.cardId ? "Beim Wechsel der Karte musst du deine PIN neu setzen." : "Verknüpfe die NFC-ID deiner HSLU-Karte mit deinem Konto."}</p>
            <form className="stack-form" onSubmit={assignCard}>
              <label className="field">Karten-ID
                <input key={user.cardId ?? ""} name="cardId" autoComplete="off" spellCheck={false} maxLength={64}
                  defaultValue={user.cardId ?? ""} required disabled={busy !== null} />
              </label>
              {cardStatus.message && <Notice error={cardStatus.error}>{cardStatus.message}</Notice>}
              <button className="button button-dark" type="submit" disabled={busy !== null}>
                {busy === "card" ? "Wird gespeichert …" : "Karte speichern"}
              </button>
            </form>
          </article>
          <article className="settings-panel">
            <span className="empty-icon"><Icon name="key" size={23} /></span>
            <h2>Terminal-PIN</h2>
            <p>{user.cardId ? "Diese PIN gibst du nach dem Karten-Scan am Terminal ein." : "Verknüpfe zuerst deine HSLU-Karte, um eine PIN zu setzen."}</p>
            {user.cardId && (
              <form className="stack-form" key={user.cardId} onSubmit={savePin}>
                <fieldset disabled={busy !== null}>
                  <label className="field">PIN<input name="pin" type="password" inputMode="numeric" pattern="[0-9]+"
                    autoComplete="new-password" required /></label>
                  <label className="field">PIN wiederholen<input name="pinRepeat" type="password" inputMode="numeric"
                    pattern="[0-9]+" autoComplete="new-password" required /></label>
                </fieldset>
                {pinStatus.message && <Notice error={pinStatus.error}>{pinStatus.message}</Notice>}
                <button className="button button-dark" type="submit" disabled={busy !== null}>
                  {busy === "pin" ? "Wird gespeichert …" : "PIN speichern"}
                </button>
              </form>
            )}
          </article>
        </div>
      ) : (
        <EmptyState icon="card" title="Karte und PIN einrichten">
          <p>Melde dich an, um deine Zutrittsdaten zu verwalten.</p>
          <button className="button button-dark" onClick={onSignIn}>Anmelden</button>
        </EmptyState>
      )}
      <AccessGuide compact />
    </section>
  );
}
