import { randomInt } from 'node:crypto';
import { ROLES, TOOLS, TOOL_PACKS, canReveal, intelSnapshot, priceFloors, revealIntel, revealRole, strategyEstimate } from './intel.mjs';

const TABLE_UNITS = 200;
const UNITS_PER_CELL = 10;
export const BOARD_SIZE = TABLE_UNITS / UNITS_PER_CELL;
const BOARD_AREA = BOARD_SIZE ** 2;
const MIN_OCCUPIED_CELLS = Math.ceil(BOARD_AREA * .30);
const MIN_SPARSE_CELLS = 70;
export const PLAYER_COUNT = 4;
export const STARTING_CREDITS = 3_000_000;
export const MIN_LOTS = 5;
// More occupied cells should not force every serious bid up against the starting balance.
const TIER_WEIGHTS = [6800, 2730, 425, 39, 5, 1];
export const VENUES = Object.freeze({
  beginner: { id: 'beginner', name: '初级场', fee: 0, min: MIN_OCCUPIED_CELLS, weights: TIER_WEIGHTS,
    description: '普通藏品较多，也可能遇到稀疏货箱。' },
  intermediate: { id: 'intermediate', name: '中级场', fee: 5000, min: 155, weights: [6200, 2900, 795, 90, 13, 2],
    description: '装载量偏大，高品质拍品更常见。' },
  advanced: { id: 'advanced', name: '高级场', fee: 20000, min: 215, weights: [5550, 3160, 1050, 200, 35, 5],
    description: '整桌通常更满，出现高价藏品的机会最高。' },
});
const ROUND_MS = 60_000;
export const REVEAL_DELAY_MS = 1000;
export const REVEAL_STEP_MS = 650;
const LOBBY_WAIT_MS = 20_000;
const EARLY_RATIOS = [20, 16, 13, 11];
const ROUND_COUNT = EARLY_RATIOS.length + 1;
const OPENING_BID = 99;
const BOT_STRATEGIES = [
  { name: '林砚', role: 'surveyor', offerShare: [.31, .38, .45, .54, .64], budgetShare: .72, scan: 'pair', think: 2100, step: .06 },
  { name: '姜落', role: 'curator', offerShare: [.43, .52, .62, .69, .78], budgetShare: .93, scan: 'expand', think: 1100, step: .16 },
  { name: '许禾', role: 'seeker', offerShare: [.22, .32, .41, .61, .82], budgetShare: .87, scan: 'pair', think: 2900, step: .10 },
];

export class GameError extends Error {
  constructor(status, message) {
    super(message);
    this.status = status;
  }
}

class TablePacking {
  occupied = new Uint8Array(BOARD_AREA);
  nextCell = new Uint32Array(49);
  freeCells = BOARD_AREA;

  place({ width, depth }) {
    const shape = width * 7 + depth;
    while (this.nextCell[shape] < BOARD_AREA) {
      const index = this.nextCell[shape]++;
      const x = index % BOARD_SIZE;
      const z = Math.floor(index / BOARD_SIZE);
      if (x + width > BOARD_SIZE || z + depth > BOARD_SIZE) continue;
      if (!this.fits(x, z, width, depth)) continue;
      for (let row = z; row < z + depth; row++) {
        const start = row * BOARD_SIZE + x;
        this.occupied.fill(1, start, start + width);
      }
      this.freeCells -= width * depth;
      return { x, z };
    }
    return null;
  }

  fits(x, z, width, depth) {
    for (let row = z; row < z + depth; row++) {
      for (let col = x; col < x + width; col++) {
        if (this.occupied[row * BOARD_SIZE + col]) return false;
      }
    }
    return true;
  }
}

export function placeLots(catalog) {
  const packing = new TablePacking();
  return catalog.map(lot => {
    validateDimensions(lot);
    const position = packing.place(lot);
    if (!position) throw new GameError(409, '这个数量的拍品放不下');
    const { value, valueMin, valueMax, ...visible } = lot;
    return { ...visible, ...position };
  });
}

