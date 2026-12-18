export const dynamic = "force-dynamic";

export async function GET() {
  return Response.json(
    { date: new Date().toISOString() },
    { headers: { "Cache-Control": "no-store" } },
  );
}
