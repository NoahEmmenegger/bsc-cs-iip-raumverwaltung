import { proxy } from '../../../../lib/backend-proxy';

export const runtime = 'nodejs';
export const dynamic = 'force-dynamic';
export { proxy as GET, proxy as HEAD, proxy as POST, proxy as PUT, proxy as PATCH, proxy as DELETE, proxy as OPTIONS };
