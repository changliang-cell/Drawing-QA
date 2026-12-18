# Mode A｜Revit 出圖前五層標準化 QA/QC 與技術規則檢核手冊

本手冊定義透過 `revit-mcp` 與內建離線引擎（`audit-engine.mjs`）執行 Revit 出圖前全模型與圖紙五層唯讀 QA/QC 之完整作業標準。相關建築製圖細部規則與技術規則法規對照請併參 [02-drawing-standards.md](./02-drawing-standards.md) 與 [05-building-technical-regulations.md](./05-building-technical-regulations.md)。

---

## 0. 唯讀安全鐵律與 MCP 參數白名單

執行本手冊所有採樣步驟時，**絕對不可修改、寫入或儲存 Revit 模型**：

| MCP 工具 | 強制唯讀參數 | 禁止事項 |
|---|---|---|
| `batch_apply_view_template` | `dryRun: true`, `skipIfSameTemplate: true` | 嚴禁設為 `dryRun: false` |
| `align_titleblocks_on_sheets` | `dryRun: true` | 嚴禁實際搬移圖框 |
| `position_viewports_on_sheet` | `dryRun: true` | 嚴禁實際移動視埠 |
| `check_smoke_exhaust_windows` | `colorize: false` | 嚴禁套用視圖顏色覆寫 |
| `check_exterior_wall_openings` | `colorizeViolations: false` | 嚴禁套用視圖顏色覆寫 |
| `analyze_floor_slopes` | **省略 `paramName`** | 嚴禁回寫參數至模型 |
| `check_beam_clear_height` | `createMarkers: false`, `highlightInView: false` | **必須指定 `levels`**（每次 1~2 層），嚴禁省略掃全棟 |
| `audit_drawing_issue` | `sheetNumberPrefix` 必帶連字號（如 `"AR1-"`、`"A2-"`） | 禁止只傳 `"AR1"`（會誤抓 `AR10~AR13` 造成重複或爆量） |

### 佇列與上下文保護規則
1. **重型檢核循序單一呼叫**：`check_beam_clear_height`、`analyze_corridor_width`、`check_smoke_exhaust_windows`、`audit_stair_model`、`align_titleblocks_on_sheets` 禁止與其他 MCP 工具並發呼叫，避免塞爆 Revit 主執行緒佇列。
2. **大型輸出直接落地複製**：當 `call_mcp_tool` 回傳暫存輸出檔路徑時，直接複製至 `<runDir>/raw/` 對應檔名，勿將數十 KB 的原始 JSON 讀入對話上下文。

---

## 1. 專案設定檔與覆蓋參數

預設範本位於 `../rules/`（可依專案複製修改後透過 `--rules` 指定）：
* **`tw-ar-dd.preset.json`**：台灣細部設計圖（`AR` 系列）預設範本。
* **`tw-permit-a.preset.json`**：台灣建造執照圖（`A` 系列）預設範本。
* **`project-profile.template.json`**：空白新專案起手範本，含各欄位說明。

**跨專案自訂建議（動手採樣前先探勘確認）**：
1. 先跑 `get_titleblocks`、`get_view_templates`、`list_schedules`、`get_all_levels`，確認當前專案的實際圖框類型名稱、索引表名稱、樣板名稱與樓層清單。
2. 將實測名稱填入專案設定檔的 `expectedTitleblockNames`、`indexScheduleNames`、`seriesRules.*.expectedTemplates`、`regulatoryThresholds.beamClearHeightLevels`、`smokeExhaustLevels` 及 `buildingCodeConfig.occupancyProfile`。
3. 如僅需抽檢單一圖號系列，執行 `audit-engine.mjs` 時可附加 `--prefix "^AR5-"` 等正規表達式覆寫。

---

## 2. 標準五層採集作業流程（SOP）

