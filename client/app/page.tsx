"use client";

import Image from "next/image";
import { useEffect, useState } from "react";
import { api, ApiError, messageFor } from "../lib/room-api";
import type { Room, Session } from "../lib/room-api";
import { AccessGuide, AccessPanel, AuthDialog } from "./components/account";
import { AdminPanel } from "./components/admin/admin-panel";
import { BookingList } from "./components/bookings";
import { RoomExplorer } from "./components/room-explorer";
import { Icon, Notice, useApiData } from "./components/ui";
import terminal from "./room-terminal.png";

const sections = [
  { id: "rooms", label: "Räume", icon: "rooms" },
  { id: "bookings", label: "Meine Buchungen", icon: "calendar" },
  { id: "access", label: "NFC & PIN", icon: "card" },
] as const;

const adminSection = { id: "admin", label: "Verwaltung", icon: "key" } as const;
type Section = (typeof sections)[number]["id"] | typeof adminSection.id;
const loadRooms = (path: string, signal: AbortSignal) => api<Room[]>(path, { signal });

export default function Home() {
  const [section, setSection] = useState<Section>("rooms");
  const [session, setSession] = useState<Session | null | undefined>(undefined);
  const [authOpen, setAuthOpen] = useState(false);
  const [logoutPending, setLogoutPending] = useState(false);
  const [logoutError, setLogoutError] = useState("");
  const rooms = useApiData("/rooms", loadRooms);

  useEffect(() => {
    const controller = new AbortController();
    api<Session>("/auth/me", { signal: controller.signal })
      .then((result) => setSession((current) => current === undefined ? result : current))
      .catch(() => {
        if (!controller.signal.aborted) setSession((current) => current === undefined ? null : current);
      });
    return () => controller.abort();
  }, []);

  function navigate(next: Section) {
    setSection(next);
    window.scrollTo(0, 0);
  }

  async function logout() {
    if (logoutPending) return;
    setLogoutPending(true);
    setLogoutError("");
    try {
      await api("/auth/logout", { method: "POST" });
      setSession(null);
      if (section === "admin") navigate("rooms");
    } catch (error) {
      setLogoutError(messageFor(error));
    } finally {
      setLogoutPending(false);
    }
  }

  async function refreshSession() {
    if (!session) return;
    try {
      const result = await api<Session>("/auth/me");
      setSession((current) => current === session ? result : current);
      if (result.user.role !== "Admin") navigate("rooms");
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) {
        setSession((current) => current === session ? null : current);
        navigate("rooms");
      }
    }
  }

  const isAdmin = session?.user.role === "Admin";
  const navigation = isAdmin ? [...sections, adminSection] : sections;

  return (
    <>
      <a className="skip-link" href="#content">Zum Inhalt</a>
      <header className="site-header">
        <div className="shell header-inner">
          <button className="brand" onClick={() => navigate("rooms")} aria-label="NFC Raumverwaltung Startseite">
            <span className="brand-mark">NFC<span aria-hidden="true" /></span>
            <span className="brand-name">Raumverwaltung</span>
          </button>
          <nav className={isAdmin ? "main-nav main-nav-admin" : "main-nav"} aria-label="Hauptnavigation">
            {navigation.map((item) => (
              <button key={item.id} aria-current={section === item.id ? "page" : undefined}
                onClick={() => navigate(item.id)}>
                <Icon name={item.icon} size={18} /><span>{item.label}</span>
              </button>
            ))}
          </nav>
          {session ? (
            <button className="button button-outline account-button" onClick={logout} disabled={logoutPending}>
              <Icon name="logout" size={17} />{logoutPending ? "Bitte warten …" : "Abmelden"}
            </button>
          ) : (
            <button className="button button-dark account-button" onClick={() => setAuthOpen(true)}>
              <Icon name="user" size={17} />Anmelden
            </button>
          )}
        </div>
      </header>

      <main className="shell main-content" id="content">
        {logoutError && <Notice error>{logoutError}</Notice>}
        {section === "rooms" && (
          <>
            <section className="hero" aria-labelledby="hero-title">
              <div className="hero-content">
                <div className="eyebrow hero-label"><span />HSLU / Interdisziplinäres Projekt</div>
                <h1 id="hero-title">Raum buchen<span>.</span></h1>
                <p>Online reservieren. Mit der<br className="hero-break" /> HSLU-Karte in den Raum.</p>
                <a className="button button-pink" href="#raeume"><Icon name="calendar" size={19} />Raum auswählen</a>
              </div>
              <figure className="terminal-figure">
                <div className="terminal-art">
                  <Image src={terminal} priority unoptimized alt="Vier CAD-Ansichten des NFC-Raumterminals mit Display, Kartenleser und Standfüssen" />
                </div>
                <figcaption>
                  <span><Icon name="card" size={16} /> Raumterminal</span>
                  <span>CAD-Ansichten</span>
                </figcaption>
              </figure>
            </section>
            <RoomExplorer rooms={rooms.data ?? []} roomsError={rooms.error} roomsLoading={rooms.loading} reloadRooms={rooms.reload}
              session={session ?? null} onSignIn={() => setAuthOpen(true)} onShowBookings={() => navigate("bookings")} />
            <AccessGuide />
          </>
        )}
        {section === "bookings" && (
          <BookingList rooms={rooms.data ?? []} session={session ?? null}
            onSignIn={() => setAuthOpen(true)} onBrowse={() => navigate("rooms")} onSessionExpired={() => setSession(null)} />
        )}
        {section === "admin" && session && isAdmin && (
          <AdminPanel key={session.user.id} user={session.user} onRoomsChanged={rooms.reload} onUserChanged={refreshSession} />
        )}
        {section === "access" && (
          <AccessPanel session={session ?? null} onSignIn={() => setAuthOpen(true)} onSessionExpired={() => setSession(null)}
            onCardChanged={(cardId) => setSession((current) => current && { ...current, user: { ...current.user, cardId } })} />
        )}
      </main>

      <footer className="shell site-footer">
        <span><i /> HSLU Hochschule Luzern</span>
        <span>Interdisziplinäres Projekt · NFC-Raumverwaltung</span>
      </footer>

      {authOpen && <AuthDialog onClose={() => setAuthOpen(false)} onSuccess={(result) => {
        setSession(result);
        setAuthOpen(false);
      }} />}
    </>
  );
}
