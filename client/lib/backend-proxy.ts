// The browser uses the same origin; Docker service names stay on the server.
// Read the URL per request so a standalone build supports runtime configuration.
const hopByHop = [
  "connection", "keep-alive", "proxy-authenticate", "proxy-authorization",
  "te", "trailer", "transfer-encoding", "upgrade", "host", "content-length",
];

function forwardHeaders(source: Headers) {
  const headers = new Headers(source);
  for (const name of (headers.get("connection") ?? "").split(",")) {
    if (name.trim()) headers.delete(name.trim());
  }
  for (const name of hopByHop) headers.delete(name);
  return headers;
}

export async function proxy(request: Request) {
  try {
    const incoming = new URL(request.url);
    const target = new URL(process.env.API_BASE_URL ?? "http://localhost:8080");
    target.pathname = incoming.pathname;
    target.search = incoming.search;

    const headers = forwardHeaders(request.headers);
    // Node fetch decompresses responses; request an uncompressed representation.
    headers.set("accept-encoding", "identity");
    const upstream = await fetch(target, {
      method: request.method,
      headers,
      body: ["GET", "HEAD"].includes(request.method) ? undefined : await request.arrayBuffer(),
      cache: "no-store",
      redirect: "manual",
      signal: AbortSignal.any([request.signal, AbortSignal.timeout(30_000)]),
    });
    const responseHeaders = forwardHeaders(upstream.headers);
    responseHeaders.delete("content-encoding");
    responseHeaders.set("cache-control", "no-store");
    return new Response(upstream.body, {
      status: upstream.status,
      headers: responseHeaders,
    });
  } catch {
    return Response.json(
      { title: "Backend nicht erreichbar", status: 502 },
      { status: 502, headers: { "Cache-Control": "no-store" } },
    );
  }
}