function validateDimensions(lot) {
  if (![lot.width, lot.depth].every(size => Number.isInteger(size) && size >= 1 && size <= 6)
    || !Number.isFinite(lot.height) || lot.height <= 0) {
    throw new Error(`Invalid dimensions for ${lot.id}`);
  }
}

export function validateCatalog(catalog) {
  const ids = new Set(catalog.map(lot => lot.id));
  const tiers = new Set(catalog.map(lot => lot.tier));
  if (catalog.length < MIN_LOTS || ids.size !== catalog.length || tiers.size !== TIER_WEIGHTS.length
    || !catalog.some(lot => lot.width === 1 && lot.depth === 1 && lot.tier <= 3)) {
    throw new Error('The catalog must contain unique lots across all six tiers and an affordable one-cell lot.');
  }
  for (const lot of catalog) {
    validateDimensions(lot);
    const { id, tier, opening, valueMin, valueMax } = lot;
    if (!Number.isInteger(tier) || tier < 1 || tier > TIER_WEIGHTS.length
      || ![opening, valueMin, valueMax].every(Number.isInteger)
      || opening < 99 || opening > STARTING_CREDITS || valueMin < opening || valueMax < valueMin || valueMax > 30_000_000) {
      throw new Error(`Invalid pricing for ${id}`);
    }
  }
}

export function drawLots(catalog, count, venue = VENUES.beginner) {
  if (count !== undefined && (!Number.isSafeInteger(count) || count < MIN_LOTS)) {
    throw new GameError(400, '每局至少需要 5 件拍品，请输入整数');
  }
  if (count > BOARD_AREA) throw new GameError(409, '拍品数量超过桌面格数');
  const sparse = count === undefined && venue === VENUES.beginner && randomInt(10) === 0;
  const targetArea = count !== undefined ? BOARD_AREA : sparse
    ? randomInt(MIN_SPARSE_CELLS, MIN_OCCUPIED_CELLS) : randomInt(venue.min, BOARD_AREA + 1);
  const packing = new TablePacking();
  const used = new Set();
  const selected = [];
  const requiredCount = count ?? MIN_LOTS;
  for (let pick = 0; count === undefined ? BOARD_AREA - packing.freeCells < targetArea : pick < count; pick++) {
    const reserve = Math.max(0, requiredCount - pick - 1);
    const areaBudget = targetArea - (BOARD_AREA - packing.freeCells) - reserve;
    const pool = catalog.filter(lot => lot.width * lot.depth <= areaBudget && (pick > 0 || lot.tier <= 3));
    const lot = pickFittingLot(pool, used, packing, venue.weights);
    if (!lot) throw new GameError(409, '这个数量的拍品放不下');
    used.add(lot.id);
    const { valueMin, valueMax } = lot;
    // A lower appraisal is likelier, with occasional draws near the top of the range.
    const roll = randomInt(10_001) / 10_000;
    const value = valueMin + Math.round((valueMax - valueMin) * roll * roll);
    selected.push({ ...lot, value });
  }
  return selected;
}

function pickFittingLot(pool, used, packing, weights) {
  const tiers = Array.from({ length: weights.length }, (_, index) => pool.filter(lot => lot.tier === index + 1));
  while (pool.length) {
    let ticket = randomInt(tiers.reduce((total, tier, index) => total + (tier.length ? weights[index] : 0), 0));
    const tier = tiers.find((lots, index) => lots.length && (ticket -= weights[index]) < 0);
    const fresh = tier.filter(lot => !used.has(lot.id));
    const candidates = fresh.length ? fresh : tier;
    const chosen = candidates[randomInt(candidates.length)];
    if (packing.place(chosen)) return chosen;
    tier.splice(tier.indexOf(chosen), 1);
    pool.splice(pool.indexOf(chosen), 1);
  }
  return null;
}

