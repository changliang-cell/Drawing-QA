# L5｜台灣《建築技術規則建築設計施工編》檢討規範（Portable Reference）

本手冊定義 `drawing-audit-rules` 套件中 **Layer 5（`L5_建築技術規則檢討`）** 之唯讀自動化與人工複核標準，同時適用 **Revit 獨立按鈕外掛（`DrawingAudit`）**、**`revit-mcp` + Node.js（Level 1）** 及 **無 MCP 通用 PDF／CAD／Excel 審圖（Level 2/3）**。

> **免責與專業簽核聲明**：本工具依台灣《建築技術規則建築設計施工編》、《各類場所消防安全設備設置標準》及《建築物無障礙設施設計規範》之通案數值基準執行設計階段預檢。因地方自治條例、使用執照變更歷程、建築物防火避難性能設計及最新修法公告差異，**最終法定適法性認定與送審簽證仍以開業建築師、相關技師及主管機關最新正式條文為準**。

---

## 一、11 大技術規則自動化檢討條文與法定基準一覽

| 模組／規則碼 | 法規依據 | 檢討項目 | 通案法定門檻（可於 `buildingCodeConfig` 或用途選單覆寫） | Revit / MCP 判定證據 |
|---|---|---|---|---|
| `CODE-32-ROOM-HEIGHT` | **建技規 §32** | 居室最小淨高 | 一般居室 **≥ 210 cm**；教室 **≥ 300 cm**；低於 **190 cm** 列 `BLOCKER` | 優先以正交 3D 向上射線量測至天花／樓板／梁底（含連結模型）；無天花或關閉 3D 時採 Room 上限參數 |
| `CODE-33-STAIR-*` / `CODE-34-STAIR-RUN-RISE` | **建技規 §33·§34**／無障礙 `302` | 樓梯寬度、級高級深、平台與舒適比 | 見下方 §33 用途 4 類表；無障礙梯 `R ≤ 16 cm`、`T ≥ 26 cm`、`55 ≤ 2R+T ≤ 65 cm`；單跑直行高差 ≤ 300 / 400 cm | **嚴格讀取 `StairsRun.ActualRunWidth` 實寬**（禁止誤用類型 `最小梯段寬度`） |
| `CODE-35-STAIR-HEADROOM` | **建技規 §35** | 樓梯垂直淨高 | **≥ 190 cm**（扣除規則檔 `stairFinishAllowanceCm` 裝修餘裕），違反列 `BLOCKER` | 每梯段起／中／終 3 點 `+Z` 3D 射線穿測大梁、樓板、上跑梯段與天花底（含連結模型） |
| `CODE-36-RAILING-HEIGHT` | **建技規 §36** | 樓梯扶手高度 | **≥ 75 cm**（無障礙梯另核對 85/65 cm 雙道扶手與端部 30 cm 延伸） | 讀取附掛於 `Stairs` 之 `RailingType.TopRailHeight`；未模型化者標記 `MANUAL` |
| `CODE-37-SANITARY` | **建技規 §37** | 衛生設備基本配置數量 | 依用途密度（如辦公 `10 m²/人`、商場 `3 m²/人`、教室 `2 m²/人`）估算大便器／小便器／洗面盆需求 | 統計 `OST_PlumbingFixtures`（住宅改列各戶複核；未放置衛浴設備列 `MANUAL`） |
| `CODE-38-GUARDRAIL-HEIGHT` | **建技規 §38** | 陽台／露台／室外欄杆高度 | 一般樓層 **≥ 110 cm**；高層或 10 樓（≥ `27 m`）以上 **≥ 120 cm** | 檢查非樓梯 host 之 `RailingType.TopRailHeight`（若以矮牆兼護欄應合併牆高複核） |
| `CODE-41-DAYLIGHT` | **建技規 §40~§42** | 居室自然採光有效面積 | 一般居室 **≥ 1/8 (12.5%)**；教室 **≥ 1/5 (20%)**；**依 §42 扣除地板面以上 `75 cm` 範圍開口** | 關聯居室邊界外牆開口與 `FromRoom`/`ToRoom`；含帷幕牆外牆提示人工加計玻璃透光面積 |
| `CODE-45-*` / `CODE-110-FIRE-SETBACK` | **建技規 §45·§110** | 外牆開口鄰地距、防火間隔與窗台高 | §45① 鄰界 **≥ 1.0 m**；§110 退 `<1.5 m` 需 **1hr**、`1.5~3.0 m` 需 **0.5hr** 防火門窗；§45⑤ 樓上可開窗台高 **≥ 110 / 120 cm** | 擷取地界線 `PropertyLine` 2D 水平最短距離與門窗 `FIRE_RATING`；未繪地界線時自動轉為窗台防墜檢核 |
| `CODE-59~62` / `CODE-167-ACCESSIBLE-PARKING` | **建技規 §59~§62·§167-6** | 停車位尺寸、法定數量與淨高 | 一般汽車 **250×550 cm**、無障礙 **350×550 cm**；淨高 **≥ 210 cm**（裝卸 `270 cm`／大客車 `380 cm`）；§59 依用途 4 類扣除免計面積試算；§167-6 無障礙比率 `≥ 2%` | 轉正車位局部座標計算旋轉車位實際寬長，並以 3D 射線偵測上方梁／板／MEP 管線淨高 |
| `CODE-62-BEAM-CLEAR` | **建技規 §62·§32** | 梁下淨高檢討 (3D 射線) | 預檢門檻 **≥ 2100 mm**（可在 `regulatoryThresholds.beamClearHeightLevels` 指定檢討樓層） | 收集主模型與已載入連結模型結構梁，`-Z` 向射線量測至下方樓板頂面 |
| `CODE-92-CORRIDOR-WIDTH` / `CODE-95-STAIR-COUNT` | **建技規 §92·§95** | 走廊淨寬與直通樓梯數量 | 依用途區分單側居室／雙側居室寬度；§95 居室超面積或 ≥8 層樓應設 **≥ 2 座直通梯** | 走廊採 **Segment-First 平行牆邊界線段配對**算法（±5° 平行、投影重疊）；BBox 僅作退回估算 |
| `CODE-101-SMOKE-*` / `CODE-FIRE4-WINDOWLESS-FLOOR` | **建技規 §100·§101**／消防 **§4·§28·§188** | 排煙窗有效面積與無開口樓層 | 居室 `> 50 m²` 天花下 `80 cm` 可開有效面積 **≥ 2%**；單室 `> 500 m²` 應設防煙壁；整層 `≥ 1000 m²` 且有效開口 `< 1/30` 判無開口樓層 | 依族群名稱自動分類推射/平開(1.0)、橫拉/百葉(0.5)、固定(0)；採機械排煙者請於簽核欄豁免 |
| `CODE-167-DOOR-WIDTH` / `CODE-167-RAMP-*` | **建技規 §167·§167-1**／無障礙規範 | 無障礙門扇淨寬與坡道檢討 | 出入口／外門寬 **≥ 90 cm**、一般室內門 **≥ 80 cm**（排除管道檢修門）；坡道坡度 **≤ 1/12**、淨寬 **≥ 90 cm** | 讀取門寬及 `Ramp` 類型 `RAMP_ATTR_MIN_INV_SLOPE` |

