# 跨電腦通用圖面核對規則（`drawing-audit-rules`）

本規範為建築與結構圖面核對（Drawing QA/QC）之最高操作憲章，適用任何電腦、任何工作區與 AI 代理環境（Antigravity、Claude Code、Codex、Gemini CLI 或一般對話審圖）。執行詳細作業前，請依核對模式讀取 `skills/drawing-audit-suite/SKILL.md` 及對應手冊。

---

## 1. 三大核對模式路由表

| 模式 | 適用情境 | 必讀規格手冊（位於 `skills/drawing-audit-suite/`） | 對應設定檔範本 |
|---|---|---|---|
| **Mode A｜Revit 出圖前五層 QA/QC** | 已連接 `revit-mcp`，執行出圖前模型健康、門窗表對帳、視圖樣板、柱位／樓梯詳圖、圖紙索引、視埠重疊與**台灣《建築技術規則》檢討 (L5)** | [01-revit-pre-issue-qa.md](./skills/drawing-audit-suite/references/01-revit-pre-issue-qa.md)<br>[02-drawing-standards.md](./skills/drawing-audit-suite/references/02-drawing-standards.md)<br>[05-building-technical-regulations.md](./skills/drawing-audit-suite/references/05-building-technical-regulations.md) | `rules/tw-ar-dd.preset.json`<br>`rules/tw-permit-a.preset.json`<br>`rules/project-profile.template.json` |
| **Mode B｜CAD (DWG) vs Revit 結構圖模比對** | 核對最新版結構平面圖（DWG）與 Revit 結構模型，含座標對位、梁柱漏繪／偏移／斷面／雙層梁、改圖雲線、跨棟錯層 QA 與假陽性排除 | [03-cad-revit-structural-audit.md](./skills/drawing-audit-suite/references/03-cad-revit-structural-audit.md) | `rules/structural-cad-audit.template.json` |
| **Mode C｜無 MCP 通用審圖** | 未安裝 `revit-mcp` 之電腦、PDF／CAD／Excel 人工審圖或一般網頁 AI 對話 | [04-universal-drawing-checklist.md](./skills/drawing-audit-suite/references/04-universal-drawing-checklist.md) | 依專案現有標準與六維度檢核表執行 |

---

## 2. 最高唯讀與跨電腦安全鐵律

1. **核對階段零模型污染（絕對唯讀）**：
   - `batch_apply_view_template` 必設 `dryRun: true`、`skipIfSameTemplate: true`。
   - `align_titleblocks_on_sheets` 與 `position_viewports_on_sheet` 必設 `dryRun: true`。
   - `check_smoke_exhaust_windows` 必設 `colorize: false`；`check_exterior_wall_openings` 必設 `colorizeViolations: false`。
   - `check_beam_clear_height` 必設 `createMarkers: false`、`highlightInView: false`。
   - `analyze_floor_slopes` 必省略 `paramName`（不回寫模型參數）。
   - 核對完成後不得觸發 `save_document` 或留下標記／臨時文字／顏色覆寫。
2. **修改階段之元件保護邊界**（僅於使用者明確核准修正後適用）：
   - 嚴禁對 **Pinned 鎖定元件**、**多實例模型群組（Model Group）** 或 **端點接合鎖定（Join-locked）** 構件未經許可強制拆組、強制解除鎖定或刪除；此類項目應列為 `P0` 手動／群組編輯清單。
   - 任何批次幾何或參數寫入前，必須先以 `dryRun: true`（或等價預覽）驗證；若會產生新 Revit 警告或構件錯誤，立即回滾或停止並回報使用者。
3. **跨專案零硬編碼鐵律**：
   - 禁止寫死任何本機使用者路徑、特定專案之 `ElementId`、特定公司圖框名稱或特定分棟稱呼。
   - 所有視圖樣板、標註樣式、文字樣式、線型與圖框，一律先透過查詢工具依**名稱**比對取得當前專案之 `ElementId`。
4. **Revit MCP 呼叫與效能紀律**：
   - 呼叫 `audit_drawing_issue` 傳入 `sheetNumberPrefix` 時，**禁止省略連字號**（必須傳 `"AR1-"` 而非 `"AR1"`），避免前綴碰撞抓入 `AR10~AR13`。
   - 重型幾何／法規工具（`check_beam_clear_height`、`analyze_corridor_width`、`check_smoke_exhaust_windows`、`audit_stair_model`、`align_titleblocks_on_sheets`）**禁止並發呼叫**，須循序單一執行。
   - 執行 `check_beam_clear_height` **務必指定 `levels`**（每次 1~2 個代表樓層），禁止無條件掃描全棟高樓層導致佇列逾時。
   - 大型 MCP 輸出若寫入暫存檔，應直接複製到工作目錄 `raw/` 供腳本分析，避免大量原始 JSON 塞滿對話上下文。
5. **100% 實體來源誠實原則**：
   - 報告中所有元件 ID、座標、誤差、數量、規則判斷與工具狀態，必須嚴格來自實際讀取之檔案與工具輸出；未執行的檢核模組應明確標記為 `SKIPPED` 或 `未檢核`，禁止臆測或補齊未觀測數據。

