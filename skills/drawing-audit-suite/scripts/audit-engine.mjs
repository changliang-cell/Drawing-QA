#!/usr/bin/env node
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { writeXlsx } from './xlsx-writer.mjs';
import { renderHtmlReport } from './html-reporter.mjs';
import { createSpatialResolver } from './spatial-resolver.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

const PROJECT_INFO_FIELD_LABELS = {
  ProjectName: '專案名稱',
  ClientName: '業主名稱',
  ProjectNumber: '專案編號',
  Address: '專案地址',
  ProjectStatus: '專案狀態',
  BuildingName: '建築物名稱',
  Author: '作者',
};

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
  const raw = fs.readFileSync(filePath, 'utf8').replace(/^\uFEFF/, '');
  return JSON.parse(raw);
}

function toRegex(patternStr) {
  if (!patternStr) return null;
  let flags = '';
  let src = patternStr;
  if (src.startsWith('(?i)')) {
    flags = 'i';
    src = src.slice(4);
  }
  return new RegExp(src, flags);
}

function extractSeries(sheetNumber) {
  const m = String(sheetNumber || '').match(/^([A-Za-z]+\d*)/);
  return m ? m[1] : 'OTHER';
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
    if (obj[n] !== undefined) return obj[n];
  }
  return undefined;
}

function loadMatchingFiles(dir, prefix, suffix = '.json') {
  if (!fs.existsSync(dir)) return [];
  return fs.readdirSync(dir)
    .filter((f) => f.startsWith(prefix) && f.endsWith(suffix))
    .sort()
    .map((f) => ({ file: f, data: readJsonSafe(path.join(dir, f)) }))
    .filter((x) => x.data !== null);
}

function cleanText(val) {
  if (val === null || val === undefined) return '';
  return String(val)
    .replace(/[\x00-\x08\x0B\x0C\x0E-\x1F\r]/g, ' ')
    .replace(/\n+/g, ' ')
    .replace(/\s{2,}/g, ' ')
    .trim();
}

function formatDoorWindowDetail(it) {
  const d = it?.Detail;
  if (d === null || d === undefined || d === '') return '';
  if (typeof d === 'string') {
    const cleaned = cleanText(d);
    return cleaned ? `圖例文字：${cleaned}` : '';
  }
  if (typeof d === 'object') {
    const fmtVal = (v) => {
      if (v === null || v === undefined || v === '') return '(空白)';
      if (Array.isArray(v)) return v.length ? v.map((x) => cleanText(x)).join('、') : '(空白)';
      return cleanText(v) || '(空白)';
    };
    const parts = [];
    if ('Legend' in d || 'Model' in d) {
      parts.push(`圖例表填寫：${fmtVal(d.Legend)} ｜ 模型實際：${fmtVal(d.Model)}`);
    }
    const ignoreKeys = new Set([
      'Legend', 'Model', 'NoteId', 'AnchorId', 'LegendIds', 'TypeIds',
      'InstanceIds', 'ElementId', 'MarkNoteId', 'ViewId',
    ]);
    for (const [k, v] of Object.entries(d)) {
      if (ignoreKeys.has(k) || v === null || v === undefined || v === '') continue;
      if (typeof v === 'object' && !Array.isArray(v)) continue;
      parts.push(`${k}：${fmtVal(v)}`);
    }
    return parts.join('；');
  }
  return cleanText(d);
}

function extractStairCentroidAndZ(st) {
  const pts = [];
  const collectSegs = (segs) => {
    if (!Array.isArray(segs)) return;
    for (const seg of segs) {
      for (const p of [seg?.Start, seg?.End, seg?.Mid]) {
        if (p && Number.isFinite(Number(p.X)) && Number.isFinite(Number(p.Y))) {
          pts.push({
            x: Number(p.X),
            y: Number(p.Y),
            z: Number.isFinite(Number(p.Z)) ? Number(p.Z) : NaN,
          });
        }
      }
    }
  };
  for (const run of st.Runs || []) {
    collectSegs(run.Path);
    collectSegs(run.Boundary);
  }
  for (const ldg of st.Landings || []) {
    collectSegs(ldg.Boundary);
  }
  if (pts.length === 0) return null;
  const x = pts.reduce((a, p) => a + p.x, 0) / pts.length;
  const y = pts.reduce((a, p) => a + p.y, 0) / pts.length;
  const zVals = pts.map((p) => p.z).filter(Number.isFinite);
  const minZ = zVals.length ? Math.min(...zVals) : NaN;
  const maxZ = zVals.length ? Math.max(...zVals) : NaN;
  return { x, y, minZ, maxZ };
}

function summarizeFloorDistribution(resolvedItems) {
  const counts = new Map();
  for (const r of resolvedItems) {
    if (!r.level) continue;
    counts.set(r.level, (counts.get(r.level) || 0) + 1);
  }
  if (counts.size === 0) return '';
  return [...counts.entries()]
    .map(([lvl, cnt]) => `${lvl} (${cnt}處)`)
    .join('、');
}

