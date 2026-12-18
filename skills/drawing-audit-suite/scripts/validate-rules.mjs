#!/usr/bin/env node
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

function toRegex(patternStr) {
  if (!patternStr) return null;
  let flags = '';
  let src = String(patternStr);
  if (src.startsWith('(?i)')) {
    flags = 'i';
    src = src.slice(4);
  }
  return new RegExp(src, flags);
}

function assertPositiveNumber(errors, fieldPath, val) {
  if (typeof val !== 'number' || Number.isNaN(val) || val <= 0) {
    errors.push(`${fieldPath} 必須為大於 0 的數字（目前為 ${JSON.stringify(val)}）`);
  }
}

function assertRegexField(errors, fieldPath, val, required = false) {
  if (val === undefined || val === null || val === '') {
    if (required) errors.push(`缺少必填正規表達式欄位 ${fieldPath}`);
    return;
  }
  try {
    toRegex(val);
  } catch (err) {
    errors.push(`${fieldPath} 正規表達式語法錯誤 (${err.message}): ${val}`);
  }
}

function validatePreIssueQaProfile(obj) {
  const errors = [];
  const requiredKeys = [
    'profileName',
    'sheetPrefixPattern',
    'indexScheduleNames',
    'requiredProjectInfoFields',
    'warningSeverityRules',
    'seriesRules',
    'doorWindowAuditConfig',
    'regulatoryThresholds',
  ];
  for (const k of requiredKeys) {
    if (obj[k] === undefined) errors.push(`缺少必要欄位: ${k}`);
  }

  assertRegexField(errors, 'sheetPrefixPattern', obj.sheetPrefixPattern, true);
  assertRegexField(errors, 'deprecatedSheetPattern', obj.deprecatedSheetPattern, false);

  if (obj.seriesRules && typeof obj.seriesRules === 'object') {
    for (const [seriesName, cfg] of Object.entries(obj.seriesRules)) {
      assertRegexField(errors, `seriesRules.${seriesName}.sheetPattern`, cfg.sheetPattern, true);
      if (cfg.expectedScale !== undefined) {
        assertPositiveNumber(errors, `seriesRules.${seriesName}.expectedScale`, cfg.expectedScale);
      }
      if (cfg.allowedScales !== undefined) {
        if (!Array.isArray(cfg.allowedScales) || cfg.allowedScales.length === 0) {
          errors.push(`seriesRules.${seriesName}.allowedScales 必須為非空數字陣列`);
        } else {
          cfg.allowedScales.forEach((sc, idx) =>
            assertPositiveNumber(errors, `seriesRules.${seriesName}.allowedScales[${idx}]`, sc));
        }
      }
    }
  }

  if (Array.isArray(obj.dirtyViewTemplatePatterns)) {
    obj.dirtyViewTemplatePatterns.forEach((pat, idx) =>
      assertRegexField(errors, `dirtyViewTemplatePatterns[${idx}]`, pat, true));
  }

  if (obj.namingRules) {
    assertRegexField(errors, 'namingRules.punctuationSpacePattern', obj.namingRules.punctuationSpacePattern, false);
    assertRegexField(errors, 'namingRules.doubleSpacePattern', obj.namingRules.doubleSpacePattern, false);
    assertRegexField(errors, 'namingRules.multiFloorSeparatorPattern', obj.namingRules.multiFloorSeparatorPattern, false);
  }

  if (obj.doorWindowAuditConfig) {
    for (const kind of ['door', 'window']) {
      if (!obj.doorWindowAuditConfig[kind]) {
        errors.push(`doorWindowAuditConfig 缺少 ${kind}`);
      } else {
        assertRegexField(errors, `doorWindowAuditConfig.${kind}.legendNamesPattern`, obj.doorWindowAuditConfig[kind].legendNamesPattern, true);
      }
    }
  }

  if (obj.regulatoryThresholds) {
    for (const numKey of [
      'stairMinHeadroomCm',
      'stairMaxRiserGeneralCm',
      'stairMaxRiserAccessibleCm',
      'stairMinTreadCm',
      'beamMinClearHeightMm',
      'corridorMinWidthMm',
    ]) {
      if (obj.regulatoryThresholds[numKey] !== undefined) {
        assertPositiveNumber(errors, `regulatoryThresholds.${numKey}`, obj.regulatoryThresholds[numKey]);
      }
    }
  }

  if (obj.buildingCodeConfig) {
    const bc = obj.buildingCodeConfig;
    const validProfiles = new Set([
      'residential',
      'office_commercial',
      'assembly_mall',
      'school',
      'hospital',
      'factory_warehouse',
    ]);
    if (bc.occupancyProfile !== undefined && !validProfiles.has(bc.occupancyProfile)) {
      errors.push(`buildingCodeConfig.occupancyProfile 無效 (${bc.occupancyProfile})，允許值為: ${[...validProfiles].join(', ')}`);
    }
    if (bc.article33Column !== undefined && (!Number.isInteger(bc.article33Column) || bc.article33Column < 1 || bc.article33Column > 4)) {
      errors.push(`buildingCodeConfig.article33Column 必須為 1~4 的整數（目前為 ${JSON.stringify(bc.article33Column)}）`);
    }
    if (bc.parkingUsageCategory !== undefined && (!Number.isInteger(bc.parkingUsageCategory) || bc.parkingUsageCategory < 1 || bc.parkingUsageCategory > 4)) {
      errors.push(`buildingCodeConfig.parkingUsageCategory 必須為 1~4 的整數（目前為 ${JSON.stringify(bc.parkingUsageCategory)}）`);
    }
    for (const numKey of [
      'roomMinClearHeightCm',
      'classroomMinClearHeightCm',
      'stairMinRailingHeightCm',
      'guardrailMinHeightCm',
      'guardrailHighRiseMinHeightCm',
      'highRiseFloorElevationM',
      'daylightSillCutoffCm',
      'exteriorOpeningMinBoundaryDistM',
      'exteriorFireSetback1HrM',
      'exteriorFireSetbackHalfHrM',
      'windowSillSafetyLowRiseCm',
      'windowSillSafetyHighRiseCm',
      'parkingStandardWidthCm',
      'parkingStandardLengthCm',
      'parkingAccessibleWidthCm',
      'parkingAccessibleLengthCm',
      'parkingMinClearHeightCm',
      'parkingLoadingClearHeightCm',
      'parkingBusClearHeightCm',
      'corridorDoubleSidedMinWidthMm',
      'corridorSingleSidedMinWidthMm',
      'smokeWindowRoomAreaThresholdM2',
      'smokeZoneMaxAreaM2',
      'smokeZoneBandHeightCm',
      'windowlessFloorAreaThresholdM2',
      'sanitaryAreaPerPersonM2',
      'accessibleEntranceDoorMinWidthCm',
      'accessibleInteriorDoorMinWidthCm',
      'rampMinWidthCm',
    ]) {
      if (bc[numKey] !== undefined) {
        assertPositiveNumber(errors, `buildingCodeConfig.${numKey}`, bc[numKey]);
      }
    }
    for (const ratioKey of [
      'daylightGeneralRatio',
      'daylightClassroomRatio',
      'accessibleParkingMinRatio',
      'smokeWindowMinAreaRatio',
      'windowlessFloorOpeningRatio',
      'sanitaryMaleRatio',
      'rampMaxSlopeRatio',
    ]) {
      if (bc[ratioKey] !== undefined) {
        const val = bc[ratioKey];
        if (typeof val !== 'number' || Number.isNaN(val) || val <= 0 || val > 1) {
          errors.push(`buildingCodeConfig.${ratioKey} 必須為介於 (0, 1] 的比例數值（目前為 ${JSON.stringify(val)}）`);
        }
      }
    }
    if (bc.stairFinishAllowanceCm !== undefined && (typeof bc.stairFinishAllowanceCm !== 'number' || Number.isNaN(bc.stairFinishAllowanceCm) || bc.stairFinishAllowanceCm < 0)) {
      errors.push(`buildingCodeConfig.stairFinishAllowanceCm 必須為 >= 0 的數字（目前為 ${JSON.stringify(bc.stairFinishAllowanceCm)}）`);
    }
  }

  return { schema: 'pre-issue-qa', errors };
}