---

## 二、常用用途類組對照表（§33 樓梯・§59 停車・§92 走廊）

| 用途設定鍵 (`occupancyProfile`) | §33 欄別 | 樓梯寬 (cm) | 級高 R (cm) | 級深 T (cm) | 平台高差 (cm) | §92 走廊 (雙側/單側 mm) | §59 停車分類 (都內免設/每輛 m²) |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---|
| `school`（學校教室 D-3） | 第 1 類 | ≥ 140 | ≤ 16 | ≥ 26 | ≤ 300 | 2400 / 1800 | 第 4 類（500 / 250） |
| `assembly_mall`（商場集會 B-2/A-1） | 第 2 類 | ≥ 140 | ≤ 18 | ≥ 26 | ≤ 300 | 1600 / 1200 | 第 1 類（300 / 150） |
| `hospital`（醫院病房 F-1） | 第 2 類 | ≥ 140 | ≤ 18 | ≥ 26 | ≤ 300 | 2400 / 2100 | 第 3 類（500 / 200） |
| `office_commercial`（辦公旅館 G-2/B-4） | 第 3 類 | ≥ 120 | ≤ 18* / 20 | ≥ 26* / 24 | ≤ 400 | 1600 / 1200 | 第 1 類（300 / 150） |
| `residential`（住宅集合住宅 H-2） | 第 3 類 | ≥ 120 | ≤ 18* / 20 | ≥ 26* / 24 | ≤ 400 | 1200 / 900 | 第 2 類（500 / 150） |
| `factory_warehouse`（工廠倉儲 C-1） | 第 3 類 | ≥ 120 | ≤ 18* / 20 | ≥ 26* / 24 | ≤ 400 | 1600 / 1200 | 第 4 類（500 / 250） |

