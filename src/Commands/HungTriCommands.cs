using System;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using HungTri.BklAddin.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(HungTri.BklAddin.Commands.HungTriExtensionApp))]
[assembly: CommandClass(typeof(HungTri.BklAddin.Commands.HungTriCommands))]

namespace HungTri.BklAddin.Commands
{
    public class HungTriExtensionApp : IExtensionApplication
    {
        public void Initialize()
        {
            try
            {
                AcadApp.DocumentManager.DocumentActivated += OnDocumentActivated;
                Document doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    doc.Editor.WriteMessage(
                        "\n======================================================================\n"
                      + " [HƯNG TRÍ - LẠNH CÔNG NGHIỆP & CƠ ĐIỆN CÔNG TRÌNH]\n"
                      + " Add-in Bốc Khối Lượng Dự Thầu & Chuẩn Hóa HTS/VCS (v2.0) đã sẵn sàng!\n"
                      + " Gõ lệnh: HTBKL (hoặc HUNGTRI_BKL) để mở bảng điều khiển nổi.\n"
                      + "======================================================================\n");
                }
            }
            catch { }
        }

        public void Terminate()
        {
            try
            {
                AcadApp.DocumentManager.DocumentActivated -= OnDocumentActivated;
                HungTriCommands.CloseFormIfOpen();
            }
            catch { }
        }

        private static void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
        {
            HungTriCommands.NotifyDocumentChanged();
        }
    }

    public class HungTriCommands
    {
        private static HungTriMainForm _mainForm;

        [CommandMethod("HTBKL", CommandFlags.Session)]
        public static void ShowHungTriBklWindow()
        {
            OpenOrFocusWindow();
        }

        [CommandMethod("HUNGTRI_BKL", CommandFlags.Session)]
        public static void ShowHungTriBklWindowAlias()
        {
            OpenOrFocusWindow();
        }

        private static void OpenOrFocusWindow()
        {
            if (_mainForm == null || _mainForm.IsDisposed)
            {
                _mainForm = new HungTriMainForm();
                // Show as Standalone Modeless Dialog owned by AutoCAD MainWindow:
                // stays on top of AutoCAD, lets user freely pan/zoom/edit CAD while open!
                AcadApp.ShowModelessDialog(AcadApp.MainWindow.Handle, _mainForm, false);
            }
            else
            {
                if (!_mainForm.Visible)
                {
                    _mainForm.Show();
                }
                if (_mainForm.WindowState == FormWindowState.Minimized)
                {
                    _mainForm.WindowState = FormWindowState.Normal;
                }
                _mainForm.BringToFront();
                _mainForm.OnActiveDocumentChanged();
            }
        }

        public static void NotifyDocumentChanged()
        {
            if (_mainForm != null && !_mainForm.IsDisposed && _mainForm.Visible)
            {
                _mainForm.OnActiveDocumentChanged();
            }
        }

        public static void CloseFormIfOpen()
        {
            if (_mainForm != null && !_mainForm.IsDisposed)
            {
                try { _mainForm.Close(); } catch { }
                _mainForm = null;
            }
        }
    }
}