---

## 3. 四級嚴重度分級與出圖簽核閘門

| 等級 | 定義與處置原則 | 典型觸發條件 |
|---|---|---|
| **`BLOCKER`** | **禁止出圖（發圖前須清零）** | 模型關鍵警告（同位置重複實體／冗餘房間／樓層重疊／樓梯高程違規）、圖框與專案資訊仍為佔位字、連結模型未載入、門窗漏標記或空白／重複標記、圖紙索引漏列或空圖紙、核心詳圖比例錯誤（如樓梯圖非 `1:50`）、樓梯淨高 `< 190 cm`、CAD 比對座標殘差 `> 5 mm` |
| **`WARNING`** | **高風險異常（須工程師複核或簽認豁免）** | 視埠外框重疊、圖框基準點偏移、跨棟用詞不一致、走廊淨寬 `< 1200 mm`、梁下淨高不足門檻（需確認設備夾層或管線空間）、自然排煙不足（需確認是否採機械排煙）、門窗表備註／五金／樓層位置差異、CAD vs Revit 梁柱偏移／斷面寬度差／實質漏繪 |
| **`INFO`** | **製圖品質優化（建議於整理期改善）** | 輕微偏離軸／稍微變形等低風險警告、圖名標點後多餘空白、專案內疑似測試／錯字視圖樣板（`test`/`copy`） |
| **`FALSE_POSITIVE`** | **圖面表達差異（記錄原因、免列入待修）** | 雙線牆梁／連續壁半寬偏心與對側假漏繪、桁架總編號 vs Revit 上下弦家族命名、CAD 該層未繪柱框導致之多餘柱、詳圖放大框重複線段、啟發式文字鄰近歸屬誤判、柱心／牆心短接段（`Stub`） |

---

## 4. 跨電腦環境自動降級機制

1. **Level 1（完整自動化）**：偵測到 `revit-mcp` 且本機具 Node.js（v18+）→ 依 Mode A / Mode B 進行唯讀採樣，並以 `scripts/audit-engine.mjs` 產出離線互動 HTML (`qa-report.html`)、6 工作表 Excel 簽核表 (`qa-signoff.xlsx`)、結構化 JSON 與 Markdown 摘要。
2. **Level 2（離線檔案分析）**：無 `revit-mcp`，但具 DWG／PDF／Excel／匯出明細表 → 執行 CAD/PDF/明細表比對（參考 Mode B 圖層與幾何規則及 Mode C 跨表對帳），產出同等四級 Markdown 報告與調整清單。
3. **Level 3（純人工與通用對話審圖）**：僅有截圖、圖面 PDF 或文字描述 → 逐項套用 `04-universal-drawing-checklist.md` 六維度檢核表產出待澄清與待修清單。

---

## 5. 專案設定檔優先順序

1. 若目標專案內已配置專屬規則 JSON（例如由 `rules/project-profile.template.json` 或 `rules/structural-cad-audit.template.json` 衍生），**優先採用專案設定檔**，並先以 `node <SKILL_DIR>/scripts/validate-rules.mjs <rules.json>` 驗證語法與正規表達式。
2. 若無專案設定檔，依圖說階段選擇內建預設範本（台灣細設 `tw-ar-dd.preset.json` 或建照 `tw-permit-a.preset.json`）。
3. 預設範本中屬專案高度相依之欄位（如 `expectedTitleblockNames`、`buildingTermMismatches`、`beamClearHeightLevels`、`smokeExhaustLevels`）預設留空；執行前應主動詢問或先由模型實況探勘取得，**未設定時跳過該子項並於報告註記「未設定專案規則」**，不得製造假性失敗。

---

## 6. 標準交付報告必備架構

每次完成圖面核對，交付給使用者的報告（無論 HTML/XLSX 或 Markdown）皆須包含以下 6 個區塊：
1. **核對範圍與基準快照**：專案名／檔名、適用規則檔、版本／切層範圍、模型構件快照與警示數、座標校正殘差（若為 CAD 比對）。
2. **執行狀態與覆蓋率**：各檢核模組狀態（`RAN` / `SKIPPED`）、實體歸戶覆蓋率（如 `Revit 100% 歸戶`）。
3. **量化總覽儀表板**：`BLOCKER` / `WARNING` / `INFO` / `FALSE_POSITIVE` 計數、圖紙準備度或各樓層分區統計表。
4. **分級待修正明細**：每筆問題必含 `編號`、`等級`、`圖號／樓層／網格位置`、`ViewId / ElementId`、`差異摘要`、`具體建議處置`。
5. **假陽性排除說明**：顯式列出已過濾之圖面表達差異與判斷依據，避免設計團隊重複查核。
6. **手動調整優先路線圖**（適用結構或大量修改任務）：依 `P0`（Pinned／Model Group／Join-locked 優先於 UI 調整）→ `P1`（關鍵結構柱／主構件）→ `P2`（特殊幾何／弧形／坡道／雙層構件需設計確認）→ `P3`（可忽略項目）排序。
