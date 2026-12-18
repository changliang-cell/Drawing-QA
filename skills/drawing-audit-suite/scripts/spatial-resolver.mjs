import fs from 'node:fs';
import path from 'node:path';

function readJsonSafe(filePath) {
  if (!fs.existsSync(filePath)) return null;
  try {
    const raw = fs.readFileSync(filePath, 'utf8').replace(/^\uFEFF/, '');
    return JSON.parse(raw);
  } catch {
    return null;
  }
}

function loadMatchingFiles(dir, prefix, suffix = '.json') {
  if (!dir || !fs.existsSync(dir)) return [];
  return fs.readdirSync(dir)
    .filter((f) => f.startsWith(prefix) && f.endsWith(suffix))
    .sort()
    .map((f) => ({ file: f, data: readJsonSafe(path.join(dir, f)) }))
    .filter((x) => x.data !== null);
}

function normalizeArray(data, keys = []) {
  if (!data) return [];
  if (Array.isArray(data)) return data;
  for (const k of keys) {
    if (Array.isArray(data[k])) return data[k];
  }
  return [];
}

function getField(obj, ...names) {
  if (!obj || typeof obj !== 'object') return undefined;
  for (const n of names) {
    if (obj[n] !== undefined && obj[n] !== null) return obj[n];
  }
  return undefined;
}

function cleanParamValue(val) {
  if (val === undefined || val === null) return '';
  const s = String(val).trim();
  if (!s || s === '-1' || s === '無' || s === 'None' || s === 'null') return '';
  return s;
}

function extractParamMap(params) {
  const map = new Map();
  if (!Array.isArray(params)) return map;
  for (const p of params) {
    const name = String(p?.Name ?? p?.name ?? '').trim();
    const val = cleanParamValue(p?.Value ?? p?.value);
    if (name && val && !map.has(name)) {
      map.set(name, val);
    }
  }
  return map;
}

function getParamFirst(paramMap, ...names) {
  for (const n of names) {
    const v = paramMap.get(n);
    if (v) return v;
  }
  return '';
}

function normalizeBbox(bb) {
  if (!bb || typeof bb !== 'object') return null;
  if (bb.HasBoundingBox === false) return null;
  const minX = Number(getField(bb, 'MinX', 'minX') ?? bb.Min?.X ?? bb.min?.x);
  const minY = Number(getField(bb, 'MinY', 'minY') ?? bb.Min?.Y ?? bb.min?.y);
  const minZ = Number(getField(bb, 'MinZ', 'minZ') ?? bb.Min?.Z ?? bb.min?.z);
  const maxX = Number(getField(bb, 'MaxX', 'maxX') ?? bb.Max?.X ?? bb.max?.x);
  const maxY = Number(getField(bb, 'MaxY', 'maxY') ?? bb.Max?.Y ?? bb.max?.y);
  const maxZ = Number(getField(bb, 'MaxZ', 'maxZ') ?? bb.Max?.Z ?? bb.max?.z);
  if (![minX, minY, maxX, maxY].every(Number.isFinite)) return null;
  const centerX = Number.isFinite(Number(getField(bb, 'CenterX', 'centerX')))
    ? Number(getField(bb, 'CenterX', 'centerX'))
    : (minX + maxX) / 2;
  const centerY = Number.isFinite(Number(getField(bb, 'CenterY', 'centerY')))
    ? Number(getField(bb, 'CenterY', 'centerY'))
    : (minY + maxY) / 2;
  const centerZ = Number.isFinite(Number(getField(bb, 'CenterZ', 'centerZ')))
    ? Number(getField(bb, 'CenterZ', 'centerZ'))
    : (Number.isFinite(minZ) && Number.isFinite(maxZ) ? (minZ + maxZ) / 2 : NaN);
  return {
    minX,
    minY,
    minZ: Number.isFinite(minZ) ? minZ : NaN,
    maxX,
    maxY,
    maxZ: Number.isFinite(maxZ) ? maxZ : NaN,
    centerX,
    centerY,
    centerZ,
    area: Math.max(0, maxX - minX) * Math.max(0, maxY - minY),
  };
}

function normalizePoint(pt) {
  if (!pt || typeof pt !== 'object') return null;
  const x = Number(getField(pt, 'X', 'x', 'LocX', 'CenterX'));
  const y = Number(getField(pt, 'Y', 'y', 'LocY', 'CenterY'));
  const z = Number(getField(pt, 'Z', 'z', 'LocZ', 'CenterZ'));
  if (!Number.isFinite(x) || !Number.isFinite(y)) return null;
  return { x, y, z: Number.isFinite(z) ? z : NaN };
}

function extractPolygonFromBoundary(boundary) {
  if (!Array.isArray(boundary) || boundary.length === 0) return null;
  const pts = [];
  for (const seg of boundary) {
    if (Array.isArray(seg)) {
      for (const s of seg) {
        const p = normalizePoint(s?.Start || s);
        if (p) pts.push(p);
      }
      continue;
    }
    const p = normalizePoint(seg?.Start || seg);
    if (p) pts.push(p);
  }
  return pts.length >= 3 ? pts : null;
}