function buildAudit(inputDir, rules, opts = {}) {
  const sheetPattern = toRegex(opts.prefixOverride || rules.sheetPrefixPattern || '^AR\\d+');
  const deprecatedPattern = toRegex(rules.deprecatedSheetPattern);
  const defaultPlanSeries = rules.defaultPlanSeries || 'PLAN';
  const stairSeries = rules.stairSeries || 'STAIR';
  const columnLayoutSeries = rules.columnLayoutSeries || 'COL';
  const primaryIndexName = (Array.isArray(rules.indexScheduleNames) && rules.indexScheduleNames[0]) || '圖說索引表';
  const resolver = createSpatialResolver(inputDir);
  const issues = [];
  const moduleStatus = [];
  let seq = 1;

  function addIssue({
    severity,
    layer,
    ruleId,
    series,
    sheetNumber = '',
    sheetName = '',
    viewName = '',
    level = '',
    roomName = '',
    gridRef = '',
    location = '',
    elementDesc = '',
    viewId = '',
    elementId = '',
    summary,
    detail = '',
    recommendedAction = '',
  }) {
    let finalSheetNumber = String(sheetNumber || '');
    let finalSheetName = String(sheetName || '');
    let finalViewName = String(viewName || '');

    if (viewId) {
      const vInfo = resolver.resolveViewSheet(viewId);
      if (vInfo) {
        if (!finalSheetNumber && vInfo.sheetNumber) finalSheetNumber = vInfo.sheetNumber;
        if (!finalSheetName && vInfo.sheetName) finalSheetName = vInfo.sheetName;
        if (!finalViewName && vInfo.viewName) finalViewName = vInfo.viewName;
      }
    }
    if (finalSheetNumber && !finalSheetName) {
      finalSheetName = resolver.resolveSheetName(finalSheetNumber);
    }

    const spatialLoc = [level, roomName, gridRef].filter(Boolean).join('｜');
    let finalLocation = String(location || '').trim();
    if (!finalLocation) {
      if (spatialLoc) {
        finalLocation = spatialLoc;
      } else if (finalSheetNumber) {
        finalLocation = `圖紙 ${finalSheetNumber}${finalSheetName ? ' ' + finalSheetName : ''}${finalViewName ? `｜視圖「${finalViewName}」` : ''}`;
      } else if (finalViewName) {
        finalLocation = `視圖「${finalViewName}」`;
      } else {
        finalLocation = '全案模型';
      }
    }

    issues.push({
      id: `QA-${String(seq++).padStart(4, '0')}`,
      severity: String(severity || 'INFO').toUpperCase(),
      layer,
      ruleId,
      series: series || (finalSheetNumber ? extractSeries(finalSheetNumber) : 'MODEL'),
      sheetNumber: finalSheetNumber,
      sheetName: finalSheetName,
      viewName: finalViewName,
      level: String(level || ''),
      roomName: String(roomName || ''),
      gridRef: String(gridRef || ''),
      location: finalLocation,
      elementDesc: String(elementDesc || ''),
      viewId: viewId ? String(viewId) : '',
      elementId: elementId ? String(elementId) : '',
      summary: cleanText(summary),
      detail: cleanText(detail),
      recommendedAction: cleanText(recommendedAction),
    });
  }

  // Load core files
  const projectInfo = readJsonSafe(path.join(inputDir, 'project_info.json'));
  const linkedModels = readJsonSafe(path.join(inputDir, 'linked_models.json'));
  const modelWarnings = readJsonSafe(path.join(inputDir, 'model_warnings.json'));
  const sheetsRaw = readJsonSafe(path.join(inputDir, 'sheets.json'));
  const viewportMapRaw = readJsonSafe(path.join(inputDir, 'viewport_map.json'));
  const viewTemplatesRaw = readJsonSafe(path.join(inputDir, 'view_templates.json'));
  const indexSchedule = readJsonSafe(path.join(inputDir, 'index_schedule.json'));
  const titleblockAlign = readJsonSafe(path.join(inputDir, 'titleblock_alignment.json'));
  const doorAudit = readJsonSafe(path.join(inputDir, 'door_audit.json'));
  const windowAudit = readJsonSafe(path.join(inputDir, 'window_audit.json'));
  const roomSchedule = readJsonSafe(path.join(inputDir, 'room_schedule.json'));
  const finishSchedule = readJsonSafe(path.join(inputDir, 'finish_schedule.json'));

  const allSheets = normalizeArray(sheetsRaw, ['Sheets', 'sheets']);
  const targetSheets = allSheets.filter((s) => sheetPattern.test(String(getField(s, 'SheetNumber', 'sheetNumber') || '')));
  const targetSheetByNum = new Map();
  const targetSheetById = new Map();
  for (const s of targetSheets) {
    const num = String(getField(s, 'SheetNumber', 'sheetNumber') || '');
    const id = String(getField(s, 'ElementId', 'Id', 'id') || '');
    targetSheetByNum.set(num, s);
    if (id) targetSheetById.set(id, s);
  }

  const allViewports = normalizeArray(viewportMapRaw, ['Viewports', 'viewports']);
  const vpBySheetId = new Map();
  for (const vp of allViewports) {
    const sid = String(getField(vp, 'SheetId', 'sheetId') || '');
    if (!vpBySheetId.has(sid)) vpBySheetId.set(sid, []);
    vpBySheetId.get(sid).push(vp);
  }

  const documentTitle = getField(projectInfo, 'ProjectName') || 'Unknown_Project';
  const linksArr = normalizeArray(linkedModels, ['LinkedModels', 'linkedModels']);
  const linkedModelSummary = linksArr.length
    ? linksArr.map((l) => `${l.LinkTypeName || l.FileName} (${l.IsLoaded ? '已載入' : '未載入'})`).join('、')
    : '無連結模型';

  // ===========================================================================
  // LAYER 1: Model Health, ProjectInfo, Links, Warnings
  // ===========================================================================
  if (projectInfo) {
    moduleStatus.push({ module: 'ProjectInfo', status: 'RAN' });
    const placeholders = new Set((rules.projectInfoPlaceholders || []).map((x) => x.trim()));
    for (const field of rules.requiredProjectInfoFields || []) {
      const val = String(projectInfo[field] ?? '').trim();
      if (!val || placeholders.has(val)) {
        const fieldLabel = PROJECT_INFO_FIELD_LABELS[field] || field;
        addIssue({
          severity: 'BLOCKER',
          layer: 'L1_模型健康與法規',
          ruleId: 'L1-PROJ-INFO',
          series: 'MODEL',
          location: '全案專案資訊（所有圖紙圖框）',
          summary: `專案資訊欄位「${fieldLabel}」為空白或預設佔位文字`,
          detail: `目前值為「${val || '(空白)'}」，將導致所有圖框表頭印出錯誤專案資訊。`,
          recommendedAction: '於 Revit「管理 > 專案資訊」補齊正式專案資訊。',
        });
      }
    }
  } else {
    moduleStatus.push({ module: 'ProjectInfo', status: 'SKIPPED' });
  }

  if (linkedModels) {
    moduleStatus.push({ module: 'LinkedModels', status: 'RAN' });
    for (const lnk of linksArr) {
      const linkName = lnk.LinkTypeName || lnk.FileName || '連結模型';
      if (!lnk.IsLoaded) {
        addIssue({
          severity: 'BLOCKER',
          layer: 'L1_模型健康與法規',
          ruleId: 'L1-LINK-UNLOADED',
          series: 'MODEL',
          elementId: lnk.LinkInstanceId,
          location: `連結模型｜${linkName}`,
          summary: `連結模型未載入：${linkName}`,
          detail: `檔案路徑：${lnk.FilePath || '-'}`,
          recommendedAction: '於「管理連結」重新載入連結模型後再出圖。',
        });
      }
      if (lnk.Transform && lnk.Transform.IsIdentity === false) {
        const t = lnk.Transform;
        addIssue({
          severity: 'WARNING',
          layer: 'L1_模型健康與法規',
          ruleId: 'L1-LINK-ORIGIN',
          series: 'MODEL',
          elementId: lnk.LinkInstanceId,
          location: `連結模型｜${linkName}`,
          summary: `連結模型座標原點非零移位：${linkName}`,
          detail: `移位基準點 (${t.OriginX}, ${t.OriginY}, ${t.OriginZ})`,
          recommendedAction: '確認結構/MEP 連結模型對位是否符合原點/共用座標規範。',
        });
      }
    }
  } else {
    moduleStatus.push({ module: 'LinkedModels', status: 'SKIPPED' });
  }

  const normalizedWarnings = [];
  if (modelWarnings) {
    moduleStatus.push({ module: 'ModelWarnings', status: 'RAN' });
    const groups = normalizeArray(modelWarnings, ['groups', 'Groups']);
    const sevRules = rules.warningSeverityRules || {};
    for (const g of groups) {
      const msg = String(g.message || g.Message || '');
      const count = Number(g.count ?? g.Count ?? 0);
      const samples = g.sampleElementIds || g.SampleElementIds || [];
      let sev = 'INFO';
      if ((sevRules.BLOCKER || []).some((kw) => msg.includes(kw))) sev = 'BLOCKER';
      else if ((sevRules.WARNING || []).some((kw) => msg.includes(kw))) sev = 'WARNING';

      const resolvedSamples = samples.map((sid) => resolver.resolveElement(sid)).filter((r) => r.resolved && r.location);
      const uniqueLocLabels = [];
      const seenLoc = new Set();
      for (const r of resolvedSamples) {
        const label = r.elementDesc && !r.location.includes(r.elementDesc)
          ? `${r.location} [${r.elementDesc}]`
          : r.location;
        if (!seenLoc.has(label)) {
          seenLoc.add(label);
          uniqueLocLabels.push(label);
        }
      }

      normalizedWarnings.push({
        severity: sev,
        count,
        message: msg,
        sampleElementIds: samples,
        sampleLocations: uniqueLocLabels,
      });

      if (sev === 'BLOCKER' || sev === 'WARNING') {
        const firstResolved = resolvedSamples[0] || null;
        const primaryLoc = uniqueLocLabels.length > 0
          ? `${uniqueLocLabels[0]}${count > 1 ? `（等共 ${count} 處）` : ''}`
          : `全案模型（共 ${count} 處，尚未執行空間座標反查）`;
        const detailText = uniqueLocLabels.length > 0
          ? `${msg}。代表位置：${uniqueLocLabels.slice(0, 5).join('；')}`
          : `${msg}（共 ${count} 處；補採 element_locations.json 後即可顯示各處樓層／空間／軸網）`;

        addIssue({
          severity: sev,
          layer: 'L1_模型健康與法規',
          ruleId: 'L1-REVIT-WARN',
          series: 'MODEL',
          level: firstResolved?.level || '',
          roomName: firstResolved?.roomName || '',
          gridRef: firstResolved?.gridRef || '',
          location: primaryLoc,
          elementDesc: firstResolved?.elementDesc || '',
          elementId: samples.slice(0, 5).join(', '),
          summary: `Revit 模型警告 (${count} 處)：${msg.slice(0, 60)}`,
          detail: detailText,
          recommendedAction: '依代表位置於平面／剖面視圖檢視，清理重疊、未封閉或重複標記問題。',
        });
      }
    }
  } else {
    moduleStatus.push({ module: 'ModelWarnings', status: 'SKIPPED' });
  }

  // ===========================================================================
  // Regulatory & Building Technical Regulations Checks (L5)
  // ===========================================================================
  const regulatory = [];
  const buildingCodeChecks = [];
  const bcCfg = rules.buildingCodeConfig || {};
  const occupancyDisplayMap = {
    residential: '住宅・集合住宅 (H-2)',
    office_commercial: '辦公・旅館 (G-2/B-4)',
    assembly_mall: '商場・集會 (B-2/A-1)',
    school: '學校教室 (D-3)',
    hospital: '醫院病房 (F-1)',
    factory_warehouse: '工廠・倉儲 (C-1)',
  };
  const occupancyProfileLabel = occupancyDisplayMap[bcCfg.occupancyProfile] || bcCfg.occupancyProfile || '依規則檔預設';
  let regFailures = 0;

  function recordCodeCheck({
    article,
    category,
    title,
    status,
    checkedCount = 0,
    failCount = 0,
    threshold = '',
    summary = '',
    detail = '',
    sampleElementIds = [],
    sampleLocations = [],
  }) {
    const cleanIds = (sampleElementIds || []).map((x) => String(x || '').trim()).filter(Boolean).slice(0, 12);
    const locList = [];
    const seen = new Set();
    for (const loc of sampleLocations || []) {
      const s = cleanText(loc);
      if (s && !seen.has(s)) { seen.add(s); locList.push(s); }
    }
    for (const sid of cleanIds) {
      if (locList.length >= 8) break;
      const r = resolver.resolveElement(sid);
      if (r.resolved && r.location) {
        const lbl = r.elementDesc && !r.location.includes(r.elementDesc)
          ? `${r.location} [${r.elementDesc}]`
          : r.location;
        if (!seen.has(lbl)) { seen.add(lbl); locList.push(lbl); }
      }
    }

    buildingCodeChecks.push({
      article,
      category,
      title,
      status,
      checkedCount,
      failCount,
      threshold,
      summary,
      detail,
      sampleElementIds: cleanIds,
      sampleLocations: locList,
    });
    regulatory.push({
      title: `${article} ${title}`,
      status,
      summary,
      detail: detail ? `${detail}（基準：${threshold}）` : `基準：${threshold}`,
    });
  }

  const stairAuditFiles = loadMatchingFiles(inputDir, 'reg_stair_audit_');
  const stairHeadroomData = readJsonSafe(path.join(inputDir, 'reg_stair_headroom.json'));
  const stairLocMap = new Map();

  for (const { data } of stairAuditFiles) {
    const stairItems = normalizeArray(data, ['Reports', 'Stairs', 'stairs', 'Results', 'results', 'Items']);
    for (const st of stairItems) {
      const stairId = String(st.StairId || st.stairId || st.ElementId || '').trim();
      const geom = extractStairCentroidAndZ(st);
      const rawName = String(st.Name || st.StairName || '').trim();
      const mark = String(st.Mark || '').trim();
      const stairName = [rawName || '樓梯', mark ? `標記 ${mark}` : ''].filter(Boolean).join(' ');
      const elResolved = stairId ? resolver.resolveElement(stairId) : null;

      let baseLvl = cleanText(st.BaseLevel || '');
      let topLvl = cleanText(st.TopLevel || '');
      if (!baseLvl && geom && Number.isFinite(geom.minZ)) baseLvl = resolver.resolveLevelByZ(geom.minZ);
      if (!topLvl && geom && Number.isFinite(geom.maxZ)) topLvl = resolver.resolveLevelByZ(geom.maxZ);

      let levelRange = '';
      if (baseLvl && topLvl && baseLvl !== topLvl) levelRange = `${baseLvl}→${topLvl}`;
      else levelRange = baseLvl || topLvl || cleanText(st.Level || elResolved?.level || '');

      const queryLevel = baseLvl || levelRange.split('→')[0] || '';
      const ptLoc = geom
        ? resolver.resolvePointLocation({ x: geom.x, y: geom.y, z: geom.minZ, level: queryLevel })
        : { level: queryLevel, roomName: '', gridRef: '', location: '' };

      const roomName = elResolved?.roomName || ptLoc.roomName || '';
      const gridRef = elResolved?.gridRef || ptLoc.gridRef || '';
      const finalLevel = levelRange || ptLoc.level || '';
      const finalLoc = [finalLevel, roomName, gridRef].filter(Boolean).join('｜') || stairName;

      if (geom && stairId) {
        resolver.registerStairGeometry(stairId, {
          x: geom.x,
          y: geom.y,
          minZ: geom.minZ,
          maxZ: geom.maxZ,
          level: finalLevel,
          roomName,
          name: stairName,
        });
      }
      if (stairId) {
        stairLocMap.set(stairId, { stairName, level: finalLevel, roomName, gridRef, location: finalLoc });
      }
    }
  }

  if (stairAuditFiles.length > 0 || stairHeadroomData) {
    moduleStatus.push({ module: 'Regulatory_Stairs', status: 'RAN' });
    let stairProblems = 0;
    let headroomFails = 0;
    let stairsAudited = 0;
    const stairSampleIds = [];
    const stairSampleLocs = [];
    const maxRiserMm = (rules.regulatoryThresholds?.stairMaxRiserGeneralCm || 18) * 10;
    const minTreadMm = (rules.regulatoryThresholds?.stairMinTreadCm || 26) * 10;

    for (const { data } of stairAuditFiles) {
      const stairItems = normalizeArray(data, ['Reports', 'Stairs', 'stairs', 'Results', 'results', 'Items']);
      stairsAudited += stairItems.length;
      for (const st of stairItems) {
        const stairId = String(st.StairId || st.stairId || st.ElementId || '').trim();
        const sLoc = stairLocMap.get(stairId) || {
          stairName: String(st.Name || st.StairName || '樓梯').trim(),
          level: '',
          roomName: '',
          gridRef: '',
          location: '樓梯模型',
        };
        if (typeof st.RiserHeightMm === 'number' && st.RiserHeightMm > maxRiserMm) {
          stairProblems++;
          if (stairId) stairSampleIds.push(stairId);
          stairSampleLocs.push(`${sLoc.location} [${sLoc.stairName}]`);
          addIssue({
            severity: 'WARNING',
            layer: 'L5_建築技術規則檢討',
            ruleId: 'CODE-33-STAIR-RISER',
            series: stairSeries,
            level: sLoc.level,
            roomName: sLoc.roomName,
            gridRef: sLoc.gridRef,
            location: sLoc.location,
            elementDesc: sLoc.stairName,
            elementId: stairId,
            summary: `[§33] 樓梯級高超出 ${maxRiserMm / 10} cm（實測 ${(st.RiserHeightMm / 10).toFixed(1)} cm）：${sLoc.stairName}`,
            detail: `實測級高 ${st.RiserHeightMm.toFixed(1)} mm、級深 ${st.TreadDepthMm ?? '-'} mm、名目最小寬 ${st.NominalMinRunWidthMm ?? '-'} mm`,
            recommendedAction: '確認是否屬建築技術規則第33條特例或調整樓梯級數。',
          });
        }
        if (typeof st.TreadDepthMm === 'number' && st.TreadDepthMm > 0 && st.TreadDepthMm < minTreadMm) {
          stairProblems++;
          if (stairId) stairSampleIds.push(stairId);
          stairSampleLocs.push(`${sLoc.location} [${sLoc.stairName}]`);
          addIssue({
            severity: 'WARNING',
            layer: 'L5_建築技術規則檢討',
            ruleId: 'CODE-33-STAIR-TREAD',
            series: stairSeries,
            level: sLoc.level,
            roomName: sLoc.roomName,
            gridRef: sLoc.gridRef,
            location: sLoc.location,
            elementDesc: sLoc.stairName,
            elementId: stairId,
            summary: `[§33] 樓梯級深小於 ${minTreadMm / 10} cm（實測 ${(st.TreadDepthMm / 10).toFixed(1)} cm）：${sLoc.stairName}`,
            detail: `實測級深 ${st.TreadDepthMm} mm、名目最小寬 ${st.NominalMinRunWidthMm ?? '-'} mm`,
            recommendedAction: '核對樓梯級深是否符合第33條適用欄別。',
          });
        }
        const issuesList = st.Issues || st.issues || st.Findings || [];
        for (const si of issuesList) {
          stairProblems++;
          if (stairId) stairSampleIds.push(stairId);
          stairSampleLocs.push(`${sLoc.location} [${sLoc.stairName}]`);
          const txt = typeof si === 'string' ? si : (si.Message || si.message || si.Check || '');
          addIssue({
            severity: 'WARNING',
            layer: 'L5_建築技術規則檢討',
            ruleId: 'CODE-33-STAIR',
            series: stairSeries,
            level: sLoc.level,
            roomName: sLoc.roomName,
            gridRef: sLoc.gridRef,
            location: sLoc.location,
            elementDesc: sLoc.stairName,
            elementId: stairId,
            summary: `[§33/§36] 樓梯模型檢討異常（${sLoc.stairName}）`,
            detail: txt,
            recommendedAction: '檢視樓梯參數與梯段實測寬度／級高級深／扶手延伸。',
          });
        }
      }
    }

    const headroomArr = normalizeArray(stairHeadroomData, ['Results', 'results', 'Items']);
    for (const hr of headroomArr) {
      const violations = hr.Violations || hr.violations || hr.FailedPoints || [];
      const failNum = hr.Failures ?? hr.failures ?? violations.length;
      if (failNum > 0 || hr.Passed === false || hr.passed === false) {
        stairProblems++;
        headroomFails++;
        const stId = String(hr.StairId || hr.stairId || '').trim();
        if (stId) stairSampleIds.push(stId);
        let sLoc = stairLocMap.get(stId);
        if (!sLoc && stId) {
          const elRes = resolver.resolveElement(stId);
          sLoc = {
            stairName: elRes.elementDesc || '樓梯',
            level: elRes.level,
            roomName: elRes.roomName,
            gridRef: elRes.gridRef,
            location: elRes.location || '樓梯模型',
          };
        }
        if (!sLoc) {
          sLoc = { stairName: '樓梯', level: '', roomName: '', gridRef: '', location: '樓梯模型' };
        }
        stairSampleLocs.push(`${sLoc.location} [${sLoc.stairName}]`);
        const minCm = hr.MinHeadroomCm ?? hr.minHeadroomCm;
        const limitCm = rules.regulatoryThresholds?.stairMinHeadroomCm || 190;
        addIssue({
          severity: 'BLOCKER',
          layer: 'L5_建築技術規則檢討',
          ruleId: 'CODE-35-STAIR-HEADROOM',
          series: stairSeries,
          level: sLoc.level,
          roomName: sLoc.roomName,
          gridRef: sLoc.gridRef,
          location: sLoc.location,
          elementDesc: sLoc.stairName,
          elementId: stId,
          summary: `[§35] 樓梯淨高不足法規 ${limitCm} cm（${sLoc.stairName} 發現 ${failNum} 處）`,
          detail: hr.Message || (minCm !== undefined ? `實測最小淨高 ${minCm} cm` : `共 ${failNum} 處淨高檢討不符。`),
          recommendedAction: '調整樓梯上層梁底高程或梯段位置並重新檢查淨高。',
        });
      }
    }

    if (stairProblems > 0) regFailures++;
    const stairThreshold = `淨高 ≥ ${rules.regulatoryThresholds?.stairMinHeadroomCm || 190} cm、級高 ≤ ${maxRiserMm / 10} cm、級深 ≥ ${minTreadMm / 10} cm`;
    const stairSummary = stairProblems > 0
      ? `已查核 ${stairsAudited} 座樓梯，檢出 ${stairProblems} 項級高/級深/淨高異常`
      : `已查核 ${stairsAudited} 座樓梯，全數合格`;
    recordCodeCheck({
      article: '建技規 §33~§35',
      category: '垂直交通',
      title: '樓梯尺度與垂直淨高檢討',
      status: headroomFails > 0 ? 'BLOCKER' : (stairProblems > 0 ? 'WARNING' : 'PASS'),
      checkedCount: stairsAudited || headroomArr.length,
      failCount: stairProblems,
      threshold: stairThreshold,
      summary: stairSummary,
      detail: '依 audit_stair_model 與 check_stair_headroom 結果評估。',
      sampleElementIds: stairSampleIds,
      sampleLocations: stairSampleLocs,
    });
  }

  const roomHeightData = readJsonSafe(path.join(inputDir, 'reg_room_heights.json'));
  if (roomHeightData) {
    moduleStatus.push({ module: 'Regulatory_RoomHeights', status: 'RAN' });
    const rooms = normalizeArray(roomHeightData, ['Rooms', 'rooms', 'Items', 'Results']);
    const minGeneralCm = bcCfg.roomMinClearHeightCm || 210;
    const minClassCm = bcCfg.classroomMinClearHeightCm || 300;
    const classKws = bcCfg.classroomKeywords || ['教室', '幼兒園', 'Classroom'];
    const nonHabKws = bcCfg.nonHabitableRoomKeywords || [];
    const habRooms = rooms.filter((r) => {
      const n = String(r.Name || r.RoomName || '');
      return !nonHabKws.some((k) => n.includes(k));
    });
    const fails = [];
    for (const r of habRooms) {
      const rid = r.ElementId || r.RoomId || '';
      const n = cleanText(r.Name || r.RoomName || '');
      const num = cleanText(r.Number || r.RoomNumber || '');
      const lvl = cleanText(r.Level || r.LevelName || '');
      const hMm = Number(r.ClearHeightMm ?? r.HeightMm ?? r.UnboundedHeightMm ?? 0);
      const hCm = Number(r.ClearHeightCm ?? r.HeightCm ?? (hMm > 0 ? hMm / 10 : 0));
      const reqCm = classKws.some((k) => n.includes(k)) ? minClassCm : minGeneralCm;
      if (hCm > 1 && hCm < reqCm - 0.5) {
        const rObj = resolver.findRoomByMeta(rid, lvl, num, n);
        const roomLabel = rObj ? resolver.formatRoomLabel(rObj) : (n ? `${n}${num ? ` (${num})` : ''}` : '未命名空間');
        const elRes = rid ? resolver.resolveElement(rid) : null;
        const gridRef = elRes?.gridRef || (rObj?.center ? resolver.resolveNearestGrid(rObj.center.x, rObj.center.y) : '');
        const finalLvl = lvl || rObj?.level || elRes?.level || '';
        const loc = [finalLvl, roomLabel, gridRef].filter(Boolean).join('｜');

        fails.push({ id: rid, loc, hCm });
        addIssue({
          severity: hCm < 190 ? 'BLOCKER' : 'WARNING',
          layer: 'L5_建築技術規則檢討',
          ruleId: 'CODE-32-ROOM-HEIGHT',
          series: defaultPlanSeries,
          level: finalLvl,
          roomName: roomLabel,
          gridRef,
          location: loc,
          elementDesc: roomLabel,
          elementId: rid,
          summary: `[§32] 居室淨高不足 ${reqCm} cm（實測 ${hCm.toFixed(1)} cm）：${roomLabel}`,
          detail: `樓層：${finalLvl || '-'}；空間：${roomLabel}（實測 ${hCm.toFixed(1)} cm < 基準 ${reqCm} cm）`,
          recommendedAction: '確認天花板／梁底高程與 Room 上限設定。',
        });
      }
    }
    if (fails.length > 0) regFailures++;
    recordCodeCheck({
      article: '建技規 §32',
      category: '居室空間',
      title: '居室最小淨高檢討',
      status: fails.some((f) => f.hCm < 190) ? 'BLOCKER' : (fails.length > 0 ? 'WARNING' : 'PASS'),
      checkedCount: habRooms.length,
      failCount: fails.length,
      threshold: `一般居室 ≥ ${minGeneralCm} cm／教室 ≥ ${minClassCm} cm`,
      summary: fails.length > 0 ? `檢討 ${habRooms.length} 間居室，${fails.length} 間淨高不足` : `檢討 ${habRooms.length} 間居室，全數合格`,
      detail: '依居室淨高檢核居室天花與梁底高度。',
      sampleElementIds: fails.map((f) => f.id),
      sampleLocations: fails.map((f) => f.loc),
    });
  }

  const beamData = readJsonSafe(path.join(inputDir, 'reg_beam_clear_height.json'));
  if (beamData) {
    moduleStatus.push({ module: 'Regulatory_BeamClearHeight', status: 'RAN' });
    const rawItems = normalizeArray(beamData, ['items', 'FailedBeams', 'Failures', 'Violations', 'Results', 'Items']);
    const minReq = beamData.requiredClearHeightMm || rules.regulatoryThresholds?.beamMinClearHeightMm || 2100;
    const fails = rawItems.filter((b) => {
      const ch = b.clearHeightMm ?? b.ClearHeightMm;
      return b.Passed === false || b.passed === false || b.Status === 'FAIL' || b.status === 'FAIL' ||
        (typeof ch === 'number' && ch < minReq);
    });
    const failCount = beamData.failCount ?? beamData.FailedCount ?? beamData.failedCount ?? fails.length;
    const minClear = beamData.MinClearHeightMm ?? beamData.minClearHeightMm ?? (
      Array.isArray(beamData.perLevel) && beamData.perLevel.length
        ? Math.min(...beamData.perLevel.map((p) => p.minClearHeightMm ?? Infinity))
        : (fails.length ? Math.min(...fails.map((b) => b.clearHeightMm ?? b.ClearHeightMm ?? Infinity)) : '-')
    );
    const checkedLevels = Array.isArray(beamData.perLevel)
      ? beamData.perLevel.map((p) => `${p.level}(${p.beams}支/${p.fail}不合格)`).join('、')
      : '';
    const sampleArr = fails.slice(0, 8).map((b) => b.elementId || b.BeamId || b.ElementId).filter(Boolean);
    const sampleBeamLocs = [];

    if (failCount > 0) {
      regFailures++;
      const maxIndividual = 30;
      const emitList = fails.length > maxIndividual ? fails.slice(0, maxIndividual - 1) : fails;
      for (const b of emitList) {
        const bid = b.elementId || b.BeamId || b.ElementId || '';
        const clearMm = b.clearHeightMm ?? b.ClearHeightMm;
        const shortageMm = b.shortageMm ?? b.ShortageMm ?? (typeof clearMm === 'number' ? minReq - clearMm : '-');
        const beamType = cleanText(b.type || b.Type || '');
        const refLevel = cleanText(b.referenceLevel || b.ReferenceLevel || '');
        const spaceLevel = cleanText(b.spaceLevel || b.SpaceLevel || '');
        const wp = b.worstPointMm || b.WorstPointMm;

        let ptLoc = { level: spaceLevel || refLevel, roomName: '', gridRef: '', location: '' };
        if (wp && Number.isFinite(Number(wp.x ?? wp.X)) && Number.isFinite(Number(wp.y ?? wp.Y))) {
          ptLoc = resolver.resolvePointLocation({
            x: Number(wp.x ?? wp.X),
            y: Number(wp.y ?? wp.Y),
            z: Number(wp.z ?? wp.Z),
            level: spaceLevel,
          });
        } else if (bid) {
          const elRes = resolver.resolveElement(bid);
          if (elRes.resolved) {
            ptLoc = {
              level: spaceLevel || elRes.level || refLevel,
              roomName: elRes.roomName,
              gridRef: elRes.gridRef,
              location: elRes.location,
            };
          }
        }
        if (!ptLoc.location) {
          ptLoc.location = [ptLoc.level, ptLoc.roomName, ptLoc.gridRef].filter(Boolean).join('｜') || '模型梁構件';
        }
        sampleBeamLocs.push(`${ptLoc.location} (${clearMm ?? '-'}mm)`);

        const detailParts = [];
        if (beamType) detailParts.push(`構件：${beamType}`);
        if (refLevel) detailParts.push(`參考樓層：${refLevel}`);
        detailParts.push(`短少 ${shortageMm} mm`);

        addIssue({
          severity: 'WARNING',
          layer: 'L5_建築技術規則檢討',
          ruleId: 'CODE-62-BEAM-CLEAR',
          series: 'MODEL',
          level: ptLoc.level,
          roomName: ptLoc.roomName,
          gridRef: ptLoc.gridRef,
          location: ptLoc.location,
          elementDesc: beamType || '結構梁',
          elementId: bid,
          summary: `[§62/§32] 梁下淨高不足 ${minReq} mm（實測 ${clearMm ?? '-'} mm）`,
          detail: detailParts.join('；'),
          recommendedAction: '核對該處是否為結構下緣鄰接樓板/設備夾層或需調整梁深與高程。',
        });
      }

      if (fails.length > maxIndividual) {
        const restCount = fails.length - (maxIndividual - 1);
        addIssue({
          severity: 'WARNING',
          layer: 'L5_建築技術規則檢討',
          ruleId: 'CODE-62-BEAM-CLEAR',
          series: 'MODEL',
          location: checkedLevels ? `其餘樓層（${checkedLevels}）` : '模型其餘樓層',
          summary: `[§62/§32] 其餘 ${restCount} 支梁下淨高不足 ${minReq} mm`,
          detail: `${checkedLevels ? `分層統計：${checkedLevels}；` : ''}全區最小實測淨高：${minClear} mm`,
          recommendedAction: '請於檢核樓層平面逐處檢視梁深與淨高檢討。',
        });
      }
    }

    const checkedTotal = beamData.checkedElements ?? rawItems.length;
    recordCodeCheck({
      article: '建技規 §62·§32',
      category: '結構與空間淨高',
      title: '梁下淨高檢討',
      status: failCount > 0 ? 'WARNING' : 'PASS',
      checkedCount: checkedTotal,
      failCount,
      threshold: `≥ ${minReq} mm`,
      summary: failCount > 0 ? `檢查 ${checkedTotal} 支梁，${failCount} 支淨高不足` : `檢查 ${checkedTotal} 支梁，全數合格`,
      detail: `${checkedLevels ? `${checkedLevels}；` : ''}最小實測淨高：${minClear} mm`,
      sampleElementIds: sampleArr,
      sampleLocations: sampleBeamLocs,
    });
  }

  const corridorData = readJsonSafe(path.join(inputDir, 'reg_corridor_width.json'));
  if (corridorData) {
    moduleStatus.push({ module: 'Regulatory_CorridorWidth', status: 'RAN' });
    const reqMin = rules.regulatoryThresholds?.corridorMinWidthMm || bcCfg.corridorSingleSidedMinWidthMm || 1200;
    let corridors = normalizeArray(corridorData, ['Corridors', 'Rooms', 'Results', 'Items']);
    if (corridors.length === 0 && corridorData.Room && corridorData.Summary) {
      corridors = [{
        RoomId: corridorData.Room.ElementId,
        Level: corridorData.Room.Level || '',
        RoomNumber: corridorData.Room.Number || '',
        RoomName: corridorData.Room.Name || '',
        MinWidthMm: corridorData.Summary.MinWidth,
        Passed: corridorData.Summary.AllPass,
      }];
    }
    const failCorridors = corridors.filter((c) => c.Passed === false || c.passed === false || (typeof c.MinWidthMm === 'number' && c.MinWidthMm < reqMin));
    const corSampleLocs = [];
    if (failCorridors.length > 0) {
      regFailures++;
      for (const fc of failCorridors.slice(0, 20)) {
        const rid = fc.RoomId || fc.ElementId || '';
        const lvl = cleanText(fc.Level || fc.level || '');
        const rNum = cleanText(fc.RoomNumber || fc.Number || '');
        const rName = cleanText(fc.RoomName || fc.Name || '');
        const rObj = resolver.findRoomByMeta(rid, lvl, rNum, rName);
        const rLabel = rObj ? resolver.formatRoomLabel(rObj) : (rName ? `${rName}${rNum ? ` (${rNum})` : ''}` : '走道空間');
        const elRes = rid ? resolver.resolveElement(rid) : null;
        const gridRef = elRes?.gridRef || (rObj?.center ? resolver.resolveNearestGrid(rObj.center.x, rObj.center.y) : '');
        const finalLvl = lvl || rObj?.level || elRes?.level || '';
        const loc = [finalLvl, rLabel, gridRef].filter(Boolean).join('｜');
        corSampleLocs.push(loc);

        addIssue({
          severity: 'WARNING',
          layer: 'L5_建築技術規則檢討',
          ruleId: 'CODE-92-CORRIDOR-WIDTH',
          series: defaultPlanSeries,
          level: finalLvl,
          roomName: rLabel,
          gridRef,
          location: loc,
          elementDesc: rLabel,
          elementId: rid,
          summary: `[§92] 走廊淨寬不足 ${reqMin} mm：${rLabel}`,
          detail: `最小實測寬度：${fc.MinWidthMm ?? fc.minWidthMm ?? '-'} mm`,
          recommendedAction: '確認隔間牆淨距是否符合建技規走廊寬度要求。',
        });
      }
    }
    recordCodeCheck({
      article: '建技規 §92',
      category: '避難與動線',
      title: '走廊淨寬分析',
      status: failCorridors.length > 0 ? 'WARNING' : 'PASS',
      checkedCount: corridors.length,
      failCount: failCorridors.length,
      threshold: `≥ ${reqMin} mm`,
      summary: failCorridors.length > 0 ? `${failCorridors.length} 處走廊段寬度低於門檻` : `已分析 ${corridors.length} 個走道空間（最小 ${corridors[0]?.MinWidthMm ?? '-'} mm），全數合格`,
      detail: `依用途單側基準 ${reqMin} mm 檢討。`,
      sampleElementIds: failCorridors.map((fc) => fc.RoomId || fc.ElementId),
      sampleLocations: corSampleLocs,
    });
  }

  const smokeFiles = loadMatchingFiles(inputDir, 'reg_smoke_windows_');
  if (smokeFiles.length > 0) {
    moduleStatus.push({ module: 'Regulatory_SmokeWindows', status: 'RAN' });
    let smokeFailCount = 0;
    let totalRoomsChecked = 0;
    const smokeFailIds = [];
    const smokeSampleLocs = [];
    const levelSummaries = [];
    for (const { file, data } of smokeFiles) {
      const lvl = cleanText(data.LevelName || file);
      const rooms = normalizeArray(data, ['Rooms', 'rooms', 'Results', 'Items']);
      const checkedOnLvl = data.LevelSummary?.RoomsChecked ?? rooms.length;
      const failedOnLvl = data.LevelSummary?.RoomsFailed ?? 0;
      totalRoomsChecked += checkedOnLvl;
      if (data.LevelSummary) {
        levelSummaries.push(`${lvl}(檢討${checkedOnLvl}間/不足${failedOnLvl}間)`);
      }
      for (const r of rooms) {
        const sObj = r.Summary || {};
        const isFail = r.Passed === false || r.passed === false || r.Status === 'FAIL' || sObj.IsCompliant === false || sObj.Result === 'FAIL';
        if (isFail) {
          smokeFailCount++;
          const rid = r.RoomId || r.ElementId || '';
          if (rid) smokeFailIds.push(rid);
          const rNum = cleanText(r.RoomNumber || '');
          const rName = cleanText(r.RoomName || r.Name || '');
          const rObj = resolver.findRoomByMeta(rid, lvl, rNum, rName);
          const roomLabel = rObj ? resolver.formatRoomLabel(rObj) : (rName ? `${rName}${rNum ? ` (${rNum})` : ''}` : '未命名空間');
          const elRes = rid ? resolver.resolveElement(rid) : null;
          const gridRef = elRes?.gridRef || (rObj?.center ? resolver.resolveNearestGrid(rObj.center.x, rObj.center.y) : '');
          const loc = [lvl, roomLabel, gridRef].filter(Boolean).join('｜');
          if (smokeSampleLocs.length < 8) smokeSampleLocs.push(loc);

          const eff = sObj.TotalEffectiveArea ?? r.EffectiveAreaSqm ?? '-';
          const req = sObj.RequiredArea ?? r.RequiredAreaSqm ?? '-';
          addIssue({
            severity: 'WARNING',
            layer: 'L5_建築技術規則檢討',
            ruleId: 'CODE-101-SMOKE-WINDOW',
            series: defaultPlanSeries,
            level: lvl,
            roomName: roomLabel,
            gridRef,
            location: loc,
            elementDesc: roomLabel,
            elementId: rid,
            summary: `[§101/無窗居室] 無足夠自然排煙窗面積 (${lvl})：${roomLabel}`,
            detail: `有效面積 ${eff} m² / 2%需求 ${req} m²（房間面積 ${r.RoomArea ?? '-'} m²，若採機械排煙請忽略）`,
            recommendedAction: '核對該居室是否已配置機械排煙設備，或調整外窗可開啟高度至天花板下 80 cm 內。',
          });
        }
      }
    }
    if (smokeFailCount > 0) regFailures++;
    recordCodeCheck({
      article: '建技規 §100·§101',
      category: '防煙與排煙',
      title: '排煙窗有效面積檢討 (天花下80cm ≥ 2%)',
      status: smokeFailCount > 0 ? 'WARNING' : 'PASS',
      checkedCount: totalRoomsChecked,
      failCount: smokeFailCount,
      threshold: '天花下 80 cm 內可開有效面積 ≥ 2%',
      summary: smokeFailCount > 0 ? `已檢討 ${totalRoomsChecked} 間，${smokeFailCount} 間自然排煙面積不足（須核對機械排煙）` : `已檢討 ${totalRoomsChecked} 間，全數符合`,
      detail: levelSummaries.join('、') || `已掃描 ${smokeFiles.length} 個樓層`,
      sampleElementIds: smokeFailIds,
      sampleLocations: smokeSampleLocs,
    });
  }

  const daylightData = readJsonSafe(path.join(inputDir, 'reg_daylight.json'));
  if (daylightData) {
    moduleStatus.push({ module: 'Regulatory_Daylight', status: 'RAN' });
    const rooms = normalizeArray(daylightData, ['Rooms', 'rooms', 'Results', 'Items']);
    const genRatio = bcCfg.daylightGeneralRatio || 0.125;
    const classRatio = bcCfg.daylightClassroomRatio || 0.2;
    const cutoffCm = bcCfg.daylightSillCutoffCm ?? 75;
    const classKws = bcCfg.classroomKeywords || ['教室', '幼兒園', 'Classroom'];
    const fails = [];
    const failLocs = [];
    for (const r of rooms) {
      const rName = cleanText(r.RoomName || r.Name || '');
      const rNum = cleanText(r.RoomNumber || r.Number || '');
      const lvl = cleanText(r.Level || r.LevelName || '');
      const areaM2 = Number(r.AreaSqm ?? r.RoomArea ?? (typeof r.AreaSqft === 'number' ? r.AreaSqft * 0.09290304 : 0));
      if (areaM2 <= 0.1) continue;
      let effM2 = Number(r.EffectiveDaylightAreaSqm ?? NaN);
      if (Number.isNaN(effM2)) {
        effM2 = 0;
        for (const op of r.Openings || r.Windows || []) {
          if (op.IsExterior === false) continue;
          const wCm = Number(op.WidthCm ?? (typeof op.WidthMm === 'number' ? op.WidthMm / 10 : 0));
          const hCm = Number(op.HeightCm ?? (typeof op.HeightMm === 'number' ? op.HeightMm / 10 : 0));
          const sillCm = Number(op.SillCm ?? (typeof op.SillMm === 'number' ? op.SillMm / 10 : 0));
          const effH = Math.max(0, (sillCm + hCm) - Math.max(sillCm, cutoffCm));
          effM2 += (wCm * effH) / 10000;
        }
      }
      const reqRatio = classKws.some((k) => rName.includes(k)) ? classRatio : genRatio;
      const ratio = effM2 / areaM2;
      if (ratio < reqRatio - 0.002) {
        const rid = r.RoomId || r.ElementId || '';
        fails.push(rid);
        const rObj = resolver.findRoomByMeta(rid, lvl, rNum, rName);
        const roomLabel = rObj ? resolver.formatRoomLabel(rObj) : (rName ? `${rName}${rNum ? ` (${rNum})` : ''}` : '未命名空間');
        const elRes = rid ? resolver.resolveElement(rid) : null;
        const gridRef = elRes?.gridRef || (rObj?.center ? resolver.resolveNearestGrid(rObj.center.x, rObj.center.y) : '');
        const finalLvl = lvl || rObj?.level || elRes?.level || '';
        const loc = [finalLvl, roomLabel, gridRef].filter(Boolean).join('｜');
        failLocs.push(loc);

        addIssue({
          severity: 'WARNING',
          layer: 'L5_建築技術規則檢討',
          ruleId: 'CODE-41-DAYLIGHT',
          series: defaultPlanSeries,
          level: finalLvl,
          roomName: roomLabel,
          gridRef,
          location: loc,
          elementDesc: roomLabel,
          elementId: rid,
          summary: `[§41] 居室有效採光比例不足 ${(reqRatio * 100).toFixed(1)}%（實測 ${(ratio * 100).toFixed(1)}%）：${roomLabel}`,
          detail: `有效採光=${effM2.toFixed(2)} m²／居室面積=${areaM2.toFixed(2)} m²（依 §42 扣除 ${cutoffCm} cm 以下）`,
          recommendedAction: '確認外窗寬高與窗台高或人工採光適用性。',
        });
      }
    }
    if (fails.length > 0) regFailures++;
    recordCodeCheck({
      article: '建技規 §40~§42',
      category: '採光與通風',
      title: '居室自然採光有效面積',
      status: fails.length > 0 ? 'WARNING' : 'PASS',
      checkedCount: rooms.length,
      failCount: fails.length,
      threshold: `一般 ≥ ${(genRatio * 100).toFixed(1)}%／教室 ≥ ${(classRatio * 100).toFixed(1)}%（扣 ${cutoffCm}cm 以下）`,
      summary: fails.length > 0 ? `檢討 ${rooms.length} 間居室，${fails.length} 間採光不足` : `檢討 ${rooms.length} 間居室，全數合格`,
      detail: '依房間自然採光結果計算 §42 有效採光面積。',
      sampleElementIds: fails,
      sampleLocations: failLocs,
    });
  }

  const extOpeningData = readJsonSafe(path.join(inputDir, 'reg_exterior_openings.json'));
  if (extOpeningData) {
    moduleStatus.push({ module: 'Regulatory_ExteriorOpenings', status: 'RAN' });
    const items = normalizeArray(extOpeningData, ['Violations', 'Results', 'Details', 'details', 'Items']);
    const fails = items.filter((it) => it.Passed === false || it.passed === false || it.Status === 'FAIL' || it.status === 'FAIL' || it.checkResults?.article45?.status === 'FAIL' || it.checkResults?.article110?.status === 'FAIL');
    const failCount = extOpeningData.ViolationsCount ?? extOpeningData.summary?.violations ?? fails.length;
    const ids = fails.map((f) => f.OpeningId || f.openingId || f.ElementId).filter(Boolean);
    const extLocs = ids.map((id) => resolver.resolveElement(id)).filter((r) => r.resolved && r.location).map((r) => r.location);
    if (failCount > 0) {
      regFailures++;
      addIssue({
        severity: 'WARNING',
        layer: 'L5_建築技術規則檢討',
        ruleId: 'CODE-45-110-EXTERIOR',
        series: defaultPlanSeries,
        location: extLocs[0] ? `${extLocs[0]}${failCount > 1 ? `（等共 ${failCount} 處）` : ''}` : `外牆開口（共 ${failCount} 處）`,
        elementId: ids.slice(0, 5).join(', '),
        summary: `[§45·§110] 外牆開口鄰地距或防火間隔異常 (${failCount} 處)`,
        detail: `已檢查 ${extOpeningData.summary?.totalOpenings ?? items.length} 處外牆開口${extLocs.length ? `，代表位置：${extLocs.slice(0, 5).join('；')}` : ''}。`,
        recommendedAction: '核對境界線退縮距離、不透視玻璃磚或 1hr/0.5hr 防火門窗配置。',
      });
    }
    recordCodeCheck({
      article: '建技規 §45·§110',
      category: '外牆開口與防火',
      title: '外牆開口鄰地距與防火間隔',
      status: failCount > 0 ? 'WARNING' : 'PASS',
      checkedCount: extOpeningData.summary?.totalOpenings ?? items.length,
      failCount,
      threshold: '鄰界 ≥ 1.0m／防火 1.5m(1hr)·3.0m(0.5hr)',
      summary: failCount > 0 ? `${failCount} 處外牆開口需檢討退縮或防火時效` : '外牆開口退縮與防火間隔檢討合格',
      detail: '依外牆開口鄰地距與防火間隔唯讀檢討彙整。',
      sampleElementIds: ids,
      sampleLocations: extLocs,
    });
  }

  const floorOpenData = readJsonSafe(path.join(inputDir, 'reg_floor_openings.json'));
  if (floorOpenData) {
    moduleStatus.push({ module: 'Regulatory_FloorOpenings', status: 'RAN' });
    const floors = normalizeArray(floorOpenData, ['Levels', 'Floors', 'Results', 'Items']);
    const fails = floors.filter((f) => f.IsWindowlessFloor === true || f.Passed === false || f.Status === 'FAIL');
    const floorLocs = [];
    if (fails.length > 0) {
      regFailures++;
      for (const fl of fails) {
        const lvl = cleanText(fl.LevelName || fl.Level || '-');
        floorLocs.push(`${lvl}（全層開口不足 1/30）`);
        addIssue({
          severity: 'WARNING',
          layer: 'L5_建築技術規則檢討',
          ruleId: 'CODE-FIRE4-WINDOWLESS-FLOOR',
          series: defaultPlanSeries,
          level: lvl,
          location: `${lvl}（全層外牆開口）`,
          summary: `[消防§4+§28③] 判定為無開口樓層：${lvl}`,
          detail: `有效開口=${fl.EffectiveAreaSqm ?? '-'} m²／1/30門檻=${fl.RequiredAreaSqm ?? '-'} m²`,
          recommendedAction: '確認 ≥1000 m² 樓層之搶救有效開口或機械排煙設備設置。',
        });
      }
    }
    recordCodeCheck({
      article: '消防設置標準 §4·§28③',
      category: '防煙與排煙',
      title: '無開口樓層判定 (有效開口 ≥ 1/30)',
      status: fails.length > 0 ? 'WARNING' : 'PASS',
      checkedCount: floors.length,
      failCount: fails.length,
      threshold: '有效開口面積 ≥ 樓地板 1/30（≥1000m² 須設排煙）',
      summary: fails.length > 0 ? `${fails.length} 個樓層判定為無開口樓層` : `檢討 ${floors.length} 個樓層，開口面積皆達 1/30`,
      detail: '依樓層有效開口面積檢討。',
      sampleLocations: floorLocs,
    });
  }

  const sanitaryData = readJsonSafe(path.join(inputDir, 'reg_sanitary.json'));
  if (sanitaryData) {
    moduleStatus.push({ module: 'Regulatory_Sanitary', status: 'RAN' });
    const isCompliant = sanitaryData.IsCompliant ?? sanitaryData.Passed ?? (Number(sanitaryData.ShortageCount || 0) === 0);
    const failCount = isCompliant === false ? Math.max(1, Number(sanitaryData.ShortageCount || 1)) : 0;
    if (failCount > 0) {
      regFailures++;
      addIssue({
        severity: 'WARNING',
        layer: 'L5_建築技術規則檢討',
        ruleId: 'CODE-37-SANITARY',
        series: 'MODEL',
        location: '全案衛生設備配置',
        summary: `[§37] 衛生設備數量不足法規要求：${sanitaryData.Summary || '請核對大便器／小便器／洗面盆數量'}`,
        detail: cleanText(sanitaryData.Detail || ''),
        recommendedAction: '補齊衛生設備數量或確認適用建築用途分類。',
      });
    }
    recordCodeCheck({
      article: '建技規 §37',
      category: '衛生設備',
      title: '衛生設備設置數量檢討',
      status: failCount > 0 ? 'WARNING' : 'PASS',
      checkedCount: Number(sanitaryData.TotalFixtures ?? 1),
      failCount,
      threshold: '依用途人數基準配設 WC／小便器／洗面盆',
      summary: sanitaryData.Summary || (failCount > 0 ? '部分衛生設備數量不足' : '衛生設備數量符合試算基準'),
      detail: cleanText(sanitaryData.Detail || '依衛生設備設置基準檢討。'),
      sampleLocations: failCount > 0 ? ['全案衛生設備配置'] : [],
    });
  }

  const parkingData = readJsonSafe(path.join(inputDir, 'reg_parking.json'));
  if (parkingData) {
    moduleStatus.push({ module: 'Regulatory_Parking', status: 'RAN' });
    const items = normalizeArray(parkingData, ['Stalls', 'Spaces', 'Results', 'Items']);
    const fails = items.filter((p) => p.Passed === false || p.Status === 'FAIL');
    const failCount = parkingData.FailedCount ?? fails.length;
    const ids = fails.map((p) => p.ElementId || p.Id).filter(Boolean);
    const pkLocs = ids.map((id) => resolver.resolveElement(id)).filter((r) => r.resolved && r.location).map((r) => r.location);
    if (failCount > 0) {
      regFailures++;
      addIssue({
        severity: 'WARNING',
        layer: 'L5_建築技術規則檢討',
        ruleId: 'CODE-59-62-PARKING',
        series: defaultPlanSeries,
        location: pkLocs[0] ? `${pkLocs[0]}${failCount > 1 ? `（等共 ${failCount} 處）` : ''}` : `停車空間（共 ${failCount} 項）`,
        elementId: ids.slice(0, 5).join(', '),
        summary: `[§59~§62·§167-6] 停車空間尺寸／數量或淨高異常 (${failCount} 項)`,
        detail: `${parkingData.Summary || ''}${pkLocs.length ? `；代表位置：${pkLocs.slice(0, 5).join('；')}` : ''}`,
        recommendedAction: '核對車位尺寸(250×550/350×550cm)、無障礙比率與梁下淨高(≥210cm)。',
      });
    }
    recordCodeCheck({
      article: '建技規 §59~§62·§167-6',
      category: '停車空間',
      title: '停車位尺寸、法定數量與淨高',
      status: failCount > 0 ? 'WARNING' : 'PASS',
      checkedCount: parkingData.TotalCount ?? items.length,
      failCount,
      threshold: '一般 250×550／無障礙 350×550 cm／淨高 ≥ 210 cm',
      summary: parkingData.Summary || (failCount > 0 ? `${failCount} 處停車位異常` : '停車空間檢討全數合格'),
      detail: parkingData.Detail || '依停車空間檢討。',
      sampleElementIds: ids,
      sampleLocations: pkLocs,
    });
  }

  const slopeData = readJsonSafe(path.join(inputDir, 'reg_floor_slopes.json'));
  if (slopeData) {
    moduleStatus.push({ module: 'Regulatory_FloorSlopes', status: 'RAN' });
    const slabs = normalizeArray(slopeData, ['Slabs', 'Floors', 'Results', 'Items']);
    const fails = slabs.filter((s) => s.Passed === false || s.Status === 'FAIL');
    const ids = fails.map((s) => s.ElementId || s.FloorId).filter(Boolean);
    const slopeLocs = [];
    const slopeDescList = [];
    for (const s of fails) {
      const fid = s.ElementId || s.FloorId || '';
      const r = fid ? resolver.resolveElement(fid) : null;
      const loc = r?.resolved && r.location ? r.location : (cleanText(s.Level || '') || '樓板');
      slopeLocs.push(loc);
      slopeDescList.push(`${loc} (${s.MinSlopePct ?? '-'}%~${s.MaxSlopePct ?? '-'}%)`);
    }
    if (fails.length > 0) {
      regFailures++;
      addIssue({
        severity: 'WARNING',
        layer: 'L5_建築技術規則檢討',
        ruleId: 'CODE-167-SLOPE',
        series: defaultPlanSeries,
        location: slopeLocs[0] ? `${slopeLocs[0]}${fails.length > 1 ? `（等共 ${fails.length} 處）` : ''}` : '室外／坡道樓板',
        elementId: ids.slice(0, 5).join(', '),
        summary: `[§167·排水坡度] ${fails.length} 片室外／坡道樓板坡度超出檢核門檻`,
        detail: slopeDescList.slice(0, 4).join('、'),
        recommendedAction: '核對排水坡度或無障礙坡道 1/12 限制。',
      });
    }
    recordCodeCheck({
      article: '建技規 §167-1·排水',
      category: '無障礙與地坪',
      title: '樓板坡度／無障礙坡道分析',
      status: fails.length > 0 ? 'WARNING' : 'PASS',
      checkedCount: slabs.length,
      failCount: fails.length,
      threshold: '無障礙坡道 ≤ 1/12 (8.33%)',
      summary: fails.length > 0 ? `${fails.length} 片樓板坡度異常` : `已分析 ${slabs.length} 片樓板坡度，全數符合`,
      detail: '依樓板坡度分析輸出檢討。',
      sampleElementIds: ids,
      sampleLocations: slopeLocs,
    });
  }

  // ===========================================================================
  // LAYER 2: Schedules, Door/Window Legends & Tag Completeness
  // ===========================================================================
  const dwAuditRows = [];
  function processDoorWindowAudit(auditObj, kindLabel, kindKey) {
    if (!auditObj) return;
    const issueMap = rules.doorWindowAuditConfig?.issueSeverityMap || {};
    const blockers = new Set(issueMap.BLOCKER || []);
    const dwCfg = rules.doorWindowAuditConfig?.[kindKey] || {};
    for (const it of auditObj.Issues || []) {
      const chk = String(it.Check || '門窗表差異');
      const sev = blockers.has(chk) ? 'BLOCKER' : 'WARNING';
      const cell = it.Cell || {};
      const sheets = Array.isArray(cell.Sheets) ? cell.Sheets.filter((s) => sheetPattern.test(s)) : [];
      const sheetNum = sheets[0] || (Array.isArray(cell.Sheets) ? cell.Sheets[0] : '') || dwCfg.defaultSheetRange || (kindLabel === '門' ? '門表圖紙' : '窗表圖紙');
      const sheetName = resolver.resolveSheetName(sheetNum);
      const resolvedSeries = dwCfg.series || (sheets[0] ? extractSeries(sheets[0]) : 'DW');
      const mark = String(it.Mark || cell.Mark || '').trim();
      const elemId = it.InstanceIds?.[0] || it.UsedTypeIds?.[0] || it.TypeIds?.[0] || cell.MarkNoteId || cell.AnchorId || '';

      const instanceIds = Array.isArray(it.InstanceIds) ? it.InstanceIds : [];
      const typeIds = [...(it.UsedTypeIds || []), ...(it.TypeIds || [])];
      const resolvedInstances = [];
      for (const iid of instanceIds.slice(0, 500)) {
        const r = resolver.resolveElement(iid);
        if (r.resolved) resolvedInstances.push(r);
      }
      if (resolvedInstances.length === 0) {
        const seenInst = new Set();
        for (const tid of typeIds) {
          for (const dw of resolver.findDoorWindowInstancesByTypeId(tid)) {
            if (!seenInst.has(dw.id)) {
              seenInst.add(dw.id);
              const r = resolver.resolveElement(dw.id);
              if (r.resolved) resolvedInstances.push(r);
            }
          }
        }
        if (resolvedInstances.length === 0 && mark) {
          for (const dw of resolver.findDoorWindowInstancesByMark(mark, kindLabel)) {
            if (!seenInst.has(dw.id)) {
              seenInst.add(dw.id);
              const r = resolver.resolveElement(dw.id);
              if (r.resolved) resolvedInstances.push(r);
            }
          }
        }
      }

      const resolvedTypes = typeIds.map((tid) => resolver.resolveElement(tid)).filter((r) => r.elementDesc);
      const uniqueTypeDescs = [...new Set(resolvedTypes.map((r) => r.elementDesc))];
      const floorDist = summarizeFloorDistribution(resolvedInstances);
      const uniqueSampleLocs = [...new Set(resolvedInstances.map((r) => r.location).filter(Boolean))];
      const firstInst = resolvedInstances[0] || null;

      let locStr = '';
      if (cell.Name) {
        locStr = `圖紙 ${sheetNum}${sheetName ? ' ' + sheetName : ''}｜${cell.Name}${mark ? `（編號 ${mark}）` : ''}`;
      } else if (uniqueSampleLocs.length > 0) {
        const total = instanceIds.length || resolvedInstances.length;
        locStr = `${uniqueSampleLocs[0]}${total > 1 ? `（等共 ${total} 處）` : ''}`;
      } else if (floorDist) {
        locStr = floorDist;
      } else if (instanceIds.length > 0) {
        locStr = `模型共 ${instanceIds.length} 處（尚未載入空間座標）`;
      } else {
        locStr = `圖紙 ${sheetNum}${sheetName ? ' ' + sheetName : ''}${mark ? `｜編號 ${mark}` : ''}`;
      }

      const detailParts = [];
      if (it.ModelCount) detailParts.push(`模型數量：${it.ModelCount}`);
      else if (instanceIds.length > 0) detailParts.push(`受影響數量：${instanceIds.length} 處`);
      const formattedDetail = formatDoorWindowDetail(it);
      if (formattedDetail) detailParts.push(formattedDetail);
      if (uniqueTypeDescs.length > 0) detailParts.push(`涉及類型：${uniqueTypeDescs.slice(0, 3).join('、')}`);
      if (floorDist) detailParts.push(`樓層分布：${floorDist}`);
      if (uniqueSampleLocs.length > 0) detailParts.push(`代表位置：${uniqueSampleLocs.slice(0, 4).join('；')}`);

      const cleanDetail = detailParts.join('；');
      const summary = `[${kindLabel}表] ${chk}${mark ? `（${mark}）` : ''}`;

      addIssue({
        severity: sev,
        layer: 'L2_圖表與元件對帳',
        ruleId: `L2-DW-${kindLabel}`,
        series: resolvedSeries,
        sheetNumber: sheetNum,
        sheetName,
        viewName: cell.Name || '',
        level: firstInst?.level || '',
        roomName: firstInst?.roomName || '',
        gridRef: firstInst?.gridRef || '',
        location: locStr,
        elementDesc: `${kindLabel}${mark ? ' ' + mark : ''}`,
        viewId: cell.ViewId || '',
        elementId: elemId,
        summary,
        detail: cleanDetail,
        recommendedAction: '依門窗表標準核對模型類型標記、Legend 圖例立面與 6 列屬性欄文字。',
      });
      dwAuditRows.push([sev, kindLabel, chk, mark, sheetNum, cell.Name || '', locStr, cleanDetail]);
    }
  }
  if (doorAudit) { moduleStatus.push({ module: 'DoorAudit', status: 'RAN' }); processDoorWindowAudit(doorAudit, '門', 'door'); }
  else { moduleStatus.push({ module: 'DoorAudit', status: 'SKIPPED' }); }
  if (windowAudit) { moduleStatus.push({ module: 'WindowAudit', status: 'RAN' }); processDoorWindowAudit(windowAudit, '窗', 'window'); }
  else { moduleStatus.push({ module: 'WindowAudit', status: 'SKIPPED' }); }

  // Check Door/Window tag anomalies (blank or '?'), grouped by view
  for (const tagFile of ['tags_doors.json', 'tags_windows.json']) {
    const tData = readJsonSafe(path.join(inputDir, tagFile));
    if (!tData) continue;
    moduleStatus.push({ module: tagFile, status: 'RAN' });
    const kindName = tagFile.includes('door') ? '門標籤' : '窗標籤';
    const tags = normalizeArray(tData, ['Tags', 'tags', 'Items']);
    const badTags = tags.filter((t) => {
      const txt = String(t.TagText ?? t.tagText ?? '').trim();
      return !txt || txt === '?';
    });
    if (badTags.length > 0) {
      const byView = new Map();
      for (const t of badTags) {
        const vid = String(t.ViewId || t.ViewName || 'unknown');
        if (!byView.has(vid)) byView.set(vid, []);
        byView.get(vid).push(t);
      }
      const viewGroups = [...byView.values()];
      for (const grp of viewGroups.slice(0, 15)) {
        const first = grp[0];
        const vid = first.ViewId || '';
        const vInfo = vid ? resolver.resolveViewSheet(vid) : null;
        const vName = cleanText(first.ViewName || vInfo?.viewName || '未知視圖');
        const sNum = vInfo?.sheetNumber || '';
        const sName = vInfo?.sheetName || '';

        const tagLocs = [];
        let firstPtLoc = null;
        for (const t of grp) {
          const pos = t.TagHeadPosition || t.Position;
          let ptLoc = null;
          if (pos && Number.isFinite(Number(pos.X ?? pos.x)) && Number.isFinite(Number(pos.Y ?? pos.y))) {
            ptLoc = resolver.resolvePointLocation({
              x: Number(pos.X ?? pos.x),
              y: Number(pos.Y ?? pos.y),
              z: Number(pos.Z ?? pos.z),
            });
          } else {
            const taggedId = t.TaggedElements?.[0]?.ElementId || t.TaggedElementId;
            if (taggedId) {
              const r = resolver.resolveElement(taggedId);
              if (r.resolved) ptLoc = r;
            }
          }
          if (ptLoc && ptLoc.location) {
            if (!firstPtLoc) firstPtLoc = ptLoc;
            if (!tagLocs.includes(ptLoc.location)) tagLocs.push(ptLoc.location);
          }
        }

        const sheetPart = sNum ? `圖紙 ${sNum}${sName ? ' ' + sName : ''}｜` : '';
        const loc = `${sheetPart}視圖「${vName}」${tagLocs[0] ? `｜${tagLocs[0]}` : ''}`;
        const detail = `視圖「${vName}」共 ${grp.length} 處${tagLocs.length ? `，代表位置：${tagLocs.slice(0, 5).join('；')}` : ''}`;

        addIssue({
          severity: 'BLOCKER',
          layer: 'L2_圖表與元件對帳',
          ruleId: 'L2-TAG-BLANK',
          series: sNum ? extractSeries(sNum) : defaultPlanSeries,
          sheetNumber: sNum,
          sheetName: sName,
          viewName: vName,
          level: firstPtLoc?.level || '',
          roomName: firstPtLoc?.roomName || '',
          gridRef: firstPtLoc?.gridRef || '',
          location: loc,
          viewId: vid,
          elementId: grp.slice(0, 5).map((x) => x.ElementId || x.TagId).filter(Boolean).join(', '),
          summary: `發現 ${grp.length} 個${kindName}顯示空白或「?」（${vName}）`,
          detail,
          recommendedAction: '補齊門窗類型標記或標記參數，使圖面標籤正確顯示。',
        });
      }
    }
  }

  // Room & Finish schedules sanity check
  for (const [label, sch] of [['房間明細表', roomSchedule], ['粉刷材料表', finishSchedule]]) {
    if (!sch) continue;
    moduleStatus.push({ module: `Schedule_${label}`, status: 'RAN' });
    const hdrs = sch.Headers || sch.Columns || [];
    const idxLevel = hdrs.findIndex((h) => String(h).includes('樓層') || /level/i.test(String(h)));
    const idxNum = hdrs.findIndex((h) => String(h).includes('編號') || /number/i.test(String(h)));
    const idxName = hdrs.findIndex((h) => String(h).includes('名稱') || /name/i.test(String(h)));

    const rows = sch.Rows || [];
    const badEntries = [];
    for (const r of rows) {
      if (!Array.isArray(r)) continue;
      const line = r.join(' ');
      const match = line.match(/未閉合|冗餘的房間|冗餘|未放置/);
      if (match) {
        const lvl = idxLevel >= 0 ? cleanText(r[idxLevel]) : cleanText(r[0]);
        const num = idxNum >= 0 ? cleanText(r[idxNum]) : cleanText(r[1]);
        const nm = idxName >= 0 ? cleanText(r[idxName]) : cleanText(r[2]);
        const statusTxt = match[0];
        const roomTxt = `${nm || '未命名空間'}${num ? ` (${num})` : ''}`;
        const entry = [lvl, `${roomTxt}（${statusTxt}）`].filter(Boolean).join('｜');
        badEntries.push({ level: lvl, roomName: roomTxt, entry });
      }
    }
    if (badEntries.length > 0) {
      const sNum = rules.scheduleSheetDefaults?.[label] || '';
      const sName = resolver.resolveSheetName(sNum);
      const uniqueLevels = [...new Set(badEntries.map((e) => e.level).filter(Boolean))];
      addIssue({
        severity: 'BLOCKER',
        layer: 'L2_圖表與元件對帳',
        ruleId: 'L2-SCH-UNCLOSED',
        series: rules.scheduleSeriesDefaults?.[label] || 'SCHEDULE',
        sheetNumber: sNum,
        sheetName: sName,
        viewName: label,
        level: uniqueLevels.length === 1 ? uniqueLevels[0] : (uniqueLevels[0] || ''),
        roomName: badEntries[0]?.roomName || '',
        location: badEntries.slice(0, 3).map((e) => e.entry).join('；'),
        summary: `${label} 含有 ${badEntries.length} 筆「未閉合 / 冗餘 / 未放置」異常列`,
        detail: `異常項目：${badEntries.slice(0, 10).map((e) => e.entry).join('；')}${badEntries.length > 10 ? `（等共 ${badEntries.length} 筆）` : ''}`,
        recommendedAction: '檢視房間明細表篩選「未放置/未閉合/冗餘」並刪除或修正房間邊界。',
      });
    }
  }

  // ===========================================================================
  // LAYER 3: View Templates, Scales, Tag=0 Rules & Dirty Templates
  // ===========================================================================
  if (viewTemplatesRaw) {
    moduleStatus.push({ module: 'ViewTemplates', status: 'RAN' });
    const vts = normalizeArray(viewTemplatesRaw, ['ViewTemplates', 'Templates', 'templates']);
    const dirtyPats = (rules.dirtyViewTemplatePatterns || []).map(toRegex).filter(Boolean);
    const dirtyFound = vts.filter((vt) => dirtyPats.some((p) => p.test(String(vt.Name || ''))));
    if (dirtyFound.length > 0) {
      addIssue({
        severity: 'INFO',
        layer: 'L3_視圖與樣板標準',
        ruleId: 'L3-DIRTY-VT',
        series: 'MODEL',
        location: '專案視圖樣板管理',
        elementId: dirtyFound.map((x) => x.ElementId).join(', '),
        summary: `專案存在 ${dirtyFound.length} 個疑似測試/錯字視圖樣板`,
        detail: `疑似測試樣板：${dirtyFound.map((x) => x.Name).join('、')}`,
        recommendedAction: '確認未誤套用於正式出圖視圖，並於模型清理期整併移除。',
      });
    }
  }

  const tplCheckDir = path.join(inputDir, 'template_checks');
  const tplCheckFiles = loadMatchingFiles(tplCheckDir, '');
  const seriesRuleEntries = Object.entries(rules.seriesRules || {}).map(([name, cfg]) => ({
    ruleName: name,
    ...cfg,
    regex: toRegex(cfg.sheetPattern),
  }));
  if (tplCheckFiles.length > 0) {
    moduleStatus.push({ module: 'TemplateDryRunChecks', status: 'RAN' });
    const viewIdToSheet = new Map();
    for (const s of targetSheets) {
      const sid = String(getField(s, 'ElementId', 'Id') || '');
      const snum = String(getField(s, 'SheetNumber') || '');
      for (const vp of vpBySheetId.get(sid) || []) {
        viewIdToSheet.set(String(vp.ViewId), snum);
      }
    }
    for (const { file, data } of tplCheckFiles) {
      const expectedTpl = data.TemplateName || file;
      for (const mod of data.Modified || []) {
        const snum = viewIdToSheet.get(String(mod.ViewId)) || '';
        const matchingRule = seriesRuleEntries.find((sr) => (!sr.regex || (snum && sr.regex.test(snum))) && (!sr.viewType || sr.viewType === mod.ViewType));
        if (matchingRule && Array.isArray(matchingRule.expectedTemplates) && matchingRule.expectedTemplates.includes(mod.PreviousTemplate)) {
          continue;
        }
        const sname = resolver.resolveSheetName(snum);
        addIssue({
          severity: 'BLOCKER',
          layer: 'L3_視圖與樣板標準',
          ruleId: 'L3-TEMPLATE-MISMATCH',
          series: snum ? extractSeries(snum) : 'MODEL',
          sheetNumber: snum,
          sheetName: sname,
          viewName: mod.ViewName || '',
          viewId: mod.ViewId,
          summary: `視圖未套用指定樣板「${expectedTpl}」：${mod.ViewName}`,
          detail: `目前樣板為「${mod.PreviousTemplate || '無'}」（${mod.ViewType}）`,
          recommendedAction: `使用 batch_apply_view_template 套用「${expectedTpl}」。`,
        });
      }
    }
  }

  const colTagsData = readJsonSafe(path.join(inputDir, 'tags_column_layout.json'));
  if (colTagsData) {
    moduleStatus.push({ module: 'ColumnLayoutTags', status: 'RAN' });
    const items = Array.isArray(colTagsData) ? colTagsData : [colTagsData];
    for (const item of items) {
      const tags = normalizeArray(item, ['Tags', 'tags', 'Items']);
      const colTags = tags.filter((t) => !t.Category || String(t.Category).includes('柱'));
      if (colTags.length > 0) {
        const vid = colTags[0].ViewId || item.ViewId || '';
        const vInfo = vid ? resolver.resolveViewSheet(vid) : null;
        const vName = item.ViewName || colTags[0].ViewName || vInfo?.viewName || '-';
        const sNum = vInfo?.sheetNumber || '';
        const sName = vInfo?.sheetName || '';
        const tagLocs = [];
        for (const t of colTags.slice(0, 8)) {
          const pos = t.TagHeadPosition || t.Position;
          if (pos && Number.isFinite(Number(pos.X ?? pos.x)) && Number.isFinite(Number(pos.Y ?? pos.y))) {
            const pLoc = resolver.resolvePointLocation({
              x: Number(pos.X ?? pos.x),
              y: Number(pos.Y ?? pos.y),
              z: Number(pos.Z ?? pos.z),
            });
            if (pLoc.location && !tagLocs.includes(pLoc.location)) tagLocs.push(pLoc.location);
          }
        }
        addIssue({
          severity: 'WARNING',
          layer: 'L3_視圖與樣板標準',
          ruleId: 'L3-COL-TAG-NONZERO',
          series: columnLayoutSeries,
          sheetNumber: sNum,
          sheetName: sName,
          viewName: vName,
          location: `${sNum ? `圖紙 ${sNum}${sName ? ' ' + sName : ''}｜` : ''}視圖「${vName}」${tagLocs[0] ? `｜${tagLocs[0]}` : ''}`,
          viewId: vid,
          elementId: colTags.slice(0, 5).map((t) => t.ElementId || t.TagId).filter(Boolean).join(', '),
          summary: `柱位放樣圖違規放置柱標籤（${vName} 共 ${colTags.length} 個）`,
          detail: `依 column-layout-standard 規定，柱位放樣平面圖 Tag 數量必須為 0。${tagLocs.length ? `代表位置：${tagLocs.slice(0, 4).join('；')}` : ''}`,
          recommendedAction: '隱藏結構柱標籤品類或移除該視圖中之柱標籤。',
        });
      }
    }
  }

  // ===========================================================================
  // LAYER 4: Sheets, Index Reconciliation, Viewports, Overlaps, Naming, Titleblocks
  // ===========================================================================
  const drawingIssueFiles = loadMatchingFiles(inputDir, 'drawing_issue_');
  const auditedSheetById = new Map();
  if (drawingIssueFiles.length > 0) {
    moduleStatus.push({ module: 'AuditDrawingIssue', status: 'RAN' });
    for (const { data } of drawingIssueFiles) {
      for (const sh of data.Sheets || []) {
        const sid = String(sh.SheetId);
        if (!auditedSheetById.has(sid)) auditedSheetById.set(sid, sh);
      }
    }
  } else {
    moduleStatus.push({ module: 'AuditDrawingIssue', status: 'SKIPPED' });
  }

  const indexMap = new Map();
  if (indexSchedule) {
    moduleStatus.push({ module: 'SheetIndexReconciliation', status: 'RAN' });
    const rows = indexSchedule.Rows || [];
    for (const r of rows) {
      const num = String(r[0] || '').trim();
      const name = String(r[1] || '').trim();
      if (!num || num === '圖紙號碼' || num === 'Sheet Number') continue;
      if (!sheetPattern.test(num)) continue;
      indexMap.set(num, name);
    }
    for (const [num, s] of targetSheetByNum.entries()) {
      const sName = String(getField(s, 'SheetName', 'Name') || '').trim();
      if (!indexMap.has(num)) {
        const isDep = deprecatedPattern && deprecatedPattern.test(num);
        addIssue({
          severity: isDep ? 'WARNING' : 'BLOCKER',
          layer: 'L4_圖紙版面與索引',
          ruleId: isDep ? 'L4-DEPRECATED-SHEET' : 'L4-INDEX-MISSING-SHEET',
          sheetNumber: num,
          sheetName: sName,
          location: `圖紙 ${num}${sName ? ' ' + sName : ''}`,
          elementId: getField(s, 'ElementId', 'Id'),
          summary: isDep ? `模型殘留疑似廢棄/備用圖紙：${num} ${sName}` : `圖紙未納入「${primaryIndexName}」：${num} ${sName}`,
          detail: isDep ? '圖號符合廢棄模式 (-x*)，出圖前應確認是否刪除或取消列印。' : '模型存在此圖紙，但索引表未列出，出圖目錄將漏列。',
          recommendedAction: '確認該圖紙是否為正式出圖張數，並勾選「顯示於圖紙清單」或移除廢棄圖紙。',
        });
      } else if (indexMap.get(num) && sName && indexMap.get(num) !== sName) {
        addIssue({
          severity: 'WARNING',
          layer: 'L4_圖紙版面與索引',
          ruleId: 'L4-INDEX-NAME-DIFF',
          sheetNumber: num,
          sheetName: sName,
          location: `圖紙 ${num} ${sName}`,
          summary: `索引表圖名與圖紙不一致：${num}`,
          detail: `索引表=「${indexMap.get(num)}」 vs 圖紙=「${sName}」`,
          recommendedAction: '重新同步圖紙名稱。',
        });
      }
    }
    for (const [num, idxName] of indexMap.entries()) {
      if (!targetSheetByNum.has(num)) {
        addIssue({
          severity: 'BLOCKER',
          layer: 'L4_圖紙版面與索引',
          ruleId: 'L4-INDEX-GHOST',
          sheetNumber: num,
          sheetName: idxName,
          location: `圖紙 ${num}${idxName ? ' ' + idxName : ''}`,
          summary: `索引表列有但模型無此圖紙：${num} ${idxName}`,
          detail: '可能是預留空號或已被刪除之圖紙。',
          recommendedAction: '於圖紙清單補建圖紙或從索引表移除。',
        });
      }
    }
  } else {
    moduleStatus.push({ module: 'SheetIndexReconciliation', status: 'SKIPPED' });
  }

  const tbBySheetNum = new Map();
  if (titleblockAlign) {
    moduleStatus.push({ module: 'TitleblockAlignment', status: 'RAN' });
    for (const m of titleblockAlign.Moved || []) {
      tbBySheetNum.set(String(m.SheetNumber), m);
    }
  }

  const sheetMatrix = [];

  for (const s of targetSheets.sort((a, b) => String(getField(a, 'SheetNumber')).localeCompare(String(getField(b, 'SheetNumber')), 'en', { numeric: true }))) {
    const sid = String(getField(s, 'ElementId', 'Id') || '');
    const snum = String(getField(s, 'SheetNumber') || '');
    const sname = String(getField(s, 'SheetName', 'Name') || '');
    const audited = auditedSheetById.get(sid);
    const vpsFromMap = vpBySheetId.get(sid) || [];
    const views = audited ? (audited.Views || []) : vpsFromMap.map((v) => ({
      ViewId: v.ViewId,
      Name: v.ViewName,
      Type: v.ViewType,
      Scale: null,
      TitleOnSheet: '',
    }));
    const schedulesOnSheet = audited ? (audited.Schedules || []) : [];
    const totalPlacements = views.length + schedulesOnSheet.length;
    const isEmpty = totalPlacements === 0;

    if (isEmpty) {
      addIssue({
        severity: 'BLOCKER',
        layer: 'L4_圖紙版面與索引',
        ruleId: 'L4-EMPTY-SHEET',
        sheetNumber: snum,
        sheetName: sname,
        location: `圖紙 ${snum}${sname ? ' ' + sname : ''}`,
        elementId: sid,
        summary: `空圖紙（無任何視埠或明細表）：${snum} ${sname}`,
        detail: '圖紙上未放置任何視圖或明細表，直接出圖將印出空白圖框。',
        recommendedAction: '補上對應視圖/明細表，或將未完成圖紙移出本批出圖範圍。',
      });
    }

    let overlapCount = 0;
    if (audited && Array.isArray(audited.Issues)) {
      for (const iss of audited.Issues) {
        const chk = String(iss.Check || '');
        if (chk.includes('未放置視圖')) continue;
        if (chk.includes('重疊')) overlapCount++;

        const firstId = iss.Detail?.First ?? iss.Detail?.first;
        const secondId = iss.Detail?.Second ?? iss.Detail?.second;
        const name1 = firstId ? resolver.resolveViewportOrScheduleName(firstId) : '';
        const name2 = secondId ? resolver.resolveViewportOrScheduleName(secondId) : '';
        const wMm = iss.Detail?.WidthMm;
        const hMm = iss.Detail?.HeightMm;
        const dimNote = (Number.isFinite(Number(wMm)) && Number.isFinite(Number(hMm)))
          ? `（重疊區約 ${Math.round(Number(wMm))} × ${Math.round(Number(hMm))} mm）`
          : '';

        let overlapDetail = '';
        let overlapViewNames = '';
        if (name1 && name2) {
          overlapViewNames = `「${name1}」與「${name2}」`;
          overlapDetail = `${overlapViewNames}視埠範圍重疊${dimNote}`;
        } else if (name1 || name2) {
          overlapViewNames = `「${name1 || name2}」`;
          overlapDetail = `${overlapViewNames}與另一視埠／明細表範圍重疊${dimNote}`;
        } else if (chk.includes('重疊')) {
          overlapDetail = `圖紙上有兩處視埠或明細表外框重疊${dimNote}`;
        } else {
          overlapDetail = typeof iss.Detail === 'string' ? cleanText(iss.Detail) : '';
        }

        addIssue({
          severity: chk.includes('重疊') ? 'WARNING' : 'BLOCKER',
          layer: 'L4_圖紙版面與索引',
          ruleId: 'L4-VIEWPORT-OVERLAP',
          sheetNumber: snum,
          sheetName: sname,
          viewName: overlapViewNames,
          location: `圖紙 ${snum}${sname ? ' ' + sname : ''}${overlapViewNames ? `｜${overlapViewNames}` : ''}`,
          elementId: iss.Detail ? `${firstId || ''},${secondId || ''}` : '',
          summary: `${chk}：${snum} ${sname}`,
          detail: overlapDetail,
          recommendedAction: '使用 position_viewports_on_sheet 或調整裁剪框範圍消除視埠重疊，並以 capture_view_image 確認。',
        });
      }
    }

    let tbStatus = '未檢';
    const tbInfo = tbBySheetNum.get(snum);
    if (tbInfo) {
      const expectedTbs = rules.expectedTitleblockNames || [];
      if (expectedTbs.length && !expectedTbs.includes(tbInfo.TitleblockTypeName)) {
        tbStatus = `錯用圖框 (${tbInfo.TitleblockTypeName})`;
        addIssue({
          severity: 'BLOCKER',
          layer: 'L4_圖紙版面與索引',
          ruleId: 'L4-TITLEBLOCK-TYPE',
          sheetNumber: snum,
          sheetName: sname,
          location: `圖紙 ${snum}${sname ? ' ' + sname : ''}｜圖框`,
          elementId: tbInfo.TitleblockId,
          summary: `圖框類型不符規範：${snum}`,
          detail: `目前為「${tbInfo.TitleblockTypeName}」，預期應為「${expectedTbs.join(' / ')}」。`,
          recommendedAction: '透過 change_element_type 替換為專案標準圖框。',
        });
      } else if (!tbInfo.AlreadyAligned) {
        const dx = Number(tbInfo.DeltaMm?.X || 0).toFixed(2);
        const dy = Number(tbInfo.DeltaMm?.Y || 0).toFixed(2);
        tbStatus = `偏移 (${dx}, ${dy})mm`;
        addIssue({
          severity: 'WARNING',
          layer: 'L4_圖紙版面與索引',
          ruleId: 'L4-TITLEBLOCK-SHIFT',
          sheetNumber: snum,
          sheetName: sname,
          location: `圖紙 ${snum}${sname ? ' ' + sname : ''}｜圖框`,
          elementId: tbInfo.TitleblockId,
          summary: `圖框原點未對齊基準點：${snum}`,
          detail: `偏移量 ΔX=${dx} mm, ΔY=${dy} mm`,
          recommendedAction: '執行 align_titleblocks_on_sheets 批次對齊。',
        });
      } else {
        tbStatus = 'OK';
      }
    }

    const punctRe = toRegex(rules.namingRules?.punctuationSpacePattern);
    const dblSpaceRe = toRegex(rules.namingRules?.doubleSpacePattern);
    if (!sname.trim()) {
      addIssue({
        severity: 'BLOCKER',
        layer: 'L4_圖紙版面與索引',
        ruleId: 'L4-BLANK-SHEETNAME',
        sheetNumber: snum,
        sheetName: '',
        location: `圖紙 ${snum}`,
        elementId: sid,
        summary: `圖紙名稱為空白：${snum}`,
        recommendedAction: '補齊圖紙名稱。',
      });
    } else if ((punctRe && punctRe.test(sname)) || (dblSpaceRe && dblSpaceRe.test(sname))) {
      addIssue({
        severity: 'INFO',
        layer: 'L4_圖紙版面與索引',
        ruleId: 'L4-NAMING-FORMAT',
        sheetNumber: snum,
        sheetName: sname,
        location: `圖紙 ${snum} ${sname}`,
        elementId: sid,
        summary: `圖紙名稱標點後含多餘空白：${snum}`,
        detail: `目前圖名：「${sname}」`,
        recommendedAction: '移除全形標點後或連續多餘空白。',
      });
    }

    for (const tm of rules.namingRules?.buildingTermMismatches || []) {
      const badView = views.find((v) => String(v.Name || '').includes(tm.viewMismatchTerm));
      if (sname.includes(tm.sheetTerm) && badView) {
        addIssue({
          severity: 'WARNING',
          layer: 'L4_圖紙版面與索引',
          ruleId: 'L4-TERM-MISMATCH',
          sheetNumber: snum,
          sheetName: sname,
          viewName: badView.Name || '',
          viewId: badView.ViewId || '',
          summary: `圖名與視圖棟別用詞不一致：${snum}`,
          detail: `圖名含「${tm.sheetTerm}」，但視圖「${badView.Name}」含「${tm.viewMismatchTerm}」`,
          recommendedAction: '統一圖名與視圖命名之棟別稱呼。',
        });
      }
    }

    for (const sr of seriesRuleEntries) {
      if (!sr.regex || !sr.regex.test(snum)) continue;
      if (typeof sr.maxViewports === 'number' && views.length > sr.maxViewports) {
        addIssue({
          severity: 'WARNING',
          layer: 'L3_視圖與樣板標準',
          ruleId: `L3-VP-COUNT-${sr.ruleName}`,
          sheetNumber: snum,
          sheetName: sname,
          location: `圖紙 ${snum}${sname ? ' ' + sname : ''}`,
          summary: `圖紙視埠數超過規範上限 (${views.length} > ${sr.maxViewports})：${snum}`,
          recommendedAction: '核對是否符合單張圖紙視埠數量規範。',
        });
      }
      for (const v of views) {
        if (sr.viewType && v.Type && v.Type !== sr.viewType) continue;
        if (typeof sr.expectedScale === 'number' && typeof v.Scale === 'number' && v.Scale !== sr.expectedScale) {
          addIssue({
            severity: 'BLOCKER',
            layer: 'L3_視圖與樣板標準',
            ruleId: `L3-SCALE-${sr.ruleName}`,
            sheetNumber: snum,
            sheetName: sname,
            viewName: v.Name || '',
            viewId: v.ViewId,
            summary: `視圖比例不符標準 1:${sr.expectedScale}（目前 1:${v.Scale}）：${snum}`,
            detail: `視圖：${v.Name}`,
            recommendedAction: `將視圖比例調整為 1:${sr.expectedScale} 或檢查所套用視圖樣板。`,
          });
        }
        if (Array.isArray(sr.allowedScales) && typeof v.Scale === 'number' && !sr.allowedScales.includes(v.Scale)) {
          addIssue({
            severity: 'WARNING',
            layer: 'L3_視圖與樣板標準',
            ruleId: `L3-SCALE-ALLOW-${sr.ruleName}`,
            sheetNumber: snum,
            sheetName: sname,
            viewName: v.Name || '',
            viewId: v.ViewId,
            summary: `視圖比例 1:${v.Scale} 不在允許清單 [${sr.allowedScales.join('/')}]：${snum}`,
            detail: `視圖：${v.Name}`,
            recommendedAction: sr.scaleGuidance || `依專案規則調整視圖比例至允許清單 [${sr.allowedScales.join('/')}]。`,
          });
        }
      }
    }

    const sheetIssues = issues.filter((i) => i.sheetNumber === snum);
    const hasB = sheetIssues.some((i) => i.severity === 'BLOCKER');
    const hasW = sheetIssues.some((i) => i.severity === 'WARNING');
    sheetMatrix.push({
      sheetNumber: snum,
      sheetName: sname,
      indexed: indexMap.size > 0 ? indexMap.has(snum) : true,
      viewportCount: views.length,
      isEmpty,
      overlapCount,
      titleblockStatus: tbStatus,
      issueCount: sheetIssues.length,
      status: hasB ? 'BLOCKER' : (hasW ? 'WARNING' : 'PASS'),
    });
  }

  // Stats & Readiness Score
  const blockerCount = issues.filter((i) => i.severity === 'BLOCKER').length;
  const warningCount = issues.filter((i) => i.severity === 'WARNING').length;
  const infoCount = issues.filter((i) => i.severity === 'INFO').length;

  const layersOrder = ['L1_模型健康與法規', 'L2_圖表與元件對帳', 'L3_視圖與樣板標準', 'L4_圖紙版面與索引', 'L5_建築技術規則檢討'];
  const layerStats = layersOrder.map((l) => {
    const arr = issues.filter((i) => i.layer === l);
    return {
      label: l,
      blocker: arr.filter((i) => i.severity === 'BLOCKER').length,
      warning: arr.filter((i) => i.severity === 'WARNING').length,
      info: arr.filter((i) => i.severity === 'INFO').length,
    };
  });

  const seriesSet = [...new Set(issues.map((i) => i.series))].sort((a, b) => a.localeCompare(b, 'en', { numeric: true }));
  const seriesStats = seriesSet.map((s) => {
    const arr = issues.filter((i) => i.series === s);
    return {
      label: s,
      blocker: arr.filter((i) => i.severity === 'BLOCKER').length,
      warning: arr.filter((i) => i.severity === 'WARNING').length,
      info: arr.filter((i) => i.severity === 'INFO').length,
    };
  });

  const blockerSheets = sheetMatrix.filter((s) => s.status === 'BLOCKER').length;
  const warningSheets = sheetMatrix.filter((s) => s.status === 'WARNING').length;
  const sheetPenalty = targetSheets.length > 0
    ? ((blockerSheets * 1.0 + warningSheets * 0.35) / targetSheets.length) * 65
    : 0;
  const issuePenalty = Math.min(35, blockerCount * 0.6 + warningCount * 0.15);
  const readinessScore = Math.max(0, Math.round(100 - sheetPenalty - issuePenalty));

  return {
    meta: {
      documentTitle,
      profileName: rules.profileName || 'Custom',
      generatedAt: new Date().toISOString().replace('T', ' ').slice(0, 19),
      linkedModelSummary,
      occupancyProfile: occupancyProfileLabel,
      spatialStats: resolver.getStats(),
      showIds: Boolean(opts.showIds),
      moduleStatus,
    },
    summary: {
      totalSheetsInModel: allSheets.length,
      targetSheetCount: targetSheets.length,
      blockerCount,
      warningCount,
      infoCount,
      totalModelWarnings: modelWarnings?.totalWarningsInModel ?? normalizedWarnings.reduce((a, b) => a + b.count, 0),
      modelWarningGroups: normalizedWarnings.length,
      regulatoryChecksRan: buildingCodeChecks.length || regulatory.length,
      regulatoryFailures: regFailures,
      buildingCodePassed: buildingCodeChecks.filter((c) => c.status === 'PASS').length,
      buildingCodeWarnings: buildingCodeChecks.filter((c) => c.status === 'WARNING').length,
      buildingCodeBlockers: buildingCodeChecks.filter((c) => c.status === 'BLOCKER').length,
      buildingCodeManual: buildingCodeChecks.filter((c) => c.status === 'MANUAL' || c.status === 'SKIPPED').length,
      readinessScore,
    },
    layerStats,
    seriesStats,
    issues,
    sheetMatrix,
    modelWarnings: normalizedWarnings,
    regulatory,
    buildingCodeChecks,
    doorWindowRows: dwAuditRows,
  };
}

