import Link from "next/link";
import { headers } from "next/headers";
import type { Metadata } from "next";
import { normalizeCardId } from "../../lib/room-api";
import { CardRegistration } from "./card-registration";

export const metadata: Metadata = {
  title: "HSLU-Karte verknüpfen | NFC Raumverwaltung",
};

export default async function RegisterCardPage({ searchParams }: {
  searchParams: Promise<{ cardId?: string | string[] }>;
}) {
  const [{ cardId }, requestHeaders] = await Promise.all([searchParams, headers()]);
  const normalizedCardId = typeof cardId === "string" ? normalizeCardId(cardId) : null;
  // A third-party navigation can carry the session cookie, but cannot authorize a card change.
  const fetchSite = requestHeaders.get("sec-fetch-site");
  const directVisit = fetchSite === "none" || fetchSite === "same-origin";

  return (
    <>
      <header className="site-header">
        <div className="shell header-inner">
          <Link className="brand" href="/" aria-label="NFC Raumverwaltung Startseite">
            <span className="brand-mark">NFC<span aria-hidden="true" /></span>
            <span className="brand-name">Raumverwaltung</span>
          </Link>
        </div>
      </header>
      <main className="shell main-content">
        <CardRegistration key={normalizedCardId} cardId={normalizedCardId} directVisit={directVisit} />
      </main>
    </>
  );
}
