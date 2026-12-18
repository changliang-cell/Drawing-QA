# 跨電腦通用建築與結構圖面核對規則套件（`drawing-audit-rules`）

本套件為一套**可隨身攜帶、零硬編碼路徑、跨專案可配置**的建築與結構圖面 QA/QC 規則與報表引擎，可透過雲端硬碟、壓縮檔或 Git 直接複製到任何一台新電腦使用。

支援環境：**Antigravity（Plugin / Skill）**、**Claude Code**、**OpenAI Codex**、**Gemini CLI**、專案共用 **`.agents/`**，以及無任何 MCP 工具的 **PDF／CAD／Excel 人工與網頁 AI 對話審圖**。

---

## 1. 目錄結構

```text
drawing-audit-rules/
├── plugin.json                              # Antigravity Plugin 宣告檔
├── AGENTS.md                                # 跨平台總憲章規則檔（< 24 KB，全域與專案共用）
├── GEMINI.md / CLAUDE.md                    # Gemini CLI / Claude Code 入口指引
├── README.md                                # 本使用說明
├── rules/
│   └── AGENTS.md                            # Plugin 啟用時自動載入的規則檔
├── install/
│   ├── install.mjs                          # 跨平台 Node.js 一鍵安裝器（最推薦，不受 PS 原則限制）
│   ├── install-windows.ps1                  # Windows PowerShell 安裝腳本（支援 -DryRun）
│   └── install-macos-linux.sh               # macOS / Linux Bash 安裝腳本（支援 --dry-run）
├── revit-addin/                             # 【新增】Revit 2024/2025/2026/2027 獨立可視化按鈕外掛（免 AI／免 MCP）
│   ├── README.md                            # Revit 外掛安裝與可視化功能說明
│   ├── dist/                                # 預編譯完成之可直接部署包（含 install-revit-addin.cmd）
│   ├── src/                                 # C# + WPF 原始碼
│   └── tests/                               # 規則解析與 HTML / Excel 匯出離線驗證測試
└── skills/
    └── drawing-audit-suite/
        ├── SKILL.md                         # 統一核心技能與五步執行 SOP
        ├── references/
        │   ├── 01-revit-pre-issue-qa.md             # Mode A：Revit 出圖前五層 QA/QC 手冊
        │   ├── 02-drawing-standards.md              # 門窗表／柱位放樣／樓梯詳圖事務所製圖準則
        │   ├── 03-cad-revit-structural-audit.md     # Mode B：CAD (DWG) vs Revit 結構圖模比對標準
        │   ├── 04-universal-drawing-checklist.md    # Mode C：無 MCP 六維度審圖表與 AI 提示詞範本
        │   └── 05-building-technical-regulations.md # L5：台灣建築技術規則檢討標準手冊
        ├── rules/
        │   ├── tw-ar-dd.preset.json                 # 台灣細部設計圖 (AR) 預設範本
        │   ├── tw-permit-a.preset.json              # 台灣建造執照圖 (A) 預設範本
        │   ├── project-profile.template.json        # 空白新專案起手規則範本
        │   └── structural-cad-audit.template.json   # CAD vs Revit 結構比對規則範本
        └── scripts/
            ├── audit-engine.mjs                     # 零相依五層檢核主引擎（含空間位置反查，僅用 Node.js 內建模組）
            ├── spatial-resolver.mjs                 # Layer 0 空間位置反查引擎（樓層／房間／軸網交點／圖紙視圖）
            ├── extract-unresolved-ids.mjs           # 未解析元件 ID 萃取器（供 MCP 分批補查位置）
            ├── html-reporter.mjs                    # 100% 離線單檔互動儀表板 (qa-report.html，預設隱藏 ElementId)
            ├── xlsx-writer.mjs                      # 零相依 6 工作表簽核表 (qa-signoff.xlsx，預設顯示空間位置)
            ├── validate-rules.mjs                   # 規則 JSON 語法與正規表達式驗證器
            └── verify-audit.mjs                     # 端到端五層與零 ID 洩漏測試 + XML 完整性驗證
```

---

## 2. 三大核對模式快速對照

| 模式 | 電腦需具備環境 | 適用任務 | 檢核成果 |
|---|---|---|---|
| **Mode A｜Revit 出圖前五層 QA/QC + 技術規則** | Revit + `revit-mcp` + Node.js (v18+)（或免 AI 直裝 Revit 外掛按鈕） | 自動反查**樓層／空間房間／軸網交點／圖紙視圖**（預設隱藏 `ElementId`），涵蓋模型健康與警告、門窗表對帳、視圖樣板與柱位／樓梯標準、索引與視埠重疊，以及**台灣建築技術規則 11 項模組檢討（§32~§167）** | 離線 `qa-report.html` + 6 工作表 `qa-signoff.xlsx`（含 `05_技術規則檢討`）+ `qa-summary.md` |
| **Mode B｜CAD (DWG) vs Revit 結構比對** | 結構模型 + DWG 平面圖（可搭配 `revit-mcp` 或解析腳本） | 座標對位殘差閘門（`≤2mm`）、全圖層防漏盤點、1D 共線梁覆蓋率／偏移／斷面寬／雙層梁、柱切片、全棟錯層 QA、6 大假陽性排除與 `P0~P3` 手動清單 | 量化分區統計總表 + `P0~P3` 分級修正路線圖 |
| **Mode C｜無 MCP 通用審圖** | **任何電腦皆可用**（免裝 Revit / MCP / Node） | PDF 圖說包、CAD 匯出表、Excel 明細表之人工審查，或直接將規則／提示詞貼入 ChatGPT / Gemini / Claude 對話 | 六維度（`U1~U6`）核對清單與簽核表 |