### Step 1：建立當次檢核工作目錄
於專案專屬工作目錄 `<runDir>` 下建立四個子資料夾（建議命名 `<Project>_<Stage>_<YYYYMMDD>`）：
* `raw/`：存放所有 MCP 唯讀原始 JSON。
* `raw/template_checks/`：存放各圖紙系列樣板 `dryRun` 檢核輸出。
* `screenshots/`：存放視覺 QC 擷取圖片（檔名 `<SheetNumber>.png`）。
* `report/`：存放引擎輸出的 `qa-report.html`、`qa-signoff.xlsx`、`qa-summary.md`、`qa-result.json`。

### Step 2：依「空間定位基準＋五層架構」採集唯讀資料

#### Layer 0｜空間定位基準（必採，唯讀）
為讓報告自動顯示「樓層｜空間房間｜軸網交點｜圖紙視圖名稱」並隱藏生硬元件編號：
1. `get_all_levels` → `raw/levels.json`
2. `get_all_grids` → `raw/grids.json`
3. `get_door_window_coordinates(category: "全部", includeLinks: false, maxCount: 5000)` → `raw/door_window_coords.json`
4. 對主要樓層呼叫 `get_rooms_by_level(level: "...")` → `raw/rooms_<level>.json`（或彙整 `raw/rooms.json`），必要時搭配 `get_room_info` 彙整為 `raw/room_info.json`。

#### Layer 1｜模型健康狀態
1. `get_project_info` → `raw/project_info.json`（檢查專案編號、地址、狀態是否仍為佔位文字，對應 `L1-PROJ-INFO`）。
2. `get_linked_models` → `raw/linked_models.json`（檢查連結模型未載入 `L1-LINK-UNLOADED`、非零原點偏移 `L1-LINK-ORIGIN`）。
3. `get_model_warnings(maxGroups: 100)` → `raw/model_warnings.json`（依規則檔關鍵字分級為 BLOCKER / WARNING / INFO，對應 `L1-REVIT-WARN`）。

#### Layer 2｜圖表與元件資料對帳
1. 呼叫 `list_legend_views`、`list_schedules` 確認當前專案之門／窗圖例 ID 與門／窗明細表 ID。
2. `audit_door_window_tables(category: "door", ...)` → `raw/door_audit.json`（`L2-DW-門`）。
3. `audit_door_window_tables(category: "window", ...)` → `raw/window_audit.json`（`L2-DW-窗`）。
4. `read_schedule` 讀取房間明細表 → `raw/room_schedule.json`、粉刷材料表 → `raw/finish_schedule.json`（檢核未閉合／冗餘／未放置房間 `L2-SCH-UNCLOSED`）。
5. `get_all_tags(category: "門", includeSpatialTags: false)` → `raw/tags_doors.json`、`get_all_tags(category: "窗", includeSpatialTags: false)` → `raw/tags_windows.json`（檢核空白或 `"?"` 標籤 `L2-TAG-BLANK`）。

#### Layer 3｜視圖標準與樣板合規
1. `get_view_templates(includeDetails: false)` → `raw/view_templates.json`（偵測疑似測試／錯字樣板 `L3-DIRTY-VT`）。
2. 依規則檔 `seriesRules` 對納管圖紙系列呼叫 `batch_apply_view_template(dryRun: true, skipIfSameTemplate: true, ...)` → `raw/template_checks/<series>.json`（`L3-TEMPLATE-MISMATCH`）。
3. 對柱位放樣平面圖代表視圖執行 `get_all_tags(viewName: "...", includeSpatialTags: false)` 彙整 → `raw/tags_column_layout.json`（檢核 `Tag = 0` 規定 `L3-COL-TAG-NONZERO`）。