> \*註：當 `useStrictInternalStairControl: true`（預設開啟）時，第 3 類一般安全梯亦採較嚴內控（R ≤ 18 cm、T ≥ 26 cm）；若專案僅採 §33 第 3 類法定基本門檻（R ≤ 20 cm、T ≥ 24 cm）或第 4 類住宅內部梯（75 / 20 / 21 cm），請於專案 JSON 中設為 `false` 或調整 `article33Column`。

---

## 三、Level 1（`revit-mcp` + Node.js）唯讀採樣檔名對照表

透過 MCP 採集後將原始 JSON 存入 `<runDir>/raw/`，由 `audit-engine.mjs` 自動整併產出 `qa-report.html` 與 6 工作表 `qa-signoff.xlsx`（含 **`05_技術規則檢討`**）：

| MCP 唯讀呼叫指令 | 強制唯讀參數 | 儲存路徑 (`<runDir>/raw/`) |
|---|---|---|
| `audit_stair_model` | 不建立模型、不修改參數 | `reg_stair_audit_<batch>.json` |
| `check_stair_headroom` | `headroomLimitCm: 190` | `reg_stair_headroom.json` |
| `check_beam_clear_height` | `createMarkers: false`, `highlightInView: false`, **必傳 `levels`** | `reg_beam_clear_height.json` |
| `analyze_corridor_width` | `minWidth: 1200`（或依用途 1600/2400） | `reg_corridor_width.json` |
| `check_smoke_exhaust_windows` | **`colorize: false`** | `reg_smoke_windows_<level>.json` |
| `get_room_daylight_info` | 唯讀查詢 | `reg_daylight.json` |
| `check_exterior_wall_openings` | **`colorizeViolations: false`** | `reg_exterior_openings.json` |
| `check_floor_effective_openings` | 唯讀查詢 | `reg_floor_openings.json` |
| `check_sanitary_fixture_requirements` | 唯讀查詢 | `reg_sanitary.json` |
| `analyze_floor_slopes` | **省略 `paramName`**（絕不回寫模型） | `reg_floor_slopes.json` |
| `get_rooms_by_level` / 停車盤點匯整 | 唯讀查詢 | `reg_room_heights.json` / `reg_parking.json` |

---

## 四、Level 2 / 3（無 MCP 通用 PDF／CAD／人工審圖檢核提示詞）

當於未安裝 Revit 或 MCP 的電腦執行法規審圖時，可將圖說 PDF／面積計算表／明細表貼入任何 AI 對話並搭配下列指令：

```text
請擔任台灣開業建築師事務所法規審圖主任，依據《建築技術規則建築設計施工編》（§32 淨高、§33~§36 樓梯與扶手、§37 衛生設備、§38 欄杆、§40~§42 採光、§45·§110 外牆開口與防火間隔、§59~§62·§167-6 停車空間、§92·§95 走廊與直通梯、§100~§101 排煙、§167 無障礙門扇與坡道）與《消防設置標準 §4/§28/§188》，核對我提供的圖面與表格資料。
【規則】
1. 只能依據圖面看得到的標註、高程、門窗寬高與空間面積判定，缺資料之條文一律標記 MANUAL（待補資料），嚴禁猜測。
2. 先詢問或確認本案建築用途類組（第33條欄別與第59條停車類別）。
3. 逐條輸出「條文｜檢討項目｜狀態(PASS/WARNING/BLOCKER/MANUAL)｜法定基準｜實測數值與圖號位置｜建議處置與待簽認事項」。
```
