import { proxy } from "../../../lib/backend-proxy";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";
export { proxy as GET, proxy as HEAD };