#### Layer 4｜圖紙索引、版面與視埠重疊
1. `get_all_sheets` → `raw/sheets.json`
2. `get_viewport_map` → `raw/viewport_map.json`
3. `read_schedule` 讀取圖說索引表（依專案名稱） → `raw/index_schedule.json`（雙向比對漏列 `L4-INDEX-MISSING-SHEET`、廢棄圖號 `L4-DEPRECATED-SHEET`、幽靈索引 `L4-INDEX-GHOST`、圖名不一致 `L4-INDEX-NAME-DIFF`）。
4. 依圖號前綴分批呼叫 `audit_drawing_issue(checkViewportOverlap: true, sheetNumberPrefix: "<前綴>-")` → `raw/drawing_issue_<prefix>.json`（檢核空圖紙 `L4-EMPTY-SHEET`、視埠重疊 `L4-VIEWPORT-OVERLAP`、比例與視埠數上限 `L3-SCALE-*` / `L3-VP-COUNT-*`）。
5. 若規則檔已設定 `expectedTitleblockNames` 或需檢查圖框基準點，呼叫 `align_titleblocks_on_sheets(dryRun: true, anchor: "top-left", referenceSheetNumber: "<基準圖號>", targetSheetNumbers: [...])` → `raw/titleblock_alignment.json`（檢核圖框類型 `L4-TITLEBLOCK-TYPE` 與基準點偏移 `L4-TITLEBLOCK-SHIFT`）。

#### Layer 5｜台灣建築技術規則檢討（`L5_建築技術規則檢討`，詳見 [05-building-technical-regulations.md](./05-building-technical-regulations.md)）
全部維持唯讀參數且**循序單一呼叫**：
1. 樓梯稽核：先 `query_elements(category: "Stairs")` 取得 ID，分批呼叫 `audit_stair_model` → `raw/reg_stair_audit_<batch>.json`；再執行 `check_stair_headroom(headroomLimitCm: 190)` → `raw/reg_stair_headroom.json`（§33~§35）。
2. 梁下淨高：`check_beam_clear_height(requiredClearHeightMm: 2100, levels: ["B2FL", "1FL"], includeLinks: true, includeCeilings: true, createMarkers: false, highlightInView: false)` → `raw/reg_beam_clear_height.json`（§62·§32）。
3. 走廊淨寬：`analyze_corridor_width(minWidth: 1200)` → `raw/reg_corridor_width.json`（§92）。
4. 排煙窗面積：對居室樓層逐層呼叫 `check_smoke_exhaust_windows(levelName: "<樓層>", colorize: false)` → `raw/reg_smoke_windows_<level>.json`（§100·§101）。
5. 居室採光：`get_room_daylight_info` → `raw/reg_daylight.json`（§40~§42）。
6. 外牆開口與防火間隔：`check_exterior_wall_openings(colorizeViolations: false)` → `raw/reg_exterior_openings.json`（§45·§110）。
7. 無開口樓層判定：`check_floor_effective_openings` → `raw/reg_floor_openings.json`（消防 §4·§28③）。
8. 衛生設備數量：`check_sanitary_fixture_requirements` → `raw/reg_sanitary.json`（§37）。
9. 坡道與樓板坡度：`analyze_floor_slopes`（不傳 `paramName`） → `raw/reg_floor_slopes.json`（§167-1）。
10. 另若產出居室淨高／停車空間盤點，存為 `raw/reg_room_heights.json`（§32）與 `raw/reg_parking.json`（§59~§62·§167-6）。

---

## 3. 異常元件空間反查、執行檢核引擎與視覺截圖嵌入

### Step 2.5：異常元件空間反查（將編號轉為人話位置）
1. 執行提取腳本取得尚未取得座標的代表性問題元件：
```bash
node "<SKILL_DIR>/scripts/extract-unresolved-ids.mjs" \
  --input "<runDir>/raw" \
  --rules "<RULES_JSON_PATH>" \
  --out "<runDir>/raw/unresolved_ids.json"
```
2. 依清單循序呼叫唯讀 `get_element_info(elementId)` 與 `get_element_geometry(elementId, geometryType: "boundingbox")`，合併儲存為 `raw/element_locations.json`。

### Step 3：執行離線引擎
```bash
node "<SKILL_DIR>/scripts/audit-engine.mjs" \
  --input "<runDir>/raw" \
  --rules "<RULES_JSON_PATH>" \
  --out "<runDir>/report"
```
（預設完全隱藏 `ElementId` / `ViewId`，僅顯示樓層、空間／房間與軸網位置；若工程除錯需額外顯示編號，可加上 `--show-ids`。）

