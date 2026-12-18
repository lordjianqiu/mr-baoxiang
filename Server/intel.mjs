import { randomInt } from 'node:crypto';

export const ROLES = Object.freeze({
  surveyor: { kind: 'outline', name: '测绘员', timing: '第 1 轮', description: '查明最多 8 件拍品的完整底座轮廓。可以按宽×深在藏品图鉴找候选。' },
  curator: { kind: 'quality', name: '鉴色师', timing: '第 1 轮', description: '查明最多 8 件拍品的品质。每件只亮一个占格，颜色对应品质。' },
  appraiser: { kind: 'high', name: '断代师', timing: '第 1、3 轮', description: '首轮获知紫色及以上拍品的件数区间。第三轮追加最多 3 件高品质拍品的轮廓。' },
  seeker: { kind: 'large', name: '寻珍客', timing: '第 1、4 轮', description: '首轮看一件至少占 8 格的底座。第四轮联鉴最多 3 件同类大件，查明轮廓和品质。' },
});
export const TOOLS = Object.freeze({
  scanner: { kind: 'outline', price: 6000, count: 3, name: '轮廓扫描仪', description: '显示最多 3 件拍品的完整底座轮廓。' },
  prism: { kind: 'quality', price: 8000, count: 3, name: '品质棱镜', description: '显示最多 3 件拍品的品质，每件点亮一个格子。' },
  lens: { kind: 'both', price: 11000, count: 1, name: '联鉴镜', description: '查明同一件拍品的轮廓和品质，方便交叉筛选图鉴。' },
});
export const TOOL_PACKS = Object.freeze({
  survey: { price: 18000, name: '测绘包', stock: { scanner: 2, prism: 1 } },
  color: { price: 20000, name: '鉴色包', stock: { scanner: 1, prism: 2 } },
  cross: { price: 23000, name: '互证包', stock: { scanner: 1, prism: 1, lens: 1 } },
});
const EMPTY = { outlines: [], qualities: [], identified: [], reports: [], estimate: 0 };
const isHigh = lot => lot.tier >= 4;
const isLarge = lot => lot.width * lot.depth >= 8;

export function canReveal(player, index, kind) {
  const known = player.knowledge.get(index);
  return kind === 'both' ? !(known?.outline && known.quality) : !known?.[kind];
}

export function revealRole(player, lots, round) {
  const role = ROLES[player.role].kind;
  if (role === 'outline' || role === 'quality') {
    if (round === 1) revealIntel(player, lots, role, 8);
  } else if (role === 'high') {
    if (round === 1) {
      const count = lots.filter(isHigh).length;
      const min = count > 0 ? Math.floor((count - 1) / 3) * 3 + 1 : 0;
      player.minHighLots = min;
      player.reports.push(count > 0 ? `断代师 · 紫色及以上有 ${min}–${min + 2} 件` : '断代师 · 本桌无紫色及以上藏品');
    }
    if (round === 3) revealIntel(player, lots, 'outline', 3, undefined, isHigh);
  } else if (role === 'large') {
    if (round === 1) revealIntel(player, lots, 'outline', 1, undefined, isLarge);
    if (round === 4) revealIntel(player, lots, 'both', 3, 'pair', isLarge);
  }
}

export function revealIntel(player, lots, kind, count, scan, filter = () => true) {
  const preferred = [];
  const backup = [];
  for (const [index, lot] of lots.entries()) {
    if (!filter(lot) || !canReveal(player, index, kind)) continue;
    const pair = player.knowledge.has(index);
    const bucket = !scan || (scan === 'pair' ? pair : !pair) ? preferred : backup;
    bucket.push(index);
  }
  for (let remaining = Math.min(count, preferred.length + backup.length); remaining > 0; remaining--) {
    const pool = preferred.length ? preferred : backup;
    const choice = randomInt(pool.length);
    const index = pool[choice];
    const last = pool.pop();
    if (choice < pool.length) pool[choice] = last;
    const lot = lots[index];
    const known = player.knowledge.get(index) ?? {};
    if (kind !== 'quality') known.outline ??= { x: lot.x, z: lot.z, width: lot.width, depth: lot.depth };
    if (kind !== 'outline') known.quality ??= {
      x: lot.x + randomInt(lot.width), z: lot.z + randomInt(lot.depth), tier: lot.tier,
    };
    player.knowledge.set(index, known);
  }
}

