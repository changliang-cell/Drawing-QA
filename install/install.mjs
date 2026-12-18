#!/usr/bin/env node
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PACKAGE_ROOT = path.resolve(__dirname, '..');
const SKILL_SRC = path.join(PACKAGE_ROOT, 'skills', 'drawing-audit-suite');

function printUsage() {
  console.log(`用法: node install.mjs --target <模式> [選項]

必要參數:
  --target <模式>       antigravity-plugin | antigravity-skill | claude | codex | project

選用參數:
  --project-path <路徑> --target project 時必填，指定目標專案根目錄
  --force               允許覆蓋專案目錄下既有的 AGENTS.md
  --dry-run             只顯示預計執行動作，不實際寫入檔案
  --home-override <路徑> 覆寫使用者家目錄路徑（供測試或自訂配置目錄使用）
  -h, --help            顯示本說明`);
}

function parseArgs(argv) {
  const opts = {
    target: '',
    projectPath: '',
    force: false,
    dryRun: false,
    homeOverride: '',
    help: false,
  };
  for (let i = 2; i < argv.length; i++) {
    const a = argv[i];
    if (a === '-h' || a === '--help') {
      opts.help = true;
    } else if (a === '--force') {
      opts.force = true;
    } else if (a === '--dry-run') {
      opts.dryRun = true;
    } else if (a === '--target') {
      opts.target = argv[++i] || '';
    } else if (a === '--project-path') {
      opts.projectPath = argv[++i] || '';
    } else if (a === '--home-override') {
      opts.homeOverride = argv[++i] || '';
    } else {
      throw new Error(`未知參數: ${a}`);
    }
  }
  return opts;
}

function copyTreeSafe(srcDir, dstDir, dryRun) {
  if (dryRun) {
    console.log(`[DryRun] 將複製資料夾: ${srcDir} -> ${dstDir}`);
    return;
  }
  fs.rmSync(dstDir, { recursive: true, force: true });
  fs.mkdirSync(path.dirname(dstDir), { recursive: true });
  fs.cpSync(srcDir, dstDir, { recursive: true });
  console.log(`[OK] 已安裝: ${dstDir}`);
}

function copyFileSafe(srcFile, dstFile, { allowOverwrite, dryRun }) {
  if (fs.existsSync(dstFile) && !allowOverwrite) {
    console.log(`[SKIP] 目標已存在且未指定 --force，保留現有檔案: ${dstFile}`);
    return;
  }
  if (dryRun) {
    console.log(`[DryRun] 將複製檔案: ${srcFile} -> ${dstFile}`);
    return;
  }
  fs.mkdirSync(path.dirname(dstFile), { recursive: true });
  fs.copyFileSync(srcFile, dstFile);
  console.log(`[OK] 已寫入: ${dstFile}`);
}

function main() {
  let opts;
  try {
    opts = parseArgs(process.argv);
  } catch (err) {
    console.error(`錯誤: ${err.message}`);
    printUsage();
    process.exit(1);
  }

  if (opts.help) {
    printUsage();
    process.exit(0);
  }

  const validTargets = new Set(['antigravity-plugin', 'antigravity-skill', 'claude', 'codex', 'project']);
  if (!validTargets.has(opts.target)) {
    console.error(`錯誤: 無效或未指定 --target (${opts.target || '空白'})`);
    printUsage();
    process.exit(1);
  }

  if (!fs.existsSync(SKILL_SRC)) {
    console.error(`錯誤: 找不到技能資料夾 ${SKILL_SRC}`);
    process.exit(1);
  }

  const homeDir = opts.homeOverride ? path.resolve(opts.homeOverride) : os.homedir();

  switch (opts.target) {
    case 'antigravity-plugin': {
      const dest = path.join(homeDir, '.gemini', 'config', 'plugins', 'drawing-audit-rules');
      if (opts.dryRun) {
        console.log(`[DryRun] 將安裝完整 Plugin 套件至: ${dest}`);
      } else {
        fs.rmSync(dest, { recursive: true, force: true });
        fs.mkdirSync(dest, { recursive: true });
        for (const item of ['plugin.json', 'AGENTS.md', 'GEMINI.md', 'CLAUDE.md', 'README.md', 'rules', 'skills']) {
          const srcPath = path.join(PACKAGE_ROOT, item);
          if (fs.existsSync(srcPath)) {
            fs.cpSync(srcPath, path.join(dest, item), { recursive: true });
          }
        }
        console.log(`[OK] 已安裝 Antigravity Plugin: ${dest}`);
      }
      break;
    }
    case 'antigravity-skill': {
      const dest = path.join(homeDir, '.gemini', 'config', 'skills', 'drawing-audit-suite');
      copyTreeSafe(SKILL_SRC, dest, opts.dryRun);
      break;
    }
    case 'claude': {
      const dest = path.join(homeDir, '.claude', 'skills', 'drawing-audit-suite');
      copyTreeSafe(SKILL_SRC, dest, opts.dryRun);
      break;
    }
    case 'codex': {
      const dest = path.join(homeDir, '.codex', 'skills', 'drawing-audit-suite');
      copyTreeSafe(SKILL_SRC, dest, opts.dryRun);
      break;
    }
    case 'project': {
      if (!opts.projectPath) {
        console.error('錯誤: --target project 時必須提供 --project-path');
        process.exit(1);
      }
      const projRoot = path.resolve(opts.projectPath);
      if (!fs.existsSync(projRoot)) {
        console.error(`錯誤: 目標專案目錄不存在: ${projRoot}`);
        process.exit(1);
      }
      const skillDest = path.join(projRoot, '.agents', 'skills', 'drawing-audit-suite');
      copyTreeSafe(SKILL_SRC, skillDest, opts.dryRun);
      const agentsSrc = path.join(PACKAGE_ROOT, 'AGENTS.md');
      const agentsDest = path.join(projRoot, 'AGENTS.md');
      copyFileSafe(agentsSrc, agentsDest, { allowOverwrite: opts.force, dryRun: opts.dryRun });
      break;
    }
  }

  console.log('\n完成。若欲驗證規則檔格式，請執行：');
  console.log(`  node "${path.join(PACKAGE_ROOT, 'skills', 'drawing-audit-suite', 'scripts', 'validate-rules.mjs')}"`);
}

main();