function loadScreenshots(dir) {
  if (!dir || !fs.existsSync(dir)) return [];
  const files = fs.readdirSync(dir).filter((f) => /\.(png|jpg|jpeg|webp)$/i.test(f)).sort();
  return files.map((f) => {
    const buf = fs.readFileSync(path.join(dir, f));
    const ext = path.extname(f).slice(1).toLowerCase();
    const mime = ext === 'jpg' ? 'jpeg' : ext;
    const base = path.basename(f, path.extname(f));
    return {
      sheetNumber: base.split('_')[0],
      viewName: base,
      caption: f,
      fileName: f,
      dataUri: `data:image/${mime};base64,${buf.toString('base64')}`,
    };
  });
}

function renderMarkdownSummary(result) {
  const { meta, summary, layerStats, issues, regulatory, buildingCodeChecks } = result;
  const topBlockers = issues.filter((i) => i.severity === 'BLOCKER').slice(0, 15);
  const codeArr = buildingCodeChecks || [];
  const sp = meta.spatialStats || {};
  return `# Revit 出圖前模型與圖紙檢核摘要

- **專案**：\`${meta.documentTitle}\`
- **規則設定**：\`${meta.profileName}\`
- **用途類組**：\`${meta.occupancyProfile || '依規則檔預設'}\`
- **檢核時間**：${meta.generatedAt}
- **目標圖紙數**：${summary.targetSheetCount} 張（模型共 ${summary.totalSheetsInModel} 張）
- **空間定位基準**：樓層 ${sp.levelsCount ?? 0}／軸網 ${sp.gridsCount ?? 0}／房間 ${sp.roomsCount ?? 0}／門窗座標 ${sp.doorWindowCoordsCount ?? 0}／反查元件 ${sp.elementLocationsCount ?? 0}
- **出圖準備度評分**：**${summary.readinessScore}%**（${summary.blockerCount > 0 ? '禁止出圖 BLOCKER' : (summary.warningCount > 0 ? '需複核 WARNING' : '可出圖 PASS')}）

## 1. 問題統計
| 等級 | 數量 |
| :--- | ---: |
| BLOCKER (禁止出圖) | ${summary.blockerCount} |
| WARNING (需複核) | ${summary.warningCount} |
| INFO (建議改善) | ${summary.infoCount} |
| Revit 模型警告總數 | ${summary.totalModelWarnings} (${summary.modelWarningGroups} 類) |

## 2. 五層分布
| 檢核層 | BLOCKER | WARNING | INFO |
| :--- | ---: | ---: | ---: |
${layerStats.map((l) => `| ${l.label} | ${l.blocker} | ${l.warning} | ${l.info} |`).join('\n')}

## 3. 台灣建築技術規則檢討 (L5)
${codeArr.length ? codeArr.map((c) => `- **[${c.status}] ${c.article} ${c.title}**：${c.summary}（基準：${c.threshold}）`).join('\n') : (regulatory.length ? regulatory.map((r) => `- **[${r.status}] ${r.title}**：${r.summary}（${r.detail}）`).join('\n') : '- 本次未納入法規檢討資料')}

## 4. 前 15 項 BLOCKER 待修正清單
${topBlockers.map((b) => `- **${b.id}** [${b.location || b.sheetNumber || b.series}] ${b.summary}${b.detail ? ` — ${b.detail}` : ''}`).join('\n')}
`;
}

