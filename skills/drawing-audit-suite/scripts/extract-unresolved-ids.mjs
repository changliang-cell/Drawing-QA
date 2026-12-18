#!/usr/bin/env node
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createSpatialResolver } from './spatial-resolver.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

function parseArgs(argv) {
  const args = {};
  for (let i = 2; i < argv.length; i++) {
    const a = argv[i];
    if (a.startsWith('--')) {
      const k = a.slice(2);
      const v = argv[i + 1] && !argv[i + 1].startsWith('--') ? argv[++i] : 'true';
      args[k] = v;
    }
  }
  return args;
}

function readJsonSafe(filePath) {
  if (!fs.existsSync(filePath)) return null;
  try {
    const raw = fs.readFileSync(filePath, 'utf8').replace(/^\uFEFF/, '');
    return JSON.parse(raw);
  } catch {
    return null;
  }
}

function normalizeArray(data, keys = []) {
  if (!data) return [];
  if (Array.isArray(data)) return data;
  for (const k of keys) {
    if (Array.isArray(data[k])) return data[k];
  }
  return [];
}

function loadMatchingFiles(dir, prefix, suffix = '.json') {
  if (!dir || !fs.existsSync(dir)) return [];
  return fs.readdirSync(dir)
    .filter((f) => f.startsWith(prefix) && f.endsWith(suffix))
    .sort()
    .map((f) => ({ file: f, data: readJsonSafe(path.join(dir, f)) }))
    .filter((x) => x.data !== null);
}

