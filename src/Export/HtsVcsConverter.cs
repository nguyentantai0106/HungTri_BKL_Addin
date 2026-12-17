using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using HungTri.BklAddin.Core;

namespace HungTri.BklAddin.Export
{
    /// <summary>
    /// Pure C# converter from tender drawings (MLINE, Rectangle, Polygon, Line/Polyline)
    /// into Htools / VCS compatible Blocks & MLINEs on a clean target layer, preserving original layers.
    /// </summary>
    public static class HtsVcsConverter
    {
        public static ConversionReport ConvertToHtsVcsFormat(Document doc, List<TakeoffItem> items, TakeoffConfig cfg)
        {
            ConversionReport report = new ConversionReport();
            if (doc == null || items == null || items.Count == 0 || cfg == null)
            {
                report.SummaryMessage = "Không có đối tượng nào để chuyển đổi.";
                return report;
            }

            string targetLayer = string.IsNullOrEmpty(cfg.TargetLayer)
                ? SystemPresets.GetDefaultTargetLayer(cfg.SystemType)
                : cfg.TargetLayer.Trim();
            report.TargetLayer = targetLayer;

            string prefix = string.IsNullOrEmpty(cfg.HtsPrefix) ? "HTS" : cfg.HtsPrefix.Trim().ToUpperInvariant();
            double scaleToMm = (cfg.UnitScaleToMeter > 0 ? cfg.UnitScaleToMeter : 0.001) * 1000.0;

            Database db = doc.Database;
            HashSet<string> sourceLayersUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureRegApp(db, tr, GeometryEngine.HtriXDataAppName);
                EnsureLayer(db, tr, targetLayer, SystemPresets.GetDefaultTargetLayerColor(cfg.SystemType));

                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                BlockTableRecord ms = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite) as BlockTableRecord;

                foreach (TakeoffItem item in items)
                {
                    if (item.ObjectId.IsNull || item.ObjectId.IsErased)
                    {
                        report.SkippedCount++;
                        continue;
                    }
                    if (item.ShapeKind == EntityShapeKind.BlockItem)
                    {
                        report.SkippedCount++;
                        continue;
                    }

                    Entity srcEnt = tr.GetObject(item.ObjectId, OpenMode.ForRead) as Entity;
                    if (srcEnt == null)
                    {
                        report.SkippedCount++;
                        continue;
                    }

                    bool ok = false;
                    if (IsPipeSystem(cfg, item))
                    {
                        ok = ConvertPipeItemToHtsMlineOrBlock(db, bt, ms, tr, srcEnt, item, cfg, targetLayer, prefix, scaleToMm);
                    }
                    else if (cfg.SystemType == MepSystemType.CableTray)
                    {
                        ok = ConvertTrayItemToHtsV2Block(db, bt, ms, tr, srcEnt, item, cfg, targetLayer, scaleToMm);
                    }
                    else
                    {
                        // HVAC / Fire smoke duct / Custom rectangular-round duct -> Htools/VCS Block format
                        ok = ConvertDuctItemToHtsBlock(db, bt, ms, tr, srcEnt, item, cfg, targetLayer, prefix, scaleToMm);
                    }

                    if (ok)
                    {
                        report.ConvertedCount++;
                        if (!string.IsNullOrEmpty(item.Layer) &&
                            !string.Equals(item.Layer, targetLayer, StringComparison.OrdinalIgnoreCase))
                        {
                            sourceLayersUsed.Add(item.Layer);
                        }
                    }
                    else
                    {
                        report.SkippedCount++;
                    }
                }

                // Optionally turn off source layers so VCS takeoff does not double-count raw geometry
                if (cfg.TurnOffSourceLayers && sourceLayersUsed.Count > 0)
                {
                    LayerTable lt = tr.GetObject(db.LayerTableId, OpenMode.ForRead) as LayerTable;
                    foreach (string srcLayer in sourceLayersUsed)
                    {
                        if (lt.Has(srcLayer))
                        {
                            LayerTableRecord ltr = tr.GetObject(lt[srcLayer], OpenMode.ForWrite) as LayerTableRecord;
                            if (ltr != null && !ltr.IsOff)
                            {
                                ltr.IsOff = true;
                                report.SourceLayersTurnedOff = true;
                            }
                        }
                    }
                }

                tr.Commit();
            }