function validateStructuralCadAudit(obj) {
  const errors = [];
  const requiredKeys = [
    'profileName',
    'cadLayerPatterns',
    'alignment',
    'beamMatching',
    'columnMatching',
    'modelQaChecks',
    'falsePositiveRules',
  ];
  for (const k of requiredKeys) {
    if (obj[k] === undefined) errors.push(`缺少必要欄位: ${k}`);
  }

  if (obj.cadLayerPatterns && typeof obj.cadLayerPatterns === 'object') {
    for (const [k, pat] of Object.entries(obj.cadLayerPatterns)) {
      assertRegexField(errors, `cadLayerPatterns.${k}`, pat, true);
    }
  }

  if (obj.alignment) {
    assertPositiveNumber(errors, 'alignment.maxResidualMm', obj.alignment.maxResidualMm);
    assertPositiveNumber(errors, 'alignment.abortResidualMm', obj.alignment.abortResidualMm);
    if (obj.alignment.maxResidualMm >= obj.alignment.abortResidualMm) {
      errors.push('alignment.maxResidualMm 必須小於 alignment.abortResidualMm');
    }
  }

  if (obj.beamMatching) {
    for (const numKey of [
      'minSegmentLengthMm',
      'alignPerpTolMm',
      'angleTolDeg',
      'arcAngleTolDeg',
      'arcMidDistTolMm',
      'endpointSlackMm',
      'coverThreshold',
      'movedMaxPerpMm',
      'movedAngleTolDeg',
      'movedMinOverlapRatio',
      'rcWidthTolCm',
      'foundationMinDepthCm',
      'stubMaxLengthMm',
    ]) {
      assertPositiveNumber(errors, `beamMatching.${numKey}`, obj.beamMatching[numKey]);
    }
    if (obj.beamMatching.coverThreshold > 1) {
      errors.push('beamMatching.coverThreshold 必須 <= 1');
    }
    assertRegexField(errors, 'beamMatching.foundationBeamPrefixPattern', obj.beamMatching.foundationBeamPrefixPattern, true);
  }

  if (obj.columnMatching) {
    assertPositiveNumber(errors, 'columnMatching.centerTolMm', obj.columnMatching.centerTolMm);
    assertPositiveNumber(errors, 'columnMatching.sizeTolCm', obj.columnMatching.sizeTolCm);
  }

  if (obj.modelQaChecks) {
    assertPositiveNumber(errors, 'modelQaChecks.highZOffsetThresholdCm', obj.modelQaChecks.highZOffsetThresholdCm);
    assertPositiveNumber(errors, 'modelQaChecks.misleveledBeamThresholdMm', obj.modelQaChecks.misleveledBeamThresholdMm);
  }

  if (!Array.isArray(obj.falsePositiveRules) || obj.falsePositiveRules.length === 0) {
    errors.push('falsePositiveRules 必須為非空陣列');
  }

  return { schema: 'structural-cad-audit', errors };
}

