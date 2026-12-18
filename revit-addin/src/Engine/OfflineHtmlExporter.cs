using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DrawingAudit.Models;
using Newtonsoft.Json;

namespace DrawingAudit.Engine
{
    public static class OfflineHtmlExporter
    {
        private static string EscapeHtml(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("&", "&amp;")
                    .Replace("<", "&lt;")
                    .Replace(">", "&gt;")
                    .Replace("\"", "&quot;");
        }

        private static string SafeJsonEmbed(AuditResult result, bool showIds)
        {
            if (showIds)
            {
                return JsonConvert.SerializeObject(result).Replace("</", "<\\/");
            }

            var sanitized = new
            {
                meta = result.Meta,
                summary = result.Summary,
                layerStats = result.LayerStats,
                seriesStats = result.SeriesStats,
                issues = (result.Issues ?? new List<AuditIssue>()).Select(i => new
                {
                    id = i.Id,
                    severity = i.Severity,
                    layer = i.Layer,
                    ruleId = i.RuleId,
                    series = i.Series,
                    sheetNumber = i.SheetNumber,
                    sheetName = i.SheetName,
                    viewName = i.ViewName,
                    level = i.Level,
                    roomName = i.RoomName,
                    gridRef = i.GridRef,
                    location = i.Location,
                    elementDesc = i.ElementDesc,
                    sheetAndViewDisplay = i.SheetAndViewDisplay,
                    summary = i.Summary,
                    detail = i.Detail,
                    recommendedAction = i.RecommendedAction
                }).ToList(),
                sheetMatrix = (result.SheetMatrix ?? new List<SheetMatrixRow>()).Select(s => new
                {
                    sheetNumber = s.SheetNumber,
                    sheetName = s.SheetName,
                    indexed = s.Indexed,
                    viewportCount = s.ViewportCount,
                    isEmpty = s.IsEmpty,
                    overlapCount = s.OverlapCount,
                    titleblockStatus = s.TitleblockStatus,
                    issueCount = s.IssueCount,
                    status = s.Status
                }).ToList(),
                modelWarnings = (result.ModelWarnings ?? new List<ModelWarningRow>()).Select(w => new
                {
                    severity = w.Severity,
                    count = w.Count,
                    message = w.Message,
                    sampleLocations = w.SampleLocations,
                    sampleLocationsText = w.SampleLocationsText
                }).ToList(),
                regulatory = result.Regulatory,
                buildingCodeChecks = (result.BuildingCodeChecks ?? new List<BuildingCodeCheckRow>()).Select(c => new
                {
                    article = c.Article,
                    category = c.Category,
                    title = c.Title,
                    status = c.Status,
                    checkedCount = c.CheckedCount,
                    failCount = c.FailCount,
                    threshold = c.Threshold,
                    summary = c.Summary,
                    detail = c.Detail,
                    sampleLocations = c.SampleLocations,
                    sampleLocationsText = c.SampleLocationsText
                }).ToList(),
                doorWindowRows = (result.DoorWindowRows ?? new List<DoorWindowAuditRow>()).Select(d => new
                {
                    severity = d.Severity,
                    category = d.Category,
                    check = d.Check,
                    mark = d.Mark,
                    sheetNumber = d.SheetNumber,
                    legendViewName = d.LegendViewName,
                    location = d.Location,
                    detail = d.Detail
                }).ToList()
            };

            string json = JsonConvert.SerializeObject(sanitized);
            return json.Replace("</", "<\\/");
        }

