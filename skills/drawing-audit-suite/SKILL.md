---
name: drawing-audit-suite
description: >-
  跨電腦可移植建築與結構圖面核對技能套件，涵蓋三大模式：(1) Revit 出圖前四層 QA/QC（模型健康與台灣法規預檢、門窗表與明細表對帳、
  視圖樣板與柱位放樣／樓梯詳圖標準、圖紙索引與視埠重疊檢查，產出離線 HTML 儀表板與 Excel 簽核表）；
  (2) CAD (DWG) vs Revit 結構圖模比對（網格座標校正、圖層全盤點、梁柱漏繪／偏移／斷面／雙層梁、錯層 QA 與假陽性排除、P0~P3 手動清單）；
  (3) 無 MCP 通用審圖規範（適用 PDF、CAD、Excel、人工審圖與任何 AI 對話）。
  當使用者提到圖面核對、出圖前檢核、QA/QC、門窗表對帳、柱位放樣、樓梯詳圖、CAD 與 Revit 比對、結構梁柱核對、PDF 審圖或跨電腦套用檢核規則時啟用此技能。
---

# 跨電腦通用圖面核對技能套件（`drawing-audit-suite`）

本技能提供**零硬編碼路徑、跨專案可配置、唯讀安全優先**的完整圖面核對標準與工具鏈，適用於任何裝有 Antigravity、Claude Code、Codex、Gemini CLI 或一般對話環境的電腦。

> **執行前必守原則**：核對階段一律**唯讀、零模型污染**；涉及專案圖框、圖號前綴、樣板名稱與樓層列表時，先由專案設定檔或實際模型查詢取得，不得直接套用他案寫死之 `ElementId` 或路徑。

---

## 1. 資源索引與模式路由表

| 核對模式 | 必讀參考手冊 | 對應規則範本／引擎 |
|---|---|---|
| **Mode A｜Revit 出圖前五層 QA/QC + 技術規則** | [01-revit-pre-issue-qa.md](./references/01-revit-pre-issue-qa.md)<br>[02-drawing-standards.md](./references/02-drawing-standards.md)<br>[05-building-technical-regulations.md](./references/05-building-technical-regulations.md) | [tw-ar-dd.preset.json](./rules/tw-ar-dd.preset.json)（細設 `AR`）<br>[tw-permit-a.preset.json](./rules/tw-permit-a.preset.json)（建照 `A`）<br>[project-profile.template.json](./rules/project-profile.template.json)（空白新案）<br>[audit-engine.mjs](./scripts/audit-engine.mjs) |
| **Mode B｜CAD (DWG) vs Revit 結構圖模比對** | [03-cad-revit-structural-audit.md](./references/03-cad-revit-structural-audit.md) | [structural-cad-audit.template.json](./rules/structural-cad-audit.template.json) |
| **Mode C｜無 MCP 通用審圖（PDF / CAD / Excel / 人工）** | [04-universal-drawing-checklist.md](./references/04-universal-drawing-checklist.md) | 通用六維度檢核表與對話提示詞範本 |

### 內附零相依 Node.js 工具（位於 `./scripts/`）
* [spatial-resolver.mjs](./scripts/spatial-resolver.mjs)：樓層、多區/斜向軸網有限線段距離、房間邊界與元件資訊空間解析器。
* [extract-unresolved-ids.mjs](./scripts/extract-unresolved-ids.mjs)：待空間反查之異常元件 ID 精簡提取工具。
* [audit-engine.mjs](./scripts/audit-engine.mjs)：五層 QA/QC 與技術規則主檢核引擎（預設將問題轉譯為人話空間位置並隱藏 ElementId，可選 `--show-ids`）。
* [html-reporter.mjs](./scripts/html-reporter.mjs)：產出 100% 離線單檔互動儀表板 `qa-report.html`（支援樓層／空間／軸網篩選與搜尋）。
* [xlsx-writer.mjs](./scripts/xlsx-writer.mjs)：產出 6 工作表 OOXML `.xlsx` 簽核追蹤表 `qa-signoff.xlsx`（含 `05_技術規則檢討`）。
* [validate-rules.mjs](./scripts/validate-rules.mjs)：規則 JSON 語法、必要欄位與正規表達式驗證器。
* [verify-audit.mjs](./scripts/verify-audit.mjs)：引擎端到端合成測試、空間定位與無 ID 洩漏及 XML 完整性驗證。

