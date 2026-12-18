using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingAudit.Engine;
using DrawingAudit.Models;

namespace DrawingAudit.RevitBridge
{
    public enum AuditActionKind
    {
        RunAudit,
        SelectAndZoom,
        OpenSheet,
        InspectMetadata
    }

    public class AuditPendingRequest
    {
        public AuditActionKind Kind { get; set; }
        public AuditRunOptions RunOptions { get; set; }
        public long SheetId { get; set; }
        public long ViewId { get; set; }
        public List<long> ElementIds { get; set; } = new List<long>();
        public Action<AuditResult, string> OnAuditDone { get; set; }
        public Action<string> OnMetadataDone { get; set; }
        public Action<string> OnStatus { get; set; }
        public Dispatcher UiDispatcher { get; set; }
    }

    public class AuditExternalEventHandler : IExternalEventHandler
    {
        private readonly object _gate = new object();
        private AuditPendingRequest _pending;
        private ExternalEvent _externalEvent;

        public void AttachEvent(ExternalEvent externalEvent)
        {
            _externalEvent = externalEvent;
        }

        public void Enqueue(AuditPendingRequest req)
        {
            if (req == null || _externalEvent == null) return;
            lock (_gate)
            {
                _pending = req;
            }
            _externalEvent.Raise();
        }

        public void Execute(UIApplication app)
        {
            AuditPendingRequest req;
            lock (_gate)
            {
                req = _pending;
                _pending = null;
            }
            if (req == null) return;

            UIDocument uiDoc = app != null ? app.ActiveUIDocument : null;
            Document doc = uiDoc != null ? uiDoc.Document : null;

            if (doc == null)
            {
                PostStatus(req, "目前沒有開啟中的 Revit 模型文件。");
                if (req.Kind == AuditActionKind.RunAudit && req.OnAuditDone != null && req.UiDispatcher != null)
                {
                    req.UiDispatcher.BeginInvoke(new Action(() => req.OnAuditDone(null, "目前沒有開啟中的 Revit 模型文件。")));
                }
                return;
            }

            try
            {
                switch (req.Kind)
                {
                    case AuditActionKind.RunAudit:
                        ExecuteAudit(doc, req);
                        break;
                    case AuditActionKind.SelectAndZoom:
                        ExecuteSelectAndZoom(uiDoc, doc, req);
                        break;
                    case AuditActionKind.OpenSheet:
                        ExecuteOpenSheet(uiDoc, doc, req);
                        break;
                    case AuditActionKind.InspectMetadata:
                        ExecuteInspectMetadata(doc, req);
                        break;
                }
            }
            catch (Exception ex)
            {
                PostStatus(req, "執行失敗：" + ex.Message);
                if (req.Kind == AuditActionKind.RunAudit && req.OnAuditDone != null && req.UiDispatcher != null)
                {
                    req.UiDispatcher.BeginInvoke(new Action(() => req.OnAuditDone(null, ex.Message)));
                }
            }
        }

        private static void ExecuteAudit(Document doc, AuditPendingRequest req)
        {
            AuditRules rules = AuditRules.LoadFromFile(req.RunOptions.RulesFilePath);
            AuditResult res = FourLayerAuditEngine.Run(doc, rules, req.RunOptions);
            if (req.OnAuditDone != null && req.UiDispatcher != null)
            {
                req.UiDispatcher.BeginInvoke(new Action(() => req.OnAuditDone(res, null)));
            }
        }

        private static void ExecuteInspectMetadata(Document doc, AuditPendingRequest req)
        {
            string info = FourLayerAuditEngine.InspectModelMetadata(doc);
            if (req.OnMetadataDone != null && req.UiDispatcher != null)
            {
                req.UiDispatcher.BeginInvoke(new Action(() => req.OnMetadataDone(info)));
            }
        }

        private static void ExecuteOpenSheet(UIDocument uiDoc, Document doc, AuditPendingRequest req)
        {
            if (req.SheetId <= 0)
            {
                PostStatus(req, "無效的圖紙 SheetId。");
                return;
            }
            ViewSheet vs = doc.GetElement(RevitCompat.ToElementId(req.SheetId)) as ViewSheet;
            if (vs == null)
            {
                PostStatus(req, "找不到圖紙（ID：" + req.SheetId + "）。");
                return;
            }
            uiDoc.ActiveView = vs;
            uiDoc.Selection.SetElementIds(new List<ElementId> { vs.Id });
            PostStatus(req, "已切換至圖紙：" + vs.SheetNumber + " " + vs.Name);
        }

        private static void ExecuteSelectAndZoom(UIDocument uiDoc, Document doc, AuditPendingRequest req)
        {
            long switchViewId = req.ViewId > 0 ? req.ViewId : req.SheetId;
            if (switchViewId > 0)
            {
                View targetView = doc.GetElement(RevitCompat.ToElementId(switchViewId)) as View;
                if (targetView != null && !targetView.IsTemplate && targetView.CanBePrinted)
                {
                    try { uiDoc.ActiveView = targetView; }
                    catch { /* some views may not activate directly; still try selection */ }
                }
                else if (targetView != null && !targetView.IsTemplate)
                {
                    try { uiDoc.ActiveView = targetView; }
                    catch { }
                }
            }

            List<ElementId> validIds = new List<ElementId>();
            if (req.ElementIds != null)
            {
                foreach (long idVal in req.ElementIds.Distinct())
                {
                    if (idVal <= 0) continue;
                    Element el = doc.GetElement(RevitCompat.ToElementId(idVal));
                    if (el != null) validIds.Add(el.Id);
                }
            }

            if (validIds.Count > 0)
            {
                uiDoc.Selection.SetElementIds(validIds);
                try { uiDoc.ShowElements(validIds); }
                catch { /* elements without geometry in active view may only be selected */ }
                PostStatus(req, "已於 Revit 選取並定位 " + validIds.Count + " 個元素（ID：" + string.Join(", ", validIds.Take(5).Select(x => x.GetIdVal())) + "）。");
            }
            else if (switchViewId > 0)
            {
                PostStatus(req, "已切換至目標視圖／圖紙（ID：" + switchViewId + "）。");
            }
            else
            {
                PostStatus(req, "此檢核項目未綁定可定位之元素或視圖 ID。");
            }
        }

        private static void PostStatus(AuditPendingRequest req, string msg)
        {
            if (req.OnStatus != null && req.UiDispatcher != null)
            {
                req.UiDispatcher.BeginInvoke(new Action(() => req.OnStatus(msg)));
            }
        }

        public string GetName()
        {
            return "DrawingAudit_ExternalEventHandler";
        }
    }
}
