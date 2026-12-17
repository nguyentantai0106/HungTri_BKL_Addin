using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: AssemblyTitle("HungTri.BklLoader")]
[assembly: AssemblyDescription("Hot-Reload Loader for HungTri BKL Du Thau Add-in")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: ExtensionApplication(typeof(HungTri.BklLoader.LoaderApp))]
[assembly: CommandClass(typeof(HungTri.BklLoader.LoaderCommands))]

namespace HungTri.BklLoader
{
    public class LoaderApp : IExtensionApplication
    {
        public void Initialize()
        {
            try
            {
                HotReloadHost.Initialize();
            }
            catch { }
        }

        public void Terminate()
        {
            try
            {
                HotReloadHost.Shutdown();
            }
            catch { }
        }
    }

    public class LoaderCommands
    {
        [CommandMethod("HTBKL", CommandFlags.Session)]
        public static void CmdOpenHungTriBkl()
        {
            HotReloadHost.OpenOrReloadWindow(false);
        }

        [CommandMethod("HUNGTRI_BKL", CommandFlags.Session)]
        public static void CmdOpenHungTriBklAlias()
        {
            HotReloadHost.OpenOrReloadWindow(false);
        }

        [CommandMethod("HTBKL_RELOAD", CommandFlags.Session)]
        public static void CmdForceHotReload()
        {
            HotReloadHost.OpenOrReloadWindow(true);
        }
    }

    internal static class HotReloadHost
    {
        private const string CoreFileName = "HungTri.BklCore.dll";
        private const string CoreEntryTypeName = "HungTri.BklAddin.CoreEntry";

        private static Assembly _loadedCoreAsm;
        private static Type _coreEntryType;
        private static DateTime _loadedWriteTimeUtc = DateTime.MinValue;
        private static FileSystemWatcher _watcher;
        private static System.Threading.Timer _debounceTimer;
        private static Control _uiInvoker;
        private static bool _initialized = false;
        private static readonly object _sync = new object();

        public static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            // Create hidden control on AutoCAD's main UI thread for safe cross-thread hot-reload marshaling
            _uiInvoker = new Control();
            IntPtr handle = _uiInvoker.Handle; // force handle creation on UI thread
            if (handle == IntPtr.Zero) { }

            AcadApp.DocumentManager.DocumentActivated += OnDocumentActivated;
            StartWatcher();
        }