---

## 2. 標準五步執行流程（SOP）

### Step 1：判斷環境能力與核對模式
1. 確認使用者需求屬於 **Mode A（建築/出圖前 QA）**、**Mode B（CAD vs Revit 結構比對）**、**Mode C（無 MCP 通用審圖）** 或多模式組合。
2. 盤點本機可用工具並套用自動降級：
   * 有 `revit-mcp` + Node.js（v18+）→ 完整唯讀採樣 + 自動引擎報表（Level 1）。
   * 無 `revit-mcp` 但有 DWG / PDF / Excel → 離線解析或視覺逐圖比對（Level 2）。
   * 僅有截圖或人工描述 → 套用 `04-universal-drawing-checklist.md`（Level 3）。

### Step 2：載入與驗證專案規則檔（`<SKILL_DIR>` 表本技能所在資料夾）
1. 檢查目標工作區或專案目錄是否已有自訂規則 JSON；若無，依階段選擇 `./rules/tw-ar-dd.preset.json`、`./rules/tw-permit-a.preset.json` 或 `./rules/structural-cad-audit.template.json`。
2. 執行規則驗證：
   ```bash
   node "<SKILL_DIR>/scripts/validate-rules.mjs" "<RULES_JSON_PATH>"
   ```
3. 若使用預設範本，請先對照模型實況（如 `get_project_info`、`get_titleblocks`、`get_all_levels`、`get_view_templates`）向使用者確認圖框名稱、圖號前綴與需檢查之法規樓層，再行採樣。

### Step 3：唯讀採集資料（禁止修改或存檔）
* **Mode A**：依 [01-revit-pre-issue-qa.md](./references/01-revit-pre-issue-qa.md) 建立 `<runDir>/raw/`、`raw/template_checks/`、`screenshots/`、`report/`，先採 **Layer 0 空間定位基準**（樓層、軸網、房間與門窗座標），再循序採樣五層 JSON 與執行 `extract-unresolved-ids.mjs` 補齊 `element_locations.json`，重型法規／幾何呼叫禁止並發，`audit_drawing_issue` 必傳含連字號前綴（如 `"AR1-"`）。
* **Mode B**：依 [03-cad-revit-structural-audit.md](./references/03-cad-revit-structural-audit.md) 取得全棟快照與 100% 構件歸戶、以網格校正座標（殘差 `≤ 2.0 mm`；`> 5.0 mm` 中止）並完整掃描 DWG 圖層。
* **Mode C**：依 [04-universal-drawing-checklist.md](./references/04-universal-drawing-checklist.md) 取得圖號目錄、平面／立剖／詳圖與明細表進行六維度交互勾稽。

### Step 4：產出結構化報告與簽核表
* **Mode A**：執行零相依檢核引擎：
  ```bash
  node "<SKILL_DIR>/scripts/audit-engine.mjs" --input "<runDir>/raw" --rules "<RULES_JSON_PATH>" --out "<runDir>/report"
  ```
  並依嚴重度挑出關鍵異常圖紙執行 `capture_view_image`，加上 `--screenshots "<runDir>/screenshots"` 重跑引擎將畫面內嵌進 `qa-report.html`。
* **Mode B / C**：依 `AGENTS.md` 六大標準區塊輸出量化總表、分級待修正明細、假陽性排除清單與 `P0~P3` 手動調整優先路線圖。

### Step 5：視覺驗收與安全修正引導
1. 對排版異常、重疊或爭議位置（含門窗 `FL`／台度標註、柱位放樣純淨度、樓梯淨高與接圖註記、結構錯層／斜撐位置）進行截圖目視複核。
2. 若使用者授權接續修正：必須將 **Pinned 鎖定構件**、**多實例 Model Group** 與 **Join-locked 端點接合鎖定** 列為 `P0` UI 人工／群組編輯指引，其餘可安全批次修改者一律先跑 `dryRun: true` 確認零新增警示後始得執行。