function main() {
  const args = parseArgs(process.argv);
  const inputDir = args.input;
  const rulesPath = args.rules || path.join(__dirname, '..', 'rules', 'tw-ar-dd.preset.json');
  const outDir = args.out || path.join(process.cwd(), 'qa-out');
  const showIds = args['show-ids'] === 'true';

  if (!inputDir || !fs.existsSync(inputDir)) {
    console.error('Missing or invalid --input directory');
    process.exit(1);
  }
  const rules = readJsonSafe(rulesPath);
  if (!rules) {
    console.error(`Failed to read rules file: ${rulesPath}`);
    process.exit(1);
  }

  const result = buildAudit(inputDir, rules, { prefixOverride: args.prefix, showIds });
  const screenshots = loadScreenshots(args.screenshots);
  const sp = result.meta.spatialStats || {};

  fs.mkdirSync(outDir, { recursive: true });
  fs.writeFileSync(path.join(outDir, 'qa-result.json'), JSON.stringify(result, null, 2), 'utf8');
  fs.writeFileSync(path.join(outDir, 'qa-summary.md'), renderMarkdownSummary(result), 'utf8');
  fs.writeFileSync(path.join(outDir, 'qa-report.html'), renderHtmlReport(result, screenshots, { showIds }), 'utf8');

  const sheet1Cols = [
    { header: '編號', width: 12 },
    { header: '等級', width: 12 },
    { header: '檢核層', width: 20 },
    { header: '系列', width: 10 },
    { header: '圖號', width: 14 },
    { header: '圖紙／視圖名稱', width: 32 },
    { header: '樓層', width: 14 },
    { header: '所在位置（空間／軸網）', width: 42 },
    ...(showIds ? [{ header: 'ViewId', width: 12 }, { header: 'ElementId', width: 18 }] : []),
    { header: '問題摘要', width: 40 },
    { header: '詳細說明', width: 50 },
    { header: '建議處置', width: 40 },
    { header: '負責人', width: 14 },
    { header: '簽核狀態', width: 14 },
  ];

  const sheet1Rows = result.issues.map((i) => [
    i.id,
    i.severity,
    i.layer,
    i.series,
    i.sheetNumber,
    [i.sheetName, i.viewName].filter(Boolean).join('｜') || (i.sheetNumber ? i.sheetNumber : '全案模型'),
    i.level || '-',
    i.location || '-',
    ...(showIds ? [i.viewId, i.elementId] : []),
    i.summary,
    i.detail,
    i.recommendedAction,
    '',
    '待處理',
  ]);

  writeXlsx(path.join(outDir, 'qa-signoff.xlsx'), [
    {
      name: '00_總覽摘要',
      columns: [
        { header: '檢核指標', width: 28 },
        { header: '數值 / 狀態', width: 36 },
        { header: '說明', width: 52 },
      ],
      rows: [
        ['專案名稱', result.meta.documentTitle, '目前開啟之 Revit 模型'],
        ['檢核規則檔', result.meta.profileName, '可切換專案自訂 JSON 規則檔'],
        ['產出時間', result.meta.generatedAt, ''],
        ['空間定位資料', `樓層 ${sp.levelsCount ?? 0} / 軸網 ${sp.gridsCount ?? 0} / 房間 ${sp.roomsCount ?? 0} / 門窗座標 ${sp.doorWindowCoordsCount ?? 0} / 反查元件 ${sp.elementLocationsCount ?? 0}`, '用於將異常轉譯為樓層、空間與軸網位置'],
        ['目標檢核圖紙數', result.summary.targetSheetCount, `全模型共 ${result.summary.totalSheetsInModel} 張圖紙`],
        ['出圖準備度評分', `${result.summary.readinessScore}%`, result.summary.blockerCount > 0 ? '禁止出圖 (含 Blocker)' : '無 Blocker'],
        ['BLOCKER 總數', result.summary.blockerCount, '須全數排除才能發圖'],
        ['WARNING 總數', result.summary.warningCount, '須人工複核簽認'],
        ['INFO 總數', result.summary.infoCount, '建議改善項目'],
        ['Revit 模型警告總數', result.summary.totalModelWarnings, `共 ${result.summary.modelWarningGroups} 個警告群組`],
        ['建築技術規則用途類組', result.meta.occupancyProfile || '依規則檔預設', '台灣建築技術規則建築設計施工編'],
        ['技術規則檢討 (L5)', `通過 ${result.summary.buildingCodePassed} / 警告 ${result.summary.buildingCodeWarnings} / 禁止 ${result.summary.buildingCodeBlockers} / 人工 ${result.summary.buildingCodeManual}`, '詳見 05_技術規則檢討 工作表'],
        ...result.layerStats.map((l) => [l.label, `B:${l.blocker} / W:${l.warning} / I:${l.info}`, '五層分類統計']),
      ],
    },
    {
      name: '01_待修正清單_全表',
      rowSeverityColIndex: 1,
      columns: sheet1Cols,
      rows: sheet1Rows,
    },
    {
      name: '02_圖紙清單檢核',
      rowSeverityColIndex: 8,
      columns: [
        { header: '圖號', width: 14 },
        { header: '圖紙名稱', width: 38 },
        { header: '索引納管', width: 12 },
        { header: '視埠數', width: 10 },
        { header: '空圖', width: 10 },
        { header: '視埠重疊數', width: 12 },
        { header: '圖框狀態', width: 24 },
        { header: '問題數', width: 10 },
        { header: '狀態', width: 12 },
      ],
      rows: result.sheetMatrix.map((s) => [
        s.sheetNumber, s.sheetName, s.indexed ? '是' : '否', s.viewportCount,
        s.isEmpty ? '是' : '否', s.overlapCount, s.titleblockStatus, s.issueCount, s.status,
      ]),
    },
    {
      name: '03_門窗表對帳',
      rowSeverityColIndex: 0,
      columns: [
        { header: '等級', width: 12 },
        { header: '類別', width: 8 },
        { header: '檢核項目', width: 24 },
        { header: '門窗編號', width: 12 },
        { header: '圖紙', width: 14 },
        { header: '圖例視圖', width: 14 },
        { header: '所在位置（樓層／空間／軸網）', width: 42 },
        { header: '差異明細', width: 55 },
      ],
      rows: result.doorWindowRows,
    },
    {
      name: '04_模型警告與法規',
      rowSeverityColIndex: 0,
      columns: [
        { header: '等級', width: 12 },
        { header: '類別 / 數量', width: 14 },
        { header: '項目 / 警告訊息', width: 55 },
        { header: showIds ? '明細 / 範例元素 ID' : '明細 / 代表位置（樓層／空間／軸網）', width: 56 },
      ],
      rows: [
        ...result.regulatory.map((r) => [r.status, '法規預檢', `${r.title}：${r.summary}`, r.detail]),
        ...result.modelWarnings.map((w) => [
          w.severity,
          w.count,
          w.message,
          showIds
            ? (w.sampleElementIds || []).join(', ')
            : ((w.sampleLocations && w.sampleLocations.length > 0)
              ? w.sampleLocations.slice(0, 6).join('；')
              : `尚未反查空間位置（共 ${w.count} 處）`),
        ]),
      ],
    },
    {
      name: '05_技術規則檢討',
      rowSeverityColIndex: 0,
      columns: [
        { header: '狀態', width: 12 },
        { header: '法規條文', width: 18 },
        { header: '檢討類別', width: 16 },
        { header: '檢討項目', width: 26 },
        { header: '檢核數', width: 10 },
        { header: '異常數', width: 10 },
        { header: '法定基準門檻', width: 34 },
        { header: '實測摘要', width: 38 },
        { header: showIds ? '明細與範例 ElementId' : '明細與代表位置（樓層／空間／軸網）', width: 52 },
        { header: '設計確認 / 簽核備註', width: 20 },
      ],
      rows: (result.buildingCodeChecks || []).map((c) => {
        const locs = (c.sampleLocations || []).slice(0, 5).join('；');
        const ids = (c.sampleElementIds || []).join(', ');
        let det = c.detail || '';
        if (showIds && ids) {
          det = det ? `${det} (ID: ${ids})` : `ID: ${ids}`;
        } else if (locs) {
          det = det ? `${det}｜代表位置：${locs}` : `代表位置：${locs}`;
        }
        const note = c.status === 'PASS' ? '符合' : (c.status === 'MANUAL' ? '待設計端補齊/確認' : '待修正複核');
        return [c.status, c.article, c.category, c.title, c.checkedCount, c.failCount, c.threshold, c.summary, det, note];
      }),
    },
  ]);

  console.log(JSON.stringify({
    status: 'OK',
    outDir,
    targetSheetCount: result.summary.targetSheetCount,
    blockerCount: result.summary.blockerCount,
    warningCount: result.summary.warningCount,
    infoCount: result.summary.infoCount,
    readinessScore: result.summary.readinessScore,
    spatialStats: sp,
  }, null, 2));
}

main();