export class AuctionRoom {
  constructor(code, catalog, valuationCatalog = catalog, { venue = VENUES.beginner, matchmaking = false, wallet } = {}) {
    this.code = code;
    this.venue = venue;
    this.matchmaking = matchmaking;
    this.wallet = wallet;
    this.lots = placeLots(catalog);
    const mirrorX = randomInt(2);
    const mirrorZ = randomInt(2);
    for (const lot of this.lots) {
      if (mirrorX) lot.x = BOARD_SIZE - lot.x - lot.width;
      if (mirrorZ) lot.z = BOARD_SIZE - lot.z - lot.depth;
    }
    this.values = catalog.map(lot => lot.value);
    this.players = [];
    this.phase = 'waiting';
    this.round = 0;
    this.lastBids = [];
    this.reveal = null;
    this.deadline = 0;
    this.lobbyDeadline = 0;
    this.winnerSeat = -1;
    this.paid = 0;
    this.early = false;
    this.result = '';
    this.touchedAt = Date.now();
    this.valuedAt = this.values.reduce((total, value) => total + value, 0);
    this.floors = priceFloors(valuationCatalog);

    this.area = this.lots.reduce((total, lot) => total + lot.width * lot.depth, 0);
    this.areaUpper = Math.ceil(this.area / 50) * 50;
    this.areaLower = Math.max(MIN_LOTS, this.areaUpper - 49);
    this.hasWideLot = this.lots.some(lot => Math.max(lot.width, lot.depth) >= 4);
    this.hasHighTier = this.lots.some(lot => lot.tier >= 4);
    const wideLots = this.lots.filter(lot => Math.max(lot.width, lot.depth) >= 4).length;
    const countBucket = Math.ceil(this.lots.length / 5) * 5;
    const wideBucket = Math.ceil(wideLots / 3) * 3;
    this.minimumCount = Math.max(MIN_LOTS, countBucket - 4);
    this.minimumWideCount = Math.max(0, wideBucket - 2);
    this.clues = [
      `底座共占 ${this.areaLower}–${this.areaUpper} 格`,
      this.hasWideLot ? '至少一件藏品的底座长边达到 4 格' : '每件藏品的底座长宽均小于 4 格',
      this.hasHighTier ? '藏有紫色或更高品质的拍品' : '品质最高为蓝色或以下',
      wideLots ? `长边达到 4 格的藏品有 ${wideBucket - 2}–${wideBucket} 件` : '本桌没有长边达到 4 格的底座',
      `本桌藏品有 ${this.minimumCount}–${countBucket} 件`,
    ];
  }

  join(account, now, loadout) {
    const seated = this.players.find(player => player.id === account.id);
    if (seated) {
      if (seated.left && this.phase === 'auction' && this.wallet) seated.credits = this.wallet.coins(account.id);
      seated.left = false;
      this.touchedAt = now;
      return;
    }
    if (this.phase !== 'waiting' || this.players.length >= PLAYER_COUNT) throw new GameError(409, '房间已满或已开局');
    const player = createPlayer(account.id, account.name);
    player.credits = (this.wallet?.coins(account.id) ?? STARTING_CREDITS) - this.venue.fee;
    if (player.credits < OPENING_BID && this.matchmaking) throw new GameError(409, '金币不足以支付入场费和最低出价');
    if (this.matchmaking) this.equip(player, loadout);
    this.players.push(player);
    this.touchedAt = now;
    if (this.players.length === 1) this.lobbyDeadline = now + LOBBY_WAIT_MS;
    if (this.players.length === PLAYER_COUNT) {
      this.lobbyDeadline = now + LOBBY_WAIT_MS;
      this.startWhenReady(now);
    }
  }