function validateFile(filePath) {
  let obj;
  try {
    const raw = fs.readFileSync(filePath, 'utf8').replace(/^\uFEFF/, '');
    obj = JSON.parse(raw);
  } catch (err) {
    return { file: path.basename(filePath), schema: 'unknown', ok: false, errors: [`JSON 解析失敗: ${err.message}`] };
  }

  const isStructural = obj.cadLayerPatterns !== undefined || obj.beamMatching !== undefined;
  const { schema, errors } = isStructural
    ? validateStructuralCadAudit(obj)
    : validatePreIssueQaProfile(obj);

  return {
    file: path.basename(filePath),
    profileName: obj.profileName || '-',
    schema,
    ok: errors.length === 0,
    errors,
  };
}

function main() {
  const args = process.argv.slice(2);
  let targets = [];
  if (args.length > 0) {
    targets = args.map((p) => path.resolve(p));
  } else {
    const rulesDir = path.join(__dirname, '..', 'rules');
    targets = fs.readdirSync(rulesDir)
      .filter((f) => f.endsWith('.json'))
      .sort()
      .map((f) => path.join(rulesDir, f));
  }

  if (targets.length === 0) {
    console.error('找不到任何規則 JSON 檔案。');
    process.exit(1);
  }

  let allOk = true;
  for (const t of targets) {
    const res = validateFile(t);
    if (res.ok) {
      console.log(`PASS | ${res.file} | ${res.schema} | ${res.profileName}`);
    } else {
      allOk = false;
      console.error(`FAIL | ${res.file} | ${res.schema}`);
      for (const e of res.errors) console.error(`  - ${e}`);
    }
  }

  if (!allOk) process.exit(1);
  console.log(`\n全部 ${targets.length} 個規則檔驗證通過。`);
}

main();