            doc.Editor.Regen();
            report.SummaryMessage = string.Format(
                "Đã chuyển thành công {0} đối tượng sang chuẩn HTS/VCS trên layer '{1}' (Bỏ qua: {2}).{3}",
                report.ConvertedCount,
                targetLayer,
                report.SkippedCount,
                report.SourceLayersTurnedOff ? " Layer gốc đã được tự động Tắt (Off) để tránh quét trùng." : "");
            return report;
        }

        private static bool IsPipeSystem(TakeoffConfig cfg, TakeoffItem item)
        {
            if (cfg.SystemType == MepSystemType.ChillerPipe ||
                cfg.SystemType == MepSystemType.Plumbing ||
                cfg.SystemType == MepSystemType.RefAndCondensate)
            {
                return true;
            }
            if (cfg.SystemType == MepSystemType.FireProtection)
            {
                // Fire smoke duct uses duct blocks; sprinkler/hydrant pipes use MLINE DNxxx
                string mat = (cfg.MaterialName ?? "").ToLowerInvariant();
                if (mat.Contains("ống gió") || mat.Contains("hút khói") || mat.Contains("tăng áp"))
                {
                    return false;
                }
                return true;
            }
            return item.ShapeKind == EntityShapeKind.PipeLine && item.IsRound;
        }

        // =========================================================================
        // 1. HVAC DUCT -> Htools/VCS Standard Blocks:
        //    Straight rect:  {prefix}-OG-{W}x{H} L{len}
        //    Straight round: {prefix}-OG-D{D} L{len}
        //    Elbow / Reducer / Tee / Custom: HTS-CO-... / HTS-CON-... / HTS-TE-...
        // =========================================================================
        private static bool ConvertDuctItemToHtsBlock(
            Database db, BlockTable bt, BlockTableRecord ms, Transaction tr,
            Entity srcEnt, TakeoffItem item, TakeoffConfig cfg, string targetLayer, string prefix, double scaleToMm)
        {
            int w = (int)Math.Round(item.WidthMm > 0 ? item.WidthMm : (item.GeomWidthMm > 0 ? item.GeomWidthMm : 300));
            int h = (int)Math.Round(item.HeightMm > 0 ? item.HeightMm : (cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 300));
            int d = (int)Math.Round(item.DiameterMm > 0 ? item.DiameterMm : w);
            int lenMm = (int)Math.Round(Math.Max(10.0, item.LengthM * 1000.0));

            string blockName;
            if (item.ShapeKind == EntityShapeKind.Straight || item.ShapeKind == EntityShapeKind.PipeLine)
            {
                if (item.IsRound)
                {
                    blockName = SanitizeBlockName(string.Format("{0}-OG-D{1} L{2}", prefix, d, lenMm));
                }
                else
                {
                    blockName = SanitizeBlockName(string.Format("{0}-OG-{1}x{2} L{3}", prefix, w, h, lenMm));
                }
                // Reuse definition if same dimensions or create clean canonical straight duct block!
                Point3d insertPt = item.StartPoint;
                double angle = item.AngleRad;
                if (item.StartPoint.DistanceTo(item.EndPoint) < 1e-3)
                {
                    // Fallback: clone exact entity geometry around center
                    return CreateClonedGeometryBlock(db, bt, ms, tr, srcEnt, blockName, item, targetLayer, false);
                }

                double lenUnits = item.StartPoint.DistanceTo(item.EndPoint);
                double widthUnits = (item.IsRound ? d : w) / scaleToMm;
                if (widthUnits <= 1e-3) widthUnits = 300.0 / scaleToMm;

                ObjectId btrId = EnsureStraightDuctBlockDef(bt, tr, blockName, lenUnits, widthUnits, item.IsRound);
                BlockReference br = new BlockReference(insertPt, btrId);
                br.Rotation = angle;
                br.Layer = targetLayer;
                ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                AttachHtriXData(br, item);
                return true;
            }
            else
            {
                // Fittings: Elbow, Reducer, Tee, CustomPolygon -> preserve exact footprint geometry inside named HTS fitting block
                if (item.ShapeKind == EntityShapeKind.SupplyPlenumBox)
                {
                    int bw = (int)Math.Round(item.WidthMm > 0 ? item.WidthMm : w);
                    int bd = (int)Math.Round(item.GeomWidthMm > 0 ? item.GeomWidthMm : 400);
                    blockName = string.Format("{0}-S-BOX-{1}x{2}x{3}-{4}", prefix, bw, bd, h, item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.ReturnPlenumBox)
                {
                    int bw = (int)Math.Round(item.WidthMm > 0 ? item.WidthMm : w);
                    int bd = (int)Math.Round(item.GeomWidthMm > 0 ? item.GeomWidthMm : 400);
                    blockName = string.Format("{0}-R-BOX-{1}x{2}x{3}-{4}", prefix, bw, bd, h, item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.FlexDuct)
                {
                    blockName = string.Format("{0}-OGM-D{1}-L{2}-{3}", prefix, d, lenMm, item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.AirTerminal)
                {
                    blockName = string.Format("{0}-MG-{1}-{2}", prefix, SanitizeBlockName(item.SizeSpec), item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.ExhaustLouver)
                {
                    blockName = string.Format("{0}-EAL-{1}-{2}", prefix, SanitizeBlockName(item.SizeSpec), item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.FreshAirLouver)
                {
                    blockName = string.Format("{0}-FAL-{1}-{2}", prefix, SanitizeBlockName(item.SizeSpec), item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.AirDamper)
                {
                    blockName = string.Format("{0}-VG-{1}-{2}", prefix, SanitizeBlockName(item.SizeSpec), item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.Silencer)
                {
                    blockName = string.Format("{0}-TA-{1}-{2}", prefix, SanitizeBlockName(item.SizeSpec), item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.FlexConnector)
                {
                    blockName = string.Format("{0}-KNM-{1}-{2}", prefix, SanitizeBlockName(item.SizeSpec), item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.EndCap)
                {
                    blockName = string.Format("{0}-BIT-{1}x{2}-{3}", prefix, w, h, item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.Elbow)
                {
                    blockName = item.IsRound
                        ? string.Format("{0}-CO-TRON-D{1}-A90-{2}", prefix, d, item.Handle)
                        : string.Format("{0}-CO-VUONG-{1}x{2}-A90-{3}", prefix, w, h, item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.ShoeTap)
                {
                    blockName = item.IsRound
                        ? string.Format("{0}-VT-TAP-D{1}-L{2}-{3}", prefix, d, lenMm, item.Handle)
                        : string.Format("{0}-VT-TAP-{1}x{2}-L{3}-{4}", prefix, w, h, lenMm, item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.Reducer)
                {
                    int w2 = (int)Math.Round(item.GeomWidth2Mm > 0 ? item.GeomWidth2Mm : Math.Max(100, w - 100));
                    blockName = item.IsRound
                        ? string.Format("{0}-CON-TRON-D{1}-D{2}-L{3}-{4}", prefix, d, w2, lenMm, item.Handle)
                        : string.Format("{0}-CON-VUONG-{1}x{2}-{3}x{2}-L{4}-{5}", prefix, w, h, w2, lenMm, item.Handle);
                }
                else if (item.ShapeKind == EntityShapeKind.TeeOrCross)
                {
                    blockName = string.Format("{0}-TE-OG-{1}x{2}-{3}", prefix, w, h, item.Handle);
                }
                else
                {
                    blockName = string.Format("{0}-PK-OG-{1}x{2}-{3}", prefix, w, h, item.Handle);
                }

                blockName = SanitizeBlockName(blockName);
                return CreateClonedGeometryBlock(db, bt, ms, tr, srcEnt, blockName, item, targetLayer, true);
            }
        }

        // =========================================================================
        // 2. CABLE TRAY / LADDER / TRUNKING -> Htools V2 Block format:
        //    HTS-MANGCAP-W{w}-H{h}-L{len}
        //    HTS-THANGCAP-W{w}-H{h}-L{len}
        //    HTS-TRUNKING-W{w}-H{h}-L{len}
        // =========================================================================
        private static bool ConvertTrayItemToHtsV2Block(
            Database db, BlockTable bt, BlockTableRecord ms, Transaction tr,
            Entity srcEnt, TakeoffItem item, TakeoffConfig cfg, string targetLayer, double scaleToMm)
        {
            string matLower = (cfg.MaterialName ?? "").ToLowerInvariant();
            string family = "HTS-MANGCAP";
            bool isLadder = false;
            if (matLower.Contains("thang") || matLower.Contains("ladder"))
            {
                family = "HTS-THANGCAP";
                isLadder = true;
            }
            else if (matLower.Contains("trunking") || matLower.Contains("nắp") || matLower.Contains("trơn"))
            {
                family = "HTS-TRUNKING";
            }

            int w = (int)Math.Round(item.WidthMm > 0 ? item.WidthMm : (item.GeomWidthMm > 0 ? item.GeomWidthMm : 200));
            int h = (int)Math.Round(item.HeightMm > 0 ? item.HeightMm : (cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 100));
            int lenMm = (int)Math.Round(Math.Max(10.0, item.LengthM * 1000.0));

            if (item.ShapeKind == EntityShapeKind.Straight || item.ShapeKind == EntityShapeKind.PipeLine)
            {
                string blockName = SanitizeBlockName(string.Format("{0}-W{1}-H{2}-L{3}", family, w, h, lenMm));
                if (item.StartPoint.DistanceTo(item.EndPoint) < 1e-3)
                {
                    return CreateClonedGeometryBlock(db, bt, ms, tr, srcEnt, blockName, item, targetLayer, false);
                }

                double lenUnits = item.StartPoint.DistanceTo(item.EndPoint);
                double widthUnits = w / scaleToMm;
                if (widthUnits <= 1e-3) widthUnits = 200.0 / scaleToMm;

                ObjectId btrId = EnsureStraightTrayBlockDef(bt, tr, blockName, lenUnits, widthUnits, isLadder, scaleToMm);
                BlockReference br = new BlockReference(item.StartPoint, btrId);
                br.Rotation = item.AngleRad;
                br.Layer = targetLayer;
                ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                AttachHtriXData(br, item);
                return true;
            }
            else
            {
                string fitCode = "PK";
                if (item.ShapeKind == EntityShapeKind.Elbow) fitCode = "CO90";
                else if (item.ShapeKind == EntityShapeKind.TeeOrCross) fitCode = "TE";
                else if (item.ShapeKind == EntityShapeKind.ShoeTap) fitCode = "TAP";
                else if (item.ShapeKind == EntityShapeKind.Reducer) fitCode = "CON";

                string blockName = SanitizeBlockName(string.Format("{0}-{1}-W{2}-H{3}-{4}", family, fitCode, w, h, item.Handle));
                return CreateClonedGeometryBlock(db, bt, ms, tr, srcEnt, blockName, item, targetLayer, true);
            }
        }

        // =========================================================================
        // 3. CHILLER / PCCC / CTN PIPE -> Htools/VCS MLINE (Style = DNxxx/Dxxx, Scale = D)
        //    + Fittings -> Block HTS-ELB90-DNxxx / HTS-TEE-DNxxx / HTS-RED-...
        // =========================================================================
        private static bool ConvertPipeItemToHtsMlineOrBlock(
            Database db, BlockTable bt, BlockTableRecord ms, Transaction tr,
            Entity srcEnt, TakeoffItem item, TakeoffConfig cfg, string targetLayer, string prefix, double scaleToMm)
        {
            double diaMm = item.DiameterMm > 0 ? item.DiameterMm : (item.WidthMm > 0 ? item.WidthMm : (item.GeomWidthMm > 0 ? item.GeomWidthMm : 50.0));
            string styleName = BuildPipeMlineStyleName(item, diaMm, cfg);

            // Fitting polygon / Refnet / Pump / OilTrap on pipe layer -> named HTS pipe fitting block
            if (item.ShapeKind == EntityShapeKind.RefnetJoint ||
                item.ShapeKind == EntityShapeKind.CondensatePump ||
                item.ShapeKind == EntityShapeKind.OilTrap ||
                item.ShapeKind == EntityShapeKind.Elbow ||
                item.ShapeKind == EntityShapeKind.Reducer ||
                item.ShapeKind == EntityShapeKind.ShoeTap ||
                item.ShapeKind == EntityShapeKind.TeeOrCross ||
                item.ShapeKind == EntityShapeKind.CustomPolygon)
            {
                string fitCode = "PK";
                if (item.ShapeKind == EntityShapeKind.RefnetJoint) fitCode = "REFNET";
                else if (item.ShapeKind == EntityShapeKind.CondensatePump) fitCode = "PUMP";
                else if (item.ShapeKind == EntityShapeKind.OilTrap) fitCode = "OILTRAP";
                else if (item.ShapeKind == EntityShapeKind.Elbow) fitCode = "ELB90";
                else if (item.ShapeKind == EntityShapeKind.TeeOrCross) fitCode = "TEE";
                else if (item.ShapeKind == EntityShapeKind.ShoeTap) fitCode = "TAP";
                else if (item.ShapeKind == EntityShapeKind.Reducer) fitCode = "RED";

                string specTag = (item.ShapeKind == EntityShapeKind.RefnetJoint && !string.IsNullOrEmpty(item.SizeSpec))
                    ? SanitizeBlockName(item.SizeSpec)
                    : styleName;
                string blockName = SanitizeBlockName(string.Format("{0}-{1}-{2}-{3}", prefix, fitCode, specTag, item.Handle));
                return CreateClonedGeometryBlock(db, bt, ms, tr, srcEnt, blockName, item, targetLayer, true);
            }

            // Straight / Line / Polyline / Mline pipe -> create clean Htools MLINE with StyleName & Scale = dia
            List<Point3d> verts = ExtractCenterlinePoints(srcEnt, item);
            if (verts.Count < 2) return false;

            ObjectId mlStyleId = EnsurePipeMlineStyle(db, tr, styleName);
            Mline newMl = new Mline();
            newMl.Style = mlStyleId;
            newMl.Justification = MlineJustification.Zero;
            newMl.Scale = diaMm / scaleToMm;
            newMl.Normal = Vector3d.ZAxis;
            newMl.Layer = targetLayer;

            foreach (Point3d pt in verts)
            {
                newMl.AppendSegment(pt);
            }

            ms.AppendEntity(newMl);
            tr.AddNewlyCreatedDBObject(newMl, true);
            AttachHtriXData(newMl, item);
            return true;
        }

        private static string BuildPipeMlineStyleName(TakeoffItem item, double diaMm, TakeoffConfig cfg)
        {
            string spec = (item.SizeSpec ?? "").Replace("*", "").Trim();
            if (item.ShapeKind == EntityShapeKind.CopperGasPipe)
            {
                return SanitizeBlockName("GAS-" + (string.IsNullOrEmpty(spec) ? string.Format("D{0:0.#}", diaMm) : spec.Replace("Ø", "D")));
            }
            if (item.ShapeKind == EntityShapeKind.CondensatePipe)
            {
                return SanitizeBlockName("NGUNG-" + (string.IsNullOrEmpty(spec) ? string.Format("D{0:0}", diaMm) : spec.Replace("Ø", "D")));
            }
            if (!string.IsNullOrEmpty(spec) &&
                (spec.StartsWith("DN", StringComparison.OrdinalIgnoreCase) ||
                 spec.StartsWith("D", StringComparison.OrdinalIgnoreCase) ||
                 spec.StartsWith("OD", StringComparison.OrdinalIgnoreCase)))
            {
                return SanitizeBlockName(spec.ToUpperInvariant());
            }
            string pfx = (cfg.SystemType == MepSystemType.Plumbing) ? "D" : "DN";
            return string.Format("{0}{1:0}", pfx, Math.Round(diaMm, 0));
        }

        private static List<Point3d> ExtractCenterlinePoints(Entity srcEnt, TakeoffItem item)
        {
            List<Point3d> pts = new List<Point3d>();
            Mline ml = srcEnt as Mline;
            if (ml != null)
            {
                for (int i = 0; i < ml.NumberOfVertices; i++)
                {
                    pts.Add(ml.VertexAt(i));
                }
                return pts;
            }
            Line ln = srcEnt as Line;
            if (ln != null)
            {
                pts.Add(ln.StartPoint);
                pts.Add(ln.EndPoint);
                return pts;
            }
            Polyline pl = srcEnt as Polyline;
            if (pl != null && !pl.Closed)
            {
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    Point3d p = pl.GetPoint3dAt(i);
                    if (pts.Count == 0 || p.DistanceTo(pts[pts.Count - 1]) > 1e-3)
                    {
                        pts.Add(p);
                    }
                }
                return pts;
            }
            if (item.StartPoint.DistanceTo(item.EndPoint) > 1e-3)
            {
                pts.Add(item.StartPoint);
                pts.Add(item.EndPoint);
            }
            return pts;
        }

        private static ObjectId EnsurePipeMlineStyle(Database db, Transaction tr, string styleName)
        {
            DBDictionary dict = tr.GetObject(db.MLStyleDictionaryId, OpenMode.ForRead) as DBDictionary;
            if (dict.Contains(styleName))
            {
                return dict.GetAt(styleName);
            }

            dict.UpgradeOpen();
            MlineStyle style = new MlineStyle();
            style.Name = styleName;
            style.Description = "HƯNG TRÍ - Chuẩn ống HTS/VCS " + styleName;
            style.StartAngle = Math.PI * 0.5;
            style.EndAngle = Math.PI * 0.5;
            style.ShowMiters = true;

            // Two parallel walls at +0.5 and -0.5 so Scale = exact diameter D
            Color byLayer = Color.FromColorIndex(ColorMethod.ByLayer, 256);
            style.Elements.Add(new MlineStyleElement(0.5, byLayer, db.Celtype), true);
            style.Elements.Add(new MlineStyleElement(-0.5, byLayer, db.Celtype), true);

            ObjectId id = dict.SetAt(styleName, style);
            tr.AddNewlyCreatedDBObject(style, true);
            return id;
        }

        private static ObjectId EnsureStraightDuctBlockDef(
            BlockTable bt, Transaction tr, string blockName, double lengthUnits, double widthUnits, bool isRound)
        {
            if (bt.Has(blockName))
            {
                return bt[blockName];
            }

            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = blockName;
            ObjectId btrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            double hw = widthUnits * 0.5;
            // Outer body rectangle (2 walls + 2 end flanges)
            Polyline body = new Polyline(4);
            body.AddVertexAt(0, new Point2d(0, -hw), 0, 0, 0);
            body.AddVertexAt(1, new Point2d(lengthUnits, -hw), 0, 0, 0);
            body.AddVertexAt(2, new Point2d(lengthUnits, hw), 0, 0, 0);
            body.AddVertexAt(3, new Point2d(0, hw), 0, 0, 0);
            body.Closed = true;
            body.Layer = "0";
            btr.AppendEntity(body);
            tr.AddNewlyCreatedDBObject(body, true);

            // Centerline for round duct
            if (isRound)
            {
                Line cl = new Line(new Point3d(0, 0, 0), new Point3d(lengthUnits, 0, 0));
                cl.Layer = "0";
                cl.ColorIndex = 8;
                btr.AppendEntity(cl);
                tr.AddNewlyCreatedDBObject(cl, true);
            }

            return btrId;
        }

        private static ObjectId EnsureStraightTrayBlockDef(
            BlockTable bt, Transaction tr, string blockName, double lengthUnits, double widthUnits, bool isLadder, double scaleToMm)
        {
            if (bt.Has(blockName))
            {
                return bt[blockName];
            }

            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = blockName;
            ObjectId btrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            double hw = widthUnits * 0.5;
            double rail = Math.Min(widthUnits * 0.08, 15.0 / scaleToMm);

            // Outer frame
            Polyline outer = new Polyline(4);
            outer.AddVertexAt(0, new Point2d(0, -hw), 0, 0, 0);
            outer.AddVertexAt(1, new Point2d(lengthUnits, -hw), 0, 0, 0);
            outer.AddVertexAt(2, new Point2d(lengthUnits, hw), 0, 0, 0);
            outer.AddVertexAt(3, new Point2d(0, hw), 0, 0, 0);
            outer.Closed = true;
            outer.Layer = "0";
            btr.AppendEntity(outer);
            tr.AddNewlyCreatedDBObject(outer, true);

            // Inner side rails
            Line rTop = new Line(new Point3d(0, hw - rail, 0), new Point3d(lengthUnits, hw - rail, 0));
            Line rBot = new Line(new Point3d(0, -hw + rail, 0), new Point3d(lengthUnits, -hw + rail, 0));
            rTop.Layer = "0";
            rBot.Layer = "0";
            btr.AppendEntity(rTop);
            tr.AddNewlyCreatedDBObject(rTop, true);
            btr.AppendEntity(rBot);
            tr.AddNewlyCreatedDBObject(rBot, true);

            // Ladder rungs every 300mm if cable ladder
            if (isLadder)
            {
                double step = 300.0 / scaleToMm;
                if (step > 1e-3)
                {
                    for (double x = step; x < lengthUnits - step * 0.3; x += step)
                    {
                        Line rung = new Line(new Point3d(x, -hw + rail, 0), new Point3d(x, hw - rail, 0));
                        rung.Layer = "0";
                        btr.AppendEntity(rung);
                        tr.AddNewlyCreatedDBObject(rung, true);
                    }
                }
            }

            return btrId;
        }

        private static bool CreateClonedGeometryBlock(
            Database db, BlockTable bt, BlockTableRecord ms, Transaction tr,
            Entity srcEnt, string blockName, TakeoffItem item, string targetLayer, bool unique)
        {
            string finalName = blockName;
            if (unique && bt.Has(finalName))
            {
                int k = 1;
                while (bt.Has(finalName + "_" + k)) k++;
                finalName = finalName + "_" + k;
            }

            Point3d origin = item.CenterPoint;
            ObjectId btrId;
            if (bt.Has(finalName))
            {
                btrId = bt[finalName];
            }
            else
            {
                Entity clone = srcEnt.Clone() as Entity;
                if (clone == null) return false;

                Matrix3d moveToZero = Matrix3d.Displacement(origin.GetVectorTo(Point3d.Origin));
                clone.TransformBy(moveToZero);
                clone.Layer = "0";
                clone.ColorIndex = 256; // ByLayer

                bt.UpgradeOpen();
                BlockTableRecord btr = new BlockTableRecord();
                btr.Name = finalName;
                btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);

                btr.AppendEntity(clone);
                tr.AddNewlyCreatedDBObject(clone, true);

                // Also clone any absorbed internal detail lines (e.g. Shoe Tap square-to-round fold lines) into the same block!
                if (item.ChildObjectIds != null && item.ChildObjectIds.Count > 0)
                {
                    foreach (ObjectId cid in item.ChildObjectIds)
                    {
                        if (cid.IsNull || cid.IsErased) continue;
                        Entity childSrc = tr.GetObject(cid, OpenMode.ForRead) as Entity;
                        if (childSrc == null) continue;
                        Entity childClone = childSrc.Clone() as Entity;
                        if (childClone == null) continue;
                        childClone.TransformBy(moveToZero);
                        childClone.Layer = "0";
                        childClone.ColorIndex = 256;
                        btr.AppendEntity(childClone);
                        tr.AddNewlyCreatedDBObject(childClone, true);
                    }
                }
            }

            BlockReference br = new BlockReference(origin, btrId);
            br.Layer = targetLayer;
            ms.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);
            AttachHtriXData(br, item);
            return true;
        }

        private static void AttachHtriXData(Entity ent, TakeoffItem item)
        {
            ResultBuffer rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, GeometryEngine.HtriXDataAppName),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, item.SystemLabel ?? ""),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, item.MaterialName ?? ""),
                new TypedValue((int)DxfCode.ExtendedDataInteger16, (short)item.ShapeKind),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, item.SizeSpec ?? ""),
                new TypedValue((int)DxfCode.ExtendedDataReal, item.WidthMm),
                new TypedValue((int)DxfCode.ExtendedDataReal, item.HeightMm),
                new TypedValue((int)DxfCode.ExtendedDataReal, item.LengthM),
                new TypedValue((int)DxfCode.ExtendedDataReal, item.AreaM2),
                new TypedValue((int)DxfCode.ExtendedDataReal, item.SheetThicknessMm)
            );
            ent.XData = rb;
            rb.Dispose();
        }

        private static void EnsureRegApp(Database db, Transaction tr, string appName)
        {
            RegAppTable rat = tr.GetObject(db.RegAppTableId, OpenMode.ForRead) as RegAppTable;
            if (!rat.Has(appName))
            {
                rat.UpgradeOpen();
                RegAppTableRecord rec = new RegAppTableRecord();
                rec.Name = appName;
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            LayerTable lt = tr.GetObject(db.LayerTableId, OpenMode.ForRead) as LayerTable;
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
            else
            {
                LayerTableRecord ltr = tr.GetObject(lt[layerName], OpenMode.ForWrite) as LayerTableRecord;
                if (ltr != null && ltr.IsOff) ltr.IsOff = false;
            }
        }

        private static string SanitizeBlockName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "HTS-ITEM";
            string s = Regex.Replace(name, @"[<>\/\\"":;\?\*\|=,`]", "-");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            if (s.Length > 120) s = s.Substring(0, 120);
            return s;
        }
    }
}