  equip(player, loadout) {
    const { role, pack, tools } = loadout;
    if (!Object.hasOwn(ROLES, role)) throw new GameError(400, '请先选择角色');
    player.role = role;
    if (pack) {
      if (!Object.hasOwn(TOOL_PACKS, pack)) throw new GameError(400, '无效的道具包');
      const { price, stock } = TOOL_PACKS[pack];
      this.buyTools(player, price, stock);
      player.pack = pack;
    }
    if (!Array.isArray(tools) || tools.length > ROUND_COUNT) throw new GameError(400, '道具选择无效');
    for (const tool of tools) {
      if (!Object.hasOwn(TOOLS, tool)) throw new GameError(400, '无效的道具');
      this.buyTools(player, TOOLS[tool].price, { [tool]: 1 });
    }
    if (player.credits < OPENING_BID) throw new GameError(409, '可用金币低于本场最低出价');
    player.ready = true;
  }

  fillBots(id, now) {
    if (this.phase !== 'waiting') return;
    if (id !== this.players[0]?.id) throw new GameError(403, '只有房主可以提前补齐人机');
    if (this.players.length === PLAYER_COUNT) return;
    let botIndex = 0;
    while (this.players.length < PLAYER_COUNT) {
      const seat = this.players.length;
      const strategy = BOT_STRATEGIES[botIndex++];
      const bot = createPlayer(-seat - 1, strategy.name, strategy);
      const tool = bot.role === 'surveyor' ? 'prism' : 'scanner';
      bot.inventory[tool]++;
      const stake = this.venue.id === 'advanced' ? 1.45 : this.venue.id === 'intermediate' ? 1.15 : 1;
      bot.credits = Math.round(randomInt(560, 1511) * 1000 * stake) - TOOLS[tool].price - this.venue.fee;
      this.players.push(bot);
    }
    this.lobbyDeadline = now + LOBBY_WAIT_MS;
    this.touchedAt = now;
    this.startWhenReady(now);
  }

  prepare(id, action, choice, now) {
    this.tick(now);
    const player = this.players.find(candidate => candidate.id === id);
    if (this.phase !== 'waiting' || !player) throw new GameError(409, '准备阶段已结束');
    if (action === 'ready' || action === 'unready') {
      player.ready = action === 'ready';
      this.startWhenReady(now);
    } else {
      if (player.ready) throw new GameError(409, '请先取消准备');
      if (action === 'role' && Object.hasOwn(ROLES, choice)) player.role = choice;
      else if (action === 'buy' && Object.hasOwn(TOOLS, choice)) {
        this.buyTools(player, TOOLS[choice].price, { [choice]: 1 });
      } else if (action === 'pack' && Object.hasOwn(TOOL_PACKS, choice)) {
        if (player.pack) throw new GameError(409, '每局只能购买一套道具包');
        const { price, stock } = TOOL_PACKS[choice];
        this.buyTools(player, price, stock);
        player.pack = choice;
      } else throw new GameError(400, '无效的准备操作');
    }
    this.touchedAt = now;
  }

  buyTools(player, price, stock) {
    const inventorySize = Object.values(player.inventory).reduce((sum, count) => sum + count, 0);
    const additions = Object.entries(stock);
    if (inventorySize + additions.reduce((sum, [, count]) => sum + count, 0) > ROUND_COUNT) {
      throw new GameError(409, '每局最多携带 5 个道具');
    }
    if (player.credits < price) throw new GameError(409, '金币不足');
    player.credits -= price;
    player.gearSpent += price;
    for (const [id, count] of additions) player.inventory[id] += count;
  }

  startWhenReady(now) {
    if (this.players.length === PLAYER_COUNT && this.players.every(player => player.ready)) this.start(now);
  }

  start(now) {
    this.wallet?.start(this);
    this.phase = 'auction';
    this.lobbyDeadline = 0;
    this.openRound(now);
  }

