# DrawingAudit — Revit 2024 / 2025 / 2026 / 2027 獨立可視化按鈕外掛

本資料夾提供**免 AI、免 MCP、免 Node.js** 的原生 C# + WPF Revit 外掛（`DrawingAudit`），讓任何同事的電腦都能直接在 Revit 功能區按下按鈕執行五層出圖前 QA/QC 與**台灣《建築技術規則建築設計施工編》檢討**。

---

## 1. 其他電腦一鍵安裝步驟

1. 複製整個 `drawing-audit-rules` 資料夾（或解壓 `drawing-audit-rules.zip`）至目標電腦。
2. 先關閉正在執行中的 Revit。
3. 進入 `revit-addin\dist\`，雙擊執行 **`install-revit-addin.cmd`**（純 Windows 批次檔，不受 PowerShell 執行原則限制）。
   * 腳本會自動偵測電腦上安裝的 **Revit 2024 / 2025 / 2026 / 2027**，並將對應版本 DLL、`DrawingAudit.addin` 與 `rules\*.json` 部署到 `%APPDATA%\Autodesk\Revit\Addins\<版本>\`。
4. 重新開啟 Revit（若首次載入詢問未簽章外掛提示，請選擇「總是載入 / Always Load」）。
5. 切換到 Revit 上方功能區頁籤 **「圖面核對 QA」** → **「出圖前檢核」** 面板，即可看到四個按鈕：
   * **`出圖前 QA 檢核儀表板`**：開啟五層唯讀可視化檢核視窗。
   * **`技術規則／法規檢討`**：直接切換至「技術規則檢討」分頁，依選定用途類組檢討 §32~§167 與無障礙規範。
   * **`規則檔資料夾`**：快速開啟外掛內附之 `rules\` 資料夾，方便複製或修改專案專屬規則 JSON。
   * **`開啟上次 HTML 報告`**：以瀏覽器開啟最近一次匯出的離線互動儀表板。

---

## 2. 可視化儀表板功能一覽

* **絕對唯讀安全**：檢核過程不開啟任何 Revit `Transaction`，絕不修改或污染模型。
* **人眼可讀空間定位（預設隱藏元件編號）**：自動建置樓層、房間與結構軸網索引，將每筆問題定位至 **樓層／空間房間／軸網交點／圖紙與視圖名稱**（支援分區與斜交軸網、門扇雙側空間、多樓層樓梯），儀表板、HTML 與 Excel 預設皆不顯示原始 `ElementId` / `ViewId`。
* **台灣《建築技術規則》自動化檢討 (L5)**：內建 6 種建築用途類組即時切換（住宅 H-2、辦公旅館 G-2/B-4、商場集會 B-2/A-1、學校 D-3、醫院 F-1、工廠倉儲 C-1），一鍵掃描 §32 居室淨高、§33~§36 樓梯尺度／3D 淨高／扶手、§37 衛生設備、§38 欄杆、§40~§42 採光、§45/§110 外牆開口與防火間隔、§59~§62/§167-6 停車空間、梁下淨高、§92/§95 走廊與直通梯、§100~§101 排煙與無開口樓層，以及 §167 無障礙門坡道。
* **多專案規則切換**：內建台灣細設（`tw-ar-dd.preset.json`）、建照（`tw-permit-a.preset.json`）與空白起手範本，也可用 `瀏覽 JSON...` 載入專案資料夾內的客製化規則檔。
* **偵測模型參數**：一鍵掃描當前開啟模型的實際圖框名稱、樓層清單、視圖樣板與明細表名稱，方便複製填入新專案 JSON 規則檔。
* **雙向即時定位**：在「待修正清單」或「技術規則檢討」雙擊任一項目（或按定位按鈕），Revit 會自動切換到對應視圖／圖紙並選取縮放問題元件；在「圖紙逐張矩陣」雙擊可開啟該圖紙，亦可一鍵「複製位置描述」。
* **一鍵雙格式報告匯出**：
  * **離線 HTML (`qa-report.html`)**：單檔離線互動儀表板，零外部網路依賴，含專屬「技術規則檢討」分頁、樓層篩選器與空間位置搜尋複製（預設隱藏原始 `ElementId`；呼叫匯出 API 時可傳入 `showIds: true` 顯示）。
  * **Excel 簽核表 (`qa-signoff.xlsx`)**：原生 OOXML 六工作表簽核簿（`00_總覽摘要`、`01_待修正清單_全表`、`02_圖紙清單檢核`、`03_門窗表對帳`、`04_模型警告與法規`、`05_技術規則檢討`），全表預設呈現圖紙／視圖、樓層與空間軸網位置。

---

## 3. 原始碼自行編譯（開發人員用）

本外掛使用標準 `Microsoft.NET.Sdk` 與 `Nice3point.Revit.Api.*` NuGet 套件，於具備 .NET 10 SDK 之環境即可編譯全部四個版本（僅編譯 Revit 2024–2026 時具備 .NET 8 SDK 即可）：

```powershell
dotnet build ./src/DrawingAudit.csproj -c Release.R24
dotnet build ./src/DrawingAudit.csproj -c Release.R25
dotnet build ./src/DrawingAudit.csproj -c Release.R26
dotnet build ./src/DrawingAudit.csproj -c Release.R27
```

離線單元與匯出器驗證測試：

```powershell
dotnet run --project ./tests/DrawingAudit.Tests/DrawingAudit.Tests.csproj
```
