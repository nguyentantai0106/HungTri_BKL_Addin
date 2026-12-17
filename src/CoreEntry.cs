using System;
using System.Drawing;
using System.Windows;
using Autodesk.AutoCAD.ApplicationServices;
using HungTri.BklAddin.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace HungTri.BklAddin
{
    /// <summary>
    /// Entry point inside HungTri.BklCore.dll invoked via reflection by HungTri.BklLoader.dll.
    /// Hosts the GPU-Accelerated WPF Standalone Modeless Window via Application.ShowModelessWindow (Singleton).
    /// </summary>
    public static class CoreEntry
    {
        private static HungTriWpfWindow _mainWindow;

        public static void ShowWindow(Rectangle? restoreBounds, bool restoreMaximized)
        {
            if (_mainWindow == null)
            {
                _mainWindow = new HungTriWpfWindow();
                if (restoreBounds.HasValue && restoreBounds.Value.Width >= 600 && restoreBounds.Value.Height >= 450)
                {
                    Rect wa = SystemParameters.WorkArea;
                    double w = Math.Min(wa.Width * 0.92, Math.Max(760, restoreBounds.Value.Width));
                    double h = Math.Min(wa.Height * 0.92, Math.Max(540, restoreBounds.Value.Height));
                    double left = Math.Max(wa.Left, Math.Min(wa.Right - w, restoreBounds.Value.Left));
                    double top = Math.Max(wa.Top, Math.Min(wa.Bottom - h, restoreBounds.Value.Top));
                    _mainWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                    _mainWindow.Left = left;
                    _mainWindow.Top = top;
                    _mainWindow.Width = w;
                    _mainWindow.Height = h;
                }
                AcadApp.ShowModelessWindow(AcadApp.MainWindow.Handle, _mainWindow, false);
                if (restoreMaximized)
                {
                    _mainWindow.WindowState = WindowState.Maximized;
                }
            }
            else
            {
                if (!_mainWindow.IsVisible) _mainWindow.Show();
                if (_mainWindow.WindowState == WindowState.Minimized) _mainWindow.WindowState = WindowState.Normal;
                _mainWindow.Activate();
                _mainWindow.OnActiveDocumentChanged();
            }
        }

        public static bool IsWindowVisible()
        {
            return _mainWindow != null && _mainWindow.IsVisible;
        }

        public static Rectangle GetWindowBounds()
        {
            if (_mainWindow == null) return Rectangle.Empty;
            Rect r = (_mainWindow.WindowState == WindowState.Normal)
                ? new Rect(_mainWindow.Left, _mainWindow.Top, _mainWindow.Width, _mainWindow.Height)
                : _mainWindow.RestoreBounds;
            if (r.IsEmpty || double.IsNaN(r.Width) || double.IsNaN(r.Height)) return Rectangle.Empty;
            return new Rectangle((int)r.Left, (int)r.Top, (int)r.Width, (int)r.Height);
        }

        public static bool IsWindowMaximized()
        {
            return _mainWindow != null && _mainWindow.WindowState == WindowState.Maximized;
        }

        public static void NotifyDocumentChanged()
        {
            if (_mainWindow != null && _mainWindow.IsVisible)
            {
                _mainWindow.OnActiveDocumentChanged();
            }
        }

        public static void CloseWindow()
        {
            if (_mainWindow != null)
            {
                try
                {
                    _mainWindow.ForceClose = true;
                    _mainWindow.Close();
                }
                catch { }
                _mainWindow = null;
            }
        }
    }
}
