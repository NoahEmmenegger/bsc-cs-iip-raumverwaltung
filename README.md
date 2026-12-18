# IIP Raumverwaltung


## Projekt lokal starten

1. Im Repository-Root `.env.example` nach `.env` kopieren und ein eigenes Passwort setzen.
2. Starten:

   ```sh
   docker compose -f docker-compose.yml -f compose.local.yml up --build -d
   docker compose -f docker-compose.yml -f compose.local.yml ps
   ```

3. Frontend: `http://localhost:3000`, API über Client: `http://localhost:3000/api/v1/rooms`,
   API direkt: `http://localhost:8080/api/v1/rooms`, Readiness: `http://localhost:8080/health/ready`.
