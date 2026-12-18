import { GameError, STARTING_CREDITS } from './auction.mjs';

const PAGE_SIZE = 6;
export const RELIEF_COINS = 200_000;
const RELIEF_THRESHOLD = 1_000_000;
const RELIEF_LIMIT = 5;
const DAY_MS = 86_400_000;
const reliefDay = now => Math.floor((now + 8 * 3_600_000) / DAY_MS);

export function createWallet(db, time = Date.now) {
  db.exec(`
    CREATE TABLE IF NOT EXISTS wallet (
      account_id INTEGER PRIMARY KEY REFERENCES account(id), coins INTEGER NOT NULL CHECK(coins >= 0)
    );
    CREATE TABLE IF NOT EXISTS collection (
      id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES account(id),
      value INTEGER NOT NULL, item TEXT NOT NULL
    );
    CREATE INDEX IF NOT EXISTS collection_owner ON collection(account_id, id);
    CREATE TABLE IF NOT EXISTS relief_claim (
      account_id INTEGER NOT NULL REFERENCES account(id), day INTEGER NOT NULL,
      count INTEGER NOT NULL CHECK(count BETWEEN 1 AND 5), PRIMARY KEY(account_id, day)
    );
  `);
  const ensure = db.prepare('INSERT OR IGNORE INTO wallet(account_id, coins) VALUES (?, ?)');
  const balance = db.prepare('SELECT coins FROM wallet WHERE account_id = ?');
  const summary = db.prepare('SELECT COUNT(*) AS lotCount, COALESCE(SUM(value), 0) AS storedValue FROM collection WHERE account_id = ?');
  const debit = db.prepare('UPDATE wallet SET coins = coins - ? WHERE account_id = ? AND coins >= ?');
  const credit = db.prepare('UPDATE wallet SET coins = coins + ? WHERE account_id = ?');
  const add = db.prepare('INSERT INTO collection(account_id, value, item) VALUES (?, ?, ?)');
  const lots = db.prepare('SELECT id, value, item FROM collection WHERE account_id = ? ORDER BY id DESC LIMIT ? OFFSET ?');
  const sell = db.prepare('DELETE FROM collection WHERE account_id = ? AND id = ? RETURNING value');
  const reliefCount = db.prepare('SELECT count FROM relief_claim WHERE account_id = ? AND day = ?');
  const addRelief = db.prepare(`INSERT INTO relief_claim(account_id, day, count) VALUES (?, ?, 1)
    ON CONFLICT(account_id, day) DO UPDATE SET count = count + 1`);

  function coins(id) {
    ensure.run(id, STARTING_CREDITS);
    return balance.get(id).coins;
  }

  function profile(account) {
    const day = reliefDay(time());
    return { name: account.name, coins: coins(account.id), ...summary.get(account.id),
      reliefDay: day, reliefClaimed: reliefCount.get(account.id, day)?.count ?? 0 };
  }

  function transaction(write) {
    db.exec('BEGIN IMMEDIATE');
    try {
      const result = write();
      db.exec('COMMIT');
      return result;
    } catch (error) {
      db.exec('ROLLBACK');
      throw error;
    }
  }

  function charge(id, amount) {
    if (amount && debit.run(amount, id, amount).changes !== 1) throw new GameError(409, '金币不足');
  }

  return {
    coins,
    profile,
    claimRelief(account) {
      const day = reliefDay(time());
      transaction(() => {
        if (coins(account.id) >= RELIEF_THRESHOLD) throw new GameError(409, '余额低于 100 万才可领取');
        if ((reliefCount.get(account.id, day)?.count ?? 0) >= RELIEF_LIMIT) {
          throw new GameError(409, '今日已领取 5 次');
        }
        addRelief.run(account.id, day);
        credit.run(RELIEF_COINS, account.id);
      });
      return profile(account);
    },
    warehouse(account, requestedPage) {
      const overview = profile(account);
      const pages = Math.max(1, Math.ceil(overview.lotCount / PAGE_SIZE));
      const page = Math.min(pages - 1, Math.max(0, requestedPage));
      const items = lots.all(account.id, PAGE_SIZE, page * PAGE_SIZE).map(({ id, value, item }) =>
        ({ ...JSON.parse(item), warehouseId: id, revealedValue: value }));
      return { profile: overview, page, pages, lots: items };
    },
    sell(account, id) {
      transaction(() => {
        const lot = sell.get(account.id, id);
        if (!lot) throw new GameError(404, '仓库里没有这件藏品');
        credit.run(lot.value, account.id);
      });
      return profile(account);
    },
    start(room) {
      transaction(() => {
        for (const player of room.players) if (!player.isBot) charge(player.id, room.venue.fee + player.gearSpent);
      });
    },
    award(winner, bid, autoSoldValue, collected) {
      if (winner.isBot) return;
      transaction(() => {
        charge(winner.id, bid);
        if (autoSoldValue > 0) credit.run(autoSoldValue, winner.id);
        for (const { lot, value } of collected) {
          const { id, model, name, tier, width, depth, height } = lot;
          add.run(winner.id, value, JSON.stringify({ id, model, name, tier, width, depth, height }));
        }
      });
    },
  };
}
