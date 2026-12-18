using System;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using DrawingAudit.Commands;
using DrawingAudit.UI;

namespace DrawingAudit
{
    public class App : IExternalApplication
    {
        public static string LastExportedHtmlPath { get; set; } = "";

        public Result OnStartup(UIControlledApplication application)
        {
            const string tabName = "圖面核對 QA";
            const string panelName = "出圖前檢核";

            try
            {
                application.CreateRibbonTab(tabName);
            }
            catch
            {
                // Tab may already exist if reloaded or shared
            }

            RibbonPanel panel = application.GetRibbonPanels(tabName)
                .FirstOrDefault(p => p.Name == panelName)
                ?? application.CreateRibbonPanel(tabName, panelName);

            string assemblyPath = Assembly.GetExecutingAssembly().Location;

            PushButtonData auditBtnData = new PushButtonData(
                "DrawingAudit_OpenDashboard",
                "出圖前 QA\n檢核儀表板",
                assemblyPath,
                "DrawingAudit.Commands.OpenAuditWindowCommand")
            {
                ToolTip = "開啟跨電腦通用五層出圖前 QA/QC 唯讀檢核儀表板（免 AI／免 MCP／零模型修改）",
                LongDescription = "支援台灣細設(AR)/建照(A)及自訂 JSON 規則，自動查核模型健康、台灣建築技術規則、門窗表、視圖樣板與圖紙重疊，並可一鍵定位元件與匯出離線 HTML / Excel 簽核表。",
                LargeImage = IconFactory.CreateAuditIcon(32),
                Image = IconFactory.CreateAuditIcon(16)
            };
            panel.AddItem(auditBtnData);

            PushButtonData codeBtnData = new PushButtonData(
                "DrawingAudit_OpenBuildingCode",
                "技術規則\n法規檢討",
                assemblyPath,
                "DrawingAudit.Commands.OpenBuildingCodeCommand")
            {
                ToolTip = "直接開啟「台灣建築技術規則檢討」分頁（§32~§167 唯讀檢核、一鍵定位元件與匯出簽核表）",
                LongDescription = "依建築用途類組自動檢討居室淨高(§32)、樓梯尺度與淨高(§33-36)、衛生設備(§37)、欄杆(§38)、採光(§40-42)、外牆開口與防火間隔(§45/§110)、停車空間(§59-62)、梁下淨高、走廊與直通梯(§92/§95)、排煙(§100-101)及無障礙門坡道(§167)。",
                LargeImage = IconFactory.CreateBuildingCodeIcon(32),
                Image = IconFactory.CreateBuildingCodeIcon(16)
            };
            panel.AddItem(codeBtnData);

            PushButtonData rulesBtnData = new PushButtonData(
                "DrawingAudit_OpenRules",
                "規則檔\n資料夾",
                assemblyPath,
                "DrawingAudit.Commands.OpenRulesFolderCommand")
            {
                ToolTip = "開啟 JSON 規則設定檔所在資料夾，可直接複製並修改為專案專屬標準",
                LargeImage = IconFactory.CreateRulesFolderIcon(32),
                Image = IconFactory.CreateRulesFolderIcon(16)
            };
            panel.AddItem(rulesBtnData);

            PushButtonData reportBtnData = new PushButtonData(
                "DrawingAudit_OpenReport",
                "開啟上次\nHTML報告",
                assemblyPath,
                "DrawingAudit.Commands.OpenLastReportCommand")
            {
                ToolTip = "以預設瀏覽器開啟本次工作階段最新匯出的離線互動式 HTML 檢核儀表板",
                LargeImage = IconFactory.CreateReportIcon(32),
                Image = IconFactory.CreateReportIcon(16)
            };
            panel.AddItem(reportBtnData);

            application.ControlledApplication.DocumentClosing += OnDocumentClosing;
            return Result.Succeeded;
        }

        private void OnDocumentClosing(object sender, DocumentClosingEventArgs e)
        {
            AuditWindowManager.ClearOnDocumentClosing();
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            application.ControlledApplication.DocumentClosing -= OnDocumentClosing;
            AuditWindowManager.Shutdown();
            return Result.Succeeded;
        }
    }
}