        public static void Export(AuditResult result, string filePath, bool showIds = false)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));

            string html = Render(result, showIds);
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(filePath, html, new UTF8Encoding(false));
        }

        public static string Render(AuditResult result, bool showIds = false)
        {
            AuditMeta meta = result.Meta ?? new AuditMeta();
            AuditSummary summary = result.Summary ?? new AuditSummary();
            string embeddedData = SafeJsonEmbed(result, showIds);

            string statusLabel = summary.BlockerCount > 0
                ? "禁止出圖 (BLOCKER)"
                : (summary.WarningCount > 0 ? "需複核 (WARNING)" : "可出圖 (PASS)");
            string statusClass = summary.BlockerCount > 0
                ? "pill-blocker"
                : (summary.WarningCount > 0 ? "pill-warning" : "pill-pass");

            string template = @"<!DOCTYPE html>
<html lang=""zh-Hant"">
<head>
  <meta charset=""UTF-8"">
  <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
  <title>Revit 出圖前模型與圖紙檢核報告 — __DOC_TITLE__</title>
  <style>
    :root {
      --bg: #f8fafc;
      --surface: #ffffff;
      --border: #e2e8f0;
      --text: #0f172a;
      --muted: #64748b;
      --primary: #1e293b;
      --accent: #2563eb;
      --blocker-bg: #fee2e2;
      --blocker-fg: #991b1b;
      --warning-bg: #fef3c7;
      --warning-fg: #92400e;
      --info-bg: #dbeafe;
      --info-fg: #1e40af;
      --pass-bg: #dcfce7;
      --pass-fg: #166534;
    }
    * { box-sizing: border-box; }
    body {
      margin: 0;
      font-family: ""Microsoft JhengHei"", -apple-system, BlinkMacSystemFont, ""Segoe UI"", sans-serif;
      background: var(--bg);
      color: var(--text);
      line-height: 1.5;
    }
    .container { max-width: 1440px; margin: 0 auto; padding: 20px 24px 48px; }
    .header {
      background: linear-gradient(135deg, #0f172a, #1e293b);
      color: #fff;
      padding: 24px 28px;
      border-radius: 14px;
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      align-items: center;
      gap: 20px;
      box-shadow: 0 8px 24px rgba(15, 23, 42, 0.14);
    }
    .header h1 { margin: 0 0 6px; font-size: 22px; font-weight: 700; letter-spacing: 0.3px; }
    .meta-line { font-size: 13px; color: #cbd5e1; display: flex; flex-wrap: wrap; gap: 14px; }
    .score-box {
      display: flex;
      align-items: center;
      gap: 16px;
      background: rgba(255,255,255,0.08);
      padding: 12px 18px;
      border-radius: 12px;
      border: 1px solid rgba(255,255,255,0.14);
    }
    .score-num { font-size: 32px; font-weight: 800; line-height: 1; }
    .score-label { font-size: 12px; color: #cbd5e1; margin-top: 4px; }
    .pill {
      display: inline-block;
      padding: 4px 10px;
      border-radius: 999px;
      font-size: 12px;
      font-weight: 700;
      white-space: nowrap;
    }
    .pill-blocker { background: var(--blocker-bg); color: var(--blocker-fg); }
    .pill-warning { background: var(--warning-bg); color: var(--warning-fg); }
    .pill-info { background: var(--info-bg); color: var(--info-fg); }
    .pill-pass { background: var(--pass-bg); color: var(--pass-fg); }
    .pill-manual { background: #f3e8ff; color: #6b21a8; }
    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
      gap: 14px;
      margin: 20px 0;
    }
    .kpi-card {
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: 12px;
      padding: 16px 18px;
      box-shadow: 0 1px 3px rgba(15, 23, 42, 0.04);
    }
    .kpi-title { font-size: 12px; color: var(--muted); font-weight: 600; }
    .kpi-val { font-size: 26px; font-weight: 800; margin-top: 4px; }
    .kpi-sub { font-size: 12px; color: var(--muted); margin-top: 2px; }
    .charts-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; margin-bottom: 20px; }
    @media (max-width: 960px) { .charts-grid { grid-template-columns: 1fr; } }
    .panel { background: var(--surface); border: 1px solid var(--border); border-radius: 12px; padding: 18px 20px; }
    .panel h2 { margin: 0 0 12px; font-size: 15px; font-weight: 700; color: var(--primary); }
    .bar-row { margin-bottom: 10px; }
    .bar-head { display: flex; justify-content: space-between; font-size: 13px; margin-bottom: 4px; }
    .bar-track { height: 10px; background: #f1f5f9; border-radius: 999px; overflow: hidden; display: flex; }
    .seg-b { background: #ef4444; }
    .seg-w { background: #f59e0b; }
    .seg-i { background: #3b82f6; }
    .tabs { display: flex; gap: 8px; border-bottom: 2px solid var(--border); margin-bottom: 16px; flex-wrap: wrap; }
    .tab-btn {
      border: none; background: transparent; padding: 10px 16px; font-size: 14px; font-weight: 700;
      color: var(--muted); cursor: pointer; border-bottom: 3px solid transparent; margin-bottom: -2px; font-family: inherit;
    }
    .tab-btn.active { color: var(--accent); border-bottom-color: var(--accent); }
    .tab-pane { display: none; }
    .tab-pane.active { display: block; }
    .toolbar {
      display: flex; flex-wrap: wrap; gap: 10px; align-items: center; margin-bottom: 14px;
      background: var(--surface); padding: 12px 14px; border: 1px solid var(--border); border-radius: 10px;
    }
    .toolbar input, .toolbar select {
      padding: 7px 11px; border: 1px solid #cbd5e1; border-radius: 8px; font-size: 13px; font-family: inherit; background: #fff;
    }
    .toolbar input { min-width: 240px; flex: 1; }
    .chip-btn {
      border: 1px solid #cbd5e1; background: #fff; padding: 6px 12px; border-radius: 999px;
      font-size: 12px; font-weight: 700; cursor: pointer; font-family: inherit;
    }
    .chip-btn.active[data-sev=""BLOCKER""] { background: var(--blocker-bg); color: var(--blocker-fg); border-color: #fca5a5; }
    .chip-btn.active[data-sev=""WARNING""] { background: var(--warning-bg); color: var(--warning-fg); border-color: #fcd34d; }
    .chip-btn.active[data-sev=""INFO""] { background: var(--info-bg); color: var(--info-fg); border-color: #93c5fd; }
    .table-wrap { background: var(--surface); border: 1px solid var(--border); border-radius: 12px; overflow: auto; max-height: 680px; }
    table { width: 100%; border-collapse: collapse; font-size: 13px; }
    th, td { padding: 10px 12px; border-bottom: 1px solid var(--border); text-align: left; vertical-align: top; }
    th {
      background: #f1f5f9; position: sticky; top: 0; z-index: 2; font-weight: 700;
      color: var(--primary); cursor: pointer; user-select: none; white-space: nowrap;
    }
    tr:hover td { background: #f8fafc; }
    .mono { font-family: ui-monospace, SFMono-Regular, Consolas, monospace; font-size: 12px; }
    .copy-btn {
      border: 1px solid #cbd5e1; background: #f8fafc; border-radius: 6px; padding: 2px 7px;
      font-size: 11px; cursor: pointer; margin-left: 4px;
    }
    .copy-btn:hover { background: #e2e8f0; }
    .reg-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(290px, 1fr)); gap: 14px; margin-bottom: 18px; }
    .muted { color: var(--muted); }
    .toast {
      position: fixed; right: 20px; bottom: 20px; background: #0f172a; color: #fff;
      padding: 10px 16px; border-radius: 8px; font-size: 13px; display: none; z-index: 99;
    }
  </style>
</head>
<body>
<div class=""container"">
  <div class=""header"">
    <div>
      <h1>Revit 出圖前模型與圖紙檢核儀表板</h1>
      <div class=""meta-line"">
        <span>專案：<strong>__DOC_TITLE__</strong></span>
        <span>規則檔：<strong>__PROFILE_NAME__</strong></span>
        <span>用途類組：<strong>__OCCUPANCY__</strong></span>
        <span>目標圖紙：<strong>__TARGET_SHEETS__ 張</strong></span>
        <span>產出時間：__GENERATED_AT__</span>
        <span>空間定位：<strong>__SPATIAL_SUMMARY__</strong></span>
        <span>連結模型：__LINKED_MODELS__</span>
      </div>
    </div>
    <div class=""score-box"">
      <div>
        <div class=""score-num"">__SCORE__%</div>
        <div class=""score-label"">出圖準備度評分</div>
      </div>
      <span class=""pill __STATUS_CLASS__"">__STATUS_LABEL__</span>
    </div>
  </div>

  <div class=""kpi-grid"">
    <div class=""kpi-card"">
      <div class=""kpi-title"">目標檢核圖紙數</div>
      <div class=""kpi-val"">__TARGET_SHEETS__</div>
      <div class=""kpi-sub"">模型總圖紙 __TOTAL_SHEETS__ 張</div>
    </div>
    <div class=""kpi-card"">
      <div class=""kpi-title"">BLOCKER (禁止出圖)</div>
      <div class=""kpi-val"" style=""color:#dc2626"">__BLOCKER_COUNT__</div>
      <div class=""kpi-sub"">必須修正後才能發圖</div>
    </div>
    <div class=""kpi-card"">
      <div class=""kpi-title"">WARNING (需複核)</div>
      <div class=""kpi-val"" style=""color:#d97706"">__WARNING_COUNT__</div>
      <div class=""kpi-sub"">可能影響標註與數量核對</div>
    </div>
    <div class=""kpi-card"">
      <div class=""kpi-title"">INFO (建議改善)</div>
      <div class=""kpi-val"" style=""color:#2563eb"">__INFO_COUNT__</div>
      <div class=""kpi-sub"">輕微幾何或命名提示</div>
    </div>
    <div class=""kpi-card"">
      <div class=""kpi-title"">Revit 模型警告總數</div>
      <div class=""kpi-val"">__TOTAL_WARNINGS__</div>
      <div class=""kpi-sub"">共 __WARNING_GROUPS__ 類警告</div>
    </div>
    <div class=""kpi-card"">
      <div class=""kpi-title"">建築技術規則檢討 (L5)</div>
      <div class=""kpi-val"" style=""color:#4338ca"">__CODE_PASS__ / __CODE_TOTAL__</div>
      <div class=""kpi-sub"">異常 __CODE_FAILS__ 項・人工確認 __CODE_MANUAL__ 項</div>
    </div>
  </div>

  <div class=""charts-grid"">
    <div class=""panel"">
      <h2>五層檢核問題分布</h2>
      <div id=""layerChart""></div>
    </div>
    <div class=""panel"">
      <h2>圖紙系列問題分布（依圖號前綴）</h2>
      <div id=""seriesChart""></div>
    </div>
  </div>

  <div class=""tabs"">
    <button class=""tab-btn active"" data-tab=""issues"">待修正清單 (<span id=""issueCountBadge"">0</span>)</button>
    <button class=""tab-btn"" data-tab=""code"">技術規則檢討 (__CODE_TOTAL__)</button>
    <button class=""tab-btn"" data-tab=""sheets"">圖紙逐張矩陣 (__MATRIX_COUNT__)</button>
    <button class=""tab-btn"" data-tab=""health"">法規與模型健康</button>
    <button class=""tab-btn"" data-tab=""modules"">檢核模組狀態</button>
  </div>

  <div id=""tab-issues"" class=""tab-pane active"">
    <div class=""toolbar"">
      <input type=""text"" id=""searchInput"" placeholder=""搜尋樓層、空間／房間、軸網、圖號 (例：AR5-01 / A2-01)、門窗號 (D1/W1) 或關鍵字..."">
      <button class=""chip-btn active"" data-sev=""BLOCKER"">BLOCKER</button>
      <button class=""chip-btn active"" data-sev=""WARNING"">WARNING</button>
      <button class=""chip-btn active"" data-sev=""INFO"">INFO</button>
      <select id=""layerFilter""><option value="""">全部檢核層</option></select>
      <select id=""seriesFilter""><option value="""">全部圖紙系列</option></select>
      <select id=""levelFilter""><option value="""">全部樓層</option></select>
    </div>
    <div class=""table-wrap"">
      <table>
        <thead>
          <tr>
            <th data-sort=""id"">編號</th>
            <th data-sort=""severity"">等級</th>
            <th data-sort=""layer"">檢核層</th>
            <th data-sort=""series"">系列</th>
            <th data-sort=""sheetNumber"">圖號／圖名</th>
            <th data-sort=""location"">所在位置（樓層／空間／軸網）</th>
            <th>問題摘要與詳細說明</th>
            <th>建議處置</th>
          </tr>
        </thead>
        <tbody id=""issuesTbody""></tbody>
      </table>
    </div>
  </div>

  <div id=""tab-code"" class=""tab-pane"">
    <div class=""toolbar"">
      <input type=""text"" id=""codeSearch"" placeholder=""搜尋條文 (§32/§33/§41/§101/§167)、類別或位置..."">
      <select id=""codeStatusFilter"">
        <option value="""">全部狀態</option>
        <option value=""BLOCKER"">僅看 BLOCKER</option>
        <option value=""WARNING"">僅看 WARNING</option>
        <option value=""PASS"">僅看 PASS</option>
        <option value=""MANUAL"">僅看 MANUAL (人工確認)</option>
      </select>
    </div>
    <div class=""table-wrap"">
      <table>
        <thead>
          <tr>
            <th>狀態</th>
            <th>法規條文</th>
            <th>類別</th>
            <th>檢討項目</th>
            <th>檢核 / 異常</th>
            <th>法定門檻</th>
            <th>實測摘要與明細</th>
            <th>代表位置（樓層／空間／軸網）</th>
          </tr>
        </thead>
        <tbody id=""codeTbody""></tbody>
      </table>
    </div>
  </div>

  <div id=""tab-sheets"" class=""tab-pane"">
    <div class=""toolbar"">
      <input type=""text"" id=""sheetSearch"" placeholder=""篩選圖號或圖名..."">
      <select id=""sheetStatusFilter"">
        <option value="""">全部狀態</option>
        <option value=""BLOCKER"">僅看 BLOCKER</option>
        <option value=""WARNING"">僅看 WARNING</option>
        <option value=""PASS"">僅看 PASS</option>
      </select>
    </div>
    <div class=""table-wrap"">
      <table>
        <thead>
          <tr>
            <th>圖號</th>
            <th>圖紙名稱</th>
            <th>索引納管</th>
            <th>視埠數</th>
            <th>空圖</th>
            <th>視埠重疊</th>
            <th>圖框狀態</th>
            <th>問題數</th>
            <th>狀態</th>
          </tr>
        </thead>
        <tbody id=""sheetsTbody""></tbody>
      </table>
    </div>
  </div>

  <div id=""tab-health"" class=""tab-pane"">
    <div class=""reg-grid"" id=""regCards""></div>
    <div class=""panel"">
      <h2>Revit 模型警告群組總表（共 __TOTAL_WARNINGS__ 則）</h2>
      <div class=""table-wrap"" style=""max-height:520px"">
        <table>
          <thead>
            <tr>
              <th>分級</th>
              <th>數量</th>
              <th>警告訊息</th>
              <th>代表位置（樓層／空間／軸網）</th>
            </tr>
          </thead>
          <tbody id=""warningsTbody""></tbody>
        </table>
      </div>
    </div>
  </div>

  <div id=""tab-modules"" class=""tab-pane"">
    <div class=""table-wrap"">
      <table>
        <thead>
          <tr>
            <th>檢核模組</th>
            <th>狀態</th>
            <th>說明</th>
          </tr>
        </thead>
        <tbody id=""modulesTbody""></tbody>
      </table>
    </div>
  </div>
</div>

<div class=""toast"" id=""toast"">已複製</div>

<script id=""qa-data"" type=""application/json"">__EMBEDDED_DATA__</script>
<script>
(function() {
  const DATA = JSON.parse(document.getElementById('qa-data').textContent);
  function esc(s) {
    return String(s ?? '').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/""/g,'&quot;');
  }
  function sevPill(sev) {
    const u = String(sev || '').toUpperCase();
    const cls = u === 'BLOCKER' ? 'pill-blocker' : (u === 'WARNING' ? 'pill-warning' : (u === 'PASS' || u === 'RAN' ? 'pill-pass' : (u === 'MANUAL' ? 'pill-manual' : 'pill-info')));
    return '<span class=""pill ' + cls + '"">' + esc(u) + '</span>';
  }
  function showToast(msg) {
    const t = document.getElementById('toast');
    t.textContent = msg;
    t.style.display = 'block';
    clearTimeout(window.__toastTimer);
    window.__toastTimer = setTimeout(() => { t.style.display = 'none'; }, 1800);
  }
  function escJsStr(s) {
    return esc(String(s ?? '').replace(/\\/g, '\\\\').replace(/'/g, ""\\'"").replace(/\r?\n/g, ' '));
  }
  window.copyText = function(txt) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(txt).then(() => showToast('已複製：' + txt));
    } else {
      showToast('位置：' + txt);
    }
  };
  function renderBars(containerId, items) {
    const el = document.getElementById(containerId);
    const maxVal = Math.max(1, ...items.map(x => x.blocker + x.warning + x.info));
    el.innerHTML = items.map(x => {
      const tot = x.blocker + x.warning + x.info;
      const bw = (x.blocker / maxVal * 100).toFixed(1);
      const ww = (x.warning / maxVal * 100).toFixed(1);
      const iw = (x.info / maxVal * 100).toFixed(1);
      return '<div class=""bar-row"">' +
        '<div class=""bar-head""><span>' + esc(x.label) + '</span><span class=""muted"">B:' + x.blocker + ' / W:' + x.warning + ' / I:' + x.info + '</span></div>' +
        '<div class=""bar-track"" title=""Total ' + tot + '"">' +
          '<div class=""seg-b"" style=""width:' + bw + '%""></div>' +
          '<div class=""seg-w"" style=""width:' + ww + '%""></div>' +
          '<div class=""seg-i"" style=""width:' + iw + '%""></div>' +
        '</div></div>';
    }).join('');
  }
  renderBars('layerChart', DATA.layerStats || []);
  renderBars('seriesChart', DATA.seriesStats || []);

  document.querySelectorAll('.tab-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.tab-btn').forEach(b => b.classList.remove('active'));
      document.querySelectorAll('.tab-pane').forEach(p => p.classList.remove('active'));
      btn.classList.add('active');
      document.getElementById('tab-' + btn.dataset.tab).classList.add('active');
    });
  });

  const SHOW_IDS = __SHOW_IDS__;
  const layerSel = document.getElementById('layerFilter');
  const seriesSel = document.getElementById('seriesFilter');
  const levelSel = document.getElementById('levelFilter');
  [...new Set((DATA.issues || []).map(i => i.layer).filter(Boolean))].forEach(l => {
    const o = document.createElement('option'); o.value = l; o.textContent = l; layerSel.appendChild(o);
  });
  [...new Set((DATA.issues || []).map(i => i.series).filter(Boolean))].sort().forEach(s => {
    const o = document.createElement('option'); o.value = s; o.textContent = s; seriesSel.appendChild(o);
  });
  [...new Set((DATA.issues || []).map(i => i.level).filter(Boolean))]
    .sort((a, b) => String(a).localeCompare(String(b), 'zh-Hant', { numeric: true }))
    .forEach(lv => {
      const o = document.createElement('option'); o.value = lv; o.textContent = lv; levelSel.appendChild(o);
    });

  const activeSev = new Set(['BLOCKER', 'WARNING', 'INFO']);
  document.querySelectorAll('.chip-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      const sev = btn.dataset.sev;
      if (activeSev.has(sev)) { activeSev.delete(sev); btn.classList.remove('active'); }
      else { activeSev.add(sev); btn.classList.add('active'); }
      renderIssues();
    });
  });
  document.getElementById('searchInput').addEventListener('input', renderIssues);
  layerSel.addEventListener('change', renderIssues);
  seriesSel.addEventListener('change', renderIssues);
  levelSel.addEventListener('change', renderIssues);

  let sortKey = 'id';
  let sortAsc = true;
  document.querySelectorAll('th[data-sort]').forEach(th => {
    th.addEventListener('click', () => {
      const k = th.dataset.sort;
      if (sortKey === k) sortAsc = !sortAsc; else { sortKey = k; sortAsc = true; }
      renderIssues();
    });
  });

  function renderIssues() {
    const q = document.getElementById('searchInput').value.trim().toLowerCase();
    const lf = layerSel.value;
    const sf = seriesSel.value;
    const lvf = levelSel.value;
    const filtered = (DATA.issues || []).filter(it => {
      if (!activeSev.has(it.severity)) return false;
      if (lf && it.layer !== lf) return false;
      if (sf && it.series !== sf) return false;
      if (lvf && (it.level || '') !== lvf) return false;
      if (q) {
        const parts = [it.id, it.sheetNumber, it.sheetName, it.viewName, it.level, it.roomName, it.gridRef, it.location, it.elementDesc, it.ruleId, it.summary, it.detail];
        if (SHOW_IDS) { parts.push(it.viewId, it.elementId); }
        const hay = parts.join(' ').toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    }).sort((a, b) => {
      const av = String(a[sortKey] ?? '');
      const bv = String(b[sortKey] ?? '');
      return sortAsc ? av.localeCompare(bv, 'zh-Hant', { numeric: true }) : bv.localeCompare(av, 'zh-Hant', { numeric: true });
    });

    document.getElementById('issueCountBadge').textContent = filtered.length;
    document.getElementById('issuesTbody').innerHTML = filtered.slice(0, 1000).map(it => {
      const sheetMain = it.sheetNumber ? ('<strong>' + esc(it.sheetNumber) + '</strong>') : '<span class=""muted"">全案模型</span>';
      const sheetSub = it.sheetName ? ('<div class=""muted"" style=""font-size:11px;margin-top:2px"">' + esc(it.sheetName) + '</div>') : '';
      const locMain = it.location || it.sheetAndViewDisplay || '-';
      const subParts = [];
      if (it.viewName && locMain.indexOf(it.viewName) < 0) subParts.push('視圖：' + esc(it.viewName));
      if (it.elementDesc && locMain.indexOf(it.elementDesc) < 0) subParts.push('元件：' + esc(it.elementDesc));
      if (SHOW_IDS) {
        if (it.viewId && it.viewId > 0) subParts.push('View:' + esc(it.viewId));
        if (it.elementId) subParts.push('Elem:' + esc(it.elementId));
      }
      const locCopy = '<button class=""copy-btn"" onclick=""copyText(\'' + escJsStr(locMain) + '\')"">複製</button>';
      const locSub = subParts.length ? ('<div class=""muted"" style=""font-size:11px;margin-top:3px"">' + subParts.join(' ｜ ') + '</div>') : '';
      return '<tr>' +
        '<td class=""mono"">' + esc(it.id) + '</td>' +
        '<td>' + sevPill(it.severity) + '</td>' +
        '<td>' + esc(it.layer) + '</td>' +
        '<td class=""mono"">' + esc(it.series) + '</td>' +
        '<td class=""mono"">' + sheetMain + sheetSub + '</td>' +
        '<td><strong>' + esc(locMain) + '</strong>' + locCopy + locSub + '</td>' +
        '<td><strong>' + esc(it.summary) + '</strong><div class=""muted"" style=""font-size:12px;margin-top:3px"">' + esc(it.detail) + '</div></td>' +
        '<td style=""font-size:12px"">' + esc(it.recommendedAction) + '</td>' +
      '</tr>';
    }).join('');
  }
  renderIssues();

  function renderSheets() {
    const q = document.getElementById('sheetSearch').value.trim().toLowerCase();
    const st = document.getElementById('sheetStatusFilter').value;
    const rows = (DATA.sheetMatrix || []).filter(s => {
      if (st && s.status !== st) return false;
      if (q && !(s.sheetNumber + ' ' + s.sheetName).toLowerCase().includes(q)) return false;
      return true;
    });
    document.getElementById('sheetsTbody').innerHTML = rows.map(s => '<tr>' +
      '<td class=""mono""><strong>' + esc(s.sheetNumber) + '</strong></td>' +
      '<td>' + esc(s.sheetName || '<span class=""muted"">(空白)</span>') + '</td>' +
      '<td>' + (s.indexed ? '<span class=""pill pill-pass"">已納管</span>' : '<span class=""pill pill-warning"">未列索引</span>') + '</td>' +
      '<td class=""mono"">' + s.viewportCount + '</td>' +
      '<td>' + (s.isEmpty ? '<span class=""pill pill-blocker"">空圖</span>' : '否') + '</td>' +
      '<td class=""mono"">' + s.overlapCount + '</td>' +
      '<td>' + esc(s.titleblockStatus) + '</td>' +
      '<td class=""mono"">' + s.issueCount + '</td>' +
      '<td>' + sevPill(s.status) + '</td>' +
    '</tr>').join('');
  }
  document.getElementById('sheetSearch').addEventListener('input', renderSheets);
  document.getElementById('sheetStatusFilter').addEventListener('change', renderSheets);
  renderSheets();

  document.getElementById('regCards').innerHTML = (DATA.regulatory || []).map(r =>
    '<div class=""kpi-card"">' +
      '<div style=""display:flex;justify-content:space-between;align-items:center"">' +
        '<strong>' + esc(r.title) + '</strong>' + sevPill(r.status) +
      '</div>' +
      '<div style=""margin-top:8px;font-size:13px"">' + esc(r.summary) + '</div>' +
      '<div class=""muted"" style=""font-size:12px;margin-top:4px"">' + esc(r.detail) + '</div>' +
    '</div>'
  ).join('');

  document.getElementById('warningsTbody').innerHTML = (DATA.modelWarnings || []).map(w => {
    const locs = (w.sampleLocations && w.sampleLocations.length)
      ? w.sampleLocations.slice(0, 6).map(l => '<div style=""margin-bottom:3px""><strong>' + esc(l) + '</strong></div>').join('')
      : ('<span class=""muted"">' + esc(w.sampleLocationsText || ('尚未反查空間位置（共 ' + w.count + ' 處）')) + '</span>');
    const idLine = (SHOW_IDS && w.sampleElementIds && w.sampleElementIds.length)
      ? ('<div class=""muted mono"" style=""font-size:11px;margin-top:3px"">ID: ' + esc(w.sampleElementIds.slice(0, 6).join(', ')) + '</div>')
      : '';
    return '<tr>' +
      '<td>' + sevPill(w.severity) + '</td>' +
      '<td class=""mono""><strong>' + w.count + '</strong></td>' +
      '<td>' + esc(w.message) + '</td>' +
      '<td>' + locs + idLine + '</td>' +
    '</tr>';
  }).join('');

  document.getElementById('modulesTbody').innerHTML = ((DATA.meta && DATA.meta.moduleStatus) || []).map(m =>
    '<tr><td class=""mono""><strong>' + esc(m.module) + '</strong></td><td>' + sevPill(m.status) + '</td><td>' + esc(m.note || '') + '</td></tr>'
  ).join('');

  function renderCodeChecks() {
    const q = document.getElementById('codeSearch').value.trim().toLowerCase();
    const st = document.getElementById('codeStatusFilter').value;
    const rows = (DATA.buildingCodeChecks || []).filter(c => {
      if (st && c.status !== st) return false;
      if (q) {
        const hay = [c.article, c.category, c.title, c.threshold, c.summary, c.detail, c.sampleLocationsText].join(' ').toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
    document.getElementById('codeTbody').innerHTML = rows.map(c => {
      const sampleLocs = (c.sampleLocations || []).slice(0, 5).map(loc =>
        '<div style=""margin-bottom:3px""><strong>' + esc(loc) + '</strong><button class=""copy-btn"" onclick=""copyText(\'' + escJsStr(loc) + '\')"">複製</button></div>'
      ).join('');
      const idLine = (SHOW_IDS && c.sampleElementIds && c.sampleElementIds.length)
        ? ('<div class=""muted mono"" style=""font-size:11px;margin-top:3px"">ID: ' + esc(c.sampleElementIds.slice(0, 5).join(', ')) + '</div>')
        : '';
      return '<tr>' +
        '<td>' + sevPill(c.status) + '</td>' +
        '<td class=""mono""><strong>' + esc(c.article) + '</strong></td>' +
        '<td>' + esc(c.category) + '</td>' +
        '<td><strong>' + esc(c.title) + '</strong></td>' +
        '<td class=""mono"">' + esc(c.checkedCount) + ' / <span style=""color:' + (c.failCount > 0 ? '#dc2626' : '#166534') + '""><strong>' + esc(c.failCount) + '</strong></span></td>' +
        '<td style=""font-size:12px"">' + esc(c.threshold) + '</td>' +
        '<td><strong>' + esc(c.summary) + '</strong><div class=""muted"" style=""font-size:12px;margin-top:3px"">' + esc(c.detail) + '</div></td>' +
        '<td>' + (sampleLocs || '<span class=""muted"">-</span>') + idLine + '</td>' +
      '</tr>';
    }).join('');
  }
  document.getElementById('codeSearch').addEventListener('input', renderCodeChecks);
  document.getElementById('codeStatusFilter').addEventListener('change', renderCodeChecks);
  renderCodeChecks();
})();
</script>
</body>
</html>";

            int codeTotal = result.BuildingCodeChecks != null ? result.BuildingCodeChecks.Count : 0;
            int codePass = summary.BuildingCodePassed;
            int codeFails = summary.BuildingCodeBlockers + summary.BuildingCodeWarnings;
            int codeManual = summary.BuildingCodeManual;

            return template
                .Replace("__DOC_TITLE__", EscapeHtml(meta.DocumentTitle))
                .Replace("__PROFILE_NAME__", EscapeHtml(meta.ProfileName))
                .Replace("__OCCUPANCY__", EscapeHtml(string.IsNullOrEmpty(meta.OccupancyProfile) ? "依規則檔預設" : meta.OccupancyProfile))
                .Replace("__TARGET_SHEETS__", summary.TargetSheetCount.ToString())
                .Replace("__TOTAL_SHEETS__", summary.TotalSheetsInModel.ToString())
                .Replace("__GENERATED_AT__", EscapeHtml(meta.GeneratedAt))
                .Replace("__SPATIAL_SUMMARY__", EscapeHtml(string.IsNullOrEmpty(meta.SpatialSummary) ? "未啟用" : meta.SpatialSummary))
                .Replace("__LINKED_MODELS__", EscapeHtml(string.IsNullOrEmpty(meta.LinkedModelSummary) ? "無" : meta.LinkedModelSummary))
                .Replace("__SCORE__", summary.ReadinessScore.ToString())
                .Replace("__STATUS_CLASS__", statusClass)
                .Replace("__STATUS_LABEL__", statusLabel)
                .Replace("__BLOCKER_COUNT__", summary.BlockerCount.ToString())
                .Replace("__WARNING_COUNT__", summary.WarningCount.ToString())
                .Replace("__INFO_COUNT__", summary.InfoCount.ToString())
                .Replace("__TOTAL_WARNINGS__", summary.TotalModelWarnings.ToString())
                .Replace("__WARNING_GROUPS__", summary.ModelWarningGroups.ToString())
                .Replace("__REG_CHECKS__", summary.RegulatoryChecksRan.ToString())
                .Replace("__REG_FAILS__", summary.RegulatoryFailures.ToString())
                .Replace("__CODE_TOTAL__", codeTotal.ToString())
                .Replace("__CODE_PASS__", codePass.ToString())
                .Replace("__CODE_FAILS__", codeFails.ToString())
                .Replace("__CODE_MANUAL__", codeManual.ToString())
                .Replace("__MATRIX_COUNT__", result.SheetMatrix.Count.ToString())
                .Replace("__SHOW_IDS__", showIds ? "true" : "false")
                .Replace("__EMBEDDED_DATA__", embeddedData);
        }
    }
}