  leave(id, now) {
    this.tick(now);
    const seat = this.players.findIndex(player => player.id === id);
    if (seat < 0) return;
    if (this.phase === 'waiting') {
      if (this.players.length === PLAYER_COUNT) this.lobbyDeadline = now + LOBBY_WAIT_MS;
      this.players.splice(seat, 1);
    } else if (this.phase === 'auction') {
      if (this.reveal) throw new GameError(409, '正在揭晓报价，本轮结束后可以离开');
      const player = this.players[seat];
      player.left = true;
      player.pending = { bid: 0, action: 'left' };
      if (this.players.every(candidate => candidate.pending)) this.beginReveal(now);
    }
    this.touchedAt = now;
  }

  openRound(now) {
    this.round++;
    this.deadline = now + ROUND_MS;
    this.touchedAt = now;
    for (const player of this.players) {
      if (!player.left) revealRole(player, this.lots, this.round);
      player.pending = player.left ? { bid: 0, action: 'left' } : null;
      player.botAt = player.isBot ? now + player.strategy.think + randomInt(0, 1401) : 0;
    }
  }

  beginReveal(now) {
    this.deadline = now;
    this.reveal = {
      firstAt: now + REVEAL_DELAY_MS,
      bids: this.players.map((player, seat) => {
        player.pending ??= { bid: 0, action: 'timeout' };
        return { seat, ...player.pending };
      }),
    };
  }

  closeRound(now) {
    const previousBids = this.lastBids;
    const closed = this.reveal.bids;
    const standings = closed.filter(entry => entry.bid > 0).sort((a, b) => b.bid - a.bid);
    const leader = standings[0];
    const nextBid = standings[1]?.bid ?? 0;
    let winner, result;
    if (this.round < ROUND_COUNT) {
      if (leader && leader.bid * 10 >= nextBid * EARLY_RATIOS[this.round - 1]) {
        winner = leader;
        result = 'ratio';
      } else if (this.players.every(player => player.left)) {
        result = 'noBid';
      }
    } else if (!leader) {
      result = 'noBid';
    } else if (leader.bid > nextBid) {
      winner = leader;
      result = 'highest';
    } else {
      const tied = standings.filter(entry => entry.bid === leader.bid)
        .sort((a, b) => previousBids[b.seat].bid - previousBids[a.seat].bid);
      if (previousBids[tied[0].seat].bid > previousBids[tied[1].seat].bid) winner = tied[0];
      result = winner ? 'previous' : 'tie';
    }

    if (result) this.settle(winner, result);
    this.reveal = null;
    this.lastBids = closed;
    for (const { seat, bid } of closed) this.players[seat].offer = bid;
    this.touchedAt = now;
    if (!result) this.openRound(now);
  }

  settle(leader, result) {
    const collected = [];
    let autoSoldValue = 0;
    if (leader) {
      for (const [index, lot] of this.lots.entries()) {
        const value = this.values[index];
        if (lot.tier === 6) collected.push({ lot, value });
        else autoSoldValue += value;
      }
      this.wallet?.award(this.players[leader.seat], leader.bid, autoSoldValue, collected);
    }
    this.phase = 'finished';
    this.early = result === 'ratio';
    this.result = result;
    this.deadline = 0;
    this.autoSoldValue = autoSoldValue;
    this.collectedLotCount = collected.length;
    if (leader) {
      this.paid = leader.bid;
      this.winnerSeat = leader.seat;
      this.players[leader.seat].credits += autoSoldValue - this.paid;
    }
    this.lots.forEach((lot, index) => { lot.revealedValue = this.values[index]; });
  }

  tick(now) {
    if (this.phase === 'waiting' && this.players.length && now >= this.lobbyDeadline) {
      if (this.players.length < PLAYER_COUNT) this.fillBots(this.players[0].id, now);
      else this.start(now);
      return;
    }
    if (this.phase !== 'auction') return;
    if (this.reveal) {
      if (now >= this.reveal.firstAt + REVEAL_STEP_MS * this.reveal.bids.length) this.closeRound(now);
      return;
    }
    // Due bot submissions are made before expiring the round, even if a server tick was delayed.
    for (const [seat, bot] of this.players.entries()) {
      if (bot.isBot && !bot.pending && now >= bot.botAt) this.bidAsBot(bot, seat, now);
    }
    if (now >= this.deadline || this.players.every(player => player.pending)) this.beginReveal(now);
  }