function bboxFromPolygon(pts) {
  if (!pts || pts.length === 0) return null;
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  let minZ = Infinity;
  let maxZ = -Infinity;
  for (const p of pts) {
    if (p.x < minX) minX = p.x;
    if (p.y < minY) minY = p.y;
    if (p.x > maxX) maxX = p.x;
    if (p.y > maxY) maxY = p.y;
    if (Number.isFinite(p.z)) {
      if (p.z < minZ) minZ = p.z;
      if (p.z > maxZ) maxZ = p.z;
    }
  }
  if (!Number.isFinite(minX)) return null;
  return {
    minX,
    minY,
    minZ: Number.isFinite(minZ) ? minZ : NaN,
    maxX,
    maxY,
    maxZ: Number.isFinite(maxZ) ? maxZ : NaN,
    centerX: (minX + maxX) / 2,
    centerY: (minY + maxY) / 2,
    centerZ: (Number.isFinite(minZ) && Number.isFinite(maxZ)) ? (minZ + maxZ) / 2 : NaN,
    area: Math.max(0, maxX - minX) * Math.max(0, maxY - minY),
  };
}

function pointToSegDist(px, py, x1, y1, x2, y2) {
  const dx = x2 - x1;
  const dy = y2 - y1;
  const lenSq = dx * dx + dy * dy;
  if (lenSq < 1e-9) return Math.hypot(px - x1, py - y1);
  let t = ((px - x1) * dx + (py - y1) * dy) / lenSq;
  t = Math.max(0, Math.min(1, t));
  return Math.hypot(px - (x1 + t * dx), py - (y1 + t * dy));
}

function pointInPolygon(px, py, poly) {
  let inside = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const xi = poly[i].x;
    const yi = poly[i].y;
    const xj = poly[j].x;
    const yj = poly[j].y;
    const intersect = ((yi > py) !== (yj > py)) &&
      (px < ((xj - xi) * (py - yi)) / ((yj - yi) || 1e-12) + xi);
    if (intersect) inside = !inside;
  }
  return inside;
}

function pointNearPolygonEdge(px, py, poly, padMm) {
  for (let i = 0; i < poly.length; i++) {
    const a = poly[i];
    const b = poly[(i + 1) % poly.length];
    if (pointToSegDist(px, py, a.x, a.y, b.x, b.y) <= padMm) return true;
  }
  return false;
}

function distToBbox(px, py, bb) {
  const dx = px < bb.minX ? bb.minX - px : (px > bb.maxX ? px - bb.maxX : 0);
  const dy = py < bb.minY ? bb.minY - py : (py > bb.maxY ? py - bb.maxY : 0);
  return Math.hypot(dx, dy);
}

function distToBboxEdge(px, py, bb) {
  if (!bb) return Infinity;
  if (px < bb.minX || px > bb.maxX || py < bb.minY || py > bb.maxY) {
    return distToBbox(px, py, bb);
  }
  return Math.min(px - bb.minX, bb.maxX - px, py - bb.minY, bb.maxY - py);
}

function isVerticalGrid(g) {
  if (g.direction === '垂直' || String(g.direction).toLowerCase() === 'vertical') return true;
  if (g.direction === '水平' || String(g.direction).toLowerCase() === 'horizontal') return false;
  return Math.abs(g.endX - g.startX) < Math.abs(g.endY - g.startY);
}

function isHorizontalGrid(g) {
  if (g.direction === '水平' || String(g.direction).toLowerCase() === 'horizontal') return true;
  if (g.direction === '垂直' || String(g.direction).toLowerCase() === 'vertical') return false;
  return Math.abs(g.endX - g.startX) >= Math.abs(g.endY - g.startY);
}

function formatRoomLabel(room) {
  if (!room) return '';
  const rawName = String(room.name ?? '').trim();
  const num = String(room.number ?? '').trim();
  const isGeneric = !rawName || rawName === 'Room' || rawName === '房間' || rawName === '-';
  const displayName = isGeneric ? '未命名空間' : rawName;
  if (num) {
    return displayName.includes(num) ? displayName : `${displayName} (${num})`;
  }
  return displayName;
}

function formatElementDesc(rec) {
  if (!rec) return '';
  const cat = String(rec.category ?? '').trim();
  const fam = String(rec.family ?? '').trim();
  let typ = String(rec.type ?? '').trim();
  const mark = String(rec.mark ?? '').trim();
  const name = String(rec.name ?? '').trim();

  if (fam && typ.startsWith(`${fam}:`)) {
    typ = typ.slice(fam.length + 1).trim();
  }
  const parts = [];
  if (cat) parts.push(cat);
  if (mark) parts.push(`標記 ${mark}`);
  const label = typ || (name && name !== cat ? name : fam);
  if (label && label !== cat) {
    parts.push(label);
  }
  return parts.join(' ').trim();
}

/**
 * Create a spatial & human-readable location resolver from collected revit-mcp raw JSON files.
 * Gracefully degrades when optional spatial files are absent.
 */