        public static void Shutdown()
        {
            try { AcadApp.DocumentManager.DocumentActivated -= OnDocumentActivated; } catch { }
            try
            {
                if (_debounceTimer != null) { _debounceTimer.Dispose(); _debounceTimer = null; }
                if (_watcher != null) { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); _watcher = null; }
            }
            catch { }
            InvokeCoreMethod("CloseWindow", null);
            try { if (_uiInvoker != null) { _uiInvoker.Dispose(); _uiInvoker = null; } } catch { }
        }

        private static string GetCoreDllPath()
        {
            string loaderDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            return Path.Combine(loaderDir, CoreFileName);
        }

        private static void StartWatcher()
        {
            try
            {
                string corePath = GetCoreDllPath();
                string dir = Path.GetDirectoryName(corePath);
                if (!Directory.Exists(dir)) return;

                _watcher = new FileSystemWatcher(dir, CoreFileName);
                _watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime;
                _watcher.Changed += OnCoreFileChanged;
                _watcher.Created += OnCoreFileChanged;
                _watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        private static void OnCoreFileChanged(object sender, FileSystemEventArgs e)
        {
            lock (_sync)
            {
                if (_debounceTimer == null)
                {
                    _debounceTimer = new System.Threading.Timer(OnDebounceElapsed, null, 450, Timeout.Infinite);
                }
                else
                {
                    _debounceTimer.Change(450, Timeout.Infinite);
                }
            }
        }

        private static void OnDebounceElapsed(object state)
        {
            if (_uiInvoker == null || _uiInvoker.IsDisposed) return;
            try
            {
                _uiInvoker.BeginInvoke(new MethodInvoker(PerformAutoHotReloadIfVisible));
            }
            catch { }
        }

        private static void PerformAutoHotReloadIfVisible()
        {
            try
            {
                bool wasVisible = GetCoreBool("IsWindowVisible");
                if (!wasVisible)
                {
                    // Do NOT pop up the window when it's closed — wait until user runs HTBKL!
                    return;
                }
                OpenOrReloadWindow(true);
                WriteCadMessage("\n[HƯNG TRÍ BKL] ⚡ Đã tự động Hot-Reload giao diện & lõi mới thành công!\n");
            }
            catch (System.Exception ex)
            {
                WriteCadMessage("\n[HƯNG TRÍ BKL] Lỗi Hot-Reload: " + ex.Message + "\n");
            }
        }

        public static void OpenOrReloadWindow(bool forceReload)
        {
            if (!_initialized) Initialize();

            string corePath = GetCoreDllPath();
            if (!File.Exists(corePath))
            {
                MessageBox.Show("Không tìm thấy file lõi:\n" + corePath, "Hưng Trí BKL", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            DateTime diskWriteUtc = File.GetLastWriteTimeUtc(corePath);
            bool needLoad = forceReload || _loadedCoreAsm == null || diskWriteUtc > _loadedWriteTimeUtc;

            Rectangle? prevBounds = null;
            bool prevMax = false;

            if (needLoad && _coreEntryType != null)
            {
                try
                {
                    if (GetCoreBool("IsWindowVisible"))
                    {
                        Rectangle b = GetCoreBounds();
                        if (b.Width >= 600 && b.Height >= 450) prevBounds = b;
                        prevMax = GetCoreBool("IsWindowMaximized");
                    }
                    InvokeCoreMethod("CloseWindow", null);
                }
                catch { }
            }

            if (needLoad)
            {
                byte[] rawBytes = ReadFileBytesWithRetry(corePath, 6, 120);
                if (rawBytes == null || rawBytes.Length == 0)
                {
                    WriteCadMessage("\n[HƯNG TRÍ BKL] Không thể đọc file " + CoreFileName + " để Hot-Reload.\n");
                    return;
                }

                // Load directly from memory -> NEVER locks HungTri.BklCore.dll on disk!
                _loadedCoreAsm = Assembly.Load(rawBytes);
                _coreEntryType = _loadedCoreAsm.GetType(CoreEntryTypeName, true);
                _loadedWriteTimeUtc = diskWriteUtc;
            }

            InvokeCoreMethod("ShowWindow", new object[] { prevBounds, prevMax });
        }

        private static byte[] ReadFileBytesWithRetry(string path, int retries, int delayMs)
        {
            for (int i = 0; i < retries; i++)
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        byte[] buf = new byte[fs.Length];
                        int read = 0;
                        while (read < buf.Length)
                        {
                            int n = fs.Read(buf, read, buf.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        return buf;
                    }
                }
                catch
                {
                    Thread.Sleep(delayMs);
                }
            }
            return null;
        }

        private static void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
        {
            InvokeCoreMethod("NotifyDocumentChanged", null);
        }

        private static void InvokeCoreMethod(string methodName, object[] args)
        {
            if (_coreEntryType == null) return;
            try
            {
                MethodInfo mi = _coreEntryType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
                if (mi != null) mi.Invoke(null, args);
            }
            catch (TargetInvocationException tie)
            {
                if (tie.InnerException != null)
                {
                    MessageBox.Show("Lỗi thực thi Hưng Trí BKL:\n" + tie.InnerException.Message, "Hưng Trí BKL");
                }
            }
            catch { }
        }

        private static bool GetCoreBool(string methodName)
        {
            if (_coreEntryType == null) return false;
            try
            {
                MethodInfo mi = _coreEntryType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
                if (mi != null) return (bool)mi.Invoke(null, null);
            }
            catch { }
            return false;
        }

        private static Rectangle GetCoreBounds()
        {
            if (_coreEntryType == null) return Rectangle.Empty;
            try
            {
                MethodInfo mi = _coreEntryType.GetMethod("GetWindowBounds", BindingFlags.Public | BindingFlags.Static);
                if (mi != null) return (Rectangle)mi.Invoke(null, null);
            }
            catch { }
            return Rectangle.Empty;
        }

        private static void WriteCadMessage(string msg)
        {
            try
            {
                Document doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc != null) doc.Editor.WriteMessage(msg);
            }
            catch { }
        }
    }
}
