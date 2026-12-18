#!/usr/bin/env node
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import zlib from 'node:zlib';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'qa-audit-verify-'));
const rawDir = path.join(tmpRoot, 'raw');
const outDir = path.join(tmpRoot, 'out');
fs.mkdirSync(path.join(rawDir, 'template_checks'), { recursive: true });

// Spatial Layer 0 fixtures: Levels, multi-zone + angled Grids, Rooms, Door/Window coords, Element locations
fs.writeFileSync(path.join(rawDir, 'levels.json'), JSON.stringify({
  Levels: [
    { ElementId: 241332, Name: 'B2FL', Elevation: -7700 },
    { ElementId: 241161, Name: 'B1FL', Elevation: -4500 },
    { ElementId: 311, Name: 'GL', Elevation: 0 },
    { ElementId: 694, Name: '1FL', Elevation: 1000 },
    { ElementId: 242131, Name: '2FL', Elevation: 6500 },
    { ElementId: 571381, Name: 'A-梁底', Elevation: 27650 },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'grids.json'), JSON.stringify({
  Grids: [
    { ElementId: 3051, Name: 'X1', Direction: '垂直', StartX: 10000, StartY: 0, EndX: 10000, EndY: 60000 },
    { ElementId: 3052, Name: 'X2', Direction: '垂直', StartX: 24500, StartY: 0, EndX: 24500, EndY: 60000 },
    { ElementId: 3053, Name: 'X3', Direction: '垂直', StartX: 40000, StartY: 0, EndX: 40000, EndY: 60000 },
    { ElementId: 3054, Name: 'X4', Direction: '垂直', StartX: 55000, StartY: 0, EndX: 55000, EndY: 60000 },
    { ElementId: 3061, Name: 'Ya1', Direction: '水平', StartX: 0, StartY: 10000, EndX: 100000, EndY: 10000 },
    { ElementId: 3062, Name: 'Ya2', Direction: '水平', StartX: 0, StartY: 22000, EndX: 100000, EndY: 22000 },
    { ElementId: 3063, Name: 'Ya3', Direction: '水平', StartX: 0, StartY: 35000, EndX: 100000, EndY: 35000 },
    { ElementId: 3071, Name: 'Yb1', Direction: '水平', StartX: 130000, StartY: 10000, EndX: 200000, EndY: 10000 },
    { ElementId: 3072, Name: 'Yb2', Direction: '水平', StartX: 130000, StartY: 22000, EndX: 200000, EndY: 22000 },
    { ElementId: 3073, Name: 'Yb3', Direction: '水平', StartX: 130000, StartY: 35000, EndX: 200000, EndY: 35000 },
    { ElementId: 3081, Name: 'S1', Direction: '斜向', StartX: 70000, StartY: 0, EndX: 85000, EndY: 40000 },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'rooms.json'), JSON.stringify({
  Rooms: [
    { ElementId: 7101, Name: '儲藏室', Number: 'A1-016', Level: '1FL', BoundingBox: { MinX: 10000, MinY: 10000, MaxX: 25000, MaxY: 22000 } },
    { ElementId: 7102, Name: '走道', Number: 'A1-001', Level: '1FL', BoundingBox: { MinX: 25000, MinY: 10000, MaxX: 40000, MaxY: 22000 } },
    { ElementId: 7103, Name: 'B1停車區', Number: 'B1-01', Level: 'B1FL', BoundingBox: { MinX: 20000, MinY: 18000, MaxX: 35000, MaxY: 28000 } },
    { ElementId: 7104, Name: '樓梯間', Number: 'ST-1', Level: '1FL', BoundingBox: { MinX: 38000, MinY: 32000, MaxX: 43000, MaxY: 38000 } },
    { ElementId: 6101, Name: '辦公走廊', Number: '2F-C1', Level: '2FL', BoundingBox: { MinX: 10000, MinY: 10000, MaxX: 30000, MaxY: 14000 } },
    { ElementId: 6201, Name: '大廳', Number: '101', Level: '1FL', BoundingBox: { MinX: 42000, MinY: 10000, MaxX: 56000, MaxY: 22000 } },
    { ElementId: 6301, Name: '辦公室A', Number: '201', Level: '2FL', BoundingBox: { MinX: 10000, MinY: 15000, MaxX: 24000, MaxY: 25000 } },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'door_window_coords.json'), JSON.stringify({
  Elements: [
    {
      ElementId: 847203,
      Category: '門',
      Family: '單開防火門',
      Type: '100 x 240 cm SD3',
      Mark: '',
      Level: '1FL',
      LocX: 25000,
      LocY: 16000,
      LocZ: 1000,
      FacingX: 1,
      FacingY: 0,
      BoundingBox: { HasBoundingBox: true, MinX: 24500, MinY: 15500, MinZ: 1000, MaxX: 25500, MaxY: 16500, MaxZ: 3400, CenterX: 25000, CenterY: 16000, CenterZ: 2200 },
    },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'element_locations.json'), JSON.stringify({
  Elements: [
    {
      ElementId: 10101,
      Category: '牆',
      Parameters: [
        { Name: '樓層', Value: '' },
        { Name: '參考樓層', Value: '1FL' },
        { Name: '族群', Value: '基本牆' },
        { Name: '類型', Value: 'RC-20cm' },
      ],
      BoundingBox: { HasBoundingBox: true, MinX: 14000, MinY: 14000, MinZ: 1000, MaxX: 16000, MaxY: 16000, MaxZ: 4500 },
    },
    {
      ElementId: 6401,
      Category: '窗',
      Parameters: [{ Name: '樓層', Value: '1FL' }, { Name: '類型', Value: '外牆開窗 120x150' }],
      BoundingBox: { HasBoundingBox: true, MinX: 48000, MinY: 11000, MinZ: 2000, MaxX: 49200, MaxY: 11500, MaxZ: 3500 },
    },
  ],
}));

// Synthetic fixtures covering all 5 layers + regulatory + special XML control chars
fs.writeFileSync(path.join(rawDir, 'project_info.json'), JSON.stringify({
  ProjectName: 'SYNTH-TEST',
  ClientName: 'Test Client',
  ProjectNumber: '專案編號', // placeholder -> BLOCKER
  Address: '在此輸入地址', // placeholder -> BLOCKER
  ProjectStatus: 'DD',
}));

fs.writeFileSync(path.join(rawDir, 'linked_models.json'), JSON.stringify({
  Count: 1,
  LinkedModels: [{ LinkInstanceId: 901, LinkTypeName: 'STRUCT.rvt', IsLoaded: false, Transform: { IsIdentity: true } }],
}));

fs.writeFileSync(path.join(rawDir, 'model_warnings.json'), JSON.stringify({
  totalWarningsInModel: 3,
  groupCount: 2,
  groups: [
    { message: '同一個位置有相同的實體。這會導致明細表中重複計數.', count: 2, sampleElementIds: [10101, 889999] },
    { message: '牆稍微偏離軸並可能導致錯誤。', count: 1, sampleElementIds: [10103] },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'sheets.json'), JSON.stringify({
  Sheets: [
    { ElementId: 1001, SheetNumber: 'AR1-10', SheetName: '一層柱位放樣平面圖' },
    { ElementId: 1002, SheetNumber: 'AR5-01A', SheetName: '樓梯AB平面詳圖' },
    { ElementId: 1003, SheetNumber: 'AR9-01', SheetName: '帷幕牆系統圖' }, // empty sheet -> BLOCKER
  ],
}));

fs.writeFileSync(path.join(rawDir, 'viewport_map.json'), JSON.stringify({
  Viewports: [
    { SheetId: 1002, SheetNumber: 'AR5-01A', SheetName: '樓梯AB平面詳圖', ViewportId: 6104103, ViewId: 2002, ViewName: '材料代碼 天花', ViewType: 'FloorPlan' },
    { SheetId: 1002, SheetNumber: 'AR5-01A', SheetName: '樓梯AB平面詳圖', ViewportId: 6134645, ViewId: 2003, ViewName: '材料代碼 地坪', ViewType: 'FloorPlan' },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'index_schedule.json'), JSON.stringify({
  Headers: ['圖紙號碼', '圖紙名稱'],
  Rows: [['AR1-10', '一層柱位放樣平面圖'], ['AR5-01A', '樓梯AB平面詳圖']], // AR9-01 missing from index -> BLOCKER
}));

fs.writeFileSync(path.join(rawDir, 'drawing_issue_AR1.json'), JSON.stringify({
  Sheets: [
    { SheetId: 1001, SheetNumber: 'AR1-10', Name: '一層柱位放樣平面圖', Views: [{ ViewId: 2001, Name: '1F柱位', Scale: 300, Type: 'FloorPlan' }], Schedules: [], Issues: [] },
    { SheetId: 1002, SheetNumber: 'AR5-01A', Name: '樓梯AB平面詳圖', Views: [{ ViewId: 2002, Name: '樓梯AB', Scale: 100, Type: 'FloorPlan' }], Schedules: [], Issues: [{ Check: '視埠範圍重疊，需目視確認', Detail: { First: 6104103, Second: 6134645, WidthMm: 45.2, HeightMm: 30.1 } }] },
    { SheetId: 1003, SheetNumber: 'AR9-01', Name: '帷幕牆系統圖', Views: [], Schedules: [], Issues: [] },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'door_audit.json'), JSON.stringify({
  Category: 'door',
  Issues: [
    { Check: '模型類型標記空白', InstanceIds: [847203] },
    { Check: '圖例尺寸缺漏或無法解析', Cell: { ViewId: 3001, Name: '門表 3', Sheets: ['AR6-03'], Mark: 'DW1' }, Detail: '490 x 220cm\r\x01</script>' },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'tags_doors.json'), JSON.stringify({
  Tags: [
    { TagId: 9901, Category: '門標籤', TagText: '?', ViewId: 2002, ViewName: '樓梯AB', TagHeadPosition: { X: 25000, Y: 16000, Z: 1000 } },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'room_schedule.json'), JSON.stringify({
  Headers: ['樓層', '編號', '名稱', '備註'],
  Rows: [['H-4FL', '', 'Room', '冗餘的房間']],
}));

fs.writeFileSync(path.join(rawDir, 'reg_beam_clear_height.json'), JSON.stringify({
  requiredClearHeightMm: 2100,
  failCount: 1,
  MinClearHeightMm: 1950,
  items: [
    {
      elementId: 5001,
      spaceLevel: 'B1FL',
      referenceLevel: '1FL',
      type: '混凝土樑-矩形: 60x80cm',
      clearHeightMm: 1950,
      shortageMm: 150,
      status: 'FAIL',
      worstPointMm: { x: 25000, y: 22000, z: -1500 },
    },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'reg_stair_audit_1.json'), JSON.stringify({
  Reports: [
    {
      StairId: 1983464,
      Name: '一般安全梯A',
      RiserHeightMm: 195,
      TreadDepthMm: 260,
      NominalMinRunWidthMm: 1200,
      Runs: [
        {
          Id: 1983679,
          Path: [{ Kind: 'Line', Start: { X: 40000, Y: 35000, Z: 1000 }, End: { X: 40000, Y: 35000, Z: 6500 } }],
        },
      ],
      Landings: [],
    },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'reg_stair_headroom.json'), JSON.stringify({
  Results: [{ StairId: 1983464, Failures: 1, Passed: false, MinHeadroomCm: 175 }],
}));

fs.writeFileSync(path.join(rawDir, 'reg_corridor_width.json'), JSON.stringify({
  Corridors: [
    { RoomId: 6101, Level: '2FL', RoomNumber: '2F-C1', RoomName: '辦公走廊', MinWidthMm: 1120, Passed: false },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'reg_smoke_windows_1FL.json'), JSON.stringify({
  LevelName: '1FL',
  LevelSummary: { RoomsChecked: 1, RoomsFailed: 1 },
  Rooms: [
    { RoomId: 6201, RoomNumber: '101', RoomName: '大廳', RoomArea: 80, Summary: { IsCompliant: false, TotalEffectiveArea: 1.1, RequiredArea: 1.6 } },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'reg_daylight.json'), JSON.stringify({
  Rooms: [
    { RoomId: 6301, Level: '2FL', RoomNumber: '201', RoomName: '辦公室A', AreaSqm: 40, Openings: [{ WidthCm: 200, HeightCm: 150, SillCm: 90, IsExterior: true }] },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'reg_exterior_openings.json'), JSON.stringify({
  summary: { totalOpenings: 5, violations: 1 },
  Violations: [{ OpeningId: 6401, Status: 'FAIL' }],
}));

fs.writeFileSync(path.join(rawDir, 'reg_floor_openings.json'), JSON.stringify({
  Levels: [{ LevelName: 'B1FL', IsWindowlessFloor: true, EffectiveAreaSqm: 20, RequiredAreaSqm: 45 }],
}));

fs.writeFileSync(path.join(rawDir, 'reg_sanitary.json'), JSON.stringify({
  TotalFixtures: 4,
  IsCompliant: false,
  ShortageCount: 1,
  Summary: '大便器實設 2 座，估算至少應設 3 座',
}));

// Test extract-unresolved-ids.mjs
const unresolvedJsonStr = execFileSync(process.execPath, [
  path.join(__dirname, 'extract-unresolved-ids.mjs'),
  '--input', rawDir,
  '--rules', path.join(__dirname, '..', 'rules', 'tw-ar-dd.preset.json'),
], { encoding: 'utf8' });
const unresolved = JSON.parse(unresolvedJsonStr);
assert.ok(unresolved.ids.includes(889999), 'Unresolved ID 889999 should be extracted');
assert.ok(!unresolved.ids.includes(10101), 'Resolved element 10101 should be filtered out');
assert.ok(!unresolved.ids.includes(847203), 'Resolved door 847203 should be filtered out');
assert.ok(!unresolved.ids.includes(1983464), 'Stair 1983464 from stair audit should be filtered out');

// Run audit-engine.mjs (default showIds=false)
execFileSync(process.execPath, [
  path.join(__dirname, 'audit-engine.mjs'),
  '--input', rawDir,
  '--rules', path.join(__dirname, '..', 'rules', 'tw-ar-dd.preset.json'),
  '--out', outDir,
], { stdio: 'inherit' });

// Assertions on qa-result.json
const res = JSON.parse(fs.readFileSync(path.join(outDir, 'qa-result.json'), 'utf8'));
assert.equal(res.summary.targetSheetCount, 3, 'Should audit 3 AR sheets');
assert.ok(res.summary.blockerCount >= 7, `Expected >=7 blockers, got ${res.summary.blockerCount}`);
assert.ok(res.issues.some((i) => i.ruleId === 'L4-EMPTY-SHEET'), 'Should detect empty sheet AR9-01');
assert.ok(res.issues.some((i) => i.ruleId === 'L3-SCALE-AR5_stair_plan'), 'Should detect wrong scale 1:100 on AR5-01A');
assert.ok(Array.isArray(res.buildingCodeChecks) && res.buildingCodeChecks.length >= 7, 'Should include >=7 L5 Building Code checks');
assert.ok(res.issues.some((i) => i.layer === 'L5_建築技術規則檢討'), 'Should emit issues in L5_建築技術規則檢討 layer');

const beamIssue = res.issues.find((i) => i.ruleId === 'CODE-62-BEAM-CLEAR');
assert.ok(beamIssue && beamIssue.elementId === '5001', 'qa-result.json must preserve internal elementId');
assert.equal(beamIssue.level, 'B1FL', 'Beam must resolve to B1FL');
assert.ok(beamIssue.location.includes('軸網 X2-Ya2'), `Beam must resolve to X2-Ya2, got: ${beamIssue.location}`);
assert.ok(!beamIssue.location.includes('Yb'), `Beam must NOT pick Yb2, got: ${beamIssue.location}`);
assert.ok(beamIssue.roomName.includes('B1停車區'), `Beam must resolve inside B1停車區, got: ${beamIssue.roomName}`);

const doorBlankIssue = res.issues.find((i) => i.ruleId === 'L2-DW-門' && i.summary.includes('模型類型標記空白'));
assert.ok(doorBlankIssue && doorBlankIssue.location.includes('儲藏室 (A1-016) ↔ 走道 (A1-001)'), `Door facing must resolve two rooms, got: ${doorBlankIssue?.location}`);

const stairRiserIssue = res.issues.find((i) => i.ruleId === 'CODE-33-STAIR-RISER');
const stairHeadroomIssue = res.issues.find((i) => i.ruleId === 'CODE-35-STAIR-HEADROOM');
assert.ok(stairRiserIssue && stairHeadroomIssue, 'Stair riser and headroom issues must exist');
for (const si of [stairRiserIssue, stairHeadroomIssue]) {
  assert.equal(si.level, '1FL→2FL');
  assert.ok(si.location.includes('樓梯間 (ST-1)') && si.location.includes('軸網 X3-Ya3'), `Stair location mismatch: ${si.location}`);
  assert.ok(!si.summary.includes('1983464') && !si.detail.includes('StairId='));
}

const warnIssue = res.issues.find((i) => i.ruleId === 'L1-REVIT-WARN');
assert.ok(warnIssue && warnIssue.location.includes('1FL') && warnIssue.location.includes('儲藏室 (A1-016)') && warnIssue.location.includes('軸網 X1-Ya1'));

const overlapIssue = res.issues.find((i) => i.ruleId === 'L4-VIEWPORT-OVERLAP');
assert.ok(overlapIssue && overlapIssue.detail.includes('材料代碼 天花') && overlapIssue.detail.includes('材料代碼 地坪'));

const blankTagIssue = res.issues.find((i) => i.ruleId === 'L2-TAG-BLANK');
assert.ok(blankTagIssue && blankTagIssue.sheetNumber === 'AR5-01A' && blankTagIssue.location.includes('1FL'));

const roomSchIssue = res.issues.find((i) => i.ruleId === 'L2-SCH-UNCLOSED');
assert.ok(roomSchIssue && roomSchIssue.location.includes('H-4FL') && roomSchIssue.detail.includes('冗餘的房間'));

// Assertions on HTML (offline, no external CDN, escaped </script>)
const html = fs.readFileSync(path.join(outDir, 'qa-report.html'), 'utf8');
const md = fs.readFileSync(path.join(outDir, 'qa-summary.md'), 'utf8');
assert.ok(!html.includes('https://') && !html.includes('http://'), 'HTML must be 100% offline with zero CDN links');
assert.ok(html.includes('<\\/script>'), 'Embedded JSON must escape </script>');
assert.ok(html.includes('技術規則檢討'), 'HTML must include 技術規則檢討 tab');

// Assertions on XLSX ZIP & XML validity
const xlsxPath = path.join(outDir, 'qa-signoff.xlsx');
assert.ok(fs.existsSync(xlsxPath), 'qa-signoff.xlsx must exist');

function inspectZipEntriesNode(buf) {
  let eocd = -1;
  for (let i = buf.length - 22; i >= Math.max(0, buf.length - 65557); i--) {
    if (buf.readUInt32LE(i) === 0x06054b50) { eocd = i; break; }
  }
  assert.ok(eocd >= 0, 'Valid ZIP EOCD signature not found');
  const totalEntries = buf.readUInt16LE(eocd + 10);
  const cdOffset = buf.readUInt32LE(eocd + 16);
  const names = [];
  let sharedStringsXml = '';
  let pos = cdOffset;
  for (let idx = 0; idx < totalEntries; idx++) {
    assert.equal(buf.readUInt32LE(pos), 0x02014b50, 'Invalid ZIP central directory header');
    const method = buf.readUInt16LE(pos + 10);
    const compSize = buf.readUInt32LE(pos + 20);
    const nameLen = buf.readUInt16LE(pos + 28);
    const extraLen = buf.readUInt16LE(pos + 30);
    const commentLen = buf.readUInt16LE(pos + 32);
    const localOff = buf.readUInt32LE(pos + 42);
    const name = buf.subarray(pos + 46, pos + 46 + nameLen).toString('utf8');
    names.push(name);
    if (/\.(xml|rels)$/i.test(name)) {
      assert.equal(buf.readUInt32LE(localOff), 0x04034b50, `Invalid local header for ${name}`);
      const lNameLen = buf.readUInt16LE(localOff + 26);
      const lExtraLen = buf.readUInt16LE(localOff + 28);
      const dataStart = localOff + 30 + lNameLen + lExtraLen;
      const compData = buf.subarray(dataStart, dataStart + compSize);
      const xmlBytes = method === 8 ? zlib.inflateRawSync(compData) : compData;
      const xmlText = xmlBytes.toString('utf8');
      assert.ok(xmlText.includes('<') && xmlText.includes('>'), `Empty or malformed XML in ${name}`);
      assert.ok(!/[\x00-\x08\x0B\x0C\x0E-\x1F]/.test(xmlText), `Illegal XML control character found in ${name}`);
      if (name === 'xl/sharedStrings.xml') sharedStringsXml = xmlText;
    }
    pos += 46 + nameLen + extraLen + commentLen;
  }
  assert.ok(names.includes('xl/worksheets/sheet5.xml'), 'Missing sheet5.xml');
  assert.ok(names.includes('xl/worksheets/sheet6.xml'), 'Missing sheet6.xml (05_技術規則檢討)');
  return { names, sharedStringsXml };
}

const { names: zipNames, sharedStringsXml } = inspectZipEntriesNode(fs.readFileSync(xlsxPath));

if (process.platform === 'win32') {
  const psScript = `
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead('${xlsxPath.replace(/'/g, "''")}')
$names = $zip.Entries | ForEach-Object { $_.FullName }
if ($names -notcontains 'xl/worksheets/sheet5.xml') { throw 'Missing sheet5.xml' }
if ($names -notcontains 'xl/worksheets/sheet6.xml') { throw 'Missing sheet6.xml' }
foreach ($e in $zip.Entries) {
  if ($e.FullName -match '\\.(xml|rels)$') {
    $sr = New-Object System.IO.StreamReader($e.Open(), [System.Text.Encoding]::UTF8)
    $txt = $sr.ReadToEnd()
    $sr.Close()
    $null = [xml]$txt
  }
}
$zip.Dispose()
Write-Output ("XML_OK entries=" + $names.Count)
`;
  const psOut = execFileSync('powershell.exe', ['-NoProfile', '-Command', psScript], { encoding: 'utf8' });
  assert.ok(psOut.includes('XML_OK'), `PowerShell XML validation failed: ${psOut}`);
} else {
  console.log(`ZIP_NODE_OK entries=${zipNames.length}`);
}

// Strict zero ElementId/ViewId leak assertions across HTML, Markdown, and Excel sharedStrings
const forbiddenIds = ['10101', '10103', '889999', '5001', '847203', '1983464', '6104103', '6134645', '2001', '2002', '2003', '3001', '9901', '7101', '7102', '7103', '7104', '6101', '6201', '6301', '6401'];
const forbiddenStrings = ['範例元素 ID', 'ViewId / ElementId', '範例 ElementId', '明細與範例 ElementId', 'StairId=', '{"First":', 'Stair 1983464'];

for (const [label, content] of [['qa-report.html', html], ['qa-summary.md', md], ['xl/sharedStrings.xml', sharedStringsXml]]) {
  for (const fid of forbiddenIds) {
    const re = new RegExp(`(?<!\\d)${fid}(?!\\d)`);
    assert.ok(!re.test(content), `Raw ElementId/ViewId ${fid} leaked into ${label}`);
  }
  for (const fsStr of forbiddenStrings) {
    assert.ok(!content.includes(fsStr), `Legacy ID label "${fsStr}" leaked into ${label}`);
  }
}

assert.ok(sharedStringsXml.includes('所在位置（空間／軸網）'), 'XLSX must include human-readable location column');
assert.ok(sharedStringsXml.includes('軸網 X2-Ya2'), 'XLSX must include resolved beam grid location');
assert.ok(html.includes('儲藏室 (A1-016) ↔ 走道 (A1-001)'), 'HTML must include resolved door room-to-room location');

fs.rmSync(tmpRoot, { recursive: true, force: true });
console.log('PASS: 5-layer spatial resolution, zero ID leakage, offline HTML, and OOXML .xlsx XML validation all passed.');