function main() {
  const args = parseArgs(process.argv);
  const inputDir = args.input;
  if (!inputDir || !fs.existsSync(inputDir)) {
    console.error('Missing or invalid --input directory');
    process.exit(1);
  }
  const limit = Math.max(1, Number(args.limit || 80));
  const rulesPath = args.rules || path.join(__dirname, '..', 'rules', 'tw-ar-dd.preset.json');
  const rules = readJsonSafe(rulesPath) || {};

  const resolver = createSpatialResolver(inputDir);

  const knownStairIds = new Set();
  for (const { data } of loadMatchingFiles(inputDir, 'reg_stair_audit_')) {
    const stairItems = normalizeArray(data, ['Reports', 'Stairs', 'stairs', 'Results', 'results', 'Items']);
    for (const st of stairItems) {
      const sid = String(st.StairId || st.stairId || st.ElementId || '').trim();
      if (sid) knownStairIds.add(sid);
    }
  }

  const candidateMap = new Map();
  function addCandidate(rawId, source, priority) {
    const idNum = Number(rawId);
    const idStr = String(rawId ?? '').trim();
    if (!idStr || (!Number.isFinite(idNum) && !/^\d+$/.test(idStr))) return;
    if (resolver.hasElement(idStr)) return;
    const prev = candidateMap.get(idStr);
    if (!prev || priority < prev.priority) {
      candidateMap.set(idStr, {
        elementId: Number.isFinite(idNum) ? idNum : idStr,
        idStr,
        source,
        priority,
      });
    }
  }

  // 1. Model Warnings (BLOCKER -> WARNING -> INFO)
  const modelWarnings = readJsonSafe(path.join(inputDir, 'model_warnings.json'));
  if (modelWarnings) {
    const groups = normalizeArray(modelWarnings, ['groups', 'Groups']);
    const sevRules = rules.warningSeverityRules || {};
    for (const g of groups) {
      const msg = String(g.message || g.Message || '');
      let prio = 3;
      if ((sevRules.BLOCKER || []).some((kw) => msg.includes(kw))) prio = 1;
      else if ((sevRules.WARNING || []).some((kw) => msg.includes(kw))) prio = 2;
      const samples = g.sampleElementIds || g.SampleElementIds || [];
      for (const sid of samples.slice(0, 6)) {
        addCandidate(sid, `model_warnings:${msg.slice(0, 32)}`, prio);
      }
    }
  }

  // 2. Door & Window Audits
  const dwBlockers = new Set(rules.doorWindowAuditConfig?.issueSeverityMap?.BLOCKER || []);
  for (const fname of ['door_audit.json', 'window_audit.json']) {
    const dw = readJsonSafe(path.join(inputDir, fname));
    if (!dw) continue;
    for (const it of dw.Issues || []) {
      const chk = String(it.Check || '');
      const prio = dwBlockers.has(chk) ? 1 : 2;
      for (const tid of (it.UsedTypeIds || [])) addCandidate(tid, `${fname}:${chk}:TypeId`, prio);
      for (const tid of (it.TypeIds || [])) addCandidate(tid, `${fname}:${chk}:TypeId`, prio);
      for (const iid of (it.InstanceIds || []).slice(0, 10)) addCandidate(iid, `${fname}:${chk}:InstanceId`, prio);
    }
  }

  // 3. Stair Headroom IDs not already in reg_stair_audit_*.json
  const stairHeadroom = readJsonSafe(path.join(inputDir, 'reg_stair_headroom.json'));
  if (stairHeadroom) {
    for (const hr of normalizeArray(stairHeadroom, ['Results', 'results', 'Items'])) {
      const sid = String(hr.StairId || hr.stairId || '').trim();
      if (sid && !knownStairIds.has(sid)) addCandidate(sid, 'reg_stair_headroom:StairId', 1);
    }
  }

  // 4. Beams failing clear height without worstPointMm
  const beamData = readJsonSafe(path.join(inputDir, 'reg_beam_clear_height.json'));
  if (beamData) {
    const minReq = beamData.requiredClearHeightMm || rules.regulatoryThresholds?.beamMinClearHeightMm || 2100;
    for (const b of normalizeArray(beamData, ['items', 'FailedBeams', 'Failures', 'Violations', 'Results', 'Items'])) {
      const ch = b.clearHeightMm ?? b.ClearHeightMm;
      const isFail = b.Passed === false || b.passed === false || b.Status === 'FAIL' || b.status === 'FAIL' ||
        (typeof ch === 'number' && ch < minReq);
      if (isFail && !b.worstPointMm && !b.WorstPointMm) {
        const bid = b.elementId || b.BeamId || b.ElementId;
        if (bid) addCandidate(bid, 'reg_beam_clear_height:BeamId', 1);
      }
    }
  }

  // 5. L5 regulatory raw JSONs
  const bcCfg = rules.buildingCodeConfig || {};
  const roomHeightData = readJsonSafe(path.join(inputDir, 'reg_room_heights.json'));
  if (roomHeightData) {
    const minGeneralCm = bcCfg.roomMinClearHeightCm || 210;
    const minClassCm = bcCfg.classroomMinClearHeightCm || 300;
    const classKws = bcCfg.classroomKeywords || ['教室', '幼兒園', 'Classroom'];
    for (const r of normalizeArray(roomHeightData, ['Rooms', 'rooms', 'Items', 'Results'])) {
      const n = String(r.Name || r.RoomName || '');
      const hMm = Number(r.ClearHeightMm ?? r.HeightMm ?? r.UnboundedHeightMm ?? 0);
      const hCm = Number(r.ClearHeightCm ?? r.HeightCm ?? (hMm > 0 ? hMm / 10 : 0));
      const reqCm = classKws.some((k) => n.includes(k)) ? minClassCm : minGeneralCm;
      if (hCm > 1 && hCm < reqCm - 0.5) {
        addCandidate(r.ElementId || r.RoomId, 'reg_room_heights:RoomId', hCm < 190 ? 1 : 2);
      }
    }
  }

  const daylightData = readJsonSafe(path.join(inputDir, 'reg_daylight.json'));
  if (daylightData) {
    for (const r of normalizeArray(daylightData, ['Rooms', 'rooms', 'Results', 'Items'])) {
      addCandidate(r.RoomId || r.ElementId, 'reg_daylight:RoomId', 2);
    }
  }

  const extOpeningData = readJsonSafe(path.join(inputDir, 'reg_exterior_openings.json'));
  if (extOpeningData) {
    for (const it of normalizeArray(extOpeningData, ['Violations', 'Results', 'Details', 'details', 'Items'])) {
      const isFail = it.Passed === false || it.passed === false || it.Status === 'FAIL' || it.status === 'FAIL' ||
        it.checkResults?.article45?.status === 'FAIL' || it.checkResults?.article110?.status === 'FAIL';
      if (isFail) addCandidate(it.OpeningId || it.openingId || it.ElementId, 'reg_exterior_openings:OpeningId', 2);
    }
  }

  const parkingData = readJsonSafe(path.join(inputDir, 'reg_parking.json'));
  if (parkingData) {
    for (const p of normalizeArray(parkingData, ['Stalls', 'Spaces', 'Results', 'Items'])) {
      if (p.Passed === false || p.Status === 'FAIL') {
        addCandidate(p.ElementId || p.Id, 'reg_parking:ParkingId', 2);
      }
    }
  }

  const slopeData = readJsonSafe(path.join(inputDir, 'reg_floor_slopes.json'));
  if (slopeData) {
    for (const s of normalizeArray(slopeData, ['Slabs', 'Floors', 'Results', 'Items'])) {
      if (s.Passed === false || s.Status === 'FAIL') {
        addCandidate(s.ElementId || s.FloorId, 'reg_floor_slopes:FloorId', 2);
      }
    }
  }

  const allUnresolved = [...candidateMap.values()].sort((a, b) => a.priority - b.priority);
  const selected = allUnresolved.slice(0, limit);

  const output = {
    totalUnresolved: allUnresolved.length,
    selectedCount: selected.length,
    ids: selected.map((x) => x.elementId),
    items: selected.map(({ elementId, source, priority }) => ({ elementId, source, priority })),
  };

  if (args.out) {
    fs.mkdirSync(path.dirname(args.out), { recursive: true });
    fs.writeFileSync(args.out, JSON.stringify(output, null, 2), 'utf8');
  }
  console.log(JSON.stringify(output, null, 2));
}

main();
