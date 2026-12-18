function escapeHtml(str) {
  return String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function safeJsonEmbed(obj) {
  return JSON.stringify(obj).replace(/<\//g, '<\\/');
}

/**
 * Render a zero-dependency offline HTML QA Dashboard.
 * By default (`showIds = false`), omits raw ElementId / ViewId from all embedded data and tables,
 * presenting human-readable spatial locations (樓層／空間／軸網／圖紙視圖) instead.
 * @param {object} auditResult
 * @param {Array<{sheetNumber: string, viewName?: string, caption?: string, dataUri?: string, fileName?: string}>} screenshots
 * @param {{ showIds?: boolean }} options
 */
export function renderHtmlReport(auditResult, screenshots = [], options = {}) {
  const showIds = Boolean(options.showIds);
  const { meta, summary, layerStats, seriesStats, issues, sheetMatrix, modelWarnings, regulatory, buildingCodeChecks = [] } = auditResult;

  const sanitizedIssues = showIds
    ? issues
    : issues.map(({ elementId, viewId, ...rest }) => rest);

  const sanitizedWarnings = showIds
    ? modelWarnings
    : (modelWarnings || []).map(({ sampleElementIds, ...rest }) => rest);

  const sanitizedCodeChecks = showIds
    ? buildingCodeChecks
    : (buildingCodeChecks || []).map(({ sampleElementIds, ...rest }) => rest);

  const embeddedData = safeJsonEmbed({
    meta,
    summary,
    layerStats,
    seriesStats,
    issues: sanitizedIssues,
    sheetMatrix,
    modelWarnings: sanitizedWarnings,
    regulatory,
    buildingCodeChecks: sanitizedCodeChecks,
    screenshots,
  });

  const statusLabel = summary.blockerCount > 0
    ? '禁止出圖 (BLOCKER)'
    : (summary.warningCount > 0 ? '需複核 (WARNING)' : '可出圖 (PASS)');
  const statusClass = summary.blockerCount > 0
    ? 'pill-blocker'
    : (summary.warningCount > 0 ? 'pill-warning' : 'pill-pass');

  const sp = meta.spatialStats || {};

  return `<!DOCTYPE html>
<html lang="zh-Hant">
<head>
  <meta charset="UTF-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>Revit 出圖前模型與圖紙檢核報告 — ${escapeHtml(meta.documentTitle)}</title>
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
      font-family: "Microsoft JhengHei", -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif;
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

    .charts-grid {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 16px;
      margin-bottom: 20px;
    }
    @media (max-width: 960px) { .charts-grid { grid-template-columns: 1fr; } }
    .panel {
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: 12px;
      padding: 18px 20px;
    }
    .panel h2 { margin: 0 0 12px; font-size: 15px; font-weight: 700; color: var(--primary); }
    .bar-row { margin-bottom: 10px; }
    .bar-head { display: flex; justify-content: space-between; font-size: 13px; margin-bottom: 4px; }
    .bar-track {
      height: 10px;
      background: #f1f5f9;
      border-radius: 999px;
      overflow: hidden;
      display: flex;
    }
    .seg-b { background: #ef4444; }
    .seg-w { background: #f59e0b; }
    .seg-i { background: #3b82f6; }

    .tabs {
      display: flex;
      gap: 8px;
      border-bottom: 2px solid var(--border);
      margin-bottom: 16px;
      flex-wrap: wrap;
    }
    .tab-btn {
      border: none;
      background: transparent;
      padding: 10px 16px;
      font-size: 14px;
      font-weight: 700;
      color: var(--muted);
      cursor: pointer;
      border-bottom: 3px solid transparent;
      margin-bottom: -2px;
      font-family: inherit;
    }
    .tab-btn.active { color: var(--accent); border-bottom-color: var(--accent); }
    .tab-pane { display: none; }
    .tab-pane.active { display: block; }

    .toolbar {
      display: flex;
      flex-wrap: wrap;
      gap: 10px;
      align-items: center;
      margin-bottom: 14px;
      background: var(--surface);
      padding: 12px 14px;
      border: 1px solid var(--border);
      border-radius: 10px;
    }
    .toolbar input, .toolbar select {
      padding: 7px 11px;
      border: 1px solid #cbd5e1;
      border-radius: 8px;
      font-size: 13px;
      font-family: inherit;
      background: #fff;
    }
    .toolbar input { min-width: 240px; flex: 1; }
    .chip-btn {
      border: 1px solid #cbd5e1;
      background: #fff;
      padding: 6px 12px;
      border-radius: 999px;
      font-size: 12px;
      font-weight: 700;
      cursor: pointer;
      font-family: inherit;
    }
    .chip-btn.active[data-sev="BLOCKER"] { background: var(--blocker-bg); color: var(--blocker-fg); border-color: #fca5a5; }
    .chip-btn.active[data-sev="WARNING"] { background: var(--warning-bg); color: var(--warning-fg); border-color: #fcd34d; }
    .chip-btn.active[data-sev="INFO"] { background: var(--info-bg); color: var(--info-fg); border-color: #93c5fd; }

    .table-wrap {
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: 12px;
      overflow: auto;
      max-height: 680px;
    }
    table { width: 100%; border-collapse: collapse; font-size: 13px; }
    th, td { padding: 10px 12px; border-bottom: 1px solid var(--border); text-align: left; vertical-align: top; }
    th {
      background: #f1f5f9;
      position: sticky;
      top: 0;
      z-index: 2;
      font-weight: 700;
      color: var(--primary);
      cursor: pointer;
      user-select: none;
      white-space: nowrap;
    }
    tr:hover td { background: #f8fafc; }
    .mono { font-family: ui-monospace, SFMono-Regular, Consolas, monospace; font-size: 12px; }
    .loc-badge { font-weight: 600; color: #0f172a; }
    .loc-list { margin: 0; padding-left: 16px; font-size: 12px; }
    .loc-list li { margin-bottom: 2px; }
    .copy-btn {
      border: 1px solid #cbd5e1;
      background: #f8fafc;
      border-radius: 6px;
      padding: 2px 7px;
      font-size: 11px;
      cursor: pointer;
      margin-left: 4px;
    }
    .copy-btn:hover { background: #e2e8f0; }
    .reg-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(290px, 1fr)); gap: 14px; margin-bottom: 18px; }
    .gallery-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(380px, 1fr)); gap: 16px; }
    .shot-card {
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: 12px;
      overflow: hidden;
    }
    .shot-card img { width: 100%; display: block; background: #f1f5f9; }
    .shot-meta { padding: 12px 14px; font-size: 13px; }
    .muted { color: var(--muted); }
    .toast {
      position: fixed;
      right: 20px;
      bottom: 20px;
      background: #0f172a;
      color: #fff;
      padding: 10px 16px;
      border-radius: 8px;
      font-size: 13px;
      display: none;
      z-index: 99;
    }
  </style>
</head>
<body>
<div class="container">
  <div class="header">
    <div>
      <h1>Revit 出圖前模型與圖紙檢核儀表板</h1>
      <div class="meta-line">
        <span>專案：<strong>${escapeHtml(meta.documentTitle)}</strong></span>
        <span>規則檔：<strong>${escapeHtml(meta.profileName)}</strong></span>
        <span>用途類組：<strong>${escapeHtml(meta.occupancyProfile || '依規則檔預設')}</strong></span>
        <span>目標圖紙：<strong>${summary.targetSheetCount} 張</strong></span>
        <span>空間定位：<strong>樓層 ${sp.levelsCount ?? 0} / 軸網 ${sp.gridsCount ?? 0} / 房間 ${sp.roomsCount ?? 0}</strong></span>
        <span>產出時間：${escapeHtml(meta.generatedAt)}</span>
        <span>連結模型：${escapeHtml(meta.linkedModelSummary || '無')}</span>
      </div>
    </div>
    <div class="score-box">
      <div>
        <div class="score-num">${summary.readinessScore}%</div>
        <div class="score-label">出圖準備度評分</div>
      </div>
      <span class="pill ${statusClass}">${statusLabel}</span>
    </div>
  </div>

  <div class="kpi-grid">
    <div class="kpi-card">
      <div class="kpi-title">目標檢核圖紙數</div>
      <div class="kpi-val">${summary.targetSheetCount}</div>
      <div class="kpi-sub">模型總圖紙 ${summary.totalSheetsInModel} 張</div>
    </div>
    <div class="kpi-card">
      <div class="kpi-title">BLOCKER (禁止出圖)</div>
      <div class="kpi-val" style="color:#dc2626">${summary.blockerCount}</div>
      <div class="kpi-sub">必須修正後才能發圖</div>
    </div>
    <div class="kpi-card">
      <div class="kpi-title">WARNING (需複核)</div>
      <div class="kpi-val" style="color:#d97706">${summary.warningCount}</div>
      <div class="kpi-sub">可能影響標註與數量核對</div>
    </div>
    <div class="kpi-card">
      <div class="kpi-title">INFO (建議改善)</div>
      <div class="kpi-val" style="color:#2563eb">${summary.infoCount}</div>
      <div class="kpi-sub">輕微幾何或命名提示</div>
    </div>
    <div class="kpi-card">
      <div class="kpi-title">Revit 模型警告總數</div>
      <div class="kpi-val">${summary.totalModelWarnings}</div>
      <div class="kpi-sub">共 ${summary.modelWarningGroups} 類警告</div>
    </div>
    <div class="kpi-card">
      <div class="kpi-title">建築技術規則檢討 (L5)</div>
      <div class="kpi-val" style="color:#4338ca">${summary.buildingCodePassed ?? 0} / ${sanitizedCodeChecks.length}</div>
      <div class="kpi-sub">異常 ${(summary.buildingCodeBlockers ?? 0) + (summary.buildingCodeWarnings ?? 0)} 項・人工 ${summary.buildingCodeManual ?? 0} 項</div>
    </div>
  </div>

  <div class="charts-grid">
    <div class="panel">
      <h2>五層檢核問題分布</h2>
      <div id="layerChart"></div>
    </div>
    <div class="panel">
      <h2>圖紙系列問題分布（依圖號前綴）</h2>
      <div id="seriesChart"></div>
    </div>
  </div>

  <div class="tabs">
    <button class="tab-btn active" data-tab="issues">待修正清單 (<span id="issueCountBadge">0</span>)</button>
    <button class="tab-btn" data-tab="code">技術規則檢討 (${sanitizedCodeChecks.length})</button>
    <button class="tab-btn" data-tab="sheets">圖紙逐張矩陣 (${sheetMatrix.length})</button>
    <button class="tab-btn" data-tab="health">法規與模型健康</button>
    <button class="tab-btn" data-tab="visual">視覺檢核快照 (${screenshots.length})</button>
  </div>

  <div id="tab-issues" class="tab-pane active">
    <div class="toolbar">
      <input type="text" id="searchInput" placeholder="搜尋樓層 (B1FL)、空間/房間、軸網 (X2-Ya3)、圖號 (AR5-01 / A2-01)、門窗號或關鍵字...">
      <button class="chip-btn active" data-sev="BLOCKER">BLOCKER</button>
      <button class="chip-btn active" data-sev="WARNING">WARNING</button>
      <button class="chip-btn active" data-sev="INFO">INFO</button>
      <select id="levelFilter"><option value="">全部樓層</option></select>
      <select id="layerFilter"><option value="">全部檢核層</option></select>
      <select id="seriesFilter"><option value="">全部圖紙系列</option></select>
    </div>
    <div class="table-wrap">
      <table>
        <thead>
          <tr>
            <th data-sort="id">編號</th>
            <th data-sort="severity">等級</th>
            <th data-sort="layer">檢核層</th>
            <th data-sort="sheetNumber">圖號／圖名</th>
            <th data-sort="location">所在位置（樓層／空間／軸網）</th>
            ${showIds ? '<th data-sort="elementId">圖元編號</th>' : ''}
            <th>問題摘要與詳細說明</th>
            <th>建議處置</th>
          </tr>
        </thead>
        <tbody id="issuesTbody"></tbody>
      </table>
    </div>
  </div>

  <div id="tab-code" class="tab-pane">
    <div class="toolbar">
      <input type="text" id="codeSearch" placeholder="搜尋條文 (§32/§33/§41/§101/§167)、樓層空間、類別或摘要...">
      <select id="codeStatusFilter">
        <option value="">全部狀態</option>
        <option value="BLOCKER">僅看 BLOCKER</option>
        <option value="WARNING">僅看 WARNING</option>
        <option value="PASS">僅看 PASS</option>
        <option value="MANUAL">僅看 MANUAL (人工確認)</option>
      </select>
    </div>
    <div class="table-wrap">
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
            <th>${showIds ? '代表位置與編號' : '代表位置（樓層／空間／軸網）'}</th>
          </tr>
        </thead>
        <tbody id="codeTbody"></tbody>
      </table>
    </div>
  </div>

  <div id="tab-sheets" class="tab-pane">
    <div class="toolbar">
      <input type="text" id="sheetSearch" placeholder="篩選圖號或圖名...">
      <select id="sheetStatusFilter">
        <option value="">全部狀態</option>
        <option value="BLOCKER">僅看 BLOCKER</option>
        <option value="WARNING">僅看 WARNING</option>
        <option value="PASS">僅看 PASS</option>
      </select>
    </div>
    <div class="table-wrap">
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
        <tbody id="sheetsTbody"></tbody>
      </table>
    </div>
  </div>

  <div id="tab-health" class="tab-pane">
    <div class="reg-grid" id="regCards"></div>
    <div class="panel">
      <h2>Revit 模型警告群組總表（共 ${summary.totalModelWarnings} 則）</h2>
      <div class="table-wrap" style="max-height:520px">
        <table>
          <thead>
            <tr>
              <th>分級</th>
              <th>數量</th>
              <th>警告訊息</th>
              <th>${showIds ? '代表位置與編號' : '代表位置（樓層／空間／軸網／元件）'}</th>
            </tr>
          </thead>
          <tbody id="warningsTbody"></tbody>
        </table>
      </div>
    </div>
  </div>

  <div id="tab-visual" class="tab-pane">
    <div class="gallery-grid" id="visualGallery"></div>
  </div>
</div>

${showIds ? '<div class="toast" id="toast">已複製</div>' : ''}

<script id="qa-data" type="application/json">${embeddedData}</script>
<script>
(function() {
  const SHOW_IDS = ${showIds ? 'true' : 'false'};
  const DATA = JSON.parse(document.getElementById('qa-data').textContent);

  function esc(s) {
    return String(s ?? '').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;');
  }
  function sevPill(sev) {
    const u = String(sev || '').toUpperCase();
    const cls = u === 'BLOCKER' ? 'pill-blocker' : (u === 'WARNING' ? 'pill-warning' : (u === 'PASS' ? 'pill-pass' : (u === 'MANUAL' ? 'pill-manual' : 'pill-info')));
    return '<span class="pill ' + cls + '">' + esc(u) + '</span>';
  }
  if (SHOW_IDS) {
    window.copyText = function(txt) {
      const t = document.getElementById('toast');
      const show = (msg) => {
        if (!t) return;
        t.textContent = msg;
        t.style.display = 'block';
        clearTimeout(window.__toastTimer);
        window.__toastTimer = setTimeout(() => { t.style.display = 'none'; }, 1800);
      };
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(txt).then(() => show('已複製：' + txt));
      } else {
        show('編號：' + txt);
      }
    };
  }

  function renderBars(containerId, items) {
    const el = document.getElementById(containerId);
    const maxVal = Math.max(1, ...items.map(x => x.blocker + x.warning + x.info));
    el.innerHTML = items.map(x => {
      const tot = x.blocker + x.warning + x.info;
      const bw = (x.blocker / maxVal * 100).toFixed(1);
      const ww = (x.warning / maxVal * 100).toFixed(1);
      const iw = (x.info / maxVal * 100).toFixed(1);
      return '<div class="bar-row">' +
        '<div class="bar-head"><span>' + esc(x.label) + '</span><span class="muted">B:' + x.blocker + ' / W:' + x.warning + ' / I:' + x.info + '</span></div>' +
        '<div class="bar-track" title="Total ' + tot + '">' +
          '<div class="seg-b" style="width:' + bw + '%"></div>' +
          '<div class="seg-w" style="width:' + ww + '%"></div>' +
          '<div class="seg-i" style="width:' + iw + '%"></div>' +
        '</div></div>';
    }).join('');
  }
  renderBars('layerChart', DATA.layerStats);
  renderBars('seriesChart', DATA.seriesStats);

  document.querySelectorAll('.tab-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.tab-btn').forEach(b => b.classList.remove('active'));
      document.querySelectorAll('.tab-pane').forEach(p => p.classList.remove('active'));
      btn.classList.add('active');
      document.getElementById('tab-' + btn.dataset.tab).classList.add('active');
    });
  });

  const levelSel = document.getElementById('levelFilter');
  const layerSel = document.getElementById('layerFilter');
  const seriesSel = document.getElementById('seriesFilter');
  [...new Set(DATA.issues.map(i => i.level).filter(Boolean))].sort((a, b) => a.localeCompare(b, 'en', { numeric: true })).forEach(lvl => {
    const o = document.createElement('option'); o.value = lvl; o.textContent = lvl; levelSel.appendChild(o);
  });
  [...new Set(DATA.issues.map(i => i.layer))].forEach(l => {
    const o = document.createElement('option'); o.value = l; o.textContent = l; layerSel.appendChild(o);
  });
  [...new Set(DATA.issues.map(i => i.series))].sort().forEach(s => {
    const o = document.createElement('option'); o.value = s; o.textContent = s; seriesSel.appendChild(o);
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
  levelSel.addEventListener('change', renderIssues);
  layerSel.addEventListener('change', renderIssues);
  seriesSel.addEventListener('change', renderIssues);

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
    const lvlf = levelSel.value;
    const lf = layerSel.value;
    const sf = seriesSel.value;
    const filtered = DATA.issues.filter(it => {
      if (!activeSev.has(it.severity)) return false;
      if (lvlf && it.level !== lvlf) return false;
      if (lf && it.layer !== lf) return false;
      if (sf && it.series !== sf) return false;
      if (q) {
        const hayFields = [
          it.id, it.sheetNumber, it.sheetName, it.viewName, it.level,
          it.roomName, it.gridRef, it.location, it.elementDesc,
          it.ruleId, it.summary, it.detail,
        ];
        if (SHOW_IDS) hayFields.push(it.viewId, it.elementId);
        if (!hayFields.join(' ').toLowerCase().includes(q)) return false;
      }
      return true;
    }).sort((a, b) => {
      const av = String(a[sortKey] ?? '');
      const bv = String(b[sortKey] ?? '');
      return sortAsc ? av.localeCompare(bv, 'zh-Hant', { numeric: true }) : bv.localeCompare(av, 'zh-Hant', { numeric: true });
    });

    document.getElementById('issueCountBadge').textContent = filtered.length;
    const tbody = document.getElementById('issuesTbody');
    tbody.innerHTML = filtered.slice(0, 1000).map(it => {
      const sheetCell = it.sheetNumber
        ? '<div class="mono"><strong>' + esc(it.sheetNumber) + '</strong></div>' + (it.sheetName ? '<div class="muted" style="font-size:12px">' + esc(it.sheetName) + '</div>' : '')
        : '<span class="muted">全案模型</span>';

      const locText = it.location || '-';
      const viewSub = (it.viewName && !locText.includes(it.viewName))
        ? '<div class="muted" style="font-size:12px;margin-top:2px">視圖：' + esc(it.viewName) + '</div>'
        : '';

      let idColHtml = '';
      if (SHOW_IDS) {
        const ids = [];
        if (it.viewId) ids.push('View:' + esc(it.viewId));
        if (it.elementId) ids.push('Elem:' + esc(it.elementId) + '<button class="copy-btn" onclick="copyText(\\'' + esc(it.elementId) + '\\')">複製</button>');
        idColHtml = '<td class="mono">' + (ids.join('<br>') || '-') + '</td>';
      }

      return '<tr>' +
        '<td class="mono">' + esc(it.id) + '</td>' +
        '<td>' + sevPill(it.severity) + '</td>' +
        '<td>' + esc(it.layer) + '</td>' +
        '<td>' + sheetCell + '</td>' +
        '<td><div class="loc-badge">' + esc(locText) + '</div>' + viewSub + '</td>' +
        idColHtml +
        '<td><strong>' + esc(it.summary) + '</strong><div class="muted" style="font-size:12px;margin-top:3px">' + esc(it.detail) + '</div></td>' +
        '<td style="font-size:12px">' + esc(it.recommendedAction) + '</td>' +
      '</tr>';
    }).join('');
  }
  renderIssues();

  function renderSheets() {
    const q = document.getElementById('sheetSearch').value.trim().toLowerCase();
    const st = document.getElementById('sheetStatusFilter').value;
    const rows = DATA.sheetMatrix.filter(s => {
      if (st && s.status !== st) return false;
      if (q && !(s.sheetNumber + ' ' + s.sheetName).toLowerCase().includes(q)) return false;
      return true;
    });
    document.getElementById('sheetsTbody').innerHTML = rows.map(s => '<tr>' +
      '<td class="mono"><strong>' + esc(s.sheetNumber) + '</strong></td>' +
      '<td>' + esc(s.sheetName || '<span class="muted">(空白)</span>') + '</td>' +
      '<td>' + (s.indexed ? '<span class="pill pill-pass">已納管</span>' : '<span class="pill pill-warning">未列索引</span>') + '</td>' +
      '<td class="mono">' + s.viewportCount + '</td>' +
      '<td>' + (s.isEmpty ? '<span class="pill pill-blocker">空圖</span>' : '否') + '</td>' +
      '<td class="mono">' + s.overlapCount + '</td>' +
      '<td>' + esc(s.titleblockStatus) + '</td>' +
      '<td class="mono">' + s.issueCount + '</td>' +
      '<td>' + sevPill(s.status) + '</td>' +
    '</tr>').join('');
  }
  document.getElementById('sheetSearch').addEventListener('input', renderSheets);
  document.getElementById('sheetStatusFilter').addEventListener('change', renderSheets);
  renderSheets();

  document.getElementById('regCards').innerHTML = (DATA.regulatory || []).map(r =>
    '<div class="kpi-card">' +
      '<div style="display:flex;justify-content:space-between;align-items:center">' +
        '<strong>' + esc(r.title) + '</strong>' + sevPill(r.status) +
      '</div>' +
      '<div style="margin-top:8px;font-size:13px">' + esc(r.summary) + '</div>' +
      '<div class="muted" style="font-size:12px;margin-top:4px">' + esc(r.detail) + '</div>' +
    '</div>'
  ).join('');

  document.getElementById('warningsTbody').innerHTML = (DATA.modelWarnings || []).map(w => {
    const locs = Array.isArray(w.sampleLocations) ? w.sampleLocations : [];
    let locHtml = locs.length
      ? '<ul class="loc-list">' + locs.slice(0, 6).map(l => '<li>' + esc(l) + '</li>').join('') + '</ul>'
      : '<span class="muted">尚未反查空間位置（共 ' + w.count + ' 處）</span>';
    if (SHOW_IDS && Array.isArray(w.sampleElementIds) && w.sampleElementIds.length) {
      locHtml += '<div style="margin-top:4px">' + w.sampleElementIds.slice(0, 6).map(id =>
        '<span class="mono">' + esc(id) + '</span><button class="copy-btn" onclick="copyText(\\'' + esc(id) + '\\')">複製</button>'
      ).join(' ') + '</div>';
    }
    return '<tr>' +
      '<td>' + sevPill(w.severity) + '</td>' +
      '<td class="mono"><strong>' + w.count + '</strong></td>' +
      '<td>' + esc(w.message) + '</td>' +
      '<td>' + locHtml + '</td>' +
    '</tr>';
  }).join('');

  const vg = document.getElementById('visualGallery');
  if (!DATA.screenshots || DATA.screenshots.length === 0) {
    vg.innerHTML = '<div class="panel muted">本次尚未嵌入視覺截圖；可使用 <code>capture_view_image</code> 擷取異常圖紙後加上 <code>--screenshots</code> 參數產生預覽。</div>';
  } else {
    vg.innerHTML = DATA.screenshots.map(sc =>
      '<div class="shot-card">' +
        '<img src="' + esc(sc.dataUri || sc.fileName) + '" alt="' + esc(sc.sheetNumber) + '">' +
        '<div class="shot-meta"><strong>' + esc(sc.sheetNumber) + '</strong> ' + esc(sc.viewName || '') +
        '<div class="muted">' + esc(sc.caption || '') + '</div></div>' +
      '</div>'
    ).join('');
  }

  function renderCodeChecks() {
    const q = document.getElementById('codeSearch').value.trim().toLowerCase();
    const st = document.getElementById('codeStatusFilter').value;
    const rows = (DATA.buildingCodeChecks || []).filter(c => {
      if (st && c.status !== st) return false;
      if (q) {
        const hay = [c.article, c.category, c.title, c.threshold, c.summary, c.detail, (c.sampleLocations || []).join(' ')].join(' ').toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
    document.getElementById('codeTbody').innerHTML = rows.map(c => {
      const locs = Array.isArray(c.sampleLocations) ? c.sampleLocations : [];
      let locHtml = locs.length
        ? '<ul class="loc-list">' + locs.slice(0, 5).map(l => '<li>' + esc(l) + '</li>').join('') + '</ul>'
        : '-';
      if (SHOW_IDS && Array.isArray(c.sampleElementIds) && c.sampleElementIds.length) {
        locHtml += '<div style="margin-top:4px">' + c.sampleElementIds.slice(0, 5).map(id =>
          '<span class="mono">' + esc(id) + '</span><button class="copy-btn" onclick="copyText(\\'' + esc(id) + '\\')">複製</button>'
        ).join(' ') + '</div>';
      }
      return '<tr>' +
        '<td>' + sevPill(c.status) + '</td>' +
        '<td class="mono"><strong>' + esc(c.article) + '</strong></td>' +
        '<td>' + esc(c.category) + '</td>' +
        '<td><strong>' + esc(c.title) + '</strong></td>' +
        '<td class="mono">' + esc(c.checkedCount) + ' / <span style="color:' + (c.failCount > 0 ? '#dc2626' : '#166534') + '"><strong>' + esc(c.failCount) + '</strong></span></td>' +
        '<td style="font-size:12px">' + esc(c.threshold) + '</td>' +
        '<td><strong>' + esc(c.summary) + '</strong><div class="muted" style="font-size:12px;margin-top:3px">' + esc(c.detail) + '</div></td>' +
        '<td>' + locHtml + '</td>' +
      '</tr>';
    }).join('');
  }
  document.getElementById('codeSearch').addEventListener('input', renderCodeChecks);
  document.getElementById('codeStatusFilter').addEventListener('change', renderCodeChecks);
  renderCodeChecks();
})();
</script>
</body>
</html>`;
}
