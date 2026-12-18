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

// Synthetic fixtures covering all 4 layers + regulatory + special XML control chars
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
    { message: '同一個位置有相同的實體。這會導致明細表中重複計數.', count: 2, sampleElementIds: [101, 102] },
    { message: '牆稍微偏離軸並可能導致錯誤。', count: 1, sampleElementIds: [103] },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'sheets.json'), JSON.stringify({
  Sheets: [
    { ElementId: 1001, SheetNumber: 'AR1-10', SheetName: '一層柱位放樣平面圖' },
    { ElementId: 1002, SheetNumber: 'AR5-01A', SheetName: '樓梯AB平面詳圖' },
    { ElementId: 1003, SheetNumber: 'AR9-01', SheetName: '帷幕牆系統圖' }, // empty sheet -> BLOCKER
  ],
}));

fs.writeFileSync(path.join(rawDir, 'index_schedule.json'), JSON.stringify({
  Headers: ['圖紙號碼', '圖紙名稱'],
  Rows: [['AR1-10', '一層柱位放樣平面圖'], ['AR5-01A', '樓梯AB平面詳圖']], // AR9-01 missing from index -> BLOCKER
}));

fs.writeFileSync(path.join(rawDir, 'drawing_issue_AR1.json'), JSON.stringify({
  Sheets: [
    { SheetId: 1001, SheetNumber: 'AR1-10', Name: '一層柱位放樣平面圖', Views: [{ ViewId: 2001, Name: '1F柱位', Scale: 300, Type: 'FloorPlan' }], Schedules: [], Issues: [] },
    { SheetId: 1002, SheetNumber: 'AR5-01A', Name: '樓梯AB平面詳圖', Views: [{ ViewId: 2002, Name: '樓梯AB', Scale: 100, Type: 'FloorPlan' }], Schedules: [], Issues: [{ Check: '視埠範圍重疊，需目視確認', Detail: { First: 1, Second: 2 } }] }, // Scale 100 != 50 -> BLOCKER + overlap -> WARNING
    { SheetId: 1003, SheetNumber: 'AR9-01', Name: '帷幕牆系統圖', Views: [], Schedules: [], Issues: [] },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'door_audit.json'), JSON.stringify({
  Category: 'door',
  Issues: [
    { Check: '圖例尺寸缺漏或無法解析', Cell: { ViewId: 3001, Name: '門表 3', Sheets: ['AR6-03'], Mark: 'DW1' }, Detail: '490 x 220cm\r\x01</script>' },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'reg_beam_clear_height.json'), JSON.stringify({
  FailedCount: 1,
  MinClearHeightMm: 1950,
  FailedBeams: [{ BeamId: 5001, ClearHeightMm: 1950, Passed: false }],
}));

fs.writeFileSync(path.join(rawDir, 'reg_stair_audit_1.json'), JSON.stringify({
  Stairs: [
    { StairId: 6001, Name: '一般安全梯A', RiserHeightMm: 195, TreadDepthMm: 260, NominalMinRunWidthMm: 1200 },
  ],
}));

fs.writeFileSync(path.join(rawDir, 'reg_corridor_width.json'), JSON.stringify({
  Corridors: [
    { RoomId: 6101, RoomName: '2FL 辦公走廊', MinWidthMm: 1120, Passed: false },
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
    { RoomId: 6301, RoomName: '辦公室A', AreaSqm: 40, Openings: [{ WidthCm: 200, HeightCm: 150, SillCm: 90, IsExterior: true }] },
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

execFileSync(process.execPath, [
  path.join(__dirname, 'audit-engine.mjs'),
  '--input', rawDir,
  '--rules', path.join(__dirname, '..', 'rules', 'tw-ar-dd.preset.json'),
  '--out', outDir,
], { stdio: 'inherit' });

// Assertions on qa-result.json
const res = JSON.parse(fs.readFileSync(path.join(outDir, 'qa-result.json'), 'utf8'));
assert.equal(res.summary.targetSheetCount, 3, 'Should audit 3 AR sheets');
assert.ok(res.summary.blockerCount >= 5, `Expected >=5 blockers, got ${res.summary.blockerCount}`);
assert.ok(res.issues.some((i) => i.ruleId === 'L4-EMPTY-SHEET'), 'Should detect empty sheet AR9-01');
assert.ok(res.issues.some((i) => i.ruleId === 'L3-SCALE-AR5_stair_plan'), 'Should detect wrong scale 1:100 on AR5-01A');
assert.ok(Array.isArray(res.buildingCodeChecks) && res.buildingCodeChecks.length >= 7, 'Should include >=7 L5 Building Code checks');
assert.ok(res.issues.some((i) => i.layer === 'L5_建築技術規則檢討'), 'Should emit issues in L5_建築技術規則檢討 layer');

// Assertions on HTML (offline, no external CDN, escaped </script>)
const html = fs.readFileSync(path.join(outDir, 'qa-report.html'), 'utf8');
assert.ok(!html.includes('https://') && !html.includes('http://'), 'HTML must be 100% offline with zero CDN links');
assert.ok(html.includes('<\\/script>'), 'Embedded JSON must escape </script>');
assert.ok(html.includes('技術規則檢討'), 'HTML must include 技術規則檢討 tab');

// Assertions on XLSX ZIP & XML validity
const xlsxPath = path.join(outDir, 'qa-signoff.xlsx');
assert.ok(fs.existsSync(xlsxPath), 'qa-signoff.xlsx must exist');

function inspectZipEntriesNode(buf) {
  // Parse ZIP End of Central Directory (0x06054b50) and Central Directory entries (0x02014b50)
  let eocd = -1;
  for (let i = buf.length - 22; i >= Math.max(0, buf.length - 65557); i--) {
    if (buf.readUInt32LE(i) === 0x06054b50) { eocd = i; break; }
  }
  assert.ok(eocd >= 0, 'Valid ZIP EOCD signature not found');
  const totalEntries = buf.readUInt16LE(eocd + 10);
  const cdOffset = buf.readUInt32LE(eocd + 16);
  const names = [];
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
    }
    pos += 46 + nameLen + extraLen + commentLen;
  }
  assert.ok(names.includes('xl/worksheets/sheet5.xml'), 'Missing sheet5.xml');
  assert.ok(names.includes('xl/worksheets/sheet6.xml'), 'Missing sheet6.xml (05_技術規則檢討)');
  return names;
}

const zipNames = inspectZipEntriesNode(fs.readFileSync(xlsxPath));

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

fs.rmSync(tmpRoot, { recursive: true, force: true });
console.log('PASS: synthetic audit, offline HTML, and OOXML .xlsx XML validation all passed.');