  bidAsBot(bot, seat, now) {
    const { strategy } = bot;
    const rivals = this.lastBids.filter(entry => entry.seat !== seat && entry.bid > 0).sort((a, b) => b.bid - a.bid);
    const rivalBid = rivals[0]?.bid ?? 0;
    const leads = bot.offer > rivalBid;
    const tool = bot.role === 'surveyor' ? 'prism' : 'scanner';
    if (bot.inventory[tool] && this.round >= (strategy.scan === 'expand' ? 1 : 2) && !leads
      && this.lots.some((_, index) => canReveal(bot, index, TOOLS[tool].kind))) {
      this.revealTool(bot, tool, now, strategy.scan);
    }
    const info = this.publicInfo();
    const value = strategyEstimate(bot, info, this.floors, this.venue.weights, info.minLots);
    const confidence = Math.min(.1, bot.knowledge.size * .004);
    const share = strategy.offerShare[this.round - 1] + confidence;
    const limit = Math.min(bot.credits * strategy.budgetShare, value * share * bot.estimateBias);
    const step = strategy.step + randomInt(1, 7) / 100;
    const base = limit * randomInt(64, 88) / 100;
    const challenge = rivalBid * (1 + step);
    const earlyTarget = this.round < ROUND_COUNT ? rivalBid * EARLY_RATIOS[this.round - 1] / 10 : Infinity;
    const press = rivals.length >= 2 && earlyTarget <= limit && earlyTarget <= challenge * 1.18;
    const target = leads ? Math.max(bot.offer, base) : Math.max(base, press ? earlyTarget : challenge);
    const cannotCatch = rivalBid >= limit && this.round >= 3;
    const bid = cannotCatch ? 0 : Math.floor(Math.min(limit, target) / 50) * 50;
    bot.pending = bid >= OPENING_BID ? { bid, action: 'bid' } : { bid: 0, action: 'pass' };
  }

  useTool(id, round, tool, now, scan) {
    this.tick(now);
    const player = this.players.find(candidate => candidate.id === id && !candidate.left);
    if (!player || this.phase !== 'auction' || round !== this.round) throw new GameError(409, '当前轮次已变化');
    if (player.pending) throw new GameError(409, '本轮已封存报价');
    if (player.toolRound === this.round) throw new GameError(409, '本轮已使用过道具');
    if (!Object.hasOwn(TOOLS, tool) || player.inventory[tool] < 1) throw new GameError(409, '没有可用的道具');
    if (scan !== undefined && scan !== 'pair' && scan !== 'expand') throw new GameError(400, '无效的扫描策略');
    const kind = TOOLS[tool].kind;
    if (!this.lots.some((_, index) => canReveal(player, index, kind))) {
      throw new GameError(409, '这类线索已全部揭示，道具未消耗');
    }
    this.revealTool(player, tool, now, scan);
  }

  revealTool(player, tool, now, scan) {
    const { kind, count } = TOOLS[tool];
    revealIntel(player, this.lots, kind, count, scan);
    player.inventory[tool]--;
    player.toolRound = this.round;
    this.touchedAt = now;
  }

  publicInfo() {
    return { round: this.round, minArea: this.areaLower, maxArea: this.areaUpper,
      wide: this.hasWideLot, high: this.hasHighTier,
      minLots: this.round >= 5 ? this.minimumCount : MIN_LOTS,
      wideCount: this.round >= 4 ? this.minimumWideCount : Number(this.round >= 2 && this.hasWideLot) };
  }