export function createSpatialResolver(inputDir) {
  // 1. Levels
  const levelsRaw = readJsonSafe(path.join(inputDir, 'levels.json'));
  const levels = normalizeArray(levelsRaw, ['Levels', 'levels', 'Items'])
    .map((l) => ({
      id: String(getField(l, 'ElementId', 'Id', 'id') || ''),
      name: String(getField(l, 'Name', 'name') || '').trim(),
      elevation: Number(getField(l, 'Elevation', 'elevation')),
    }))
    .filter((l) => l.name && Number.isFinite(l.elevation));
  const levelNameById = new Map(levels.filter((l) => l.id).map((l) => [l.id, l.name]));

  const nonRefLevels = levels.filter((l) => {
    const n = l.name;
    if (/梁底|梁頂|TOP$/i.test(n)) return false;
    if (n.toUpperCase() === 'GL') return false;
    return true;
  });
  const floorLevelsSorted = [...(nonRefLevels.length > 0 ? nonRefLevels : levels)]
    .sort((a, b) => a.elevation - b.elevation);

  // 2. Grids
  const gridsRaw = readJsonSafe(path.join(inputDir, 'grids.json'));
  const grids = normalizeArray(gridsRaw, ['Grids', 'grids', 'Items'])
    .map((g) => {
      const startX = Number(getField(g, 'StartX', 'startX'));
      const startY = Number(getField(g, 'StartY', 'startY'));
      const endX = Number(getField(g, 'EndX', 'endX'));
      const endY = Number(getField(g, 'EndY', 'endY'));
      const name = String(getField(g, 'Name', 'name') || '').trim();
      if (!name || ![startX, startY, endX, endY].every(Number.isFinite)) return null;
      let theta = Math.atan2(endY - startY, endX - startX);
      while (theta < 0) theta += Math.PI;
      while (theta >= Math.PI) theta -= Math.PI;
      return {
        id: String(getField(g, 'ElementId', 'Id', 'id') || ''),
        name,
        direction: String(getField(g, 'Direction', 'direction') || ''),
        startX,
        startY,
        endX,
        endY,
        theta,
      };
    })
    .filter(Boolean);

  // 3. Rooms (merge across rooms.json, rooms_*.json, room_info*.json, reg_smoke_windows_*.json, reg_corridor_width.json)
  const roomsById = new Map();
  const roomFallbackByLevelKey = new Map();

  function upsertRoom(raw, fallbackLevel = '') {
    if (!raw || typeof raw !== 'object') return;
    const id = String(getField(raw, 'ElementId', 'RoomId', 'roomId', 'Id', 'id') || '').trim();
    const levelId = String(getField(raw, 'LevelId', 'levelId') || '').trim();
    const level = String(
      getField(raw, 'Level', 'level', 'LevelName', 'levelName') ||
      levelNameById.get(levelId) ||
      fallbackLevel ||
      ''
    ).trim();
    const name = String(getField(raw, 'Name', 'RoomName', 'roomName', 'name') || '').trim();
    const number = String(getField(raw, 'Number', 'RoomNumber', 'roomNumber', 'number') || '').trim();
    const areaVal = getField(raw, 'Area', 'RoomArea', 'area');
    const area = Number.isFinite(Number(areaVal)) ? Number(areaVal) : NaN;
    const polygon = extractPolygonFromBoundary(
      getField(raw, 'Boundary', 'boundary', 'BoundarySegments', 'Polygon', 'polygon')
    );
    let bbox = normalizeBbox(getField(raw, 'BoundingBox', 'boundingBox', 'BBox', 'bbox'));
    if (!bbox && polygon) bbox = bboxFromPolygon(polygon);
    const center = normalizePoint(
      getField(raw, 'Center', 'center', 'Centroid', 'centroid', 'CenterPoint', 'LocationPoint')
    ) || (bbox ? { x: bbox.centerX, y: bbox.centerY, z: bbox.centerZ } : null);

    const existing = id ? roomsById.get(id) : null;
    const merged = {
      id: id || existing?.id || '',
      level: level || existing?.level || '',
      name: name || existing?.name || '',
      number: number || existing?.number || '',
      area: Number.isFinite(area) ? area : (existing?.area ?? NaN),
      center: center || existing?.center || null,
      bbox: bbox || existing?.bbox || null,
      polygon: polygon || existing?.polygon || null,
    };
    if (merged.id) {
      roomsById.set(merged.id, merged);
    } else if (merged.level || merged.number || merged.name) {
      const lvlL = merged.level.toLowerCase();
      const numL = merged.number.toLowerCase();
      const nmL = merged.name.toLowerCase();
      const alreadyInById = [...roomsById.values()].some((r) =>
        r.level.toLowerCase() === lvlL &&
        (numL ? r.number.toLowerCase() === numL : r.name.toLowerCase() === nmL)
      );
      if (alreadyInById) return;
      const k = `${lvlL}|${numL}|${nmL}`;
      const prev = roomFallbackByLevelKey.get(k);
      roomFallbackByLevelKey.set(k, {
        ...prev,
        ...merged,
        center: merged.center || prev?.center || null,
        bbox: merged.bbox || prev?.bbox || null,
        polygon: merged.polygon || prev?.polygon || null,
      });
    }
  }

  function ingestRoomContainer(data, defaultLevel = '') {
    if (!data) return;
    if (Array.isArray(data)) {
      for (const item of data) upsertRoom(item, defaultLevel);
      return;
    }
    const wrapperLevel = String(getField(data, 'Level', 'LevelName', 'level', 'levelName') || defaultLevel || '').trim();
    if (data.Room && typeof data.Room === 'object') {
      upsertRoom(data.Room, wrapperLevel);
    }
    const arr = normalizeArray(data, ['Rooms', 'rooms', 'Elements', 'elements', 'Items', 'items', 'Results', 'Corridors']);
    for (const item of arr) {
      if (item?.Room && typeof item.Room === 'object') upsertRoom(item.Room, wrapperLevel);
      else upsertRoom(item, wrapperLevel);
    }
    if (arr.length === 0 && !data.Room && (getField(data, 'ElementId', 'RoomId', 'roomId') || getField(data, 'Center', 'BoundingBox', 'Boundary'))) {
      upsertRoom(data, wrapperLevel);
    }
  }

  ingestRoomContainer(readJsonSafe(path.join(inputDir, 'rooms.json')));
  for (const { data } of loadMatchingFiles(inputDir, 'rooms_')) ingestRoomContainer(data);
  for (const { data } of loadMatchingFiles(inputDir, 'room_info')) ingestRoomContainer(data);
  for (const { data } of loadMatchingFiles(inputDir, 'reg_smoke_windows_')) ingestRoomContainer(data);
  ingestRoomContainer(readJsonSafe(path.join(inputDir, 'reg_corridor_width.json')));

  const roomScheduleRaw = readJsonSafe(path.join(inputDir, 'room_schedule.json'));
  if (roomScheduleRaw && Array.isArray(roomScheduleRaw.Rows)) {
    const hdrs = roomScheduleRaw.Headers || roomScheduleRaw.Columns || [];
    const idxLevel = hdrs.findIndex((h) => String(h).includes('樓層') || /level/i.test(String(h)));
    const idxNum = hdrs.findIndex((h) => String(h).includes('編號') || /number/i.test(String(h)));
    const idxName = hdrs.findIndex((h) => String(h).includes('名稱') || /name/i.test(String(h)));
    for (const row of roomScheduleRaw.Rows) {
      if (!Array.isArray(row)) continue;
      const lvl = idxLevel >= 0 ? String(row[idxLevel] || '').trim() : '';
      const num = idxNum >= 0 ? String(row[idxNum] || '').trim() : '';
      const nm = idxName >= 0 ? String(row[idxName] || '').trim() : '';
      if (lvl || num || nm) {
        upsertRoom({ Level: lvl, Number: num, Name: nm });
      }
    }
  }

  const allRooms = [...roomsById.values(), ...roomFallbackByLevelKey.values()];

  // 4. Door & Window Coordinates
  const dwRaw = readJsonSafe(path.join(inputDir, 'door_window_coords.json'));
  const dwElements = normalizeArray(dwRaw, ['Elements', 'elements', 'Items', 'items']);
  const doorWindowById = new Map();
  for (const el of dwElements) {
    const id = String(getField(el, 'ElementId', 'Id', 'id') || '').trim();
    if (!id) continue;
    const bb = normalizeBbox(el.BoundingBox || el.boundingBox);
    const x = Number.isFinite(Number(el.LocX)) ? Number(el.LocX) : bb?.centerX;
    const y = Number.isFinite(Number(el.LocY)) ? Number(el.LocY) : bb?.centerY;
    const z = Number.isFinite(Number(el.LocZ)) ? Number(el.LocZ) : bb?.centerZ;
    const fx = Number(el.FacingX);
    const fy = Number(el.FacingY);
    doorWindowById.set(id, {
      id,
      category: String(el.Category || '').trim(),
      family: String(el.Family || '').trim(),
      type: String(el.Type || '').trim(),
      typeId: el.TypeId !== undefined ? String(el.TypeId) : '',
      mark: String(el.Mark || '').trim(),
      level: String(el.Level || '').trim(),
      source: String(el.Source || '').trim(),
      x: Number.isFinite(x) ? x : NaN,
      y: Number.isFinite(y) ? y : NaN,
      z: Number.isFinite(z) ? z : NaN,
      facing: (Number.isFinite(fx) && Number.isFinite(fy) && Math.hypot(fx, fy) > 1e-6)
        ? { x: fx, y: fy }
        : null,
      bbox: bb,
    });
  }

  // 5. Element locations (from get_element_info + get_element_geometry)
  const elementLocationsById = new Map();

  function ingestElementRecord(raw, keyId = '') {
    if (!raw || typeof raw !== 'object') return;
    const info = (raw.Info && typeof raw.Info === 'object') ? raw.Info : raw;
    const geom = (raw.Geometry && typeof raw.Geometry === 'object') ? raw.Geometry : raw;
    const id = String(
      getField(info, 'ElementId', 'Id', 'id') ||
      getField(geom, 'ElementId', 'Id', 'id') ||
      getField(raw, 'ElementId', 'Id', 'id') ||
      keyId ||
      ''
    ).trim();
    if (!id) return;

    const pMap = extractParamMap(info.Parameters || raw.Parameters);
    const level = cleanParamValue(getField(info, 'Level', 'level', 'BaseLevel', 'ReferenceLevel', 'SpaceLevel')) ||
      getParamFirst(
        pMap,
        '樓層', '參考樓層', '基準樓層', '底部樓層', '底層', '頂部樓層', '頂層',
        'Level', 'Reference Level', 'Base Level', 'Top Level'
      );
    const baseLevel = cleanParamValue(getField(info, 'BaseLevel')) || getParamFirst(pMap, '底部樓層', '基準樓層', '底層', 'Base Level');
    const topLevel = cleanParamValue(getField(info, 'TopLevel')) || getParamFirst(pMap, '頂部樓層', '頂層', 'Top Level');

    const fromRoom = getParamFirst(pMap, '從房間', 'From Room');
    const toRoom = getParamFirst(pMap, '到房間', 'To Room');
    let roomName = cleanParamValue(getField(info, 'RoomName', 'Room')) || getParamFirst(pMap, '房間', 'Room');
    if (!roomName) {
      if (fromRoom && toRoom && fromRoom !== toRoom) roomName = `${fromRoom} ↔ ${toRoom}`;
      else roomName = fromRoom || toRoom || '';
    }

    const familyAndType = getParamFirst(pMap, '族群與類型');
    const family = cleanParamValue(getField(info, 'Family', 'FamilyName')) || getParamFirst(pMap, '族群', 'Family');
    const type = cleanParamValue(getField(info, 'Type', 'TypeName')) || getParamFirst(pMap, '類型', 'Type') || familyAndType;
    const typeId = cleanParamValue(getField(info, 'TypeId')) || getParamFirst(pMap, '類型 ID', 'Type Id');
    const category = cleanParamValue(getField(info, 'Category', 'category')) || getParamFirst(pMap, '品類', 'Category');
    const mark = cleanParamValue(getField(info, 'Mark', 'mark')) || getParamFirst(pMap, '類型標記', '標記', '編號', 'Mark', 'Type Mark');
    const name = cleanParamValue(getField(info, 'Name', 'name')) || getParamFirst(pMap, '名稱', 'Name');

    const bb = normalizeBbox(getField(geom, 'BoundingBox', 'boundingBox') || getField(raw, 'BoundingBox', 'boundingBox'));
    const pt = normalizePoint(getField(geom, 'LocationPoint', 'Location', 'Center', 'WorstPoint', 'worstPointMm') ||
      getField(raw, 'LocationPoint', 'Location', 'Center', 'worstPointMm'));

    let x = pt ? pt.x : (bb ? bb.centerX : NaN);
    let y = pt ? pt.y : (bb ? bb.centerY : NaN);
    let z = (pt && Number.isFinite(pt.z)) ? pt.z : (bb ? bb.centerZ : NaN);

    if ((!Number.isFinite(x) || !Number.isFinite(y)) && Array.isArray(geom.Centerline?.Points) && geom.Centerline.Points.length > 0) {
      const cpts = geom.Centerline.Points.map(normalizePoint).filter(Boolean);
      if (cpts.length > 0) {
        x = cpts.reduce((a, p) => a + p.x, 0) / cpts.length;
        y = cpts.reduce((a, p) => a + p.y, 0) / cpts.length;
        const zPts = cpts.filter((p) => Number.isFinite(p.z));
        if (zPts.length > 0) z = zPts.reduce((a, p) => a + p.z, 0) / zPts.length;
      }
    }

    const prev = elementLocationsById.get(id);
    elementLocationsById.set(id, {
      id,
      category: category || prev?.category || '',
      family: family || prev?.family || '',
      type: type || prev?.type || '',
      typeId: typeId || prev?.typeId || '',
      mark: mark || prev?.mark || '',
      name: name || prev?.name || '',
      level: level || prev?.level || '',
      baseLevel: baseLevel || prev?.baseLevel || '',
      topLevel: topLevel || prev?.topLevel || '',
      roomName: roomName || prev?.roomName || '',
      x: Number.isFinite(x) ? x : (prev?.x ?? NaN),
      y: Number.isFinite(y) ? y : (prev?.y ?? NaN),
      z: Number.isFinite(z) ? z : (prev?.z ?? NaN),
      bbox: bb || prev?.bbox || null,
    });
  }

  function ingestElementLocationFile(data) {
    if (!data) return;
    if (Array.isArray(data)) {
      for (const item of data) ingestElementRecord(item);
      return;
    }
    const arr = normalizeArray(data, ['Elements', 'elements', 'Items', 'items']);
    if (arr.length > 0) {
      for (const item of arr) ingestElementRecord(item);
      return;
    }
    if (typeof data === 'object') {
      if (getField(data, 'ElementId', 'Id', 'id') || data.Info || data.Geometry || data.Parameters) {
        ingestElementRecord(data);
        return;
      }
      for (const [k, v] of Object.entries(data)) {
        if (v && typeof v === 'object') ingestElementRecord(v, k);
      }
    }
  }

  ingestElementLocationFile(readJsonSafe(path.join(inputDir, 'element_locations.json')));
  for (const { data } of loadMatchingFiles(inputDir, 'element_locations_')) {
    ingestElementLocationFile(data);
  }

  // 6. Sheets, Views, Viewports, Schedules lookups
  const sheetNameByNum = new Map();
  const sheetById = new Map();
  const sheetsRaw = readJsonSafe(path.join(inputDir, 'sheets.json'));
  for (const s of normalizeArray(sheetsRaw, ['Sheets', 'sheets'])) {
    const num = String(getField(s, 'SheetNumber', 'sheetNumber') || '').trim();
    const name = String(getField(s, 'SheetName', 'Name', 'sheetName') || '').trim();
    const sid = String(getField(s, 'ElementId', 'Id', 'id') || '').trim();
    if (num) sheetNameByNum.set(num, name);
    if (sid) sheetById.set(sid, { sheetNumber: num, sheetName: name });
  }

  const viewportsById = new Map();
  const viewsById = new Map();
  const schedulesById = new Map();

  const vpMapRaw = readJsonSafe(path.join(inputDir, 'viewport_map.json'));
  for (const vp of normalizeArray(vpMapRaw, ['Viewports', 'viewports'])) {
    const vpId = String(getField(vp, 'ViewportId', 'viewportId') || '').trim();
    const viewId = String(getField(vp, 'ViewId', 'viewId') || '').trim();
    const sheetId = String(getField(vp, 'SheetId', 'sheetId') || '').trim();
    const sheetNumber = String(getField(vp, 'SheetNumber', 'sheetNumber') || '').trim();
    const sheetName = String(getField(vp, 'SheetName', 'sheetName') || sheetNameByNum.get(sheetNumber) || '').trim();
    const viewName = String(getField(vp, 'ViewName', 'viewName', 'Name') || '').trim();
    const viewType = String(getField(vp, 'ViewType', 'viewType', 'Type') || '').trim();
    if (sheetNumber && sheetName && !sheetNameByNum.has(sheetNumber)) {
      sheetNameByNum.set(sheetNumber, sheetName);
    }
    if (sheetId && sheetNumber && !sheetById.has(sheetId)) {
      sheetById.set(sheetId, { sheetNumber, sheetName });
    }
    const info = { sheetNumber, sheetName, viewId, viewName, viewType };
    if (vpId) viewportsById.set(vpId, info);
    if (viewId && !viewsById.has(viewId)) viewsById.set(viewId, info);
  }

  for (const { data } of loadMatchingFiles(inputDir, 'drawing_issue_')) {
    for (const sh of data?.Sheets || []) {
      const snum = String(sh.SheetNumber || '').trim();
      const sname = String(sh.Name || sheetNameByNum.get(snum) || '').trim();
      const sid = String(sh.SheetId || '').trim();
      if (snum && sname && !sheetNameByNum.has(snum)) sheetNameByNum.set(snum, sname);
      if (sid && snum && !sheetById.has(sid)) sheetById.set(sid, { sheetNumber: snum, sheetName: sname });
      for (const v of sh.Views || []) {
        const vid = String(v.ViewId || '').trim();
        const vname = String(v.Name || v.TitleOnSheet || '').trim();
        if (vid && !viewsById.has(vid)) {
          viewsById.set(vid, { sheetNumber: snum, sheetName: sname, viewId: vid, viewName: vname, viewType: String(v.Type || '') });
        }
      }
      for (const sc of sh.Schedules || []) {
        const scId = String(sc.Id || sc.ScheduleId || '').trim();
        const scName = String(sc.Name || '').trim();
        if (scId) schedulesById.set(scId, { sheetNumber: snum, sheetName: sname, scheduleName: scName });
      }
    }
  }

  // Registered stairs geometry (populated by audit-engine when reading reg_stair_audit_*.json)
  const stairsById = new Map();

  function resolveLevelByZ(zMm) {
    if (!Number.isFinite(Number(zMm)) || floorLevelsSorted.length === 0) return '';
    const z = Number(zMm);
    let chosen = floorLevelsSorted[0];
    for (const l of floorLevelsSorted) {
      if (l.elevation <= z + 300) {
        chosen = l;
      } else {
        break;
      }
    }
    return chosen.name;
  }

  function resolveNearestGrid(x, y) {
    if (!Number.isFinite(Number(x)) || !Number.isFinite(Number(y)) || grids.length === 0) return '';
    const px = Number(x);
    const py = Number(y);
    const MAX_DIST = 30000;

    const withDist = grids.map((g) => ({
      grid: g,
      dist: pointToSegDist(px, py, g.startX, g.startY, g.endX, g.endY),
    })).filter((x) => x.dist <= MAX_DIST);

    if (withDist.length === 0) return '';
    withDist.sort((a, b) => a.dist - b.dist);

    const g1 = withDist[0];
    const minAngleRad = (25 * Math.PI) / 180;
    let g2 = null;
    for (let i = 1; i < withDist.length; i++) {
      const cand = withDist[i];
      let diff = Math.abs(g1.grid.theta - cand.grid.theta);
      if (diff > Math.PI / 2) diff = Math.PI - diff;
      if (diff >= minAngleRad) {
        g2 = cand;
        break;
      }
    }

    if (g1 && g2) {
      let first = g1.grid;
      let second = g2.grid;
      const g1Vert = isVerticalGrid(first);
      const g2Vert = isVerticalGrid(second);
      const g1Horz = isHorizontalGrid(first);
      const g2Horz = isHorizontalGrid(second);
      if (g2Vert && g1Horz) {
        first = g2.grid;
        second = g1.grid;
      } else if (!(g1Vert && g2Horz)) {
        if (first.name.localeCompare(second.name, 'en', { numeric: true }) > 0) {
          const tmp = first;
          first = second;
          second = tmp;
        }
      }
      const suffix = (g1.dist <= 500 && g2.dist <= 500) ? '交點' : '附近';
      return `軸網 ${first.name}-${second.name} ${suffix}`;
    }
    return `軸網 ${g1.grid.name} 附近`;
  }

  function resolveRoomAtPoint(x, y, z, levelName = '', facing = null) {
    if (!Number.isFinite(Number(x)) || !Number.isFinite(Number(y)) || allRooms.length === 0) return '';
    const px = Number(x);
    const py = Number(y);
    const lvl = String(levelName || '').trim() || (Number.isFinite(Number(z)) ? resolveLevelByZ(z) : '');

    let candidates = allRooms.filter((r) => r.bbox || r.polygon || r.center);
    if (lvl) {
      const lvlLow = lvl.toLowerCase();
      const onLevel = candidates.filter((r) => r.level && r.level.toLowerCase() === lvlLow);
      if (onLevel.length > 0) candidates = onLevel;
      else if (allRooms.some((r) => r.level)) candidates = [];
    }
    if (candidates.length === 0) return '';

    function findRoomsContaining(qx, qy, padMm = 200) {
      const hits = [];
      for (const r of candidates) {
        if (r.polygon) {
          const bbOk = !r.bbox || (
            qx >= r.bbox.minX - padMm && qx <= r.bbox.maxX + padMm &&
            qy >= r.bbox.minY - padMm && qy <= r.bbox.maxY + padMm
          );
          if (bbOk && (pointInPolygon(qx, qy, r.polygon) || (padMm > 0 && pointNearPolygonEdge(qx, qy, r.polygon, padMm)))) {
            hits.push(r);
          }
        } else if (r.bbox) {
          if (
            qx >= r.bbox.minX - padMm && qx <= r.bbox.maxX + padMm &&
            qy >= r.bbox.minY - padMm && qy <= r.bbox.maxY + padMm
          ) {
            hits.push(r);
          }
        }
      }
      hits.sort((a, b) => {
        const aa = a.bbox ? a.bbox.area : (Number.isFinite(a.area) ? a.area * 1e6 : Infinity);
        const ab = b.bbox ? b.bbox.area : (Number.isFinite(b.area) ? b.area * 1e6 : Infinity);
        return aa - ab;
      });
      return hits;
    }

    if (facing && Number.isFinite(Number(facing.x)) && Number.isFinite(Number(facing.y))) {
      const len = Math.hypot(Number(facing.x), Number(facing.y));
      if (len > 1e-6) {
        const fx = Number(facing.x) / len;
        const fy = Number(facing.y) / len;
        const hBack = findRoomsContaining(px - 600 * fx, py - 600 * fy, 150);
        const hFront = findRoomsContaining(px + 600 * fx, py + 600 * fy, 150);
        const r1 = hBack[0] || null;
        const r2 = hFront[0] || null;
        if (r1 && r2) {
          const l1 = formatRoomLabel(r1);
          const l2 = formatRoomLabel(r2);
          if ((r1.id && r2.id && r1.id !== r2.id) || l1 !== l2) {
            return `${l1} ↔ ${l2}`;
          }
          return l1;
        }
        if (r1 || r2) {
          return formatRoomLabel(r1 || r2);
        }
      }
    }

    const hits = findRoomsContaining(px, py, 200);
    if (hits.length === 1) {
      return formatRoomLabel(hits[0]);
    }
    if (hits.length >= 2) {
      const r1 = hits[0];
      const r2 = hits[1];
      const l1 = formatRoomLabel(r1);
      const l2 = formatRoomLabel(r2);
      const distinct = (r1.id && r2.id && r1.id !== r2.id) || l1 !== l2;
      if (distinct && r1.bbox && r2.bbox && distToBboxEdge(px, py, r1.bbox) <= 250 && distToBboxEdge(px, py, r2.bbox) <= 250) {
        return `${l1}／${l2} 交界`;
      }
      return l1;
    }

    // Nearest room within 3000 mm on same level
    let bestRoom = null;
    let bestDist = 3000;
    for (const r of candidates) {
      const d = r.bbox
        ? distToBbox(px, py, r.bbox)
        : (r.center ? Math.hypot(px - r.center.x, py - r.center.y) : Infinity);
      if (d <= bestDist) {
        bestDist = d;
        bestRoom = r;
      }
    }
    if (bestRoom) {
      return `${formatRoomLabel(bestRoom)} 附近`;
    }
    return '';
  }

  function resolvePointLocation({ x, y, z, level = '', roomName = '', facing = null } = {}) {
    const numX = Number(x);
    const numY = Number(y);
    const numZ = Number(z);
    const hasXY = Number.isFinite(numX) && Number.isFinite(numY);
    const hasZ = Number.isFinite(numZ);

    let resolvedLevel = String(level || '').trim();
    if (!resolvedLevel && hasZ) {
      resolvedLevel = resolveLevelByZ(numZ);
    }

    let resolvedRoom = String(roomName || '').trim();
    if (!resolvedRoom && hasXY) {
      resolvedRoom = resolveRoomAtPoint(numX, numY, numZ, resolvedLevel, facing);
    }

    const gridRef = hasXY ? resolveNearestGrid(numX, numY) : '';
    const location = [resolvedLevel, resolvedRoom, gridRef].filter(Boolean).join('｜');
    return {
      level: resolvedLevel,
      roomName: resolvedRoom,
      gridRef,
      location,
    };
  }

  function registerStairGeometry(stairId, geom) {
    const id = String(stairId || '').trim();
    if (!id || !geom) return;
    stairsById.set(id, geom);
  }

  function resolveElement(elementId) {
    const id = String(elementId ?? '').trim();
    const empty = {
      elementDesc: '',
      level: '',
      roomName: '',
      gridRef: '',
      location: '',
      sheetNumber: '',
      sheetName: '',
      viewName: '',
      resolved: false,
    };
    if (!id) return empty;

    const elInfo = elementLocationsById.get(id);
    const dwInfo = doorWindowById.get(id);
    if (elInfo || dwInfo) {
      const merged = {
        category: dwInfo?.category || elInfo?.category || '',
        family: dwInfo?.family || elInfo?.family || '',
        type: dwInfo?.type || elInfo?.type || '',
        mark: dwInfo?.mark || elInfo?.mark || '',
        name: elInfo?.name || '',
        level: dwInfo?.level || elInfo?.level || '',
        roomName: elInfo?.roomName || '',
        x: Number.isFinite(dwInfo?.x) ? dwInfo.x : (elInfo?.x ?? NaN),
        y: Number.isFinite(dwInfo?.y) ? dwInfo.y : (elInfo?.y ?? NaN),
        z: Number.isFinite(dwInfo?.z) ? dwInfo.z : (elInfo?.z ?? NaN),
        facing: dwInfo?.facing || null,
      };
      const ptLoc = resolvePointLocation({
        x: merged.x,
        y: merged.y,
        z: merged.z,
        level: merged.level,
        roomName: merged.roomName,
        facing: merged.facing,
      });
      const elementDesc = formatElementDesc(merged);
      const resolved = Boolean(ptLoc.location || elementDesc);
      return {
        ...empty,
        elementDesc,
        level: ptLoc.level,
        roomName: ptLoc.roomName,
        gridRef: ptLoc.gridRef,
        location: ptLoc.location || elementDesc,
        resolved,
      };
    }

    const room = roomsById.get(id);
    if (room) {
      const roomLabel = formatRoomLabel(room);
      const gridRef = room.center ? resolveNearestGrid(room.center.x, room.center.y) : '';
      const location = [room.level, roomLabel, gridRef].filter(Boolean).join('｜');
      return {
        ...empty,
        elementDesc: `房間 ${roomLabel}`,
        level: room.level || '',
        roomName: roomLabel,
        gridRef,
        location,
        resolved: Boolean(location),
      };
    }

    const stair = stairsById.get(id);
    if (stair) {
      const ptLoc = resolvePointLocation({
        x: stair.x,
        y: stair.y,
        z: stair.minZ,
        level: stair.level || '',
        roomName: stair.roomName || '',
      });
      return {
        ...empty,
        elementDesc: stair.name || '樓梯',
        level: stair.level || ptLoc.level,
        roomName: ptLoc.roomName,
        gridRef: ptLoc.gridRef,
        location: [stair.level || ptLoc.level, ptLoc.roomName, ptLoc.gridRef].filter(Boolean).join('｜'),
        resolved: true,
      };
    }

    const vp = viewportsById.get(id) || viewsById.get(id);
    if (vp) {
      const loc = [
        vp.sheetNumber ? `圖紙 ${vp.sheetNumber}${vp.sheetName ? ' ' + vp.sheetName : ''}` : '',
        vp.viewName ? `視圖「${vp.viewName}」` : '',
      ].filter(Boolean).join('｜');
      return {
        ...empty,
        elementDesc: vp.viewName || '視圖',
        sheetNumber: vp.sheetNumber,
        sheetName: vp.sheetName,
        viewName: vp.viewName,
        location: loc,
        resolved: Boolean(loc),
      };
    }

    const sch = schedulesById.get(id);
    if (sch) {
      const loc = [
        sch.sheetNumber ? `圖紙 ${sch.sheetNumber}${sch.sheetName ? ' ' + sch.sheetName : ''}` : '',
        sch.scheduleName ? `明細表「${sch.scheduleName}」` : '',
      ].filter(Boolean).join('｜');
      return {
        ...empty,
        elementDesc: sch.scheduleName || '明細表',
        sheetNumber: sch.sheetNumber,
        sheetName: sch.sheetName,
        viewName: sch.scheduleName,
        location: loc,
        resolved: Boolean(loc),
      };
    }

    const sh = sheetById.get(id);
    if (sh) {
      const loc = `圖紙 ${sh.sheetNumber}${sh.sheetName ? ' ' + sh.sheetName : ''}`.trim();
      return {
        ...empty,
        elementDesc: sh.sheetName || sh.sheetNumber,
        sheetNumber: sh.sheetNumber,
        sheetName: sh.sheetName,
        location: loc,
        resolved: Boolean(loc),
      };
    }

    return empty;
  }

  function resolveViewportOrScheduleName(id) {
    const key = String(id ?? '').trim();
    if (!key) return '';
    const vp = viewportsById.get(key);
    if (vp?.viewName) return vp.viewName;
    const sc = schedulesById.get(key);
    if (sc?.scheduleName) return sc.scheduleName;
    const vw = viewsById.get(key);
    if (vw?.viewName) return vw.viewName;
    const el = elementLocationsById.get(key);
    if (el?.name) return el.name;
    return '';
  }

  function resolveViewSheet(viewId) {
    const key = String(viewId ?? '').trim();
    if (!key) return null;
    return viewsById.get(key) || viewportsById.get(key) || null;
  }

  function resolveSheetName(sheetNumber) {
    const key = String(sheetNumber ?? '').trim();
    return key ? (sheetNameByNum.get(key) || '') : '';
  }

  function findDoorWindowInstancesByMark(mark, category = '') {
    const m = String(mark || '').trim();
    if (!m) return [];
    const catFilter = String(category || '').trim();
    const results = [];
    for (const dw of doorWindowById.values()) {
      if (catFilter && dw.category && !dw.category.includes(catFilter)) continue;
      if (dw.mark === m || dw.type.includes(m)) {
        results.push(dw);
      }
    }
    return results;
  }

  function findDoorWindowInstancesByTypeId(typeId) {
    const tid = String(typeId ?? '').trim();
    if (!tid) return [];
    const results = [];
    for (const dw of doorWindowById.values()) {
      if (dw.typeId && dw.typeId === tid) results.push(dw);
    }
    return results;
  }

  function findRoomByMeta(roomId, levelName = '', roomNumber = '', roomName = '') {
    const rid = String(roomId ?? '').trim();
    if (rid && roomsById.has(rid)) return roomsById.get(rid);
    const lvl = String(levelName || '').trim().toLowerCase();
    const num = String(roomNumber || '').trim().toLowerCase();
    const nm = String(roomName || '').trim().toLowerCase();
    for (const r of allRooms) {
      if (lvl && r.level.toLowerCase() !== lvl) continue;
      if (num && r.number.toLowerCase() === num) return r;
      if (nm && r.name.toLowerCase() === nm) return r;
    }
    return null;
  }

  function hasElement(elementId) {
    const id = String(elementId ?? '').trim();
    if (!id) return false;
    return elementLocationsById.has(id) ||
      doorWindowById.has(id) ||
      roomsById.has(id) ||
      stairsById.has(id) ||
      viewportsById.has(id) ||
      viewsById.has(id) ||
      schedulesById.has(id) ||
      sheetById.has(id);
  }

  function getStats() {
    return {
      levelsCount: levels.length,
      gridsCount: grids.length,
      roomsCount: allRooms.length,
      doorWindowCoordsCount: doorWindowById.size,
      elementLocationsCount: elementLocationsById.size,
    };
  }

  return {
    resolveLevelByZ,
    resolveNearestGrid,
    resolveRoomAtPoint,
    resolvePointLocation,
    resolveElement,
    resolveViewportOrScheduleName,
    resolveViewSheet,
    resolveSheetName,
    registerStairGeometry,
    findDoorWindowInstancesByMark,
    findDoorWindowInstancesByTypeId,
    findRoomByMeta,
    hasElement,
    getStats,
    formatRoomLabel,
  };
}
