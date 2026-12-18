import { useState } from "react";
import type { FormEvent, ReactNode } from "react";
import { api, messageFor } from "../../../lib/room-api";
import { EmptyState, Modal, Notice, useApiData } from "../ui";

export type Action = {
  title: string;
  label: string;
  path: string;
  method: "POST" | "PUT" | "DELETE";
  success: string;
  description?: string;
  fields?: ReactNode;
  body?: (data: FormData) => unknown;
};

export function AdminAction({ action, onClose, onSaved }: {
  action: Action;
  onClose: () => void;
  onSaved: (message: string) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const data = new FormData(event.currentTarget);
    setBusy(true);
    setError("");
    try {
      await api(action.path, { method: action.method, json: action.body?.(data) });
      onSaved(action.success);
    } catch (error) {
      setError(messageFor(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title={action.title} onClose={onClose} busy={busy}>
      <form className="stack-form" onSubmit={submit}>
        {action.description && <p className="muted">{action.description}</p>}
        {error && <Notice error>{error}</Notice>}
        {action.fields && <fieldset disabled={busy}>{action.fields}</fieldset>}
        <div className="admin-actions admin-modal-actions">
          <button type="button" className="button button-outline" disabled={busy} onClick={onClose}>Abbrechen</button>
          <button className="button button-dark" disabled={busy}>{busy ? "Bitte warten …" : action.label}</button>
        </div>
      </form>
    </Modal>
  );
}

export function AdminResults({ loading, error, reload, empty, children }: {
  loading: boolean;
  error: string;
  reload: () => void;
  empty?: string;
  children: ReactNode;
}) {
  if (loading) return <p className="load-line" role="status">Wird geladen …</p>;
  if (error) return <Notice error>{error} <button className="text-button" onClick={reload}>Erneut laden</button></Notice>;
  if (empty) return <EmptyState icon="search" title={empty} />;
  return children;
}

export function AdminRecord<T>({ path, load, title, onClose, children }: {
  path: string;
  load: (path: string, signal: AbortSignal) => Promise<T>;
  title: string;
  onClose: () => void;
  children: (record: T) => ReactNode;
}) {
  const record = useApiData(path, load);
  if (record.data) return children(record.data);
  return (
    <Modal title={title} onClose={onClose} busy={false}>
      <AdminResults {...record}>{null}</AdminResults>
    </Modal>
  );
}