  act(id, round, action, now, requestedAmount) {
    this.tick(now);
    if (this.phase !== 'auction' || round !== this.round) throw new GameError(409, '回合已经变化');
    const player = this.players.find(candidate => candidate.id === id && !candidate.left);
    if (!player) throw new GameError(403, '你已离开竞拍');
    if (player.pending) throw new GameError(409, '本轮已封存报价');
    if (action === 'bid') {
      const amount = requestedAmount;
      if (!Number.isSafeInteger(amount) || amount <= 0) throw new GameError(400, '请输入正整数金币');
      if (amount < OPENING_BID) throw new GameError(409, '出价低于本轮最低价');
      if (player.credits < amount) throw new GameError(409, '余额不足');
      player.pending = { bid: amount, action: 'bid' };
    } else if (action === 'pass') {
      player.pending = { bid: 0, action: 'pass' };
    } else {
      throw new GameError(400, '无效的竞拍操作');
    }
    this.touchedAt = now;
    if (this.players.every(candidate => candidate.pending)) this.beginReveal(now);
  }

  snapshot(id, now) {
    this.tick(now);
    const yourSeat = this.players.findIndex(player => player.id === id);
    const you = this.players[yourSeat];
    const finished = this.phase === 'finished';
    const info = this.publicInfo();
    const players = this.players.map(({ name, role, credits, offer, left, isBot, ready, pending }, seat) => ({
      seat, name, credits: finished || seat === yourSeat ? credits : undefined, left, isBot, ready, locked: Boolean(pending),
      role: this.phase === 'waiting' ? undefined : role,
      finalOffer: finished ? offer : undefined,
    }));
    const exposed = this.reveal && now >= this.reveal.firstAt
      ? 1 + Math.floor((now - this.reveal.firstAt) / REVEAL_STEP_MS) : 0;
    return {
      code: this.code, phase: this.phase, players, yourSeat, boardSize: BOARD_SIZE, round: this.round, roundCount: ROUND_COUNT,
      venue: this.venue.name, entryFee: this.venue.fee, matching: this.matchmaking, gearSpent: you?.gearSpent ?? 0,
      threshold: EARLY_RATIOS[this.round - 1] ?? 0,
      yourBid: you?.pending?.bid ?? 0, minBid: this.phase === 'auction' && you ? OPENING_BID : 0,
      lastBids: this.lastBids, revealing: this.reveal !== null, revealBids: this.reveal?.bids.slice(0, exposed) ?? [],
      clues: this.clues.slice(0, this.round), remainingMs: Math.max(0, this.deadline - now),
      roundDurationMs: ROUND_MS,
      lobbyRemainingMs: Math.max(0, this.lobbyDeadline - now),
      role: you?.role, ready: you?.ready, toolUsed: you?.toolRound === this.round && this.round > 0,
      pack: you?.pack,
      packs: Object.entries(TOOL_PACKS).map(([id, pack]) => ({ id, price: pack.price })),
      tools: Object.entries(TOOLS).map(([key, tool]) => ({ id: key, price: tool.price, count: you?.inventory[key] ?? 0 })),
      intel: intelSnapshot(you, info, this.floors, info.minLots),
      ...(finished ? { lots: this.lots, valuedAt: this.valuedAt, paid: this.paid, winnerSeat: this.winnerSeat,
        occupiedCells: this.area, autoSoldValue: this.autoSoldValue, collectedLotCount: this.collectedLotCount,
        early: this.early, result: this.result } : {}),
    };
  }
}

function createPlayer(id, name, strategy = null) {
  const isBot = strategy !== null;
  return { id, name, isBot, strategy, credits: STARTING_CREDITS, offer: 0, pending: null, botAt: 0, left: false,
    ready: isBot, role: strategy?.role ?? 'surveyor', knowledge: new Map(), reports: [], minHighLots: 0,
    inventory: Object.fromEntries(Object.keys(TOOLS).map(id => [id, 0])), pack: '', toolRound: 0, gearSpent: 0,
    estimateBias: isBot ? randomInt(91, 110) / 100 : 0 };
}
