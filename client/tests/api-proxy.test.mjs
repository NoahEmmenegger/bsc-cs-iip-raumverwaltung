import assert from "node:assert/strict";
import { createServer } from "node:http";
import { once } from "node:events";
import { test } from "node:test";
import { proxy as GET, proxy as POST } from "../lib/backend-proxy.ts";

test("proxy forwards requests and responses, reads runtime URL and handles outages", async () => {
  const original = process.env.API_BASE_URL;
  const server = createServer(async (req, res) => {
    let body = "";
    for await (const chunk of req) body += chunk;
    if (req.url.startsWith("/swagger/") || req.url === "/openapi/v1.json") {
      res.writeHead(200, { "content-type": "text/plain" });
      res.end(req.url);
    } else if (req.method === "POST") {
      assert.equal(req.url, "/api/v1/rooms?floor=2");
      assert.equal(req.headers.authorization, "Bearer test");
      assert.equal(body, '{"name":"A"}');
      res.writeHead(201, { "content-type": "application/json", location: "/api/v1/rooms/1" });
      res.end(body);
    } else {
      res.writeHead(404, { "content-type": "application/problem+json" });
      res.end('{"status":404}');
    }
  });
  try {
    server.listen(0, "127.0.0.1");
    await once(server, "listening");
    process.env.API_BASE_URL = `http://127.0.0.1:${server.address().port}`;
    const response = await POST(new Request("http://client/api/v1/rooms?floor=2", {
      method: "POST",
      headers: { "content-type": "application/json", authorization: "Bearer test" },
      body: '{"name":"A"}',
    }));
    assert.equal(response.status, 201);
    assert.equal(response.headers.get("location"), "/api/v1/rooms/1");
    assert.equal(response.headers.get("cache-control"), "no-store");
    assert.deepEqual(await response.json(), { name: "A" });
    const missing = await GET(new Request("http://client/api/v1/rooms/missing"));
    assert.equal(missing.status, 404);
    assert.equal(missing.headers.get("content-type"), "application/problem+json");
    assert.deepEqual(await missing.json(), { status: 404 });
    for (const path of ["/swagger/index.html", "/swagger/swagger-ui-bundle.js", "/openapi/v1.json"]) {
      const documentation = await GET(new Request(`http://client${path}`));
      assert.equal(documentation.status, 200);
      assert.equal(await documentation.text(), path);
    }
    server.closeAllConnections();
    await new Promise(resolve => server.close(resolve));
    const unavailable = await GET(new Request("http://client/api/v1/rooms"));
    assert.equal(unavailable.status, 502);
  } finally {
    server.closeAllConnections();
    server.close();
    if (original === undefined) delete process.env.API_BASE_URL;
    else process.env.API_BASE_URL = original;
  }
});

test("proxy hands the session cookie on in both directions", async () => {
  const original = process.env.API_BASE_URL;
  const received = [];
  const server = createServer((req, res) => {
    received.push({ method: req.method, url: req.url, cookie: req.headers.cookie, authorization: req.headers.authorization });
    if (req.url === "/api/v1/auth/login") {
      // Two cookies in two headers, as the API sends them: they must stay two headers on the way to the browser.
      res.writeHead(200, {
        "content-type": "application/json",
        "set-cookie": [
          "rv_session=token123; expires=Wed, 25 Nov 2026 10:00:00 GMT; path=/; samesite=lax; httponly",
          "other=1; path=/",
        ],
      });
      res.end("{}");
    } else {
      res.writeHead(200, { "content-type": "application/json" });
      res.end("{}");
    }
  });
  try {
    server.listen(0, "127.0.0.1");
    await once(server, "listening");
    process.env.API_BASE_URL = `http://127.0.0.1:${server.address().port}`;

    const login = await POST(new Request("http://client/api/v1/auth/login", {
      method: "POST",
      headers: { "content-type": "application/json", "x-forwarded-proto": "https" },
      body: '{"email":"jan@example.com","password":"correct horse"}',
    }));
    const me = await GET(new Request("http://client/api/v1/auth/me", { headers: { cookie: "rv_session=token123; theme=dark" } }));

    assert.equal(login.status, 200);
    assert.deepEqual(login.headers.getSetCookie(), [
      "rv_session=token123; expires=Wed, 25 Nov 2026 10:00:00 GMT; path=/; samesite=lax; httponly",
      "other=1; path=/",
    ]);
    assert.equal(login.headers.get("cache-control"), "no-store");
    assert.equal(me.status, 200);
    assert.equal(received[1].cookie, "rv_session=token123; theme=dark");
  } finally {
    server.closeAllConnections();
    server.close();
    if (original === undefined) delete process.env.API_BASE_URL;
    else process.env.API_BASE_URL = original;
  }
});
