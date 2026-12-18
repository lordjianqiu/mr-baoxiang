import { createHash, randomBytes, randomInt } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { DatabaseSync } from 'node:sqlite';
import { pathToFileURL } from 'node:url';
import { gzipSync } from 'node:zlib';
import { AuctionRoom, GameError, VENUES, drawLots, validateCatalog } from './auction.mjs';
import { ROLES, TOOLS, TOOL_PACKS } from './intel.mjs';
import { RELIEF_COINS, createWallet } from './wallet.mjs';

const catalog = JSON.parse(readFileSync(new URL('./catalog.json', import.meta.url), 'utf8'));
validateCatalog(catalog);
const guide = {
  lots: catalog.map(({ id, model, name, tier, width, depth, height, valueMin, valueMax }) =>
    ({ id, model, name, tier, width, depth, height, valueMin, valueMax })),
  roles: Object.entries(ROLES).map(([id, { name, timing, description }]) => ({ id, name, timing, description })),
  tools: Object.entries(TOOLS).map(([id, { name, price, description }]) => ({ id, name, price, description })),
  packs: Object.entries(TOOL_PACKS).map(([id, { name, price, stock }]) => ({
    id, name, price, stock: Object.entries(stock).map(([tool, count]) => ({ id: tool, count })),
    description: Object.entries(stock).map(([tool, count]) => `${TOOLS[tool].name} ×${count}`).join(' · '),
  })),
};
const roomAlphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
const sessionDuration = 24 * 60 * 60 * 1000;
const hash = value => createHash('sha256').update(value).digest('hex');
const venues = Object.values(VENUES).map(({ id, name, fee, description }) => ({ id, name, fee, description }));
export function offlineContent() {
  return { guide, venues, weights: Object.values(VENUES).flatMap(venue => venue.weights) };
}

