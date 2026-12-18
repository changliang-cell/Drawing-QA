import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';

// Precompute IEEE 802.3 CRC32 table
const CRC_TABLE = new Uint32Array(256);
for (let i = 0; i < 256; i++) {
  let c = i;
  for (let k = 0; k < 8; k++) {
    c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
  }
  CRC_TABLE[i] = c >>> 0;
}

function crc32(buf) {
  let crc = 0xffffffff;
  for (let i = 0; i < buf.length; i++) {
    crc = CRC_TABLE[(crc ^ buf[i]) & 0xff] ^ (crc >>> 8);
  }
  return (crc ^ 0xffffffff) >>> 0;
}

/**
 * Strip XML-disallowed control characters and escape special XML entities.
 */
export function sanitizeXmlText(val) {
  if (val === null || val === undefined) return '';
  return String(val)
    .replace(/[\x00-\x08\x0B\x0C\x0E-\x1F\r]/g, '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&apos;');
}

function sanitizeSheetName(name, usedNames) {
  let clean = String(name || 'Sheet')
    .replace(/[:\\/?*\[\]\x00-\x1F]/g, '_')
    .trim();
  if (!clean) clean = 'Sheet';
  clean = clean.slice(0, 31);
  let candidate = clean;
  let idx = 1;
  while (usedNames.has(candidate)) {
    const suffix = `_${idx++}`;
    candidate = clean.slice(0, 31 - suffix.length) + suffix;
  }
  usedNames.add(candidate);
  return candidate;
}

function colLetter(colIndexZeroBased) {
  let n = colIndexZeroBased + 1;
  let s = '';
  while (n > 0) {
    const rem = (n - 1) % 26;
    s = String.fromCharCode(65 + rem) + s;
    n = Math.floor((n - 1) / 26);
  }
  return s;
}

function dosDateTime(date = new Date()) {
  const year = Math.max(1980, date.getFullYear());
  const dosTime = ((date.getHours() & 0x1f) << 11) |
    ((date.getMinutes() & 0x3f) << 5) |
    ((date.getSeconds() >> 1) & 0x1f);
  const dosDate = (((year - 1980) & 0x7f) << 9) |
    (((date.getMonth() + 1) & 0x0f) << 5) |
    (date.getDate() & 0x1f);
  return { dosTime, dosDate };
}

function buildZip(entries) {
  const { dosTime, dosDate } = dosDateTime();
  const localChunks = [];
  const centralChunks = [];
  let offset = 0;

  for (const entry of entries) {
    const nameBuf = Buffer.from(entry.name, 'utf8');
    const rawBuf = Buffer.isBuffer(entry.data) ? entry.data : Buffer.from(String(entry.data), 'utf8');
    const compBuf = zlib.deflateRawSync(rawBuf);
    const crc = crc32(rawBuf);

    // Local file header (30 bytes)
    const lfh = Buffer.alloc(30);
    lfh.writeUInt32LE(0x04034b50, 0);
    lfh.writeUInt16LE(20, 4); // version needed 2.0
    lfh.writeUInt16LE(0x0800, 6); // UTF-8 flag
    lfh.writeUInt16LE(8, 8); // deflate
    lfh.writeUInt16LE(dosTime, 10);
    lfh.writeUInt16LE(dosDate, 12);
    lfh.writeUInt32LE(crc, 14);
    lfh.writeUInt32LE(compBuf.length, 18);
    lfh.writeUInt32LE(rawBuf.length, 22);
    lfh.writeUInt16LE(nameBuf.length, 26);
    lfh.writeUInt16LE(0, 28);

    localChunks.push(lfh, nameBuf, compBuf);

    // Central directory header (46 bytes)
    const cdh = Buffer.alloc(46);
    cdh.writeUInt32LE(0x02014b50, 0);
    cdh.writeUInt16LE(20, 4);
    cdh.writeUInt16LE(20, 6);
    cdh.writeUInt16LE(0x0800, 8); // UTF-8 flag
    cdh.writeUInt16LE(8, 10); // deflate
    cdh.writeUInt16LE(dosTime, 12);
    cdh.writeUInt16LE(dosDate, 14);
    cdh.writeUInt32LE(crc, 16);
    cdh.writeUInt32LE(compBuf.length, 20);
    cdh.writeUInt32LE(rawBuf.length, 24);
    cdh.writeUInt16LE(nameBuf.length, 28);
    cdh.writeUInt16LE(0, 30);
    cdh.writeUInt16LE(0, 32);
    cdh.writeUInt16LE(0, 34);
    cdh.writeUInt16LE(0, 36);
    cdh.writeUInt32LE(0, 38);
    cdh.writeUInt32LE(offset, 42);

    centralChunks.push(cdh, nameBuf);
    offset += lfh.length + nameBuf.length + compBuf.length;
  }

  const centralDirBuf = Buffer.concat(centralChunks);
  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0);
  eocd.writeUInt16LE(0, 4);
  eocd.writeUInt16LE(0, 6);
  eocd.writeUInt16LE(entries.length, 8);
  eocd.writeUInt16LE(entries.length, 10);
  eocd.writeUInt32LE(centralDirBuf.length, 12);
  eocd.writeUInt32LE(offset, 16);
  eocd.writeUInt16LE(0, 20);

  return Buffer.concat([...localChunks, centralDirBuf, eocd]);
}

