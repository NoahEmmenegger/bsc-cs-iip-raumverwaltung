import { useEffect, useId, useRef, useState } from "react";
import type { ReactNode } from "react";
import { messageFor } from "../../lib/room-api";

const icons = {
  calendar: <><rect x="3" y="5" width="18" height="16" rx="2" /><path d="M8 3v4m8-4v4M3 10h18" /></>,
  rooms: <><rect x="3" y="3" width="7" height="7" rx="1" /><rect x="14" y="3" width="7" height="7" rx="1" /><rect x="3" y="14" width="7" height="7" rx="1" /><rect x="14" y="14" width="7" height="7" rx="1" /></>,
  card: <><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M3 10h18m-14 5h4" /></>,
  user: <><circle cx="12" cy="8" r="3" /><path d="M5 20v-2a5 5 0 0 1 5-5h4a5 5 0 0 1 5 5v2" /></>,
  search: <><circle cx="10.8" cy="10.8" r="5.8" /><path d="m15 15 4.5 4.5" /></>,
  place: <><path d="M20 10c0 5-8 10-8 10s-8-5-8-10a8 8 0 1 1 16 0Z" /><circle cx="12" cy="10" r="2" /></>,
  users: <><circle cx="9" cy="8" r="3" /><path d="M3 20v-2a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v2m1-14a3 3 0 0 1 0 6m1 2a4 4 0 0 1 4 4v2" /></>,
  right: <path d="m9 6 6 6-6 6" />,
  left: <path d="m15 6-6 6 6 6" />,
  down: <path d="m6 9 6 6 6-6" />,
  check: <path d="m5 12 4 4L19 6" />,
  close: <path d="m6 6 12 12M6 18 18 6" />,
  clock: <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></>,
  key: <><circle cx="8" cy="10" r="4" /><path d="m11 13 7 7m-1-1 3-3m-5 1 2-2" /></>,
  door: <><path d="M4 21h16M7 21V4h10v17m-4-8h.01" /></>,
  logout: <><path d="M11 4H5v16h6m3-12 4 4-4 4m-4-4h8" /></>,
};

export function Icon({ name, size = 20 }: { name: keyof typeof icons; size?: number }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 24 24" fill="none"
      stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">
      {icons[name]}
    </svg>
  );
}

export function Notice({ children, error = false }: { children: ReactNode; error?: boolean }) {
  return <div className={`notice${error ? " notice-error" : ""}`} role={error ? "alert" : "status"}>{children}</div>;
}

export function EmptyState({ icon, title, children }: {
  icon: keyof typeof icons;
  title: string;
  children?: ReactNode;
}) {
  return (
    <div className="empty-state">
      <span className="empty-icon"><Icon name={icon} size={23} /></span>
      <h3>{title}</h3>
      {children}
    </div>
  );
}

export function Modal({ title, onClose, busy, children }: {
  title: string;
  onClose: () => void;
  busy: boolean;
  children: ReactNode;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const element = dialog.current!;
    const previousFocus = document.activeElement;
    element.showModal();
    return () => {
      element.close();
      if (previousFocus instanceof HTMLElement && previousFocus.isConnected) previousFocus.focus();
    };
  }, []);

  return (
    <dialog ref={dialog} className="modal" aria-labelledby={titleId}
      onCancel={(event) => { event.preventDefault(); if (!busy) onClose(); }}>
      <div className="modal-header">
        <h2 id={titleId}>{title}</h2>
        <button type="button" className="icon-button" aria-label="Schliessen" disabled={busy} onClick={onClose}>
          <Icon name="close" />
        </button>
      </div>
      {children}
    </dialog>
  );
}

type LoadState<T> = { data: T | null; error: string; loading: boolean };

export function useApiData<T>(key: string | null, load: (key: string, signal: AbortSignal) => Promise<T>, poll = false) {
  const [version, setVersion] = useState(0);
  const [state, setState] = useState<LoadState<T> & { key: string } | null>(null);

  useEffect(() => {
    if (!key) return;

    const requestKey = key;
    const controller = new AbortController();
    let pending = false;

    async function refresh() {
      if (pending || document.hidden) return;
      pending = true;
      try {
        const data = await load(requestKey, controller.signal);
        if (!controller.signal.aborted) setState({ key: requestKey, data, error: "", loading: false });
      } catch (error) {
        if (!controller.signal.aborted) {
          setState({ key: requestKey, data: null, error: messageFor(error), loading: false });
        }
      } finally {
        pending = false;
      }
    }

    void refresh();
    const timer = poll ? window.setInterval(refresh, 30_000) : undefined;
    document.addEventListener("visibilitychange", refresh);
    return () => {
      controller.abort();
      window.clearInterval(timer);
      document.removeEventListener("visibilitychange", refresh);
    };
  }, [key, load, poll, version]);

  const result: LoadState<T> = state && state.key === key
    ? state
    : { data: null, error: "", loading: Boolean(key) };

  return { ...result, reload: () => setVersion((previous) => previous + 1) };
}