export function priceFloors(catalog) {
  return {
    catalog, minimum: Math.min(...catalog.map(lot => lot.valueMin)),
    byCell: Math.min(...catalog.map(lot => lot.valueMin / (lot.width * lot.depth))),
    wide: minimumMatching(catalog, lot => Math.max(lot.width, lot.depth) >= 4),
    high: minimumMatching(catalog, lot => lot.tier >= 4),
  };
}

function minimumMatching(catalog, predicate) {
  return Math.min(...catalog.filter(predicate).map(lot => lot.valueMin));
}

function matches(lot, outline, quality) {
  return (!outline || (lot.width === outline.width && lot.depth === outline.depth))
    && (!quality || lot.tier === quality.tier);
}

// Estimate with catalog priors and the same clues available to a human seat.
export function strategyEstimate(player, info, floors, tierWeights, minLots) {
  const candidates = floors.catalog.filter(lot => (info.round < 2 || info.wide || Math.max(lot.width, lot.depth) < 4)
    && (info.round < 3 || info.high || lot.tier < 4));
  const tierCounts = new Map();
  for (const { tier } of candidates) tierCounts.set(tier, (tierCounts.get(tier) ?? 0) + 1);
  const features = candidates.map(lot => ({ lot, weight: tierWeights[lot.tier - 1] / tierCounts.get(lot.tier),
    area: lot.width * lot.depth, value: lot.valueMin + (lot.valueMax - lot.valueMin) / 3 }));

  function average(matching) {
    let weight = 0, area = 0, value = 0;
    for (const item of matching) {
      weight += item.weight;
      area += item.area * item.weight;
      value += item.value * item.weight;
    }
    return weight ? { area: area / weight, value: value / weight } : { area: 1, value: 0 };
  }

  let knownArea = 0, knownValue = 0;
  for (const { outline, quality } of player.knowledge.values()) {
    const estimate = average(features.filter(({ lot }) => matches(lot, outline, quality)));
    knownArea += estimate.area;
    knownValue += estimate.value;
  }
  const prior = average(features);
  const unknownArea = Math.max(0, (info.minArea + info.maxArea) / 2 - knownArea);
  const unknownCount = Math.max(minLots - player.knowledge.size, unknownArea / prior.area * .5);
  return Math.max(knownValue + prior.value * unknownCount, intelSnapshot(player, info, floors, minLots).estimate);
}

export function intelSnapshot(player, publicInfo, floors, minLots) {
  if (!player || !publicInfo.round) return EMPTY;
  const outlines = [];
  const qualities = [];
  const identified = [];
  let estimate = Math.max(0, minLots - player.knowledge.size) * floors.minimum;
  for (const { outline, quality } of player.knowledge.values()) {
    if (outline) outlines.push(outline);
    if (quality) qualities.push(quality);
    const candidates = floors.catalog.filter(lot => matches(lot, outline, quality));
    estimate += Math.min(...candidates.map(lot => lot.valueMin));
    if (outline && candidates.length === 1) {
      const { id, name, model, height, tier, valueMin, valueMax } = candidates[0];
      identified.push({ id, name, model, height, tier, valueMin, valueMax, ...outline });
    }
  }
  // These clues can describe the same objects as the scans. Take the strongest lower bound.
  estimate = Math.max(estimate, Math.floor(publicInfo.minArea * floors.byCell),
    publicInfo.wideCount > 0 ? publicInfo.wideCount * floors.wide : 0,
    player.minHighLots > 0 ? player.minHighLots * floors.high : 0,
    publicInfo.round >= 3 && publicInfo.high ? floors.high : 0);
  return { outlines, qualities, identified, reports: player.reports, estimate };
}