### Step 4：關鍵問題圖紙視覺快照嵌入
1. 依 `qa-result.json` 挑出 `BLOCKER` 最多、視埠嚴重重疊或圖例／詳圖疑慮最高的圖紙（建議前 3~5 張）。
2. 呼叫 `capture_view_image` 擷取對應 `SheetId` 畫面，複製並命名為 `<runDir>/screenshots/<SheetNumber>.png`。
3. 加上 `--screenshots "<runDir>/screenshots"` 重跑 `audit-engine.mjs`，引擎會自動將圖紙影像以 Base64 內嵌至 `qa-report.html` 的「視覺檢核快照」分頁，確保檔案可單檔離線傳閱。

---

## 4. 標準產出物說明

| 產出檔案 | 內容與用途 |
|---|---|
| **`qa-report.html`** | 100% 離線單檔互動式儀表板（零外部 CDN），支援依**樓層、空間／房間、軸網、圖號、門窗號**搜尋與篩選、預設隱藏元件編號，含技術規則條文分頁與視覺截圖檢視 |
| **`qa-signoff.xlsx`** | 零相依原生 OOXML 六工作表簽核追蹤簿：`00_總覽摘要`、`01_待修正清單_全表`、`02_圖紙清單檢核`、`03_門窗表對帳`、`04_模型警告與法規`、`05_技術規則檢討`（全面改以樓層／空間／軸網呈現位置） |
| **`qa-summary.md`** | 人話空間定位摘要、技術規則條文摘要與前 15 項 Blocker 摘要，適合直接貼入工務群組或會議紀錄 |
| **`qa-result.json`** | 完整結構化檢核資料（內部仍保留 `elementId` / `viewId` 供後續自動化修復腳本使用） |

---

## 5. 引擎內建規則碼（Rule ID）總覽

* **L1**：`L1-PROJ-INFO`、`L1-LINK-UNLOADED`、`L1-LINK-ORIGIN`、`L1-REVIT-WARN`
* **L2**：`L2-DW-門`、`L2-DW-窗`、`L2-TAG-BLANK`、`L2-SCH-UNCLOSED`
* **L3**：`L3-DIRTY-VT`、`L3-TEMPLATE-MISMATCH`、`L3-COL-TAG-NONZERO`、`L3-SCALE-<series>`、`L3-SCALE-ALLOW-<series>`、`L3-VP-COUNT-<series>`
* **L4**：`L4-INDEX-MISSING-SHEET`、`L4-DEPRECATED-SHEET`、`L4-INDEX-GHOST`、`L4-INDEX-NAME-DIFF`、`L4-EMPTY-SHEET`、`L4-VIEWPORT-OVERLAP`、`L4-TITLEBLOCK-TYPE`、`L4-TITLEBLOCK-SHIFT`、`L4-BLANK-SHEETNAME`、`L4-NAMING-FORMAT`、`L4-TERM-MISMATCH`
* **L5（建築技術規則檢討）**：`CODE-32-ROOM-HEIGHT`、`CODE-33-STAIR-WIDTH`、`CODE-33-STAIR-RISER`、`CODE-33-STAIR-TREAD`、`CODE-33-STAIR-RATIO`、`CODE-34-STAIR-RUN-RISE`、`CODE-35-STAIR-HEADROOM`、`CODE-36-RAILING-HEIGHT`、`CODE-37-SANITARY`、`CODE-38-GUARDRAIL-HEIGHT`、`CODE-41-DAYLIGHT`、`CODE-45-SILL-HEIGHT`、`CODE-45-BOUNDARY-DIST`、`CODE-110-FIRE-SETBACK`、`CODE-59-PARKING-COUNT`、`CODE-60-PARKING-SIZE`、`CODE-62-PARKING-CLEARANCE`、`CODE-167-ACCESSIBLE-PARKING`、`CODE-62-BEAM-CLEAR`、`CODE-92-CORRIDOR-WIDTH`、`CODE-95-STAIR-COUNT`、`CODE-101-SMOKE-ZONE`、`CODE-101-SMOKE-WINDOW`、`CODE-FIRE4-WINDOWLESS-FLOOR`、`CODE-167-DOOR-WIDTH`、`CODE-167-RAMP-SLOPE`、`CODE-167-RAMP-WIDTH`
