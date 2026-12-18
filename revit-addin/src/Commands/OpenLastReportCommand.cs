using System.Diagnostics;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace DrawingAudit.Commands
{
    [Transaction(TransactionMode.ReadOnly)]
    public class OpenLastReportCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            string htmlPath = App.LastExportedHtmlPath;
            if (string.IsNullOrWhiteSpace(htmlPath) || !File.Exists(htmlPath))
            {
                TaskDialog.Show(
                    "DrawingAudit",
                    "尚未在本次 Revit 工作階段匯出 HTML 報告。\n請先點選「出圖前 QA 檢核儀表板」，執行檢核後按「匯出 HTML」。");
                return Result.Succeeded;
            }
            Process.Start(new ProcessStartInfo(htmlPath) { UseShellExecute = true });
            return Result.Succeeded;
        }
    }
}
