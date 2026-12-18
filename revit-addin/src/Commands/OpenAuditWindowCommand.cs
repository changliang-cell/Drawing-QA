using System;
using System.Diagnostics;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingAudit.RevitBridge;
using DrawingAudit.UI;

namespace DrawingAudit.Commands
{
    internal static class AuditWindowManager
    {
        private static AuditWindow _window;
        private static AuditExternalEventHandler _handler;
        private static ExternalEvent _externalEvent;

        public static void ShowOrActivate(int initialTabIndex = 0)
        {
            if (_window != null && _window.IsLoaded)
            {
                if (_window.WindowState == System.Windows.WindowState.Minimized)
                {
                    _window.WindowState = System.Windows.WindowState.Normal;
                }
                _window.SelectTab(initialTabIndex);
                _window.Activate();
                return;
            }

            if (_handler == null)
            {
                _handler = new AuditExternalEventHandler();
                _externalEvent = ExternalEvent.Create(_handler);
                _handler.AttachEvent(_externalEvent);
            }

            _window = new AuditWindow(_handler);
            IntPtr revitHwnd = Process.GetCurrentProcess().MainWindowHandle;
            if (revitHwnd != IntPtr.Zero)
            {
                new WindowInteropHelper(_window).Owner = revitHwnd;
            }
            _window.Closed += (s, e) => { _window = null; };
            _window.SelectTab(initialTabIndex);
            _window.Show();
        }

        public static void ClearOnDocumentClosing()
        {
            if (_window != null && _window.IsLoaded)
            {
                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_window != null && _window.IsLoaded)
                    {
                        _window.ClearOnDocumentClosed();
                    }
                }));
            }
        }

        public static void Shutdown()
        {
            if (_window != null)
            {
                try { _window.Close(); }
                catch { }
                _window = null;
            }
            if (_externalEvent != null)
            {
                try { _externalEvent.Dispose(); }
                catch { }
                _externalEvent = null;
            }
            _handler = null;
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class OpenAuditWindowCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            AuditWindowManager.ShowOrActivate(0);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class OpenBuildingCodeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            AuditWindowManager.ShowOrActivate(1);
            return Result.Succeeded;
        }
    }
}
