import type { Metadata } from "next";
import type { ReactNode } from "react";
import "./globals.css";

export const metadata: Metadata = {
  title: "NFC Raumverwaltung | HSLU",
  description: "Räume an der Hochschule Luzern reservieren und mit der HSLU-Karte einchecken.",
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="de-CH">
      <body>{children}</body>
    </html>
  );
}