export function createAuctionServer({ dbPath, dev = false, appId, appSecret, time = Date.now }) {
  const db = new DatabaseSync(dbPath);
  db.exec(`
    PRAGMA foreign_keys = ON;
    CREATE TABLE IF NOT EXISTS account (
      id INTEGER PRIMARY KEY, provider TEXT NOT NULL, subject TEXT NOT NULL,
      name TEXT NOT NULL, UNIQUE(provider, subject)
    );
    CREATE TABLE IF NOT EXISTS session (
      hash TEXT PRIMARY KEY, account_id INTEGER NOT NULL REFERENCES account(id), expires INTEGER NOT NULL
    );
  `);
  const saveAccount = db.prepare(`INSERT INTO account(provider, subject, name) VALUES (?, ?, ?)
    ON CONFLICT(provider, subject) DO UPDATE SET name = excluded.name RETURNING id, name`);
  const saveSession = db.prepare('INSERT INTO session(hash, account_id, expires) VALUES (?, ?, ?)');
  const findSession = db.prepare(`SELECT account.id, account.name FROM session JOIN account ON account_id = account.id
    WHERE hash = ? AND expires > ?`);
  const cleanSessions = db.prepare('DELETE FROM session WHERE expires <= ?');
  const wallet = createWallet(db, time);
  const rooms = new Map();
  const membership = new Map();
  const queues = new Map();

  function openRoom(now, venue = VENUES.beginner, matchmaking = false) {
    let code;
    do {
      code = Array.from({ length: 5 }, () => roomAlphabet[randomInt(roomAlphabet.length)]).join('');
    } while (rooms.has(code));
    const room = new AuctionRoom(code, drawLots(catalog, undefined, venue), catalog, { venue, matchmaking, wallet });
    room.touchedAt = now;
    rooms.set(code, room);
    return room;
  }

  function enterRoom(room, account, now, loadout) {
    const previous = membership.get(account.id);
    if (previous && previous !== room) throw new GameError(409, '请先离开当前房间');
    room.join(account, now, loadout);
    membership.set(account.id, room);
    return room.snapshot(account.id, now);
  }

  function match(account, body, now) {
    if (!Object.hasOwn(VENUES, body.venue)) throw new GameError(400, '请选择场次');
    if (!Object.hasOwn(ROLES, body.role)) throw new GameError(400, '请先选择角色');
    const venue = VENUES[body.venue];
    const existing = membership.get(account.id);
    if (existing) {
      if (existing.matchmaking && existing.venue === venue) return existing.snapshot(account.id, now);
      throw new GameError(409, '请先退出当前房间');
    }
    let room = queues.get(venue.id);
    room?.tick(now);
    const newRoom = room?.phase !== 'waiting';
    if (newRoom) room = openRoom(now, venue, true);
    try {
      const state = enterRoom(room, account, now, { role: body.role, pack: body.pack, tools: body.tools ?? [] });
      queues.set(venue.id, room);
      return state;
    } catch (error) {
      if (newRoom && !room.players.length) rooms.delete(room.code);
      throw error;
    }
  }

  async function login(body) {
    const name = typeof body.name === 'string' ? body.name.trim().slice(0, 18) : '';
    if (!name) throw new GameError(400, '需要填写昵称');
    let provider;
    let subject;
    if (body.provider === 'dev' && dev) {
      if (typeof body.devId !== 'string' || !/^[0-9a-f]{32}$/.test(body.devId)) throw new GameError(400, '开发身份无效');
      provider = 'dev';
      subject = body.devId;
    } else if (body.provider === 'quest') {
      if (!appId || !appSecret) throw new GameError(503, '服务端尚未配置 Meta 应用');
      if (typeof body.userId !== 'string' || !/^\d{1,20}$/.test(body.userId)
        || typeof body.nonce !== 'string' || body.nonce.length < 1 || body.nonce.length > 1024) {
        throw new GameError(400, 'Quest 登录凭证格式无效');
      }
      let result;
      try {
        const response = await fetch('https://graph.oculus.com/user_nonce_validate', {
          method: 'POST',
          body: new URLSearchParams({ access_token: `OC|${appId}|${appSecret}`, user_id: body.userId, nonce: body.nonce }),
          signal: AbortSignal.timeout(8000),
        });
        if (response.ok) result = await response.json();
        else if (response.status >= 500 || response.status === 429) throw new Error('Meta unavailable');
      } catch {
        throw new GameError(502, '暂时无法连接 Meta 验证服务');
      }
      if (result?.is_valid !== true) throw new GameError(401, 'Meta 账户验证失败');
      provider = `quest:${appId}`;
      subject = body.userId;
    } else {
      throw new GameError(403, '该服务端只接受 Quest 登录');
    }
    const account = saveAccount.get(provider, subject, name);
    const token = randomBytes(32).toString('hex');
    const now = time();
    saveSession.run(hash(token), account.id, now + sessionDuration);
    return { token, name: account.name, profile: wallet.profile(account), venues, guide,
      room: membership.get(account.id)?.snapshot(account.id, now) ?? null };
  }

  const server = createServer(async (request, response) => {
    try {
      const url = new URL(request.url, 'http://auction.local');
      const path = url.pathname;
      const method = request.method;
      if (method === 'GET' && path === '/health') return send(response, 200, { ok: true });
      if (request.headers['x-auction-view'] !== 'venue-wallet') throw new GameError(426, '请更新到大厅匹配客户端');
      if (method === 'POST' && path === '/session') return send(response, 200, await login(await readBody(request)));

      const token = request.headers.authorization?.match(/^Bearer ([0-9a-f]{64})$/)?.[1];
      const account = token ? findSession.get(hash(token), time()) : null;
      if (!account) throw new GameError(401, '登录已失效，请重新登录');
      if (method === 'GET' && path === '/guide') return send(response, 200, guide);
      if (method === 'GET' && path === '/profile') return send(response, 200, wallet.profile(account));
      if (method === 'GET' && path === '/warehouse') {
        const requested = Number(url.searchParams.get('page'));
        return send(response, 200, wallet.warehouse(account, Number.isSafeInteger(requested) ? requested : 0));
      }
      const room = membership.get(account.id);
      if (method === 'POST' && path === '/relief') {
        await readBody(request, true);
        const profile = wallet.claimRelief(account);
        const seat = membership.get(account.id)?.players.find(player => player.id === account.id && !player.left);
        if (seat) seat.credits += RELIEF_COINS;
        return send(response, 200, profile);
      }
      if (method === 'POST' && path === '/sell') {
        const { id } = await readBody(request);
        if (!Number.isSafeInteger(id) || id < 1) throw new GameError(400, '藏品编号无效');
        const current = membership.get(account.id);
        if (current && current.phase !== 'finished') throw new GameError(409, '离开当前对局后可出售藏品');
        return send(response, 200, wallet.sell(account, id));
      }
      if (method === 'POST' && path === '/match') {
        return send(response, 200, match(account, await readBody(request), time()));
      }
      if (method === 'POST' && path === '/rooms') {
        await readBody(request, true);
        const now = time();
        const current = membership.get(account.id);
        return send(response, 200, enterRoom(current ?? openRoom(now), account, now));
      }
      if (method === 'POST' && path === '/join') {
        const body = await readBody(request);
        const target = typeof body.code === 'string' ? rooms.get(body.code.trim().toUpperCase()) : null;
        if (!target || target.matchmaking) throw new GameError(404, '房间码无效或房间已关闭');
        return send(response, 200, enterRoom(target, account, time()));
      }
      if (method === 'POST' && path === '/leave') {
        room?.leave(account.id, time());
        membership.delete(account.id);
        if (room?.phase === 'waiting' && !room.players.length) {
          rooms.delete(room.code);
          if (queues.get(room.venue.id) === room) queues.delete(room.venue.id);
        }
        return send(response, 200, { ok: true, profile: wallet.profile(account) });
      }
      if (method === 'POST' && path === '/fill') {
        if (!room) throw new GameError(404, '当前没有房间');
        if (room.matchmaking) throw new GameError(409, '匹配结束后自动补齐人机');
        const now = time();
        room.fillBots(account.id, now);
        return send(response, 200, room.snapshot(account.id, now));
      }
      if (method === 'POST' && (path === '/prepare' || path === '/tool')) {
        if (!room) throw new GameError(404, '当前没有房间');
        const body = await readBody(request);
        if (membership.get(account.id) !== room) throw new GameError(409, '你已离开当前房间');
        if (path === '/prepare' && room.matchmaking) throw new GameError(409, '匹配期间已锁定配置');
        const now = time();
        if (path === '/prepare') room.prepare(account.id, body.action, body.choice, now);
        else room.useTool(account.id, body.round, body.choice, now, body.scan);
        return send(response, 200, room.snapshot(account.id, now));
      }
      if ((method === 'GET' && path === '/room') || (method === 'POST' && path === '/turn')) {
        if (!room) throw new GameError(404, '当前没有房间');
        if (method === 'POST') {
          const body = await readBody(request);
          if (membership.get(account.id) !== room) throw new GameError(409, '你已离开当前房间');
          room.act(account.id, body.round, body.action, time(), body.amount);
        }
        return send(response, 200, room.snapshot(account.id, time()));
      }
      throw new GameError(404, '接口不存在');
    } catch (error) {
      if (!(error instanceof GameError)) console.error(error);
      send(response, error.status ?? 500, { error: error.status ? error.message : '服务端错误' });
    }
  });

  const clock = setInterval(() => {
    const now = time();
    for (const room of rooms.values()) {
      try { room.tick(now); } catch (error) { console.error(error); }
      if (now - room.touchedAt < 2 * 60 * 60 * 1000) continue;
      rooms.delete(room.code);
      if (queues.get(room.venue.id) === room) queues.delete(room.venue.id);
      for (const player of room.players) {
        if (membership.get(player.id) === room) membership.delete(player.id);
      }
    }
  }, 250);
  const cleanup = setInterval(() => cleanSessions.run(time()), 600_000);
  server.on('close', () => {
    clearInterval(clock);
    clearInterval(cleanup);
    db.close();
  });
  return server;
}

