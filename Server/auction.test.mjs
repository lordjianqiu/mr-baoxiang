import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { readFileSync, unlinkSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { once } from 'node:events';
import { DatabaseSync } from 'node:sqlite';
import { test } from 'node:test';
import { AuctionRoom, BOARD_SIZE, drawLots, placeLots, REVEAL_DELAY_MS, REVEAL_STEP_MS, STARTING_CREDITS, validateCatalog } from './auction.mjs';
import { createAuctionServer } from './server.mjs';
import { createWallet } from './wallet.mjs';

const catalog = JSON.parse(readFileSync(new URL('./catalog.json', import.meta.url), 'utf8'));
const identity = index => ({ provider: 'dev', name: `Player ${index}`, devId: randomBytes(16).toString('hex') });
const REVEAL_TOTAL_MS = REVEAL_DELAY_MS + 4 * REVEAL_STEP_MS;

function assertSealed(snapshot) {
  for (const key of ['lots', 'totalLots', 'occupiedCells', 'activeLot', 'lastLot', 'winnerSeat', 'paid', 'valuedAt', 'autoSoldValue', 'collectedLotCount']) {
    assert.equal(Object.hasOwn(snapshot, key), false, `leaked ${key}`);
  }
  for (const player of snapshot.players) {
    assert.equal(player.finalOffer, undefined);
    assert.equal(player.pending, undefined);
    if (player.seat !== snapshot.yourSeat) assert.equal(player.credits, undefined);
  }
}

function prepareAll(room, now) {
  for (const player of room.players) if (!player.isBot) room.prepare(player.id, 'ready', '', now);
}

function submitRound(room, bids, now = room.touchedAt) {
  const round = room.round;
  for (const [seat, bid] of bids.entries()) {
    room.act(seat, round, typeof bid === 'string' ? bid : bid ? 'bid' : 'pass', now, bid);
  }
  room.tick(now + REVEAL_TOTAL_MS);
}

test('the system draws varied quantities and densities on a 20 by 20 board', () => {
  assert.equal(BOARD_SIZE, 20);
  const capacity = BOARD_SIZE ** 2;
  assert.throws(() => drawLots(catalog, 4), { status: 400 });
  assert.throws(() => drawLots(catalog, capacity + 1), { status: 409 });
  const max = placeLots(drawLots(catalog, capacity));
  assert.equal(max.length, capacity);
  assert.ok(max.every(lot => lot.width === 1 && lot.depth === 1));
  assert.equal(new Set(max.map(lot => lot.z * BOARD_SIZE + lot.x)).size, capacity);

  const sample = Array.from({ length: 300 }, () => placeLots(drawLots(catalog)));
  const occupied = sample.map(lots => lots.reduce((sum, lot) => sum + lot.width * lot.depth, 0));
  assert.ok(sample.every(lots => lots.length >= 5));
  assert.ok(new Set(sample.map(lots => lots.length)).size > 10);
  assert.ok(occupied.every(area => area >= 70 && area <= capacity));
  assert.ok(occupied.some(area => area < 120));
  assert.ok(occupied.some(area => area > 360));
});

test('mixed footprints stay in bounds on one layer', () => {
  const sample = placeLots(catalog.filter(lot => ['pearl', 'map', 'watchlight-staff', 'red-dune-coupe', 'morning-star-diamond'].includes(lot.id)));
  const tower = sample.find(lot => lot.id === 'pearl');
  const map = sample.find(lot => lot.id === 'map');
  assert.deepEqual([tower.width, tower.depth, map.width, map.depth], [2, 2, 6, 6]);
  assert.ok(tower.height > map.height * 10);
  assert.deepEqual(sample.slice(2).map(lot => [lot.width, lot.depth]), [[1, 5], [5, 5], [1, 1]]);
  const cells = new Set();
  const lots = placeLots(drawLots(catalog, 120));
  for (const lot of lots) {
    for (let z = lot.z; z < lot.z + lot.depth; z++) {
      for (let x = lot.x; x < lot.x + lot.width; x++) {
        assert.ok(x >= 0 && x < BOARD_SIZE && z >= 0 && z < BOARD_SIZE);
        assert.equal(cells.has(z * BOARD_SIZE + x), false);
        cells.add(z * BOARD_SIZE + x);
      }
    }
  }
  assert.equal(cells.size, lots.reduce((sum, lot) => sum + lot.width * lot.depth, 0));
});

test('six overlapping value tiers and room prices are kept in the valid range', () => {
  validateCatalog(catalog);
  const bounds = Array.from({ length: 6 }, (_, index) => {
    const tier = catalog.filter(lot => lot.tier === index + 1);
    return [Math.min(...tier.map(lot => lot.valueMin)), Math.max(...tier.map(lot => lot.valueMax))];
  });
  assert.equal(bounds[0][0], 99);
  assert.equal(bounds[5][1], 30_000_000);
  for (let tier = 1; tier < bounds.length; tier++) assert.ok(bounds[tier][0] < bounds[tier - 1][1]);
});

test('a shared timeout seals the missing offers before revealing and does not carry forward earlier bids', () => {
  const room = new AuctionRoom('CLOCK', drawLots(catalog));
  for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
  prepareAll(room, 0);
  const start = room.snapshot(2, 0);
  assert.equal(start.roundDurationMs, 60_000);
  assert.equal(start.remainingMs, 60_000);
  room.act(0, 1, 'bid', 0, 1000);
  room.act(1, 1, 'bid', 0, 900);
  assert.equal(room.snapshot(2, 59_999).lastBids.length, 0);
  const sealed = room.snapshot(2, 60_000);
  assert.equal(sealed.round, 1);
  assert.equal(sealed.revealing, true);
  assert.ok(sealed.players.every(player => player.locked));
  assert.deepEqual(sealed.revealBids, []);
  assert.throws(() => room.act(2, 1, 'bid', 60_000, 1000), { status: 409 });
  const next = room.snapshot(2, 60_000 + REVEAL_TOTAL_MS);
  assert.equal(next.round, 2);
  assert.equal(next.remainingMs, 60_000);
  assert.deepEqual(next.lastBids.map(({ bid, action }) => [bid, action]),
    [[1000, 'bid'], [900, 'bid'], [0, 'timeout'], [0, 'timeout']]);
  assert.equal(next.yourBid, 0);
  assertSealed(next);
  room.tick(120_000 + REVEAL_TOTAL_MS);
  const third = room.snapshot(2, 120_000 + 2 * REVEAL_TOTAL_MS);
  assert.equal(third.round, 3);
  assert.deepEqual(third.lastBids.map(({ bid, action }) => [bid, action]),
    [[0, 'timeout'], [0, 'timeout'], [0, 'timeout'], [0, 'timeout']]);
});

test('bots fill empty seats and can finish an entire match with one human', () => {
  const room = new AuctionRoom('BOTS2', drawLots(catalog, 5));
  room.join({ id: 1, name: 'Human' }, 0);
  assert.equal(room.snapshot(1, 19_999).lobbyRemainingMs, 1);
  let now = 20_000;
  let state = room.snapshot(1, now);
  assert.equal(state.players.filter(player => player.isBot).length, 3);
  const botBalances = room.players.filter(player => player.isBot).map(player => player.credits);
  assert.ok(botBalances.every(balance => balance >= 500_000 && balance <= 1_510_000));
  assert.ok(new Set(botBalances).size > 1);
  assert.equal(state.phase, 'waiting');
  room.prepare(1, 'ready', '', now);
  state = room.snapshot(1, now);
  for (let round = 1; round <= 5 && state.phase === 'auction'; round++) {
    assertSealed(state);
    room.act(1, state.round, 'pass', now);
    now += 5_000;
    room.tick(now);
    now += REVEAL_TOTAL_MS;
    state = room.snapshot(1, now);
  }
  assert.equal(state.phase, 'finished');
  assert.ok(state.players[state.winnerSeat].isBot);
  assert.equal(state.lots.length, 5);
  assert.equal(state.valuedAt, state.lots.reduce((total, lot) => total + lot.revealedValue, 0));
});

test('a seat can inspect uniquely identified footprints without seeing their rolled value', () => {
  const staff = catalog.find(lot => lot.id === 'watchlight-staff');
  const room = new AuctionRoom('KNOWN', Array.from({ length: 5 }, () => ({ ...staff, value: 80_000 })), catalog);
  for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
  room.prepare(1, 'role', 'curator', 0);
  prepareAll(room, 0);
  const inspected = room.snapshot(0, 0).intel.identified;
  assert.equal(inspected.length, 5);
  assert.ok(inspected.every(lot => lot.id === staff.id && lot.revealedValue === undefined && lot.value === undefined));
  assert.deepEqual(room.snapshot(1, 0).intel.identified, []);
});

test('only the creator can fill early, and all-pass matches still open the crate', () => {
  const room = new AuctionRoom('EMPTY', drawLots(catalog, 31));
  for (let id = 0; id < 3; id++) room.join({ id, name: `Player ${id}` }, 0);
  assert.throws(() => room.fillBots(1, 1), { status: 403 });
  room.join({ id: 3, name: 'Player 3' }, 1);
  prepareAll(room, 2);
  for (let round = 0; round < 5; round++) submitRound(room, [0, 0, 0, 0]);
  const result = room.snapshot(0, room.touchedAt);
  assert.equal(result.phase, 'finished');
  assert.equal(result.winnerSeat, -1);
  assert.equal(result.paid, 0);
  assert.equal(result.lots.length, 31);
});

test('roles reveal private marks, quality occupies one correct cell, and purchased tools only work once per round', () => {
  const room = new AuctionRoom('INTEL', drawLots(catalog, 14), catalog);
  for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
  room.prepare(1, 'role', 'curator', 0);
  room.prepare(0, 'buy', 'prism', 0);
  room.prepare(0, 'buy', 'prism', 0);
  room.prepare(0, 'buy', 'scanner', 0);
  assert.equal(room.snapshot(0, 0).players[0].credits, STARTING_CREDITS - 22_000);
  prepareAll(room, 0);
  const surveyor = room.snapshot(0, 0).intel;
  const curator = room.snapshot(1, 0).intel;
  assert.equal(surveyor.outlines.length, 8);
  assert.equal(surveyor.qualities.length, 0);
  assert.equal(curator.qualities.length, 8);
  assert.equal(curator.outlines.length, 0);
  const cells = new Set();
  for (const quality of curator.qualities) {
    const lot = room.lots.find(lot => quality.x >= lot.x && quality.x < lot.x + lot.width && quality.z >= lot.z && quality.z < lot.z + lot.depth);
    assert.equal(quality.tier, lot.tier);
    assert.deepEqual(Object.keys(quality).sort(), ['tier', 'x', 'z']);
    cells.add(`${lot.x},${lot.z}`);
  }
  assert.equal(cells.size, 8);
  assert.throws(() => room.prepare(0, 'buy', 'scanner', 0), { status: 409 });
  room.useTool(0, 1, 'prism', 0);
  assert.throws(() => room.useTool(0, 1, 'scanner', 0), { status: 409 });
  const after = room.snapshot(0, 0);
  assert.equal(after.tools.find(tool => tool.id === 'prism').count, 1);
  assert.equal(after.tools.find(tool => tool.id === 'scanner').count, 1);
  assert.equal(after.intel.qualities.length, 3);
  assert.equal(room.snapshot(1, 0).intel.qualities.length, 8);
  assert.ok(after.intel.estimate >= surveyor.estimate && after.intel.estimate <= room.valuedAt);
  room.act(0, 1, 'pass', 0);
  assert.throws(() => room.useTool(0, 1, 'scanner', 0), { status: 409 });
  for (const id of [1, 2, 3]) room.act(id, 1, 'pass', 0);
  assert.throws(() => room.useTool(0, 1, 'scanner', 0), { status: 409 });
  room.useTool(0, 2, 'scanner', REVEAL_TOTAL_MS);
  assert.equal(room.snapshot(0, REVEAL_TOTAL_MS).intel.outlines.length, 11);
});

test('each early ratio is checked at the end of its round and includes the exact threshold', () => {
  for (const [index, ratio] of [20, 16, 13, 11].entries()) {
    for (const difference of [-1, 0]) {
      const room = new AuctionRoom('RATIO', drawLots(catalog));
      for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
      prepareAll(room, 0);
      const endRound = index + 1;
      for (let round = 1; round <= endRound; round++) {
        const amount = round === endRound ? ratio * 100 + difference : 1000;
        const now = (round - 1) * REVEAL_TOTAL_MS;
        room.act(0, round, 'bid', now, amount);
        room.act(1, round, 'bid', now, 1000);
        room.act(3, round, 'pass', now);
        assert.equal(room.phase, 'auction');
        room.act(2, round, 'pass', now);
        room.tick(now + REVEAL_TOTAL_MS);
      }
      const result = room.snapshot(0, room.touchedAt);
      assert.equal(result.phase, difference === 0 ? 'finished' : 'auction');
      assert.equal(result.round, difference === 0 ? endRound : endRound + 1);
      if (difference === 0) assert.equal(result.paid, ratio * 100);
    }
  }
});

test('role timing and kit contents enable private, targeted intel without overfilling inventory', () => {
  const lots = catalog.filter(lot => ['seal', 'ship', 'map', 'red-dune-coupe', 'morning-star-diamond'].includes(lot.id))
    .map(lot => ({ ...lot, value: lot.valueMin }));
  const room = new AuctionRoom('KITS1', lots, catalog);
  for (let seat = 0; seat < 4; seat++) room.join({ id: seat, name: `Player ${seat}` }, 0);
  room.prepare(0, 'role', 'appraiser', 0);
  room.prepare(1, 'role', 'seeker', 0);
  room.prepare(2, 'pack', 'cross', 0);
  assert.throws(() => room.prepare(2, 'pack', 'survey', 0), { status: 409 });
  room.prepare(2, 'buy', 'prism', 0);
  room.prepare(2, 'buy', 'scanner', 0);
  assert.throws(() => room.prepare(2, 'buy', 'lens', 0), { status: 409 });
  const prep = room.snapshot(2, 0);
  assert.deepEqual(prep.tools.map(tool => tool.count), [2, 2, 1]);
  assert.deepEqual(room.snapshot(3, 0).tools.map(tool => tool.count), [0, 0, 0]);
  assert.equal(prep.players[2].credits, STARTING_CREDITS - 37_000);
  prepareAll(room, 0);
  assert.match(room.snapshot(0, 0).intel.reports[0], /1–3/);
  assert.deepEqual(room.snapshot(1, 0).intel.reports, []);
  assert.equal(room.snapshot(1, 0).intel.outlines.length, 1);
  room.useTool(2, 1, 'lens', 0, 'pair');
  assert.equal(room.snapshot(2, 0).intel.qualities.length, 1);
  assert.throws(() => room.useTool(2, 1, 'scanner', 0), { status: 409 });
  for (let round = 1; round <= 3; round++) submitRound(room, [1000, 1000, 0, 0]);
  const high = room.snapshot(0, 0).intel;
  assert.equal(high.outlines.length, 3);
  assert.ok(high.outlines.every(outline => room.lots.some(lot => lot.x === outline.x && lot.z === outline.z && lot.tier >= 4)));
  const large = room.snapshot(1, 0).intel;
  assert.equal(large.outlines.length, 3);
  assert.equal(large.qualities.length, 3);
  assert.ok(large.outlines.every(outline => outline.width * outline.depth >= 8));
});

test('a quality scan of already outlined lots never counts those lots twice', () => {
  const seal = { ...catalog.find(lot => lot.id === 'seal'), value: 99 };
  const room = new AuctionRoom('VALUE', Array.from({ length: 5 }, () => seal), catalog);
  for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
  room.prepare(0, 'buy', 'prism', 0);
  prepareAll(room, 0);
  assert.equal(room.snapshot(0, 0).intel.estimate, 495);
  room.useTool(0, 1, 'prism', 0);
  const known = room.snapshot(0, 0).intel;
  assert.equal(known.qualities.length, 3);
  assert.equal(known.estimate, 495);
});

test('scan modes either pair known clues or expand coverage when there is room for both', () => {
  const room = new AuctionRoom('SCAN2', drawLots(catalog, 14), catalog);
  for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
  for (const id of [0, 1]) room.prepare(id, 'buy', 'prism', 0);
  prepareAll(room, 0);
  const owners = room.players.slice(0, 2);
  const original = owners.map(player => new Set(player.knowledge.keys()));
  assert.throws(() => room.useTool(0, 1, 'prism', 0, 'unknown'), { status: 400 });
  assert.equal(owners[0].inventory.prism, 1);
  room.useTool(0, 1, 'prism', 0, 'pair');
  room.useTool(1, 1, 'prism', 0, 'expand');
  for (const [id, player] of owners.entries()) {
    const qualities = [...player.knowledge].filter(([, clue]) => clue.quality);
    assert.equal(qualities.length, 3);
    assert.ok(qualities.every(([index]) => original[id].has(index) === (id === 0)));
    assert.equal(player.inventory.prism, 0);
  }
});

test('only tied fifth-round leaders are compared by previous bid, and two ties do not charge anyone', () => {
  for (const [fourthBid, winner, result] of [[1050, 0, 'previous'], [1000, -1, 'tie']]) {
    const room = new AuctionRoom('TIES5', drawLots(catalog), catalog);
    for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
    prepareAll(room, 0);
    for (let round = 0; round < 3; round++) submitRound(room, [1000, 1000, 1075, 0]);
    submitRound(room, [fourthBid, 1000, 1080, 0]);
    const finalClues = room.snapshot(0, room.touchedAt);
    assert.equal(finalClues.round, 5);
    assert.equal(finalClues.clues.length, 5);
    assert.ok(finalClues.intel.estimate <= room.valuedAt);
    submitRound(room, [1200, 1200, 700, 0]);
    const final = room.snapshot(0, room.touchedAt);
    assert.equal(final.winnerSeat, winner);
    assert.equal(final.result, result);
    assert.equal(final.paid, winner < 0 ? 0 : 1200);
    assert.equal(final.players[0].credits, STARTING_CREDITS - final.paid + final.autoSoldValue);
  }
});

test('leaving before reveal withdraws a submitted bid, while rejoining cannot reopen it', () => {
  let balance = STARTING_CREDITS;
  const wallet = { coins: () => balance, start() {} };
  const room = new AuctionRoom('LEAVE', drawLots(catalog), catalog, { wallet });
  for (let id = 0; id < 4; id++) room.join({ id, name: `Player ${id}` }, 0);
  prepareAll(room, 0);
  room.act(0, 1, 'bid', 0, 5000);
  room.leave(0, 0);
  balance -= 5000;
  room.join({ id: 0, name: 'Player 0' }, 0);
  assert.equal(room.snapshot(0, 0).players[0].credits, balance);
  assert.throws(() => room.act(0, 1, 'bid', 0), { status: 409 });
  for (const id of [1, 2, 3]) room.act(id, 1, 'bid', 0, 1000);
  assert.deepEqual(room.snapshot(0, REVEAL_TOTAL_MS).lastBids[0], { seat: 0, bid: 0, action: 'left' });
  assert.throws(() => room.act(0, 2, 'bid', REVEAL_TOTAL_MS, balance + 1), { status: 409 });
  room.act(0, 2, 'bid', REVEAL_TOTAL_MS, 99);
  assert.equal(room.snapshot(0, REVEAL_TOTAL_MS).yourBid, 99);
});

test('four HTTP clients seal a simultaneous round without seeing current opponent prices', async t => {
  let now = 1_000_000;
  const server = createAuctionServer({ dbPath: ':memory:', dev: true, time: () => now }).listen(0, '127.0.0.1');
  t.after(() => new Promise(resolve => server.close(resolve)));
  await once(server, 'listening');
  const base = `http://127.0.0.1:${server.address().port}`;
  async function send(path, body, token, version = 'venue-wallet') {
    const headers = { 'X-Auction-View': version };
    if (token) headers.Authorization = `Bearer ${token}`;
    const response = await fetch(base + path, { method: body === undefined ? 'GET' : 'POST', headers,
      body: body === undefined ? undefined : JSON.stringify(body) });
    return { status: response.status, data: await response.json() };
  }

  assert.equal((await send('/session', identity(9), undefined, 'rect-grid')).status, 426);
  assert.equal((await send('/guide')).status, 401);
  const identities = Array.from({ length: 4 }, (_, index) => identity(index));
  const tokens = (await Promise.all(identities.map(account => send('/session', account)))).map(response => response.data.token);
  const library = (await send('/guide', undefined, tokens[0])).data;
  assert.deepEqual(library.lots, catalog.map(({ opening, ...entry }) => entry));
  assert.ok(library.lots.every(lot => lot.x === undefined && lot.z === undefined && lot.revealedValue === undefined));
  assert.deepEqual(library.roles.map(role => role.id), ['surveyor', 'curator', 'appraiser', 'seeker']);
  assert.deepEqual(library.tools.map(tool => tool.price), [6000, 8000, 11000]);
  assert.equal(library.packs.find(pack => pack.id === 'cross').description, '轮廓扫描仪 ×1 · 品质棱镜 ×1 · 联鉴镜 ×1');
  const { data: lobby } = await send('/rooms', { lotCount: 40_001 }, tokens[0]);
  assert.equal(lobby.phase, 'waiting');
  assert.equal(lobby.boardSize, 20);
  assert.equal(lobby.clues.length, 0);
  assertSealed(lobby);
  let state;
  for (const token of tokens.slice(1)) {
    state = (await send('/join', { code: lobby.code }, token)).data;
    assertSealed(state);
  }
  assert.equal(state.phase, 'waiting');
  assert.ok(state.players.every(player => player.role === undefined));
  const prep = await send('/prepare', { action: 'role', choice: 'curator' }, tokens[1]);
  assert.equal(prep.data.role, 'curator');
  for (const token of tokens) state = (await send('/prepare', { action: 'ready' }, token)).data;
  assert.equal(state.phase, 'auction');
  assert.deepEqual(state.players.map(player => player.role), ['surveyor', 'curator', 'surveyor', 'surveyor']);
  assert.equal(state.clues.length, 1);
  assert.deepEqual((await send('/guide', undefined, tokens[1])).data, library);
  const resumed = (await send('/session', identities[1])).data;
  assert.equal(resumed.room.yourSeat, 1);
  assertSealed(resumed.room);
  tokens[1] = resumed.token;
  const firstSeat = 0;
  const rival = tokens[1];
  const request = { round: state.round, action: 'bid', amount: 125_000 };
  for (const [amount, status] of [[undefined, 400], [0, 400], [12, 409], [100.5, 400], ['125000', 400], [STARTING_CREDITS + 1, 409]]) {
    assert.equal((await send('/turn', { ...request, amount }, tokens[firstSeat])).status, status);
  }
  assert.equal((await send('/turn', { ...request, action: 'hold' }, tokens[firstSeat])).status, 400);
  assert.equal((await send('/turn', { ...request, action: 'customBid' }, tokens[firstSeat])).status, 400);
  const first = await send('/turn', request, tokens[firstSeat]);
  assert.equal(first.status, 200);
  assert.equal(first.data.yourBid, request.amount);
  assert.equal(first.data.minBid, 99);
  assert.equal((await send('/turn', request, tokens[firstSeat])).status, 409);
  const rivalView = (await send('/room', undefined, rival)).data;
  assertSealed(rivalView);
  assert.equal(rivalView.yourBid, 0);
  assert.equal(rivalView.minBid, 99);
  assert.equal(rivalView.players[0].locked, true);
  assert.equal(rivalView.revealing, false);
  assert.deepEqual(rivalView.revealBids, []);
  assert.deepEqual(rivalView.lastBids, []);
  const otherSeats = await Promise.all(tokens.slice(1).map((token, index) =>
    send('/turn', index === 0 ? request : { round: 1, action: 'pass' }, token)));
  assert.ok(otherSeats.every(response => response.status === 200));
  assert.equal((await send('/leave', {}, rival)).status, 409);
  now += REVEAL_DELAY_MS - 1;
  state = (await send('/room', undefined, rival)).data;
  assert.equal(state.revealing, true);
  assert.equal(state.round, 1);
  assert.deepEqual(state.revealBids, []);
  assertSealed(state);
  now++;
  for (let count = 1; count <= 4; count++) {
    const views = await Promise.all(tokens.map(token => send('/room', undefined, token)));
    const bids = views[0].data.revealBids;
    assert.deepEqual(bids.map(entry => entry.seat), [0, 1, 2, 3].slice(0, count));
    assert.deepEqual(bids.map(entry => entry.bid), [125_000, 125_000, 0, 0].slice(0, count));
    for (const { data } of views) {
      assertSealed(data);
      assert.deepEqual(data.revealBids, bids);
      assert.deepEqual(data.lastBids, []);
    }
    now += REVEAL_STEP_MS;
  }
  state = (await send('/room', undefined, rival)).data;
  assert.equal(state.round, 2);
  assert.deepEqual(state.lastBids.map(entry => entry.bid), [125_000, 125_000, 0, 0]);
  assert.equal((await send('/turn', request, rival)).status, 409);
  for (let round = 2; round <= 5; round++) {
    assertSealed(state);
    assert.equal(state.clues.length, round);
    const responses = await Promise.all(tokens.map((token, seat) => send('/turn',
      { round, action: 'bid', amount: (seat === firstSeat ? 125_000 : 120_000) + round * 1000 }, token)));
    assert.ok(responses.every(response => response.status === 200));
    now += REVEAL_TOTAL_MS;
    state = (await send('/room', undefined, tokens[0])).data;
  }
  assert.equal(state.phase, 'finished');
  assert.equal(state.winnerSeat, firstSeat);
  assert.equal(state.paid, 130_000);
  assert.equal(state.players[firstSeat].credits, STARTING_CREDITS - 130_000 + state.autoSoldValue);
  assert.ok(state.lots.length >= 5);
  assert.equal(state.occupiedCells, state.lots.reduce((sum, lot) => sum + lot.width * lot.depth, 0));
  assert.ok(state.lots.every(lot => lot.revealedValue >= 99));
});

test('venue queues prefer humans for 20 seconds and persist fees and settlement', async t => {
  const dbPath = join(tmpdir(), `baoxiang-${randomBytes(12).toString('hex')}.sqlite`);
  let now = 1_000_000;
  let server;
  async function start() {
    server = createAuctionServer({ dbPath, dev: true, time: () => now }).listen(0, '127.0.0.1');
    await once(server, 'listening');
  }
  await start();
  t.after(async () => {
    if (server.listening) await new Promise(resolve => server.close(resolve));
    unlinkSync(dbPath);
  });
  async function send(path, token, body) {
    const headers = { 'X-Auction-View': 'venue-wallet' };
    if (token) headers.Authorization = `Bearer ${token}`;
    const response = await fetch(`http://127.0.0.1:${server.address().port}${path}`, {
      method: body === undefined ? 'GET' : 'POST', headers, body: body === undefined ? undefined : JSON.stringify(body),
    });
    return { status: response.status, data: await response.json() };
  }
  const identities = Array.from({ length: 6 }, (_, index) => identity(index));
  const sessions = await Promise.all(identities.map(account => send('/session', null, account)));
  const tokens = sessions.map(session => session.data.token);
  assert.deepEqual(sessions[0].data.venues.map(({ fee }) => fee), [0, 5000, 20000]);
  assert.deepEqual(sessions[0].data.profile, {
    name: identities[0].name, coins: 3_000_000, lotCount: 0, storedValue: 0, reliefDay: 0, reliefClaimed: 0,
  });
  assert.equal((await send('/relief', tokens[0], {})).status, 409);
  assert.equal((await send('/match', tokens[0], { venue: 'intermediate' })).status, 400);
  const loadout = { venue: 'intermediate', role: 'curator', pack: '', tools: [] };
  const first = (await send('/match', tokens[0], { ...loadout, pack: 'cross', tools: ['scanner'] })).data;
  assert.equal(first.phase, 'waiting');
  assert.equal(first.lobbyRemainingMs, 20_000);
  assert.equal(first.players[0].credits, STARTING_CREDITS - 34_000);
  assert.equal((await send('/profile', tokens[0])).data.coins, STARTING_CREDITS);
  assert.equal((await send('/fill', tokens[0], {})).status, 409);

  const advanced = { ...loadout, venue: 'advanced' };
  const isolated = (await send('/match', tokens[4], advanced)).data;
  assert.notEqual(isolated.code, first.code);
  const cancellation = (await send('/match', tokens[5], advanced)).data;
  assert.equal(cancellation.code, isolated.code);
  assert.equal((await send('/leave', tokens[5], {})).data.profile.coins, STARTING_CREDITS);

  now += 19_999;
  const almost = (await send('/room', tokens[4])).data;
  assert.equal(almost.phase, 'waiting');
  assert.equal(almost.players.length, 1);
  assert.equal(almost.lobbyRemainingMs, 1);
  for (const token of tokens.slice(1, 4)) assert.equal((await send('/match', token, loadout)).status, 200);
  const game = (await send('/room', tokens[0])).data;
  assert.equal(game.phase, 'auction');
  assert.equal(game.players.filter(player => player.isBot).length, 0);
  assert.equal((await send('/profile', tokens[0])).data.coins, STARTING_CREDITS - 34_000);
  assert.equal((await send('/profile', tokens[1])).data.coins, STARTING_CREDITS - 5000);
  now += 1;
  const fallback = (await send('/room', tokens[4])).data;
  assert.equal(fallback.phase, 'auction');
  assert.equal(fallback.players.filter(player => player.isBot).length, 3);
  assert.equal((await send('/profile', tokens[4])).data.coins, STARTING_CREDITS - 20_000);

  for (const token of tokens.slice(1, 4)) await send('/turn', token, { round: 1, action: 'pass' });
  assert.equal((await send('/turn', tokens[0], { round: 1, action: 'bid', amount: 50_000 })).status, 200);
  now += REVEAL_TOTAL_MS;
  const result = (await send('/room', tokens[0])).data;
  assert.equal(result.paid, 50_000);
  assert.ok(result.occupiedCells >= 155);
  const stash = (await send('/warehouse', tokens[0])).data;
  const red = result.lots.filter(lot => lot.tier === 6);
  const collectedValue = red.reduce((sum, lot) => sum + lot.revealedValue, 0);
  assert.equal(result.autoSoldValue, result.valuedAt - collectedValue);
  assert.equal(result.collectedLotCount, red.length);
  assert.equal(stash.profile.coins, STARTING_CREDITS - 84_000 + result.autoSoldValue);
  assert.equal(stash.profile.lotCount, red.length);
  assert.equal(stash.profile.storedValue, collectedValue);
  assert.ok(stash.lots.every(lot => lot.tier === 6));

  await new Promise(resolve => server.close(resolve));
  await start();
  const relogin = (await send('/session', null, identities[0])).data;
  assert.equal(relogin.room, null);
  assert.deepEqual(relogin.profile, stash.profile);
});

test('mixed lots credit non-red values once and red lots remain collectible and owner-sellable', () => {
  const db = new DatabaseSync(':memory:');
  try {
    db.exec('CREATE TABLE account (id INTEGER PRIMARY KEY); INSERT INTO account VALUES (1), (2), (3), (4)');
    const wallet = createWallet(db);
    const tiers = [1, 2, 3, 5, 6];
    const lots = tiers.map(tier => ({ ...catalog.find(lot => lot.tier === tier), value: tier * 1000 }));
    const room = new AuctionRoom('KEEP1', lots, catalog, { wallet });
    const accounts = tiers.slice(0, 4).map((_, i) => ({ id: i + 1, name: `Player ${i + 1}` }));
    for (const account of accounts) room.join(account, 0);
    prepareAll(room, 0);
    assertSealed(room.snapshot(1, 0));
    for (const account of accounts.slice(1)) room.act(account.id, 1, 'pass', 0);
    room.act(1, 1, 'bid', 0, 5000);

    const result = room.snapshot(1, REVEAL_TOTAL_MS);
    assert.equal(result.autoSoldValue, 11_000);
    assert.equal(result.collectedLotCount, 1);
    assert.equal(result.players[0].credits, STARTING_CREDITS + 6000);
    assert.throws(() => room.act(1, 1, 'bid', REVEAL_TOTAL_MS, 5000), { status: 409 });
    const stash = wallet.warehouse(accounts[0], 0);
    assert.equal(stash.profile.coins, STARTING_CREDITS + 6000);
    assert.equal(stash.profile.storedValue, 6000);
    assert.deepEqual(stash.lots.map(lot => lot.tier), [6]);
    const red = stash.lots[0];
    assert.throws(() => wallet.sell(accounts[1], red.warehouseId), { status: 404 });
    const sold = wallet.sell(accounts[0], red.warehouseId);
    assert.equal(sold.coins, STARTING_CREDITS + 12_000);
    assert.equal(sold.lotCount, 0);
    assert.throws(() => wallet.sell(accounts[0], red.warehouseId), { status: 404 });
  } finally {
    db.close();
  }
});

test('relief grants are limited by the current balance and each account’s China calendar day', () => {
  const db = new DatabaseSync(':memory:');
  try {
    db.exec('CREATE TABLE account (id INTEGER PRIMARY KEY); INSERT INTO account VALUES (1), (2)');
    let now = Date.UTC(2026, 11, 15, 15, 59, 59);
    const wallet = createWallet(db, () => now);
    const a = { id: 1, name: 'A' }, b = { id: 2, name: 'B' };
    const setCoins = db.prepare('UPDATE wallet SET coins = ? WHERE account_id = ?');
    assert.equal(wallet.profile(a).coins, 3_000_000);
    assert.equal(wallet.profile(b).coins, 3_000_000);
    setCoins.run(1_000_000, a.id);
    assert.throws(() => wallet.claimRelief(a), /余额低于/);
    setCoins.run(0, a.id);
    for (let grant = 1; grant <= 5; grant++) {
      const profile = wallet.claimRelief(a);
      assert.equal(profile.coins, 200_000 * grant);
      assert.equal(profile.reliefClaimed, grant);
    }
    setCoins.run(0, a.id);
    assert.throws(() => createWallet(db, () => now).claimRelief(a), /今日已领取 5 次/);
    setCoins.run(950_000, b.id);
    assert.equal(wallet.claimRelief(b).coins, 1_150_000);
    assert.throws(() => wallet.claimRelief(b), /余额低于/);
    now += 1000;
    assert.equal(wallet.claimRelief(a).reliefClaimed, 1);
    assert.equal(wallet.profile(b).reliefClaimed, 0);
  } finally {
    db.close();
  }
});
