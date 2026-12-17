using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using HungTri.BklAddin.Core;

namespace HungTri.BklAddin.Export
{
    public static class CadActionsService
    {
        public const string QaLayerName = "HTRI_BKL_QA_ERR";

        public static List<string> PickLayersFromEntities(Document doc)
        {
            List<string> picked = new List<string>();
            if (doc == null) return picked;

            Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
            Editor ed = doc.Editor;
            PromptSelectionOptions opts = new PromptSelectionOptions();
            opts.MessageForAdding = "\n[HƯNG TRÍ BKL] Chọn các đối tượng mẫu để lấy Layer (Enter để xong): ";

            PromptSelectionResult psr = ed.GetSelection(opts);
            if (psr.Status != PromptStatus.OK || psr.Value == null) return picked;

            HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null || so.ObjectId.IsNull) continue;
                    Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                    if (ent != null && !string.IsNullOrEmpty(ent.Layer))
                    {
                        if (unique.Add(ent.Layer))
                        {
                            picked.Add(ent.Layer);
                        }
                    }
                }
                tr.Commit();
            }
            return picked;
        }

        public static bool PickWindowRegion(Document doc, out Point3d minPt, out Point3d maxPt)
        {
            minPt = Point3d.Origin;
            maxPt = Point3d.Origin;
            if (doc == null) return false;

            Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
            Editor ed = doc.Editor;

            PromptPointResult p1 = ed.GetPoint("\n[HƯNG TRÍ BKL] Chọn góc thứ 1 của vùng cần bóc KL: ");
            if (p1.Status != PromptStatus.OK) return false;

            PromptCornerOptions pco = new PromptCornerOptions("\n[HƯNG TRÍ BKL] Chọn góc đối diện của vùng cần bóc KL: ", p1.Value);
            PromptPointResult p2 = ed.GetCorner(pco);
            if (p2.Status != PromptStatus.OK) return false;

            minPt = new Point3d(Math.Min(p1.Value.X, p2.Value.X), Math.Min(p1.Value.Y, p2.Value.Y), 0);
            maxPt = new Point3d(Math.Max(p1.Value.X, p2.Value.X), Math.Max(p1.Value.Y, p2.Value.Y), 0);
            return true;
        }

        public static void ZoomAndHighlightEntity(Document doc, TakeoffItem item)
        {
            if (item == null) return;
            ZoomAndHighlightEntities(doc, new List<TakeoffItem> { item });
        }

        public static ObjectId PickSingleEntityOnCad(Document doc)
        {
            if (doc == null) return ObjectId.Null;
            Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
            Editor ed = doc.Editor;
            PromptEntityOptions peo = new PromptEntityOptions("\n[HƯNG TRÍ BKL] Chọn 1 đối tượng trên CAD để tìm dòng trong bảng: ");
            peo.AllowNone = true;
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return ObjectId.Null;
            return per.ObjectId;
        }

        public static string ZoomAndHighlightEntities(Document doc, List<TakeoffItem> items)
        {
            if (doc == null || items == null || items.Count == 0) return null;

            try
            {
                Editor ed = doc.Editor;
                List<ObjectId> validIds = new List<ObjectId>();
                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;
                bool hasExt = false;

                using (doc.LockDocument())
                {
                    using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        foreach (TakeoffItem item in items)
                        {
                            if (item == null || item.ObjectId.IsNull || item.ObjectId.IsErased) continue;
                            Entity ent = tr.GetObject(item.ObjectId, OpenMode.ForRead) as Entity;
                            if (ent == null) continue;
                            validIds.Add(item.ObjectId);
                            if (item.ChildObjectIds != null)
                            {
                                foreach (ObjectId cid in item.ChildObjectIds)
                                {
                                    if (!cid.IsNull && !cid.IsErased) validIds.Add(cid);
                                }
                            }

                            try
                            {
                                Extents3d ext = ent.GeometricExtents;
                                if (ext.MinPoint.X < minX) minX = ext.MinPoint.X;
                                if (ext.MinPoint.Y < minY) minY = ext.MinPoint.Y;
                                if (ext.MaxPoint.X > maxX) maxX = ext.MaxPoint.X;
                                if (ext.MaxPoint.Y > maxY) maxY = ext.MaxPoint.Y;
                                hasExt = true;
                            }
                            catch
                            {
                                if (item.CenterPoint.X - 400 < minX) minX = item.CenterPoint.X - 400;
                                if (item.CenterPoint.Y - 400 < minY) minY = item.CenterPoint.Y - 400;
                                if (item.CenterPoint.X + 400 > maxX) maxX = item.CenterPoint.X + 400;
                                if (item.CenterPoint.Y + 400 > maxY) maxY = item.CenterPoint.Y + 400;
                                hasExt = true;
                            }
                        }

                        // Single native SetCurrentView call inside transaction triggers AutoCAD's hardware GPU VTENABLE smooth glide!
                        if (hasExt && validIds.Count > 0)
                        {
                            double w = Math.Max(maxX - minX, 900.0);
                            double h = Math.Max(maxY - minY, 900.0);
                            double padMul = validIds.Count == 1 ? 3.2 : 1.45;
                            double cx = (minX + maxX) * 0.5;
                            double cy = (minY + maxY) * 0.5;

                            using (ViewTableRecord view = ed.GetCurrentView())
                            {
                                // Preserve view.Target so AutoCAD's native 2D GPU smooth pan/zoom glide stays enabled!
                                view.CenterPoint = new Point2d(cx - view.Target.X, cy - view.Target.Y);
                                view.Width = w * padMul;
                                view.Height = h * padMul;
                                ed.SetCurrentView(view);
                            }
                        }
                        tr.Commit();
                    }

                    if (validIds.Count > 0)
                    {
                        ed.SetImpliedSelection(validIds.ToArray());
                        ed.UpdateScreen();
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public static int DrawQaErrorMarkers(Document doc, List<TakeoffItem> items, TakeoffConfig cfg)
        {
            if (doc == null || items == null) return 0;
            ClearQaErrorMarkers(doc);

            double scaleToMm = (cfg != null && cfg.UnitScaleToMeter > 0 ? cfg.UnitScaleToMeter : 0.001) * 1000.0;
            double radius = 350.0 / scaleToMm;
            double textH = 140.0 / scaleToMm;
            int count = 0;

            Database db = doc.Database;
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureQaLayer(db, tr);
                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                BlockTableRecord ms = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite) as BlockTableRecord;

                foreach (TakeoffItem it in items)
                {
                    if (!it.IsWarning) continue;

                    Circle c = new Circle(it.CenterPoint, Vector3d.ZAxis, radius);
                    c.Layer = QaLayerName;
                    c.ColorIndex = (it.Status == MatchStatus.MissingText) ? 1 : 2; // Red = Missing, Yellow = Mismatch
                    ms.AppendEntity(c);
                    tr.AddNewlyCreatedDBObject(c, true);

                    DBText t = new DBText();
                    t.Position = new Point3d(it.CenterPoint.X + radius * 1.1, it.CenterPoint.Y + radius * 0.3, 0);
                    t.Height = textH;
                    t.TextString = (it.Status == MatchStatus.MissingText)
                        ? string.Format("QA: THIEU TEXT ({0})", it.Handle)
                        : string.Format("QA: LECH W ({0})", it.SizeSpec);
                    t.Layer = QaLayerName;
                    t.ColorIndex = c.ColorIndex;
                    ms.AppendEntity(t);
                    tr.AddNewlyCreatedDBObject(t, true);

                    count++;
                }

                tr.Commit();
            }

            doc.Editor.Regen();
            return count;
        }

        public static int ClearQaErrorMarkers(Document doc)
        {
            if (doc == null) return 0;
            int erased = 0;
            Database db = doc.Database;
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                BlockTableRecord ms = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead) as BlockTableRecord;
                foreach (ObjectId id in ms)
                {
                    if (id.IsErased) continue;
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent != null && string.Equals(ent.Layer, QaLayerName, StringComparison.OrdinalIgnoreCase))
                    {
                        ent.UpgradeOpen();
                        ent.Erase();
                        erased++;
                    }
                }
                tr.Commit();
            }
            if (erased > 0) doc.Editor.Regen();
            return erased;
        }

        public static bool InsertBoqTableOnCad(
            Document doc, List<TakeoffSummaryRow> rows, double wastePercent, double unitScaleToMeter, string titleSuffix)
        {
            if (doc == null || rows == null || rows.Count == 0) return false;

            Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
            Editor ed = doc.Editor;
            PromptPointResult ppr = ed.GetPoint("\n[HƯNG TRÍ BKL] Chọn điểm đặt Bảng Bóc Khối Lượng Dự Thầu: ");
            if (ppr.Status != PromptStatus.OK) return false;

            double scaleToMm = (unitScaleToMeter > 0 ? unitScaleToMeter : 0.001) * 1000.0;
            double s = 1.0 / scaleToMm; // 1.0 for mm drawing, 0.001 for m drawing

            Database db = doc.Database;
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                BlockTableRecord ms = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite) as BlockTableRecord;

                int totalRows = rows.Count + 3; // Title + Header + Data + Total
                int totalCols = 10;

                Table tb = new Table();
                tb.TableStyle = db.Tablestyle;
                tb.SetSize(totalRows, totalCols);
                tb.Position = ppr.Value;

                double[] colWidths = new double[] { 700, 1400, 3200, 1800, 2000, 1100, 1000, 1400, 1400, 1600 };
                for (int c = 0; c < totalCols; c++)
                {
                    tb.Columns[c].Width = colWidths[c] * s;
                }

                // Title row
                tb.Rows[0].Height = 650 * s;
                tb.Cells[0, 0].TextString = string.Format("HƯNG TRÍ — BẢNG BÓC KHỐI LƯỢNG DỰ THẦU ({0})", titleSuffix ?? "ĐA HỆ MEP");
                tb.Cells[0, 0].TextHeight = 260 * s;
                tb.Cells[0, 0].Alignment = CellAlignment.MiddleCenter;

                // Header row
                string[] headers = new string[]
                {
                    "STT", "HỆ", "LOẠI VẬT TƯ", "PHÂN LOẠI", "QUY CÁCH",
                    "DÀY TÔN", "SL", "DÀI (m)", "DT (m²)",
                    wastePercent > 0 ? string.Format("DT+{0:0.#}%", wastePercent) : "ĐVT"
                };
                tb.Rows[1].Height = 480 * s;
                for (int c = 0; c < totalCols; c++)
                {
                    tb.Cells[1, c].TextString = headers[c];
                    tb.Cells[1, c].TextHeight = 180 * s;
                    tb.Cells[1, c].Alignment = CellAlignment.MiddleCenter;
                }

                int totCount = 0;
                double totLen = 0, totArea = 0, totAreaW = 0;

                for (int i = 0; i < rows.Count; i++)
                {
                    TakeoffSummaryRow r = rows[i];
                    int rr = i + 2;
                    tb.Rows[rr].Height = 380 * s;

                    string[] vals = new string[]
                    {
                        (i + 1).ToString(),
                        r.SystemLabel ?? "",
                        r.MaterialName ?? "",
                        r.ShapeKindLabel ?? "",
                        r.SizeSpec ?? "",
                        r.SheetThicknessMm > 0 ? r.SheetThicknessMm.ToString("0.00") : "-",
                        r.Count.ToString(),
                        r.TotalLengthM.ToString("0.00"),
                        r.TotalAreaM2.ToString("0.00"),
                        wastePercent > 0 ? r.TotalAreaWithWasteM2.ToString("0.00") : (r.PrimaryUnit ?? "")
                    };

                    for (int c = 0; c < totalCols; c++)
                    {
                        tb.Cells[rr, c].TextString = vals[c];
                        tb.Cells[rr, c].TextHeight = 160 * s;
                        tb.Cells[rr, c].Alignment = (c >= 6 && c <= 9) ? CellAlignment.MiddleRight : CellAlignment.MiddleLeft;
                        if (c == 0 || c == 1 || c == 5) tb.Cells[rr, c].Alignment = CellAlignment.MiddleCenter;
                    }

                    totCount += r.Count;
                    totLen += r.TotalLengthM;
                    totArea += r.TotalAreaM2;
                    totAreaW += r.TotalAreaWithWasteM2;
                }

                // Total row
                int lastRow = rows.Count + 2;
                tb.Rows[lastRow].Height = 460 * s;
                tb.Cells[lastRow, 1].TextString = "TỔNG CỘNG";
                tb.Cells[lastRow, 6].TextString = totCount.ToString();
                tb.Cells[lastRow, 7].TextString = totLen.ToString("0.00");
                tb.Cells[lastRow, 8].TextString = totArea.ToString("0.00");
                tb.Cells[lastRow, 9].TextString = wastePercent > 0 ? totAreaW.ToString("0.00") : "";
                for (int c = 0; c < totalCols; c++)
                {
                    tb.Cells[lastRow, c].TextHeight = 180 * s;
                    tb.Cells[lastRow, c].Alignment = (c >= 6) ? CellAlignment.MiddleRight : CellAlignment.MiddleCenter;
                }

                tb.GenerateLayout();
                ms.AppendEntity(tb);
                tr.AddNewlyCreatedDBObject(tb, true);
                tr.Commit();
            }

            ed.Regen();
            return true;
        }

        private static void EnsureQaLayer(Database db, Transaction tr)
        {
            LayerTable lt = tr.GetObject(db.LayerTableId, OpenMode.ForRead) as LayerTable;
            if (!lt.Has(QaLayerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = QaLayerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 1);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
            else
            {
                LayerTableRecord ltr = tr.GetObject(lt[QaLayerName], OpenMode.ForWrite) as LayerTableRecord;
                if (ltr != null && ltr.IsOff) ltr.IsOff = false;
            }
        }
    }
}