function resolveSeverityStyle(val) {
  const s = String(val || '').trim().toUpperCase();
  if (s === 'BLOCKER' || s === 'FAIL' || s === '禁止出圖') return 2;
  if (s === 'WARNING' || s === 'WARN' || s === '需複核') return 3;
  if (s === 'INFO' || s === 'MANUAL' || s === '待確認') return 4;
  if (s === 'PASS' || s === 'OK' || s === '可出圖') return 5;
  return 0;
}

/**
 * Write a multi-sheet OOXML .xlsx workbook with frozen headers, auto-filter, and severity styles.
 * @param {string} filePath
 * @param {Array<{name: string, columns: Array<{header: string, width?: number}>, rows: Array<Array<string|number>>, rowSeverityColIndex?: number}>} sheets
 */
export function writeXlsx(filePath, sheets) {
  const usedNames = new Set();
  const normalizedSheets = sheets.map((sh) => ({
    ...sh,
    safeName: sanitizeSheetName(sh.name, usedNames),
  }));

  // Shared strings table
  const sharedStrings = [];
  const stringMap = new Map();
  function internString(str) {
    const clean = sanitizeXmlText(str);
    if (stringMap.has(clean)) return stringMap.get(clean);
    const idx = sharedStrings.length;
    sharedStrings.push(clean);
    stringMap.set(clean, idx);
    return idx;
  }

  const sheetXmlFiles = normalizedSheets.map((sh, sIdx) => {
    const cols = sh.columns || [];
    const rows = sh.rows || [];
    const colCount = Math.max(cols.length, 1);
    const lastCol = colLetter(colCount - 1);
    const lastRow = rows.length + 1;

    const colsXml = cols.length
      ? `<cols>${cols.map((c, idx) => `<col min="${idx + 1}" max="${idx + 1}" width="${c.width || 18}" customWidth="1"/>`).join('')}</cols>`
      : '';

    const headerCells = cols.map((c, cIdx) => {
      const ref = `${colLetter(cIdx)}1`;
      const sId = internString(c.header || '');
      return `<c r="${ref}" t="s" s="1"><v>${sId}</v></c>`;
    }).join('');
    const headerRowXml = `<row r="1" ht="24" customHeight="1">${headerCells}</row>`;

    const bodyRowsXml = rows.map((row, rIdx) => {
      const excelRow = rIdx + 2;
      const sevStyle = typeof sh.rowSeverityColIndex === 'number'
        ? resolveSeverityStyle(row[sh.rowSeverityColIndex])
        : 0;

      const cellsXml = cols.map((_, cIdx) => {
        const ref = `${colLetter(cIdx)}${excelRow}`;
        const rawVal = cIdx < row.length ? row[cIdx] : '';
        const cellStyle = (typeof sh.rowSeverityColIndex === 'number' && cIdx === sh.rowSeverityColIndex && sevStyle !== 0)
          ? sevStyle
          : (resolveSeverityStyle(rawVal) !== 0 && cIdx === sh.rowSeverityColIndex ? resolveSeverityStyle(rawVal) : 0);

        if (typeof rawVal === 'number' && Number.isFinite(rawVal)) {
          return `<c r="${ref}" s="${cellStyle}"><v>${rawVal}</v></c>`;
        }
        const sId = internString(rawVal === null || rawVal === undefined ? '' : String(rawVal));
        return `<c r="${ref}" t="s" s="${cellStyle}"><v>${sId}</v></c>`;
      }).join('');
      return `<row r="${excelRow}">${cellsXml}</row>`;
    }).join('');

    const autoFilterXml = cols.length > 0 ? `<autoFilter ref="A1:${lastCol}${lastRow}"/>` : '';

    const xml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/relationships">
  <sheetViews>
    <sheetView workbookViewId="0">
      <pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/>
    </sheetView>
  </sheetViews>
  <sheetFormatPr defaultRowHeight="20"/>
  ${colsXml}
  <sheetData>${headerRowXml}${bodyRowsXml}</sheetData>
  ${autoFilterXml}
</worksheet>`;
    return { name: `xl/worksheets/sheet${sIdx + 1}.xml`, data: xml };
  });

  const sharedStringsXml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="${sharedStrings.length}" uniqueCount="${sharedStrings.length}">
${sharedStrings.map((s) => `  <si><t xml:space="preserve">${s}</t></si>`).join('\n')}
</sst>`;

  const stylesXml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
  <fonts count="6">
    <font><sz val="10"/><color rgb="FF0F172A"/><name val="Microsoft JhengHei"/></font>
    <font><b/><sz val="10"/><color rgb="FFFFFFFF"/><name val="Microsoft JhengHei"/></font>
    <font><b/><sz val="10"/><color rgb="FF991B1B"/><name val="Microsoft JhengHei"/></font>
    <font><b/><sz val="10"/><color rgb="FF92400E"/><name val="Microsoft JhengHei"/></font>
    <font><b/><sz val="10"/><color rgb="FF1E40AF"/><name val="Microsoft JhengHei"/></font>
    <font><b/><sz val="10"/><color rgb="FF166534"/><name val="Microsoft JhengHei"/></font>
  </fonts>
  <fills count="7">
    <fill><patternFill patternType="none"/></fill>
    <fill><patternFill patternType="gray125"/></fill>
    <fill><patternFill patternType="solid"><fgColor rgb="FF1E293B"/></patternFill></fill>
    <fill><patternFill patternType="solid"><fgColor rgb="FFFEE2E2"/></patternFill></fill>
    <fill><patternFill patternType="solid"><fgColor rgb="FFFEF3C7"/></patternFill></fill>
    <fill><patternFill patternType="solid"><fgColor rgb="FFDBEAFE"/></patternFill></fill>
    <fill><patternFill patternType="solid"><fgColor rgb="FFDCFCE7"/></patternFill></fill>
  </fills>
  <borders count="2">
    <border><left/><right/><top/><bottom/><diagonal/></border>
    <border>
      <left style="thin"><color rgb="FFE2E8F0"/></left>
      <right style="thin"><color rgb="FFE2E8F0"/></right>
      <top style="thin"><color rgb="FFE2E8F0"/></top>
      <bottom style="thin"><color rgb="FFE2E8F0"/></bottom>
      <diagonal/>
    </border>
  </borders>
  <cellStyleXfs count="1">
    <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>
  </cellStyleXfs>
  <cellXfs count="6">
    <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
    <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
    <xf numFmtId="0" fontId="2" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
    <xf numFmtId="0" fontId="3" fillId="4" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
    <xf numFmtId="0" fontId="4" fillId="5" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
    <xf numFmtId="0" fontId="5" fillId="6" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
  </cellXfs>
  <cellStyles count="1">
    <cellStyle name="Normal" xfId="0" builtinId="0"/>
  </cellStyles>
</styleSheet>`;

  const workbookXml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/relationships">
  <sheets>
${normalizedSheets.map((sh, i) => `    <sheet name="${sanitizeXmlText(sh.safeName)}" sheetId="${i + 1}" r:id="rId${i + 1}"/>`).join('\n')}
  </sheets>
</workbook>`;

  const workbookRelsXml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
${normalizedSheets.map((_, i) => `  <Relationship Id="rId${i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/relationships/worksheet" Target="worksheets/sheet${i + 1}.xml"/>`).join('\n')}
  <Relationship Id="rId${normalizedSheets.length + 1}" Type="http://schemas.openxmlformats.org/officeDocument/relationships/styles" Target="styles.xml"/>
  <Relationship Id="rId${normalizedSheets.length + 2}" Type="http://schemas.openxmlformats.org/officeDocument/relationships/sharedStrings" Target="sharedStrings.xml"/>
</Relationships>`;

  const rootRelsXml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/relationships/officeDocument" Target="xl/workbook.xml"/>
</Relationships>`;

  const contentTypesXml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
  <Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>
${normalizedSheets.map((_, i) => `  <Override PartName="/xl/worksheets/sheet${i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>`).join('\n')}
</Types>`;

  const entries = [
    { name: '[Content_Types].xml', data: contentTypesXml },
    { name: '_rels/.rels', data: rootRelsXml },
    { name: 'xl/workbook.xml', data: workbookXml },
    { name: 'xl/_rels/workbook.xml.rels', data: workbookRelsXml },
    { name: 'xl/styles.xml', data: stylesXml },
    { name: 'xl/sharedStrings.xml', data: sharedStringsXml },
    ...sheetXmlFiles,
  ];

  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  fs.writeFileSync(filePath, buildZip(entries));
}
