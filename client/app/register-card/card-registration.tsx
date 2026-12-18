"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { api, ApiError, messageFor } from "../../lib/room-api";
import type { Session } from "../../lib/room-api";
import { AuthDialog } from "../components/account";
import { Icon, Notice } from "../components/ui";

type RegistrationStatus =
  | { kind: "pending" | "sign-in" | "confirm" | "success" }
  | { kind: "error"; message: string };

export function CardRegistration({ cardId, directVisit }: { cardId: string | null; directVisit: boolean }) {
  const [status, setStatus] = useState<RegistrationStatus>({ kind: "pending" });
  const [authMode, setAuthMode] = useState<"login" | "register" | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (!cardId || window.top !== window) return;
    const controller = new AbortController();
    const { signal } = controller;

    async function register() {
      try {
        const { user } = await api<Session>("/auth/me", { signal });
        if (signal.aborted) return;
        if (!directVisit && !confirmed) {
          setStatus({ kind: "confirm" });
          return;
        }
        await api(`/users/${user.id}/card`, { method: "PUT", json: { cardId }, signal });
        if (!signal.aborted) setStatus({ kind: "success" });
      } catch (error) {
        if (signal.aborted) return;
        setStatus(error instanceof ApiError && error.status === 401
          ? { kind: "sign-in" }
          : { kind: "error", message: messageFor(error) });
      }
    }

    void register();
    return () => controller.abort();
  }, [cardId, directVisit, confirmed, attempt]);

  function retry() {
    setStatus({ kind: "pending" });
    setAttempt((current) => current + 1);
  }

  function confirm() {
    setConfirmed(true);
    retry();
  }

  const success = status.kind === "success";

  return (
    <section className="inner-page card-registration">
      <div className="settings-panel empty-state card-registration-panel">
        <span className={success ? "empty-icon card-registration-success" : "empty-icon"}>
          <Icon name={success ? "check" : "card"} size={26} />
        </span>
        <h1>{success ? "Karte erfolgreich verknüpft" : "HSLU-Karte verknüpfen"}</h1>
        {!cardId ? (
          <>
            <Notice error>Der Link enthält keine gültige Karten-ID.</Notice>
            <Link href="/" className="button button-outline">Zur Raumverwaltung</Link>
          </>
        ) : status.kind === "success" ? (
          <>
            <p role="status">Deine HSLU-Karte ist jetzt mit deinem Konto verbunden.</p>
            <Link href="/" className="button button-dark">Zur Raumverwaltung</Link>
          </>
        ) : status.kind === "sign-in" ? (
          <>
            <p>Melde dich zuerst an oder erstelle ein Konto, um deine HSLU-Karte zu verknüpfen.</p>
            <div className="card-registration-actions">
              <button className="button button-dark" onClick={() => setAuthMode("login")}>Anmelden</button>
              <button className="button button-outline" onClick={() => setAuthMode("register")}>Registrieren</button>
            </div>
          </>
        ) : status.kind === "confirm" ? (
          <>
            <p>Verknüpfe die Karte <strong className="card-registration-id">{cardId}</strong> mit deinem Konto.</p>
            <button className="button button-dark" onClick={confirm}>Karte verknüpfen</button>
          </>
        ) : status.kind === "error" ? (
          <>
            <Notice error>{status.message}</Notice>
            <button className="button button-outline" onClick={retry}>Erneut versuchen</button>
          </>
        ) : (
          <p role="status">Die Karte wird verknüpft …</p>
        )}
      </div>
      {authMode && (
        <AuthDialog initialRegister={authMode === "register"} onClose={() => setAuthMode(null)}
          onSuccess={() => {
            setAuthMode(null);
            confirm();
          }} />
      )}
    </section>
  );
}