---

## 3. 在其他電腦安裝與啟用

將整個 `drawing-audit-rules` 資料夾複製到目標電腦後，依需求選擇以下任一種方式：

### 方式 0：免 AI／免 MCP — 直接安裝 Revit 可視化按鈕外掛（最直覺，適用一般繪圖人員）
1. 先關閉目標電腦的 Revit。
2. 雙擊執行 **`revit-addin\dist\install-revit-addin.cmd`**（支援自動偵測 Revit 2024 / 2025 / 2026 / 2027）。
3. 重開 Revit 後切換至功能區頁籤 **「圖面核對 QA」** → **「出圖前 QA 檢核儀表板」** 即可一鍵檢核、雙擊定位元素並匯出 HTML / Excel（詳見 [revit-addin/README.md](./revit-addin/README.md)）。

### 方式 1：跨平台 Node.js 一鍵安裝（AI Agent 環境最推薦，適用 Windows / macOS / Linux）
不依賴 `npm install`，且**不受 Windows PowerShell 執行原則（ExecutionPolicy）限制**：
```bash
# 先以 --dry-run 預覽預計安裝目標路徑
node ./install/install.mjs --target antigravity-plugin --dry-run

# 1) 安裝為 Antigravity 全域 Plugin（推薦：同時包含規則 AGENTS.md 與技能）
node ./install/install.mjs --target antigravity-plugin

# 2) 或只安裝為 Antigravity / Claude Code / Codex 技能
node ./install/install.mjs --target antigravity-skill
node ./install/install.mjs --target claude
node ./install/install.mjs --target codex

# 3) 或安裝到特定專案資料夾（方便團隊透過 Git 共用，不主動覆蓋既有的 AGENTS.md）
node ./install/install.mjs --target project --project-path "/path/to/MyProject"
```

### 方式 2：原生 Shell 腳本（PowerShell / Bash）
* **Windows PowerShell**（若目標電腦群組原則禁止執行 `.ps1` 腳本，請改用方式 1 的 `install.mjs` 或手動複製資料夾）：
  ```powershell
  .\install\install-windows.ps1 -Target antigravity-plugin -DryRun
  .\install\install-windows.ps1 -Target antigravity-plugin
  .\install\install-windows.ps1 -Target project -ProjectPath "D:\Projects\MyProject"
  ```
* **macOS / Linux Bash**：
  ```bash
  chmod +x ./install/install-macos-linux.sh
  ./install/install-macos-linux.sh --target antigravity-plugin
  # 或 --target claude / --target codex / --target project --project-path /path/to/repo
  ```

### 方式 3：完全免安裝（一般網頁 AI 對話或純人工）
1. 直接打開 [04-universal-drawing-checklist.md](./skills/drawing-audit-suite/references/04-universal-drawing-checklist.md)。
2. 複製文中的「**通用 AI 審圖提示詞範本**」連同圖面 PDF／截圖／明細表 Excel 貼入任何 AI 對話視窗即可使用。

---

## 4. 新專案自訂規則步驟

本套件預設已將特定專案的圖框名、棟別用語與樓層名單抽離，換到新案時只需 3 步：
1. 複製 `skills/drawing-audit-suite/rules/project-profile.template.json`（或 `tw-ar-dd.preset.json` / `tw-permit-a.preset.json` / `structural-cad-audit.template.json`）至專案目錄並更名（如 `my-project-qa.json`）。
2. 依新專案現況填入：
   * `expectedTitleblockNames`：專案標準圖框名稱。
   * `indexScheduleNames`：專案目錄／圖說索引表名稱。
   * `seriesRules`：各圖號系列之視圖樣板名稱與比例。
   * `regulatoryThresholds`：須檢查梁下淨高與排煙窗之樓層清單。
3. 執行內建驗證器確認 JSON 結構與正規表達式皆正確：
   ```bash
   node ./skills/drawing-audit-suite/scripts/validate-rules.mjs ./my-project-qa.json
   ```

---

## 5. 本機健康檢查與自動化測試

在任一台有安裝 Node.js（v18 以上，**無需 `npm install`**）的電腦上，都可執行以下兩支指令確認引擎正常運作：

```bash
# 1. 驗證套件內附全部規則 JSON 範本
node ./skills/drawing-audit-suite/scripts/validate-rules.mjs

# 2. 執行五層檢核與空間定位合成測試、離線 HTML 安全性與零 ID 洩漏檢查、OOXML .xlsx XML 驗證
node ./skills/drawing-audit-suite/scripts/verify-audit.mjs

# 3. 執行 Revit C# 外掛離線單元測試（空間定位演算法與匯出器驗證）
dotnet run --project ./revit-addin/tests/DrawingAudit.Tests/DrawingAudit.Tests.csproj
```