async function readBody(request, allowEmpty = false) {
  const chunks = [];
  let length = 0;
  for await (const chunk of request.iterator({ destroyOnReturn: false })) {
    length += chunk.length;
    if (length > 4096) {
      request.resume();
      throw new GameError(413, '请求过大');
    }
    chunks.push(chunk);
  }
  if (allowEmpty && length === 0) return {};
  try {
    const parsed = JSON.parse(Buffer.concat(chunks).toString('utf8'));
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) return parsed;
  } catch {
    // Invalid JSON is sent back as a client error.
  }
  throw new GameError(400, '无效的请求格式');
}

function send(response, status, payload) {
  let body = JSON.stringify(payload);
  const headers = { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' };
  const encoding = response.req.headers['accept-encoding'] ?? '';
  if (body.length > 65536 && /(?:^|,)\s*gzip\s*(?:,|$)/i.test(encoding)) {
    body = gzipSync(body);
    headers['Content-Encoding'] = 'gzip';
  }
  response.writeHead(status, headers);
  response.end(body);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const { META_APP_ID: appId, META_APP_SECRET_FILE: secretFile } = process.env;
  const appSecret = secretFile ? readFileSync(secretFile, 'utf8').trim() : process.env.META_APP_SECRET;
  const dev = process.env.AUCTION_DEV_AUTH === '1';
  if (!dev && (!appId || !appSecret)) throw new Error('Configure META_APP_ID and META_APP_SECRET, or explicitly enable AUCTION_DEV_AUTH=1.');
  const host = process.env.AUCTION_HOST ?? '127.0.0.1';
  const port = Number(process.env.AUCTION_PORT ?? 8787);
  const server = createAuctionServer({ dbPath: process.env.AUCTION_DB ?? new URL('./auction.sqlite', import.meta.url), dev, appId, appSecret })
    .listen(port, host, () => console.log(`Auction server listening on http://${host}:${port}`));
  const stop = () => server.close();
  process.once('SIGINT', stop);
  process.once('SIGTERM', stop);
}
