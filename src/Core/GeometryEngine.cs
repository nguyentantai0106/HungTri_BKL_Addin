using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace HungTri.BklAddin.Core
{
    public static class GeometryEngine
    {
        public const string HtriXDataAppName = "HTRI_BKL";

        public static List<string> GetAllLayerNames(Document doc)
        {
            List<string> result = new List<string>();
            if (doc == null) return result;
            Database db = doc.Database;
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = tr.GetObject(db.LayerTableId, OpenMode.ForRead) as LayerTable;
                if (lt != null)
                {
                    foreach (ObjectId id in lt)
                    {
                        LayerTableRecord ltr = tr.GetObject(id, OpenMode.ForRead) as LayerTableRecord;
                        if (ltr != null && !ltr.IsErased)
                        {
                            result.Add(ltr.Name);
                        }
                    }
                }
                tr.Commit();
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static TakeoffResult RunTakeoff(Document doc, TakeoffConfig cfg)
        {
            TakeoffResult res = new TakeoffResult();
            if (doc == null || cfg == null) return res;
            res.DrawingName = System.IO.Path.GetFileName(doc.Name);
            res.Timestamp = DateTime.Now;

            HashSet<string> layerSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string l in cfg.SelectedLayers)
            {
                if (!string.IsNullOrEmpty(l) &&
                    SystemPresets.IsLayerAllowedForToolMode(l, cfg.ToolMode) &&
                    SystemPresets.IsLayerAllowedForSystem(l, cfg.SystemType, false))
                {
                    layerSet.Add(l);
                }
            }
            if (layerSet.Count == 0) return res;

            double scaleToMm = (cfg.UnitScaleToMeter > 0 ? cfg.UnitScaleToMeter : 0.001) * 1000.0;
            double searchRadiusDrawingUnits = cfg.TextSearchRadiusMm / scaleToMm;

            Database db = doc.Database;
            List<TextCandidate> texts = new List<TextCandidate>();
            List<TakeoffItem> items = new List<TakeoffItem>();
            List<EquipmentHint> equipHints = new List<EquipmentHint>();
            List<GrilleHint> grilleHints = new List<GrilleHint>();
            List<HvacAccessoryCandidate> accessoryTexts = new List<HvacAccessoryCandidate>();
            List<BlockHint> allSceneBlocks = new List<BlockHint>();
            List<TakeoffItem> allSceneBoxCandidates = new List<TakeoffItem>();
            List<AirflowArrowHint> arrowHints = new List<AirflowArrowHint>();
            Dictionary<ObjectId, AirflowArrowHint> blockInternalArrows = new Dictionary<ObjectId, AirflowArrowHint>();
            Dictionary<string, Autodesk.AutoCAD.Colors.Color> layerColorCache =
                new Dictionary<string, Autodesk.AutoCAD.Colors.Color>(StringComparer.OrdinalIgnoreCase);

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                // Pre-cache layer colors for fast ByLayer RGB/ACI resolution
                LayerTable lt = tr.GetObject(db.LayerTableId, OpenMode.ForRead) as LayerTable;
                if (lt != null)
                {
                    foreach (ObjectId lid in lt)
                    {
                        LayerTableRecord ltr = tr.GetObject(lid, OpenMode.ForRead) as LayerTableRecord;
                        if (ltr != null && !ltr.IsErased)
                        {
                            layerColorCache[ltr.Name] = ltr.Color;
                        }
                    }
                }

                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                BlockTableRecord ms = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead) as BlockTableRecord;

                // Pass 1: Collect all candidate size texts, equipment/grille hints & target layer entities
                foreach (ObjectId id in ms)
                {
                    if (id.IsErased) continue;
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null) continue;

                    // Collect text candidates (anywhere in drawing or expanded window)
                    TryCollectTextCandidate(ent, tr, cfg, searchRadiusDrawingUnits, texts);
                    // Collect HVAC equipment (FCU/AHU), grille/damper hints & scene blocks
                    TryCollectEquipmentAndGrilleHints(ent, tr, cfg, searchRadiusDrawingUnits * 2.0, scaleToMm,
                        equipHints, grilleHints, accessoryTexts, allSceneBlocks);
                    // Collect airflow direction arrows (for Exhaust Louver vs Fresh Air Louver classification)
                    if (cfg.SystemType == MepSystemType.HvacDuct || cfg.SystemType == MepSystemType.FireProtection)
                    {
                        TryCollectAirflowArrowHint(ent, tr, cfg, searchRadiusDrawingUnits * 1.5, scaleToMm, arrowHints, blockInternalArrows);
                    }

                    bool onSelectedLayer = layerSet.Contains(ent.Layer);
                    bool inWindow = !cfg.UseWindowSelection || IsInsideWindow(ent, cfg.WindowMin, cfg.WindowMax);

                    if (!onSelectedLayer)
                    {
                        // Also cache closed 4-vertex polygons (Rectangle / Trapezoid) on OTHER layers inside the scan area
                        // so when a Return Box is found on one side of an FCU, we can automatically pull its opposite Supply Box!
                        if (inWindow && (cfg.SystemType == MepSystemType.HvacDuct || cfg.SystemType == MepSystemType.FireProtection))
                        {
                            Polyline otherPl = ent as Polyline;
                            if (otherPl != null && otherPl.NumberOfVertices >= 4 && otherPl.NumberOfVertices <= 6)
                            {
                                TakeoffItem cand = ExtractPolyline(otherPl, cfg, scaleToMm);
                                if (cand != null && (cand.IsRectangle || cand.ShapeKind == EntityShapeKind.Reducer || cand.ShapeKind == EntityShapeKind.ShoeTap))
                                {
                                    ResolveEntityColor(ent, layerColorCache, cand);
                                    allSceneBoxCandidates.Add(cand);
                                }
                            }
                        }
                        continue;
                    }
                    if (!inWindow) continue;

                    TakeoffItem item = ExtractEntity(ent, tr, cfg, scaleToMm);
                    if (item != null)
                    {
                        ResolveEntityColor(ent, layerColorCache, item);
                        items.Add(item);
                        AppendAutoVerticalFittingsIfNeeded(item, cfg, items);
                    }
                }

                tr.Commit();
            }

            // Pass 1.5: Absorb internal fold/crease lines & sub-triangles inside Shoe Taps / fittings
            // so the entire Shoe Tap detail (outer trapezoid + diagonal lines inside) counts as ONE single "Gót giày"
            AbsorbInnerDetailEntities(items, scaleToMm);
            // Pass 1.6: Topological verification — if a trapezoid connects 2 collinear ducts at BOTH ends (Start & End)
            // and has no internal square-to-round fold lines, it is strictly an Eccentric Reducer ("Côn thu"), never a Shoe Tap!
            RefineShoeTapVsReducerByTopology(items, scaleToMm);

            // Pass 2: Match nearest valid size text to each geometry item
            foreach (TakeoffItem item in items)
            {
                if (item.Status == MatchStatus.FromHtriBlock ||
                    item.Status == MatchStatus.FromNttLibrary ||
                    item.ShapeKind == EntityShapeKind.BlockItem)
                {
                    continue;
                }
                MatchTextToItem(item, texts, cfg, scaleToMm);
            }

            // Pass 2.5: Detect & classify Supply/Return Plenum Boxes ("Box gió cấp" / "Box gió hồi")
            // Priority 1: Green/Cyan/Blue -> Supply, Red -> Return; Priority 2 (no color): Equipment orientation / grille direction
            if (cfg.SystemType == MepSystemType.HvacDuct || cfg.SystemType == MepSystemType.FireProtection)
            {
                ClassifyPlenumBoxes(items, equipHints, grilleHints, cfg, scaleToMm);
                PairOppositePlenumBoxesAcrossEquipment(items, equipHints, allSceneBoxCandidates, cfg, scaleToMm);
                ClassifyEndCaps(items, scaleToMm);
                ClassifyWeatherLouvers(items, arrowHints, blockInternalArrows, cfg, scaleToMm);
                if (cfg.IncludeHvacGrillesAndDampers)
                {
                    MergeHvacGrillesDampersAndAccessories(items, accessoryTexts, allSceneBlocks, cfg, scaleToMm);
                }
            }
            else if (cfg.SystemType == MepSystemType.RefAndCondensate)
            {
                ClassifyRefAndCondensateEntities(items, accessoryTexts, allSceneBlocks, cfg, scaleToMm);
            }

            // Pass 3: Propagate size from matched items to adjacent unmatched items of matching width
            if (cfg.EnablePropagation)
            {
                PropagateSizes(items, cfg, scaleToMm);
            }

            // Pass 4: Final metric calculation & warnings
            foreach (TakeoffItem item in items)
            {
                if (item.ShapeKind == EntityShapeKind.FlexDuct && string.IsNullOrEmpty(item.SizeSpec) && item.DiameterMm > 0)
                {
                    item.SizeSpec = string.Format("Ø{0:0}", item.DiameterMm);
                    item.Status = MatchStatus.MatchedExact;
                    item.StatusNote = string.Format("Tự đo đường kính ống mềm từ hình vẽ (Ø{0:0}mm)", item.DiameterMm);
                }

                if (item.Status != MatchStatus.FromHtriBlock && item.Status != MatchStatus.FromNttLibrary)
                {
                    if (string.IsNullOrEmpty(item.SizeSpec))
                    {
                        if (item.GeomWidthMm > 0)
                        {
                            if (cfg.DefaultHeightMm > 0)
                            {
                                item.WidthMm = Math.Round(item.GeomWidthMm, 0);
                                item.HeightMm = cfg.DefaultHeightMm;
                                item.SizeSpec = string.Format("{0:0}x{1:0}*", item.WidthMm, item.HeightMm);
                            }
                            else
                            {
                                item.WidthMm = Math.Round(item.GeomWidthMm, 0);
                                item.SizeSpec = string.Format("W{0:0}*", item.WidthMm);
                            }
                        }
                        else
                        {
                            item.SizeSpec = "(Chưa rõ cỡ)";
                        }
                        item.Status = MatchStatus.MissingText;
                        if (string.IsNullOrEmpty(item.StatusNote))
                        {
                            item.StatusNote = "Không tìm thấy Text kích thước gần đối tượng";
                        }
                    }
                    TextSizeParser.RecalculateItemMetrics(item, cfg);
                }
            }

            res.Items = items;
            RebuildSummary(res, cfg);
            return res;
        }

        public static void RebuildSummary(TakeoffResult res, TakeoffConfig cfg)
        {
            res.Summary.Clear();
            res.WarningCount = 0;
            res.GrandTotalLengthM = 0.0;
            res.GrandTotalAreaM2 = 0.0;

            double wasteMul = 1.0 + (cfg.WasteFactorPercent / 100.0);
            Dictionary<string, TakeoffSummaryRow> map = new Dictionary<string, TakeoffSummaryRow>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<TakeoffItem>> groupItems = new Dictionary<string, List<TakeoffItem>>(StringComparer.OrdinalIgnoreCase);

            foreach (TakeoffItem item in res.Items)
            {
                if (item.IsWarning) res.WarningCount++;
                res.GrandTotalLengthM += item.LengthM;
                res.GrandTotalAreaM2 += item.AreaM2;

                string key = string.Format("{0}|{1}|{2}|{3}|{4:0.00}",
                    item.SystemLabel, item.MaterialName, item.ShapeKindLabel, item.SizeSpec, item.SheetThicknessMm);

                TakeoffSummaryRow row;
                if (!map.TryGetValue(key, out row))
                {
                    row = new TakeoffSummaryRow();
                    row.SystemLabel = item.SystemLabel;
                    row.MaterialName = item.MaterialName;
                    row.ShapeKindLabel = item.ShapeKindLabel;
                    row.SizeSpec = item.SizeSpec;
                    row.SheetThicknessMm = item.SheetThicknessMm;
                    row.PrimaryUnit = ResolvePrimaryUnit(item, cfg);
                    map[key] = row;
                    groupItems[key] = new List<TakeoffItem>();
                }
                groupItems[key].Add(item);

                row.Count += item.Quantity;
                row.TotalLengthM += item.LengthM;
                row.TotalAreaM2 += item.AreaM2;
                row.TotalLengthWithWasteM = row.TotalLengthM * wasteMul;
                row.TotalAreaWithWasteM2 = row.TotalAreaM2 * wasteMul;
            }

            foreach (KeyValuePair<string, TakeoffSummaryRow> kv in map)
            {
                kv.Value.FormulaDetail = BuildSummaryFormulaDetail(kv.Value, groupItems[kv.Key]);
            }

            List<TakeoffSummaryRow> sorted = new List<TakeoffSummaryRow>(map.Values);
            sorted.Sort(delegate(TakeoffSummaryRow a, TakeoffSummaryRow b)
            {
                int c = string.Compare(a.MaterialName, b.MaterialName, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = string.Compare(a.ShapeKindLabel, b.ShapeKindLabel, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                return string.Compare(a.SizeSpec, b.SizeSpec, StringComparison.OrdinalIgnoreCase);
            });
            AppendTmcAuxiliaryMaterials(res.Items, sorted, cfg);
            res.Summary = sorted;
        }

        private class TmcAuxJointBucket
        {
            public string SystemLabel;
            public string TrayKind;        // "khay cáp" | "máng cáp Trunking" | "thang cáp"
            public string MatTag;          // "STĐ" | "HDG" | "TMK"
            public bool IsHotDipOrZinc;
            public string ColorSuffix;     // e.g. " - màu cam (#F97316)"
            public string VtpMaterialName;
            public double HeightMm;
            public int StickCount;
            public double StraightLenM;
            public int ElbowCount;
            public int ReducerCount;
            public int TeeCount;
            public int CrossCount;

            public int FittingJoints
            {
                get { return ElbowCount + ReducerCount + TeeCount * 2 + CrossCount * 3; }
            }

            public int TotalJoints
            {
                get { return StickCount + FittingJoints; }
            }
        }

        private class TmcStraightRunAcc
        {
            public string BucketKey;
            public double TotalLenM;
        }

        private static void AppendTmcAuxiliaryMaterials(List<TakeoffItem> items, List<TakeoffSummaryRow> summary, TakeoffConfig cfg)
        {
            if (items == null || items.Count == 0 || summary == null || cfg == null || !cfg.IncludeTmcAccessories)
            {
                return;
            }

            double stickLen = (cfg.TmcStickLengthM >= 0.5 && cfg.TmcStickLengthM <= 12.0) ? cfg.TmcStickLengthM : 2.5;
            Dictionary<string, TmcAuxJointBucket> buckets = new Dictionary<string, TmcAuxJointBucket>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, TmcStraightRunAcc> straightRuns = new Dictionary<string, TmcStraightRunAcc>(StringComparer.OrdinalIgnoreCase);

            foreach (TakeoffItem it in items)
            {
                if (it == null) continue;
                if (it.ShapeKind == EntityShapeKind.CableTraySupport ||
                    it.ShapeKind == EntityShapeKind.ConduitPipe ||
                    it.ShapeKind == EntityShapeKind.ConduitFitting ||
                    it.ShapeKind == EntityShapeKind.ElectricalEquipment ||
                    it.ShapeKind == EntityShapeKind.LightingFixture ||
                    it.ShapeKind == EntityShapeKind.SwitchSocket ||
                    it.ShapeKind == EntityShapeKind.ElvDevice)
                {
                    continue;
                }

                string mat = (it.MaterialName ?? "").Trim();
                string spec = (it.SizeSpec ?? "").Trim();
                string probe = (mat + " " + spec).ToLowerInvariant();

                string trayKind = null;
                if (probe.Contains("thang cáp") || probe.Contains("cable ladder") || probe.Contains("ladder"))
                {
                    trayKind = "thang cáp";
                }
                else if (probe.Contains("trunking"))
                {
                    trayKind = "máng cáp Trunking";
                }
                else if (probe.Contains("khay cáp") || probe.Contains("máng cáp") || probe.Contains("cable tray"))
                {
                    trayKind = "khay cáp";
                }
                else if (cfg.SystemType == MepSystemType.CableTray &&
                         (it.ShapeKind == EntityShapeKind.Straight ||
                          it.ShapeKind == EntityShapeKind.Elbow ||
                          it.ShapeKind == EntityShapeKind.Reducer ||
                          it.ShapeKind == EntityShapeKind.TeeOrCross))
                {
                    string cfgMat = (cfg.MaterialName ?? "").ToLowerInvariant();
                    if (cfgMat.Contains("thang cáp") || cfgMat.Contains("ladder")) trayKind = "thang cáp";
                    else if (cfgMat.Contains("trunking")) trayKind = "máng cáp Trunking";
                    else trayKind = "khay cáp";
                }

                if (string.IsNullOrEmpty(trayKind)) continue;

                // Determine finish (HDG / TMK / STĐ) and paint color suffix
                bool isHdg = probe.Contains("hdg") || probe.Contains("nhúng nóng");
                bool isZinc = !isHdg && (probe.Contains("tôn mạ kẽm") || spec.IndexOf(" - TMK", StringComparison.OrdinalIgnoreCase) >= 0);
                string matTag = isHdg ? "HDG" : (isZinc ? "TMK" : "STĐ");
                bool isGalv = isHdg || isZinc;

                string colorSuffix = "";
                if (!isGalv)
                {
                    int cIdx = mat.IndexOf(" - màu ", StringComparison.OrdinalIgnoreCase);
                    if (cIdx >= 0)
                    {
                        colorSuffix = mat.Substring(cIdx);
                    }
                    else
                    {
                        int dIdx = mat.LastIndexOf(" - ", StringComparison.Ordinal);
                        if (dIdx >= 0 && dIdx + 3 < mat.Length)
                        {
                            string tail = mat.Substring(dIdx + 3).Trim();
                            if (tail.StartsWith("#", StringComparison.Ordinal) ||
                                tail.StartsWith("RAL", StringComparison.OrdinalIgnoreCase))
                            {
                                colorSuffix = " - " + tail;
                            }
                        }
                    }
                }

                string vtpMatName;
                if (isHdg)
                {
                    vtpMatName = "Vật tư phụ " + trayKind + " mạ kẽm nhúng nóng (HDG)";
                }
                else if (isZinc)
                {
                    vtpMatName = "Vật tư phụ " + trayKind + " tôn mạ kẽm";
                }
                else
                {
                    vtpMatName = "Vật tư phụ " + trayKind + " sơn tĩnh điện" + colorSuffix;
                }

                // Resolve tray height H (mm)
                double hMm = it.HeightMm;
                if (hMm <= 0.0)
                {
                    Match mH = Regex.Match(spec, @"[xX×](\d{2,3})[Hh]");
                    if (mH.Success) hMm = ParseInvDouble(mH.Groups[1].Value);
                }
                if (hMm <= 0.0)
                {
                    hMm = cfg.DefaultHeightMm > 0.0 ? cfg.DefaultHeightMm : 100.0;
                }
                double hRounded = Math.Round(hMm, 0);
                double wRounded = Math.Round(it.WidthMm > 0 ? it.WidthMm : it.GeomWidthMm, 0);

                string bucketKey = string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3:0}",
                    trayKind, matTag, colorSuffix, hRounded);

                TmcAuxJointBucket bucket;
                if (!buckets.TryGetValue(bucketKey, out bucket))
                {
                    bucket = new TmcAuxJointBucket
                    {
                        SystemLabel = string.IsNullOrEmpty(it.SystemLabel) ? cfg.SystemLabel : it.SystemLabel,
                        TrayKind = trayKind,
                        MatTag = matTag,
                        IsHotDipOrZinc = isGalv,
                        ColorSuffix = colorSuffix,
                        VtpMaterialName = vtpMatName,
                        HeightMm = hRounded
                    };
                    buckets[bucketKey] = bucket;
                }

                int qty = it.Quantity > 0 ? it.Quantity : 1;
                if ((it.ShapeKind == EntityShapeKind.Straight || it.ShapeKind == EntityShapeKind.PipeLine) && it.LengthM > 0.001)
                {
                    // Group straight length by (bucket + width) before ceiling to stick count
                    string runKey = string.Format(CultureInfo.InvariantCulture, "{0}|W{1:0}", bucketKey, wRounded);
                    TmcStraightRunAcc acc;
                    if (!straightRuns.TryGetValue(runKey, out acc))
                    {
                        acc = new TmcStraightRunAcc { BucketKey = bucketKey, TotalLenM = 0.0 };
                        straightRuns[runKey] = acc;
                    }
                    acc.TotalLenM += it.LengthM;
                }
                else if (it.ShapeKind == EntityShapeKind.Elbow)
                {
                    bucket.ElbowCount += qty;
                }
                else if (it.ShapeKind == EntityShapeKind.Reducer)
                {
                    bucket.ReducerCount += qty;
                }
                else if (it.ShapeKind == EntityShapeKind.TeeOrCross)
                {
                    bool isCross = spec.IndexOf("Chữ thập", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   spec.IndexOf("Ngã tư", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   spec.IndexOf("Cross", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isCross) bucket.CrossCount += qty;
                    else bucket.TeeCount += qty;
                }
            }

            // Convert each straight run total length into standard sticks (2.5m or 3m)
            foreach (TmcStraightRunAcc run in straightRuns.Values)
            {
                if (run.TotalLenM <= 0.001) continue;
                int sticks = (int)Math.Ceiling(run.TotalLenM / stickLen);
                if (sticks < 1) sticks = 1;
                TmcAuxJointBucket b = buckets[run.BucketKey];
                b.StickCount += sticks;
                b.StraightLenM += run.TotalLenM;
            }

            List<TmcAuxJointBucket> sortedBuckets = new List<TmcAuxJointBucket>();
            foreach (TmcAuxJointBucket b in buckets.Values)
            {
                if (b.TotalJoints > 0) sortedBuckets.Add(b);
            }
            if (sortedBuckets.Count == 0) return;

            sortedBuckets.Sort(delegate(TmcAuxJointBucket a, TmcAuxJointBucket b)
            {
                int c = string.Compare(a.VtpMaterialName, b.VtpMaterialName, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                return a.HeightMm.CompareTo(b.HeightMm);
            });

            string sysLabel = sortedBuckets[0].SystemLabel;
            int totalJointsAll = 0;
            int totalSticksAll = 0;
            int totalFitJointsAll = 0;
            int stdJointsH50 = 0, stdJointsH100 = 0;
            int hdgJointsH50 = 0, hdgJointsH100 = 0;

            // 1. Bát nối khay / trunking / thang (ĐVT: cặp) — tách theo Loại + H + Vật liệu & Màu sắc
            foreach (TmcAuxJointBucket b in sortedBuckets)
            {
                int joints = b.TotalJoints;
                totalJointsAll += joints;
                totalSticksAll += b.StickCount;
                totalFitJointsAll += b.FittingJoints;

                bool isLowH = (b.HeightMm <= 50.5);
                if (b.IsHotDipOrZinc)
                {
                    if (isLowH) hdgJointsH50 += joints;
                    else hdgJointsH100 += joints;
                }
                else
                {
                    if (isLowH) stdJointsH50 += joints;
                    else stdJointsH100 += joints;
                }

                List<string> fParts = new List<string>();
                if (b.StickCount > 0)
                    fParts.Add(string.Format(CultureInfo.InvariantCulture, "{0} cây ({1:0.00}m/{2:0.#}m)", b.StickCount, b.StraightLenM, stickLen));
                if (b.ElbowCount > 0)
                    fParts.Add(string.Format("{0} co", b.ElbowCount));
                if (b.ReducerCount > 0)
                    fParts.Add(string.Format("{0} giảm", b.ReducerCount));
                if (b.TeeCount > 0)
                    fParts.Add(string.Format("2×{0} tê", b.TeeCount));
                if (b.CrossCount > 0)
                    fParts.Add(string.Format("3×{0} chữ thập", b.CrossCount));

                TakeoffSummaryRow spliceRow = new TakeoffSummaryRow
                {
                    SystemLabel = sysLabel,
                    MaterialName = b.VtpMaterialName,
                    ShapeKindLabel = "Vật tư phụ",
                    SizeSpec = string.Format(CultureInfo.InvariantCulture, "Bát nối {0} {1:0}H - {2}", b.TrayKind, b.HeightMm, b.MatTag),
                    SheetThicknessMm = 0.0,
                    Count = joints,
                    TotalLengthM = 0.0,
                    TotalAreaM2 = 0.0,
                    TotalLengthWithWasteM = 0.0,
                    TotalAreaWithWasteM2 = 0.0,
                    PrimaryUnit = "cặp",
                    FormulaDetail = "= " + string.Join(" + ", fParts.ToArray()) + string.Format(" = {0} cặp", joints)
                };
                summary.Add(spliceRow);
            }

            // 2. Bát te đầu máng cáp: tại mỗi mối nối = 1 cái
            if (totalJointsAll > 0)
            {
                summary.Add(new TakeoffSummaryRow
                {
                    SystemLabel = sysLabel,
                    MaterialName = "Vật tư phụ thang máng cáp (Chung)",
                    ShapeKindLabel = "Vật tư phụ",
                    SizeSpec = "Bát te đầu máng cáp",
                    SheetThicknessMm = 0.0,
                    Count = totalJointsAll,
                    PrimaryUnit = "cái",
                    FormulaDetail = string.Format(CultureInfo.InvariantCulture,
                        "= 1 × {0} mối nối ({1} cây {2:0.#}m + {3} mối nối PK)",
                        totalJointsAll, totalSticksAll, stickLen, totalFitJointsAll)
                });
            }

            // 3. Bulon kẽm M8 + Tán + Vòng đệm (cho sơn tĩnh điện: H <= 50 -> 4 bộ/mối nối, H > 50 -> 8 bộ/mối nối)
            int stdBolts = stdJointsH50 * 4 + stdJointsH100 * 8;
            if (stdBolts > 0)
            {
                List<string> bParts = new List<string>();
                if (stdJointsH50 > 0) bParts.Add(string.Format("4×{0} (H≤50)", stdJointsH50));
                if (stdJointsH100 > 0) bParts.Add(string.Format("8×{0} (H>50)", stdJointsH100));
                summary.Add(new TakeoffSummaryRow
                {
                    SystemLabel = sysLabel,
                    MaterialName = "Vật tư phụ thang máng cáp sơn tĩnh điện",
                    ShapeKindLabel = "Vật tư phụ",
                    SizeSpec = "Bulon kẽm M8 + Tán + Vòng đệm",
                    SheetThicknessMm = 0.0,
                    Count = stdBolts,
                    PrimaryUnit = "bộ",
                    FormulaDetail = "= " + string.Join(" + ", bParts.ToArray()) + string.Format(" = {0} bộ", stdBolts)
                });
            }

            // 4. Bulon kẽm M8 + Tán + Vòng đệm (nhúng nóng) — chỉ dùng cho thang, khay, trunking nhúng nóng / mạ kẽm
            int hdgBolts = hdgJointsH50 * 4 + hdgJointsH100 * 8;
            if (hdgBolts > 0)
            {
                List<string> bParts = new List<string>();
                if (hdgJointsH50 > 0) bParts.Add(string.Format("4×{0} (H≤50)", hdgJointsH50));
                if (hdgJointsH100 > 0) bParts.Add(string.Format("8×{0} (H>50)", hdgJointsH100));
                summary.Add(new TakeoffSummaryRow
                {
                    SystemLabel = sysLabel,
                    MaterialName = "Vật tư phụ thang máng cáp mạ kẽm nhúng nóng (HDG)",
                    ShapeKindLabel = "Vật tư phụ",
                    SizeSpec = "Bulon kẽm M8 + Tán + Vòng đệm (nhúng nóng)",
                    SheetThicknessMm = 0.0,
                    Count = hdgBolts,
                    PrimaryUnit = "bộ",
                    FormulaDetail = "= " + string.Join(" + ", bParts.ToArray()) + string.Format(" = {0} bộ", hdgBolts)
                });
            }
        }

        private static string BuildSummaryFormulaDetail(TakeoffSummaryRow row, List<TakeoffItem> members)
        {
            if (row == null || members == null || members.Count == 0) return "";
            bool isLenUnit = string.Equals(row.PrimaryUnit, "m", StringComparison.OrdinalIgnoreCase);
            bool isAreaUnit = (row.PrimaryUnit ?? "").IndexOf("m²", StringComparison.OrdinalIgnoreCase) >= 0;

            if (isLenUnit)
            {
                List<string> terms = new List<string>();
                int maxShow = 10;
                for (int i = 0; i < members.Count && i < maxShow; i++)
                {
                    TakeoffItem it = members[i];
                    string elev = it.ElevationText;
                    bool isVert = it.VerticalHeightM > 0.001 && Math.Abs(it.LengthM - it.VerticalHeightM) < 0.05;
                    string tag = "";
                    if (isVert)
                        tag = elev != "-" ? ("Đứng " + elev) : "Đứng";
                    else if (elev != "-")
                        tag = elev;

                    terms.Add(string.IsNullOrEmpty(tag)
                        ? string.Format(CultureInfo.InvariantCulture, "{0:0.00}", it.LengthM)
                        : string.Format(CultureInfo.InvariantCulture, "{0:0.00} ({1})", it.LengthM, tag));
                }
                if (members.Count > maxShow)
                {
                    terms.Add(string.Format("... (+{0} đoạn)", members.Count - maxShow));
                }
                return "= " + string.Join(" + ", terms.ToArray());
            }

            if (isAreaUnit)
            {
                List<string> terms = new List<string>();
                int maxShow = 8;
                for (int i = 0; i < members.Count && i < maxShow; i++)
                {
                    terms.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.00}", members[i].AreaM2));
                }
                if (members.Count > maxShow)
                {
                    terms.Add(string.Format("... (+{0} mục)", members.Count - maxShow));
                }
                return "= " + string.Join(" + ", terms.ToArray()) + " m²";
            }

            // Count-based items (cái / bộ): group by elevation EL/BOP
            Dictionary<string, int> byElev = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (TakeoffItem it in members)
            {
                string e = string.IsNullOrEmpty(it.ElevationText) ? "-" : it.ElevationText;
                int prev;
                byElev.TryGetValue(e, out prev);
                byElev[e] = prev + it.Quantity;
            }
            if (byElev.Count == 1 && byElev.ContainsKey("-"))
            {
                return string.Format("{0} {1}", row.Count, row.PrimaryUnit);
            }
            List<string> parts = new List<string>();
            foreach (KeyValuePair<string, int> kv in byElev)
            {
                parts.Add(kv.Key == "-"
                    ? string.Format("{0}", kv.Value)
                    : string.Format("{0} ({1})", kv.Value, kv.Key));
            }
            return "= " + string.Join(" + ", parts.ToArray()) + " " + row.PrimaryUnit;
        }

        private static string ResolvePrimaryUnit(TakeoffItem item, TakeoffConfig cfg)
        {
            if (item.ShapeKind == EntityShapeKind.RefnetJoint)
            {
                return "bộ";
            }
            if (item.ShapeKind == EntityShapeKind.BlockItem ||
                item.ShapeKind == EntityShapeKind.AirTerminal ||
                item.ShapeKind == EntityShapeKind.AirDamper ||
                item.ShapeKind == EntityShapeKind.Silencer ||
                item.ShapeKind == EntityShapeKind.FlexConnector ||
                item.ShapeKind == EntityShapeKind.HvacEquipment ||
                item.ShapeKind == EntityShapeKind.CondensatePump ||
                item.ShapeKind == EntityShapeKind.OilTrap ||
                item.ShapeKind == EntityShapeKind.ExhaustLouver ||
                item.ShapeKind == EntityShapeKind.FreshAirLouver ||
                item.ShapeKind == EntityShapeKind.ElectricalEquipment ||
                item.ShapeKind == EntityShapeKind.LightingFixture ||
                item.ShapeKind == EntityShapeKind.SwitchSocket ||
                item.ShapeKind == EntityShapeKind.CableTraySupport ||
                item.ShapeKind == EntityShapeKind.ConduitFitting ||
                item.ShapeKind == EntityShapeKind.ElvDevice)
            {
                return "cái";
            }
            if (item.ShapeKind == EntityShapeKind.ConduitPipe)
            {
                return item.LengthM > 0.001 ? "m" : "cái";
            }
            if (item.ShapeKind == EntityShapeKind.CopperGasPipe ||
                item.ShapeKind == EntityShapeKind.CondensatePipe)
            {
                return "m";
            }
            if (item.ShapeKind == EntityShapeKind.FlexDuct) return "m";
            if (cfg.SystemType == MepSystemType.HvacDuct) return "m²";
            if (cfg.SystemType == MepSystemType.ChillerPipe && cfg.InsulationThicknessMm > 0) return "m / m²";
            if (item.ShapeKind == EntityShapeKind.Elbow ||
                item.ShapeKind == EntityShapeKind.Reducer ||
                item.ShapeKind == EntityShapeKind.TeeOrCross ||
                item.ShapeKind == EntityShapeKind.CustomPolygon)
            {
                return item.AreaM2 > 0 ? "m² / cái" : "cái";
            }
            return "m";
        }

        private static void TryCollectTextCandidate(
            Entity ent, Transaction tr, TakeoffConfig cfg, double pad, List<TextCandidate> texts)
        {
            string raw = null;
            Point3d pos = Point3d.Origin;
            double rot = 0.0;

            DBText dbt = ent as DBText;
            if (dbt != null)
            {
                raw = dbt.TextString;
                pos = dbt.Position;
                try
                {
                    Extents3d ext = dbt.GeometricExtents;
                    pos = MidPoint(ext.MinPoint, ext.MaxPoint);
                }
                catch { }
                rot = dbt.Rotation;
            }
            else
            {
                MText mt = ent as MText;
                if (mt != null)
                {
                    raw = mt.Contents;
                    pos = mt.Location;
                    try
                    {
                        Extents3d ext = mt.GeometricExtents;
                        pos = MidPoint(ext.MinPoint, ext.MaxPoint);
                    }
                    catch { }
                    rot = mt.Rotation;
                }
                else
                {
                    MLeader ml = ent as MLeader;
                    if (ml != null && ml.ContentType == ContentType.MTextContent)
                    {
                        try
                        {
                            MText lmt = ml.MText;
                            if (lmt != null)
                            {
                                raw = lmt.Contents;
                                pos = lmt.Location;
                                rot = lmt.Rotation;
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        BlockReference br = ent as BlockReference;
                        if (br != null && br.AttributeCollection != null && br.AttributeCollection.Count > 0)
                        {
                            foreach (ObjectId attId in br.AttributeCollection)
                            {
                                AttributeReference att = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                                if (att != null && !string.IsNullOrEmpty(att.TextString))
                                {
                                    ParsedSizeInfo pi = TextSizeParser.Parse(att.TextString);
                                    if (pi.IsValid)
                                    {
                                        Point3d apos = att.Position;
                                        if (!cfg.UseWindowSelection || IsPointInExpandedWindow(apos, cfg.WindowMin, cfg.WindowMax, pad))
                                        {
                                            TextCandidate tc = new TextCandidate();
                                            tc.ObjectId = attId;
                                            tc.RawText = att.TextString;
                                            tc.CleanText = TextSizeParser.CleanMText(att.TextString);
                                            tc.Position = apos;
                                            tc.RotationRad = att.Rotation;
                                            tc.SizeInfo = pi;
                                            texts.Add(tc);
                                        }
                                    }
                                }
                            }
                            return;
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(raw)) return;
            if (cfg.UseWindowSelection && !IsPointInExpandedWindow(pos, cfg.WindowMin, cfg.WindowMax, pad)) return;

            // Skip grille labels (RAG/SAG/SAD/RAD 600x600) so flex ducts & shoe taps never grab diffuser dimensions!
            string upperClean = TextSizeParser.CleanMText(raw).ToUpperInvariant();
            if (upperClean.Contains("SAG") || upperClean.Contains("RAG") ||
                upperClean.Contains("SAD") || upperClean.Contains("RAD") ||
                upperClean.Contains("EAL") || upperClean.Contains("FAL") ||
                upperClean.Contains("LOUVER"))
            {
                return;
            }

            ParsedSizeInfo parsed = TextSizeParser.Parse(raw);
            if (!parsed.IsValid) return;

            TextCandidate cand = new TextCandidate();
            cand.ObjectId = ent.ObjectId;
            cand.RawText = raw;
            cand.CleanText = TextSizeParser.CleanMText(raw);
            cand.Position = pos;
            cand.RotationRad = rot;
            cand.SizeInfo = parsed;
            texts.Add(cand);
        }

        private static TakeoffItem ExtractEntity(Entity ent, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            // 0. Check if already converted to HƯNG TRÍ standard block (has HTRI_BKL XData)
            BlockReference br = ent as BlockReference;
            if (br != null)
            {
                if (cfg.ToolMode == SourceToolMode.Htools || cfg.ToolMode == SourceToolMode.NttTools)
                {
                    TakeoffItem fromHtri = TryReadHtriBlockXData(br, tr, cfg);
                    if (fromHtri != null) return fromHtri;
                }

                if (!cfg.IncludeBlocksOnLayer) return null;

                // 0.5 Tool-specific smart Block extraction
                if (cfg.ToolMode == SourceToolMode.NttTools)
                {
                    TakeoffItem fromNtt = TryExtractNttBlockItem(br, tr, cfg, scaleToMm);
                    if (fromNtt != null) return fromNtt;
                }
                else if (cfg.ToolMode == SourceToolMode.Htools)
                {
                    // In Htools mode: strictly return TryExtractHtoolsBlockItem (null if NTT block) — never fall through to generic block!
                    return TryExtractHtoolsBlockItem(br, tr, cfg, scaleToMm);
                }

                return ExtractBlockItem(br, tr, cfg);
            }

            // 1. MLINE
            Mline ml = ent as Mline;
            if (ml != null)
            {
                return ExtractMline(ml, tr, cfg, scaleToMm);
            }

            // 2. LWPOLYLINE (Rectangle, Polygon fitting, or Open duct/pipe polyline)
            Polyline pl = ent as Polyline;
            if (pl != null)
            {
                TakeoffItem plItem = ExtractPolyline(pl, cfg, scaleToMm);
                if (plItem != null && cfg.ToolMode == SourceToolMode.NttTools) TryApplyNttHvacPipeXData(pl, plItem);
                return plItem;
            }

            // 3. Polyline2d (heavy 2D polyline)
            Polyline2d pl2d = ent as Polyline2d;
            if (pl2d != null)
            {
                TakeoffItem pl2dItem = ExtractPolyline2d(pl2d, tr, cfg, scaleToMm);
                if (pl2dItem != null && cfg.ToolMode == SourceToolMode.NttTools) TryApplyNttHvacPipeXData(pl2d, pl2dItem);
                return pl2dItem;
            }

            // 3.5 Polyline3d (3D vertical risers, 3D pipes/conduits with Z-elevation)
            Polyline3d pl3d = ent as Polyline3d;
            if (pl3d != null)
            {
                TakeoffItem pl3dItem = ExtractPolyline3d(pl3d, tr, cfg, scaleToMm);
                if (pl3dItem != null && cfg.ToolMode == SourceToolMode.NttTools) TryApplyNttHvacPipeXData(pl3d, pl3dItem);
                return pl3dItem;
            }

            // 3.6 Spline (3D curved pipes/conduits/flex ducts)
            Spline sp = ent as Spline;
            if (sp != null)
            {
                TakeoffItem spItem = ExtractSpline(sp, cfg, scaleToMm);
                if (spItem != null && cfg.ToolMode == SourceToolMode.NttTools) TryApplyNttHvacPipeXData(sp, spItem);
                return spItem;
            }

            // 3.7 Solid3d (3D swept pipes/conduits/risers)
            Solid3d s3d = ent as Solid3d;
            if (s3d != null)
            {
                TakeoffItem s3dItem = ExtractSolid3d(s3d, cfg, scaleToMm);
                if (s3dItem != null && cfg.ToolMode == SourceToolMode.NttTools) TryApplyNttHvacPipeXData(s3d, s3dItem);
                return s3dItem;
            }

            // 4. LINE / ARC (single-line pipes, chiller, PCCC, cable, vertical risers)
            Line ln = ent as Line;
            if (ln != null)
            {
                // In Htools mode: skip ALL LINE entities (only measure blocks/polylines/mlines)
                if (cfg.ToolMode == SourceToolMode.Htools)
                {
                    return null;
                }
                // In NTT Tools mode, skip centerline/construction lines on NTT TMC or Conduit layers
                if (cfg.ToolMode == SourceToolMode.NttTools)
                {
                    string lnLayUp = (ln.Layer ?? "").ToUpperInvariant();
                    if (lnLayUp.Contains("MEP_ELEC_TMC") || lnLayUp.Contains("MEP_ELEC_CONDUIT") || lnLayUp.Contains("MEP_ELEC_STEEL"))
                    {
                        return null;
                    }
                }
                double lenMm = ln.Length * scaleToMm;
                if (lenMm < 5.0) return null;
                TakeoffItem item = CreateBaseItem(ln, "LINE", cfg);
                if (item.IsVerticalRiser) item.SourceEntityType = "LINE (ĐỨNG)";
                item.ShapeKind = EntityShapeKind.PipeLine;
                item.GeomLengthMm = lenMm;
                item.LengthM = lenMm / 1000.0;
                item.StartPoint = ln.StartPoint;
                item.EndPoint = ln.EndPoint;
                item.CenterPoint = MidPoint(ln.StartPoint, ln.EndPoint);
                item.AngleRad = Math.Atan2(ln.EndPoint.Y - ln.StartPoint.Y, ln.EndPoint.X - ln.StartPoint.X);
                if (cfg.ToolMode == SourceToolMode.NttTools) TryApplyNttHvacPipeXData(ln, item);
                return item;
            }

            Arc arc = ent as Arc;
            if (arc != null)
            {
                double lenMm = arc.Length * scaleToMm;
                if (lenMm < 5.0) return null;
                TakeoffItem item = CreateBaseItem(arc, "ARC", cfg);
                if (item.IsVerticalRiser) item.SourceEntityType = "ARC (ĐỨNG)";
                item.ShapeKind = EntityShapeKind.PipeLine;
                item.GeomLengthMm = lenMm;
                item.LengthM = lenMm / 1000.0;
                item.StartPoint = arc.StartPoint;
                item.EndPoint = arc.EndPoint;
                item.CenterPoint = arc.GetPointAtDist(arc.Length * 0.5);
                if (cfg.ToolMode == SourceToolMode.NttTools) TryApplyNttHvacPipeXData(arc, item);
                return item;
            }

            return null;
        }

        private static TakeoffItem ExtractMline(Mline ml, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            int n = ml.NumberOfVertices;
            if (n < 2) return null;

            double totalLen = 0.0;
            Point3d p0 = ml.VertexAt(0);
            Point3d pLast = ml.VertexAt(n - 1);
            double sumX = p0.X, sumY = p0.Y;

            for (int i = 1; i < n; i++)
            {
                Point3d a = ml.VertexAt(i - 1);
                Point3d b = ml.VertexAt(i);
                totalLen += a.DistanceTo(b);
                sumX += b.X;
                sumY += b.Y;
            }

            double lenMm = totalLen * scaleToMm;
            if (lenMm < 5.0) return null;

            // Determine actual physical width from MlineStyle offsets * Math.Abs(ml.Scale)
            double styleSpan = 1.0;
            try
            {
                if (!ml.Style.IsNull && !ml.Style.IsErased)
                {
                    MlineStyle style = tr.GetObject(ml.Style, OpenMode.ForRead) as MlineStyle;
                    if (style != null && style.Elements.Count >= 2)
                    {
                        double minOff = double.MaxValue;
                        double maxOff = double.MinValue;
                        for (int i = 0; i < style.Elements.Count; i++)
                        {
                            double off = style.Elements[i].Offset;
                            if (off < minOff) minOff = off;
                            if (off > maxOff) maxOff = off;
                        }
                        double diff = maxOff - minOff;
                        if (diff > 1e-6) styleSpan = diff;
                    }
                }
            }
            catch { }

            double geomWidthMm = Math.Abs(ml.Scale) * styleSpan * scaleToMm;

            TakeoffItem item = CreateBaseItem(ml, "MLINE", cfg);
            item.ShapeKind = EntityShapeKind.Straight;
            item.GeomWidthMm = geomWidthMm;
            item.GeomLengthMm = lenMm;
            item.LengthM = lenMm / 1000.0;
            item.StartPoint = p0;
            item.EndPoint = pLast;
            item.CenterPoint = new Point3d(sumX / n, sumY / n, p0.Z);
            item.AngleRad = Math.Atan2(ml.VertexAt(1).Y - p0.Y, ml.VertexAt(1).X - p0.X);
            return item;
        }

        private static TakeoffItem TryExtractFlexDuct(
            Polyline pl, List<Point2d> pts, List<double> bulges, TakeoffConfig cfg, double scaleToMm)
        {
            if (pts == null || pts.Count < 10) return null;

            int arcCount = 0;
            int sharpTurns = 0;
            List<double> ribLengthsMm = new List<double>();
            List<Point2d> ribMidpoints = new List<Point2d>();
            Vector2d prevDir = new Vector2d(0, 0);
            bool hasPrevDir = false;

            int segCount = pl.Closed ? pts.Count : pts.Count - 1;
            for (int i = 0; i < segCount; i++)
            {
                Point2d a = pts[i];
                Point2d b = pts[(i + 1) % pts.Count];
                double bulge = bulges[i];
                Vector2d v = b - a;
                double dMm = v.Length * scaleToMm;

                if (dMm > 5.0)
                {
                    Vector2d dir = v.GetNormal();
                    if (hasPrevDir)
                    {
                        double dot = prevDir.DotProduct(dir);
                        if (dot < 0.25) sharpTurns++; // turn > ~75 deg (zigzag or corrugated flex)
                    }
                    prevDir = dir;
                    hasPrevDir = true;
                }

                if (Math.Abs(bulge) > 0.08)
                {
                    arcCount++;
                }
                else if (dMm >= 70.0 && dMm <= 650.0)
                {
                    ribLengthsMm.Add(dMm);
                    ribMidpoints.Add(new Point2d((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5));
                }
            }

            // Measure bounding box diagonal to detect corrugated/zigzag tortuosity
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < pts.Count; i++)
            {
                if (pts[i].X < minX) minX = pts[i].X;
                if (pts[i].Y < minY) minY = pts[i].Y;
                if (pts[i].X > maxX) maxX = pts[i].X;
                if (pts[i].Y > maxY) maxY = pts[i].Y;
            }
            double diagMm = Math.Sqrt(Math.Pow(maxX - minX, 2) + Math.Pow(maxY - minY, 2)) * scaleToMm;
            double totalPathMm = pl.Length * scaleToMm;
            if (diagMm < 50.0) return null;

            double tortuosity = totalPathMm / diagMm;
            bool isCorrugatedFlex = (arcCount >= 6 && tortuosity >= 2.0) ||
                                    (ribLengthsMm.Count >= 5 && tortuosity >= 2.2) ||
                                    (sharpTurns >= 6 && ribLengthsMm.Count >= 6 && tortuosity >= 1.80);
            if (!isCorrugatedFlex) return null;

            // Estimate flex duct diameter D from median rib/zigzag segment length
            double diaMm = 0.0;
            if (ribLengthsMm.Count >= 3)
            {
                List<double> sortedRibs = new List<double>(ribLengthsMm);
                sortedRibs.Sort();
                double medRib = sortedRibs[sortedRibs.Count / 2];
                // For sawtooth zigzag (no arcs, sharp turns), segment is diagonal across duct -> slightly > D (~1.05..1.15 D)
                diaMm = (arcCount < 4 && sharpTurns >= 6) ? (medRib * 0.90) : medRib;
            }
            else
            {
                double bw = (maxX - minX) * scaleToMm;
                double bh = (maxY - minY) * scaleToMm;
                diaMm = Math.Min(bw, bh);
            }

            // Compute TRUE centerline length along rib midpoints (handles straight, L-bend, and S-curve flex ducts!)
            double trueLenMm = 0.0;
            Point3d startPt = new Point3d(pts[0].X, pts[0].Y, pl.Elevation);
            Point3d endPt = new Point3d(pts[pts.Count - 1].X, pts[pts.Count - 1].Y, pl.Elevation);

            if (ribMidpoints.Count >= 2)
            {
                // Filter ribs whose length is close to diameter D (avoid counting short end caps twice)
                List<Point2d> centerPts = new List<Point2d>();
                for (int i = 0; i < ribLengthsMm.Count; i++)
                {
                    if (diaMm <= 0 || Math.Abs(ribLengthsMm[i] - diaMm) <= Math.Max(45.0, diaMm * 0.25))
                    {
                        Point2d mp = ribMidpoints[i];
                        if (centerPts.Count == 0 || mp.GetDistanceTo(centerPts[centerPts.Count - 1]) * scaleToMm >= 10.0)
                        {
                            centerPts.Add(mp);
                        }
                    }
                }
                if (centerPts.Count >= 2)
                {
                    // Guard against closed/looped flex drawings that trace out-and-back (2 ribs per step)
                    double rawMidLen = 0.0;
                    for (int i = 1; i < centerPts.Count; i++)
                    {
                        rawMidLen += centerPts[i - 1].GetDistanceTo(centerPts[i]) * scaleToMm;
                    }
                    // Add half-pitch at start and end (~0.35 * D total)
                    double avgStep = rawMidLen / (centerPts.Count - 1);
                    trueLenMm = rawMidLen + Math.Min(avgStep, 120.0);
                    startPt = new Point3d(centerPts[0].X, centerPts[0].Y, pl.Elevation);
                    endPt = new Point3d(centerPts[centerPts.Count - 1].X, centerPts[centerPts.Count - 1].Y, pl.Elevation);

                    // If polyline is closed (goes down one side and back up the other), halve the double-counted path
                    if (pl.Closed && centerPts[0].GetDistanceTo(centerPts[centerPts.Count - 1]) * scaleToMm < diaMm * 1.5 && rawMidLen > diagMm * 1.55)
                    {
                        trueLenMm = rawMidLen * 0.5;
                    }
                }
            }

            if (trueLenMm < 50.0)
            {
                // Clean geometric fallback when no horizontal straight ribs exist (pure sine-wave flex)
                trueLenMm = Math.Max(diagMm, totalPathMm / 6.0);
            }

            TakeoffItem item = CreateBaseItem(pl, "FLEX_PLINE", cfg);
            item.ShapeKind = EntityShapeKind.FlexDuct;
            item.IsRound = true;
            item.GeomWidthMm = diaMm;
            item.DiameterMm = SnapStandardFlexDiameter(diaMm);
            item.WidthMm = item.DiameterMm;
            item.GeomLengthMm = trueLenMm;
            item.LengthM = trueLenMm / 1000.0;
            item.AreaM2 = 0.0;
            item.StartPoint = startPt;
            item.EndPoint = endPt;
            item.CenterPoint = new Point3d((minX + maxX) * 0.5, (minY + maxY) * 0.5, pl.Elevation);
            return item;
        }

        private static double SnapStandardFlexDiameter(double rawMm)
        {
            double[] std = new double[] { 100, 125, 150, 200, 250, 300, 350, 400, 450, 500 };
            double best = Math.Round(rawMm, 0);
            double bestDiff = double.MaxValue;
            for (int i = 0; i < std.Length; i++)
            {
                double diff = Math.Abs(rawMm - std[i]);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = std[i];
                }
            }
            return bestDiff <= 25.0 ? best : Math.Round(rawMm, 0);
        }

        private static TakeoffItem ExtractPolyline(Polyline pl, TakeoffConfig cfg, double scaleToMm)
        {
            if (pl.NumberOfVertices < 2) return null;

            // Collect unique vertices (ignoring zero-length duplicate consecutive points)
            List<Point2d> pts = new List<Point2d>();
            List<double> bulges = new List<double>();
            bool hasBulge = false;

            for (int i = 0; i < pl.NumberOfVertices; i++)
            {
                Point2d p = pl.GetPoint2dAt(i);
                double b = pl.GetBulgeAt(i);
                if (pts.Count == 0 || p.GetDistanceTo(pts[pts.Count - 1]) > 1e-3)
                {
                    pts.Add(p);
                    bulges.Add(b);
                    if (Math.Abs(b) > 1e-3) hasBulge = true;
                }
            }

            // Check if effectively closed (either pl.Closed or last point == first point)
            bool isClosed = pl.Closed;
            if (!isClosed && pts.Count >= 4 && pts[0].GetDistanceTo(pts[pts.Count - 1]) <= 1.0 / scaleToMm)
            {
                pts.RemoveAt(pts.Count - 1);
                bulges.RemoveAt(bulges.Count - 1);
                isClosed = true;
            }

            // Check corrugated/ribbed Flex Duct ("Ống gió mềm") BEFORE treating as ordinary open polyline or polygon!
            TakeoffItem flexItem = TryExtractFlexDuct(pl, pts, bulges, cfg, scaleToMm);
            if (flexItem != null)
            {
                return flexItem;
            }

            // Open polyline -> single-line pipe / duct center / cable
            if (!isClosed || pts.Count < 3)
            {
                double lenMm = pl.Length * scaleToMm;
                if (lenMm < 5.0) return null;
                TakeoffItem openItem = CreateBaseItem(pl, "POLYLINE", cfg);
                openItem.ShapeKind = EntityShapeKind.PipeLine;
                openItem.GeomLengthMm = lenMm;
                openItem.LengthM = lenMm / 1000.0;
                openItem.StartPoint = pl.StartPoint;
                openItem.EndPoint = pl.EndPoint;
                try { openItem.CenterPoint = pl.GetPointAtDist(pl.Length * 0.5); }
                catch { openItem.CenterPoint = MidPoint(pl.StartPoint, pl.EndPoint); }
                return openItem;
            }

            double planAreaMm2 = Math.Abs(pl.Area) * scaleToMm * scaleToMm;
            double planPerimMm = pl.Length * scaleToMm;
            if (planAreaMm2 < 100.0) return null; // ignore tiny symbol/dot

            // Compute centroid
            double cx = 0, cy = 0;
            for (int i = 0; i < pts.Count; i++) { cx += pts[i].X; cy += pts[i].Y; }
            Point3d center = new Point3d(cx / pts.Count, cy / pts.Count, pl.Elevation);

            // Case A: 4 vertices without arcs -> Check Rectangle vs Trapezoid (Reducer)
            if (pts.Count == 4 && !hasBulge)
            {
                Vector2d v0 = pts[1] - pts[0];
                Vector2d v1 = pts[2] - pts[1];
                Vector2d v2 = pts[3] - pts[2];
                Vector2d v3 = pts[0] - pts[3];

                double d0 = v0.Length * scaleToMm;
                double d1 = v1.Length * scaleToMm;
                double d2 = v2.Length * scaleToMm;
                double d3 = v3.Length * scaleToMm;

                bool opp02Equal = Math.Abs(d0 - d2) <= Math.Max(5.0, 0.03 * Math.Max(d0, d2));
                bool opp13Equal = Math.Abs(d1 - d3) <= Math.Max(5.0, 0.03 * Math.Max(d1, d3));
                double dot01 = Math.Abs(v0.GetNormal().DotProduct(v1.GetNormal()));

                // A1. Rectangle (Straight duct/tray segment)
                if (opp02Equal && opp13Equal && dot01 < 0.08)
                {
                    TakeoffItem rectItem = CreateBaseItem(pl, "RECTANGLE", cfg);
                    rectItem.ShapeKind = EntityShapeKind.Straight;
                    rectItem.IsRectangle = true;
                    rectItem.RectEdge1Mm = (d0 + d2) * 0.5;
                    rectItem.RectEdge2Mm = (d1 + d3) * 0.5;
                    rectItem.RectAngle1Rad = Math.Atan2(v0.Y, v0.X);
                    rectItem.RectAngle2Rad = Math.Atan2(v1.Y, v1.X);
                    rectItem.GeomWidthMm = Math.Min(rectItem.RectEdge1Mm, rectItem.RectEdge2Mm);
                    rectItem.GeomLengthMm = Math.Max(rectItem.RectEdge1Mm, rectItem.RectEdge2Mm);
                    rectItem.LengthM = rectItem.GeomLengthMm / 1000.0;
                    rectItem.PlanAreaMm2 = planAreaMm2;
                    rectItem.PlanPerimeterMm = planPerimMm;
                    rectItem.OpenEndsCount = 2;
                    rectItem.CenterPoint = center;
                    rectItem.AngleRad = rectItem.RectEdge1Mm >= rectItem.RectEdge2Mm ? rectItem.RectAngle1Rad : rectItem.RectAngle2Rad;

                    // Start/End points along longer axis
                    if (rectItem.RectEdge1Mm >= rectItem.RectEdge2Mm)
                    {
                        rectItem.StartPoint = new Point3d((pts[0].X + pts[3].X) * 0.5, (pts[0].Y + pts[3].Y) * 0.5, pl.Elevation);
                        rectItem.EndPoint = new Point3d((pts[1].X + pts[2].X) * 0.5, (pts[1].Y + pts[2].Y) * 0.5, pl.Elevation);
                    }
                    else
                    {
                        rectItem.StartPoint = new Point3d((pts[0].X + pts[1].X) * 0.5, (pts[0].Y + pts[1].Y) * 0.5, pl.Elevation);
                        rectItem.EndPoint = new Point3d((pts[2].X + pts[3].X) * 0.5, (pts[2].Y + pts[3].Y) * 0.5, pl.Elevation);
                    }
                    return rectItem;
                }

                // A2. Trapezoid -> Distinguish Shoe Tap ("Gót giày" - right trapezoid / short tap) vs Reducer ("Côn thu")
                bool par02 = Math.Abs(v0.GetNormal().DotProduct(v2.GetNormal())) > 0.96;
                bool par13 = Math.Abs(v1.GetNormal().DotProduct(v3.GetNormal())) > 0.96;
                if (par02 || par13)
                {
                    double baseA, baseB, tapLenMm;
                    Point3d pStart, pEnd;
                    double dotSide1, dotSide2;

                    if (par02 && !opp02Equal)
                    {
                        baseA = d0;
                        baseB = d2;
                        Vector2d baseDir = v0.GetNormal();
                        dotSide1 = Math.Abs(baseDir.DotProduct(v1.GetNormal()));
                        dotSide2 = Math.Abs(baseDir.DotProduct(v3.GetNormal()));
                        Point2d m0 = new Point2d((pts[0].X + pts[1].X) * 0.5, (pts[0].Y + pts[1].Y) * 0.5);
                        Point2d m2 = new Point2d((pts[2].X + pts[3].X) * 0.5, (pts[2].Y + pts[3].Y) * 0.5);
                        pStart = new Point3d(m0.X, m0.Y, pl.Elevation);
                        pEnd = new Point3d(m2.X, m2.Y, pl.Elevation);
                        // Perpendicular distance between parallel bases
                        Vector2d normalDir = new Vector2d(-baseDir.Y, baseDir.X);
                        tapLenMm = Math.Abs((pts[2] - pts[0]).DotProduct(normalDir)) * scaleToMm;
                    }
                    else
                    {
                        baseA = d1;
                        baseB = d3;
                        Vector2d baseDir = v1.GetNormal();
                        dotSide1 = Math.Abs(baseDir.DotProduct(v0.GetNormal()));
                        dotSide2 = Math.Abs(baseDir.DotProduct(v2.GetNormal()));
                        Point2d m1 = new Point2d((pts[1].X + pts[2].X) * 0.5, (pts[1].Y + pts[2].Y) * 0.5);
                        Point2d m3 = new Point2d((pts[3].X + pts[0].X) * 0.5, (pts[3].Y + pts[0].Y) * 0.5);
                        pStart = new Point3d(m1.X, m1.Y, pl.Elevation);
                        pEnd = new Point3d(m3.X, m3.Y, pl.Elevation);
                        Vector2d normalDir = new Vector2d(-baseDir.Y, baseDir.X);
                        tapLenMm = Math.Abs((pts[3] - pts[1]).DotProduct(normalDir)) * scaleToMm;
                    }

                    double wLarge = Math.Max(baseA, baseB);
                    double wSmall = Math.Min(baseA, baseB);
                    // Right trapezoid: one side is ~90 deg to parallel bases (dot < 0.16) and other side is angled (dot >= 0.14)
                    bool isRightTrapezoid = (dotSide1 < 0.16 && dotSide2 >= 0.14) || (dotSide2 < 0.16 && dotSide1 >= 0.14);
                    // Distinguish Shoe Tap ("Gót giày") vs Eccentric Reducer ("Côn thu lệch"):
                    // - Shoe Tap is short (<= 220mm) with a STEEP ~45-deg flare: (wLarge - wSmall) / L >= 0.55
                    // - Eccentric Reducer is longer (> 220mm) or has a gentle taper slope (< 0.55) connecting 2 collinear ducts
                    double taperSlope = tapLenMm > 1.0 ? ((wLarge - wSmall) / tapLenMm) : 0.0;
                    bool isShoeTap = isRightTrapezoid && (tapLenMm <= 220.0) && (taperSlope >= 0.55);

                    TakeoffItem trapItem = CreateBaseItem(pl, "POLYGON", cfg);
                    trapItem.ShapeKind = isShoeTap ? EntityShapeKind.ShoeTap : EntityShapeKind.Reducer;
                    trapItem.PlanAreaMm2 = planAreaMm2;
                    trapItem.PlanPerimeterMm = planPerimMm;
                    trapItem.OpenEndsCount = 2;
                    trapItem.CenterPoint = center;
                    trapItem.StartPoint = pStart;
                    trapItem.EndPoint = pEnd;
                    trapItem.GeomLengthMm = tapLenMm;
                    trapItem.LengthM = tapLenMm / 1000.0;

                    if (isShoeTap)
                    {
                        // For Shoe Tap ("Gót giày"), primary width is neck/branch width (wSmall, e.g. 250), secondary is flared root (wLarge, e.g. 375)
                        trapItem.GeomWidthMm = wSmall;
                        trapItem.GeomWidth2Mm = wLarge;
                    }
                    else
                    {
                        trapItem.GeomWidthMm = wLarge;
                        trapItem.GeomWidth2Mm = wSmall;
                    }
                    return trapItem;
                }
            }

            // Case B: General Polygon / Curved fitting (Elbow, Tee, Cross, Shoe Tap, Custom)
            return ClassifyGeneralPolygon(pl, pts, bulges, hasBulge, planAreaMm2, planPerimMm, center, cfg, scaleToMm);
        }

        private static TakeoffItem ClassifyGeneralPolygon(
            Entity ent,
            List<Point2d> pts,
            List<double> bulges,
            bool hasBulge,
            double planAreaMm2,
            double planPerimMm,
            Point3d center,
            TakeoffConfig cfg,
            double scaleToMm)
        {
            TakeoffItem item = CreateBaseItem(ent, "POLYGON", cfg);
            item.PlanAreaMm2 = planAreaMm2;
            item.PlanPerimeterMm = planPerimMm;
            item.CenterPoint = center;
            item.StartPoint = center;
            item.EndPoint = center;

            int arcSegs = 0;
            List<double> straightLens = new List<double>();
            List<Vector2d> straightDirs = new List<Vector2d>();
            int concaveCorners = 0;

            // Compute signed area to know winding (CCW vs CW) for concave corner detection
            double signedArea = 0.0;
            for (int i = 0; i < pts.Count; i++)
            {
                Point2d a = pts[i];
                Point2d b = pts[(i + 1) % pts.Count];
                signedArea += (a.X * b.Y - b.X * a.Y);
            }
            double sign = signedArea >= 0 ? 1.0 : -1.0;

            for (int i = 0; i < pts.Count; i++)
            {
                Point2d pPrev = pts[(i - 1 + pts.Count) % pts.Count];
                Point2d pCurr = pts[i];
                Point2d pNext = pts[(i + 1) % pts.Count];

                if (Math.Abs(bulges[i]) > 1e-3)
                {
                    arcSegs++;
                }
                else
                {
                    Vector2d seg = pNext - pCurr;
                    double lMm = seg.Length * scaleToMm;
                    if (lMm >= 30.0)
                    {
                        straightLens.Add(lMm);
                        straightDirs.Add(seg.GetNormal());
                    }
                }

                // Check interior turn (concave corner)
                Vector2d vIn = (pCurr - pPrev);
                Vector2d vOut = (pNext - pCurr);
                if (vIn.Length > 1e-3 && vOut.Length > 1e-3)
                {
                    double cross = (vIn.X * vOut.Y - vIn.Y * vOut.X) * sign;
                    double dot = vIn.GetNormal().DotProduct(vOut.GetNormal());
                    if (cross < -0.15 * vIn.Length * vOut.Length && dot < 0.85)
                    {
                        concaveCorners++;
                    }
                }
            }

            // Heuristic classification of MEP polygon fittings
            // 1. Elbow with radius arcs (2 concentric arcs + 2 straight end mouths)
            if (hasBulge && arcSegs >= 1 && arcSegs <= 2 && straightLens.Count >= 2 && straightLens.Count <= 4)
            {
                item.ShapeKind = EntityShapeKind.Elbow;
                item.OpenEndsCount = 2;
                // Two straight mouths have nearly equal width
                straightLens.Sort();
                item.GeomWidthMm = FindMatchingPairLength(straightLens);
            }
            // 2. Square / Mitered elbow (L-shape 6 vertices, 1 concave corner)
            else if (pts.Count >= 5 && pts.Count <= 8 && concaveCorners == 1)
            {
                item.ShapeKind = EntityShapeKind.Elbow;
                item.OpenEndsCount = 2;
                straightLens.Sort();
                item.GeomWidthMm = FindMatchingPairLength(straightLens);
            }
            // 3. Tee / Cross / Branch (T-shape has 2 concave corners, Cross has 4, or >= 3 arcs/branches)
            else if (concaveCorners >= 2 || arcSegs >= 3)
            {
                item.ShapeKind = EntityShapeKind.TeeOrCross;
                item.OpenEndsCount = concaveCorners >= 4 ? 4 : 3;
                straightLens.Sort();
                item.GeomWidthMm = FindMatchingPairLength(straightLens);
            }
            else
            {
                item.ShapeKind = EntityShapeKind.CustomPolygon;
                item.OpenEndsCount = 2;
                if (straightLens.Count > 0)
                {
                    straightLens.Sort();
                    item.GeomWidthMm = straightLens[0];
                }
            }

            if (item.GeomWidthMm > 0)
            {
                item.GeomLengthMm = planAreaMm2 / item.GeomWidthMm;
                item.LengthM = item.GeomLengthMm / 1000.0;
            }
            return item;
        }

        private static double FindMatchingPairLength(List<double> sortedLens)
        {
            if (sortedLens == null || sortedLens.Count == 0) return 0.0;
            // Prefer a pair of edges that are close to each other in length (typical duct mouths)
            for (int i = 0; i < sortedLens.Count - 1; i++)
            {
                double a = sortedLens[i];
                double b = sortedLens[i + 1];
                if (a >= 50.0 && Math.Abs(b - a) <= Math.Max(10.0, 0.05 * b))
                {
                    return (a + b) * 0.5;
                }
            }
            return sortedLens[0];
        }

        private static TakeoffItem ExtractPolyline2d(Polyline2d pl2d, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            double lenMm = pl2d.Length * scaleToMm;
            if (lenMm < 5.0) return null;
            TakeoffItem item = CreateBaseItem(pl2d, "POLYLINE2D", cfg);
            item.ShapeKind = pl2d.Closed ? EntityShapeKind.CustomPolygon : EntityShapeKind.PipeLine;
            item.GeomLengthMm = lenMm;
            item.LengthM = lenMm / 1000.0;
            item.StartPoint = pl2d.StartPoint;
            item.EndPoint = pl2d.EndPoint;
            try
            {
                item.PlanAreaMm2 = Math.Abs(pl2d.Area) * scaleToMm * scaleToMm;
                item.PlanPerimeterMm = lenMm;
                Extents3d ext = pl2d.GeometricExtents;
                item.CenterPoint = MidPoint(ext.MinPoint, ext.MaxPoint);
            }
            catch
            {
                item.CenterPoint = MidPoint(pl2d.StartPoint, pl2d.EndPoint);
            }
            if (item.IsVerticalRiser) item.SourceEntityType = "PLINE2D (ĐỨNG)";
            return item;
        }

        private static TakeoffItem ExtractPolyline3d(Polyline3d pl3d, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            double lenMm = 0.0;
            try { lenMm = pl3d.Length * scaleToMm; } catch { }

            Point3d firstPt = Point3d.Origin;
            Point3d lastPt = Point3d.Origin;
            bool hasFirst = false;
            Point3d prevPt = Point3d.Origin;
            double manualLenMm = 0.0;
            double minZ = double.MaxValue;
            double maxZ = double.MinValue;

            foreach (ObjectId vId in pl3d)
            {
                PolylineVertex3d v = tr.GetObject(vId, OpenMode.ForRead) as PolylineVertex3d;
                if (v == null) continue;
                Point3d pt = v.Position;
                if (pt.Z < minZ) minZ = pt.Z;
                if (pt.Z > maxZ) maxZ = pt.Z;
                if (!hasFirst) { firstPt = pt; hasFirst = true; }
                else { manualLenMm += prevPt.DistanceTo(pt) * scaleToMm; }
                prevPt = pt;
                lastPt = pt;
            }

            if (lenMm < 5.0) lenMm = manualLenMm;
            if (!hasFirst || lenMm < 5.0) return null;

            TakeoffItem item = CreateBaseItem(pl3d, "PLINE3D", cfg);
            if (minZ < double.MaxValue && maxZ > double.MinValue)
            {
                item.MinZMm = minZ * scaleToMm;
                item.MaxZMm = maxZ * scaleToMm;
            }
            if (item.IsVerticalRiser) item.SourceEntityType = "PLINE3D (ĐỨNG)";
            item.ShapeKind = EntityShapeKind.PipeLine;
            item.GeomLengthMm = lenMm;
            item.LengthM = lenMm / 1000.0;
            item.StartPoint = firstPt;
            item.EndPoint = lastPt;
            item.CenterPoint = MidPoint(firstPt, lastPt);
            item.AngleRad = Math.Atan2(lastPt.Y - firstPt.Y, lastPt.X - firstPt.X);
            return item;
        }

        private static TakeoffItem ExtractSpline(Spline sp, TakeoffConfig cfg, double scaleToMm)
        {
            double lenMm = 0.0;
            try { lenMm = Math.Abs(sp.GetDistanceAtParameter(sp.EndParam)) * scaleToMm; } catch { }
            if (lenMm < 5.0) return null;

            TakeoffItem item = CreateBaseItem(sp, "SPLINE", cfg);
            if (item.IsVerticalRiser) item.SourceEntityType = "SPLINE (ĐỨNG)";
            item.ShapeKind = EntityShapeKind.PipeLine;
            item.GeomLengthMm = lenMm;
            item.LengthM = lenMm / 1000.0;
            try
            {
                item.StartPoint = sp.StartPoint;
                item.EndPoint = sp.EndPoint;
                item.CenterPoint = sp.GetPointAtDist(sp.GetDistanceAtParameter(sp.EndParam) * 0.5);
            }
            catch
            {
                item.CenterPoint = MidPoint(item.MinPoint, item.MaxPoint);
            }
            return item;
        }

        private static TakeoffItem ExtractSolid3d(Solid3d s3d, TakeoffConfig cfg, double scaleToMm)
        {
            TakeoffItem item = CreateBaseItem(s3d, "SOLID3D", cfg);
            if (!item.HasValidBounds) return null;

            double dx = (item.MaxPoint.X - item.MinPoint.X) * scaleToMm;
            double dy = (item.MaxPoint.Y - item.MinPoint.Y) * scaleToMm;
            double dz = (item.MaxPoint.Z - item.MinPoint.Z) * scaleToMm;
            double maxSpan = Math.Max(dx, Math.Max(dy, dz));
            if (maxSpan < 10.0) return null;

            double[] dims = new double[] { dx, dy, dz };
            Array.Sort(dims);
            double crossSection = dims[0];
            double lenMm = dims[2];
            if (dims[1] > crossSection * 2.5)
            {
                lenMm += (dims[1] - crossSection);
            }

            if (item.IsVerticalRiser) item.SourceEntityType = "SOLID3D (ĐỨNG)";
            item.ShapeKind = EntityShapeKind.PipeLine;
            item.GeomWidthMm = crossSection;
            item.GeomLengthMm = lenMm;
            item.LengthM = lenMm / 1000.0;
            item.CenterPoint = MidPoint(item.MinPoint, item.MaxPoint);
            item.StartPoint = item.MinPoint;
            item.EndPoint = item.MaxPoint;
            return item;
        }

        private static TakeoffItem ExtractBlockItem(BlockReference br, Transaction tr, TakeoffConfig cfg)
        {
            string bName = br.Name;
            try
            {
                if (br.IsDynamicBlock && !br.DynamicBlockTableRecord.IsNull)
                {
                    BlockTableRecord btr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (btr != null) bName = btr.Name;
                }
            }
            catch { }

            TakeoffItem item = CreateBaseItem(br, "BLOCK", cfg);
            item.ShapeKind = ClassifyHvacBlockKind(bName, cfg);
            item.SizeSpec = bName;
            item.Quantity = 1;
            item.CenterPoint = br.Position;
            item.StartPoint = br.Position;
            item.EndPoint = br.Position;
            item.Status = MatchStatus.MatchedExact;
            item.StatusNote = item.ShapeKind == EntityShapeKind.BlockItem
                ? "Block trên layer"
                : ("Nhận diện " + item.ShapeKindLabel + " từ tên Block");
            return item;
        }

        private static EntityShapeKind ClassifyHvacBlockKind(string blockName, TakeoffConfig cfg)
        {
            string up = (blockName ?? "").ToUpperInvariant();
            if (cfg.SystemType == MepSystemType.RefAndCondensate)
            {
                if (up.Contains("REFNET") || up.Contains("KHRQ") || up.Contains("KHRP") || up.Contains("HRQ") ||
                    up.Contains("CMY-Y") || up.Contains("CMY-R") || up.Contains("Y-BRANCH") || up.Contains("YBRANCH") ||
                    up.Contains("Y-JOINT") || up.Contains("YJOINT") || up.Contains("DIS-22") || up.Contains("DIS-180") ||
                    up.Contains("DIS-371") || up.Contains("DIS-540") || up.Contains("DIS-WA") || up.Contains("UTP-AX") ||
                    up.Contains("FQZHN") || up.Contains("CHIAGAS") || up.Contains("CHIA_GAS") || up.Contains("CHIA-GAS") ||
                    up.Contains("BRANCH") || up.Contains("HEADER") || Regex.IsMatch(up, @"(?:^|[-_\s])BCG(?:$|[-_\s\d])"))
                {
                    return EntityShapeKind.RefnetJoint;
                }
                if (up.Contains("OILTRAP") || up.Contains("OIL_TRAP") || up.Contains("BAYDAU") || up.Contains("BAY_DAU"))
                {
                    return EntityShapeKind.OilTrap;
                }
                if (up.Contains("PUMP") || up.Contains("BOM_NGUNG") || up.Contains("BOMNGUNG") || up.Contains("COND_PUMP"))
                {
                    return EntityShapeKind.CondensatePump;
                }
                if (up.Contains("FCU") || up.Contains("AHU") || up.Contains("VRV") || up.Contains("VRF") ||
                    up.Contains("ODU") || up.Contains("IDU") || up.Contains("RXYQ") || up.Contains("FXSQ") ||
                    up.Contains("FXDQ") || up.Contains("FXMQ") || up.Contains("CASSETTE") || up.Contains("INDOOR"))
                {
                    return EntityShapeKind.HvacEquipment;
                }
                return EntityShapeKind.BlockItem;
            }
            if (cfg.SystemType != MepSystemType.HvacDuct && cfg.SystemType != MepSystemType.FireProtection)
            {
                return EntityShapeKind.BlockItem;
            }
            if (up.Contains("VCD") || up.Contains("MFD") || up.Contains("MSFD") || up.Contains("OBD") ||
                up.Contains("NRD") || up.Contains("RND") || up.Contains("DAMPER") || up.Contains("HTS-VG") ||
                Regex.IsMatch(up, @"(?:^|[-_\s])(FD|MD)(?:$|[-_\s\d])"))
            {
                return EntityShapeKind.AirDamper;
            }
            if (up.Contains("LOUV") || up.Contains("EAL") || up.Contains("FAL") || up.Contains("OAL"))
            {
                if (up.Contains("FAL") || up.Contains("OAL") || up.Contains("FRESH") || up.Contains("TUOI") || up.Contains("SUPPLY"))
                {
                    return EntityShapeKind.FreshAirLouver;
                }
                return EntityShapeKind.ExhaustLouver;
            }
            if (up.Contains("CHAN RE") || up.Contains("CHANRE") || up.Contains("CHAN_RE") || up.Contains("GOT GIAY") || up.Contains("GOTGIAY"))
            {
                return EntityShapeKind.ShoeTap;
            }
            if (up.Contains("CON CHUYEN") || up.Contains("CONCHUYEN") || up.Contains("CON THU") || up.Contains("CONTHU"))
            {
                return EntityShapeKind.Reducer;
            }
            if (up.Contains("SAG") || up.Contains("RAG") || up.Contains("SAD") || up.Contains("RAD") ||
                up.Contains("SLD") || up.Contains("RLD") || up.Contains("EAG") || up.Contains("FAG") ||
                up.Contains("GRILLE") || up.Contains("DIFFUSER") || up.Contains("HTS-MG") ||
                up.Contains("$GV") || up.Contains("MIENGGIO"))
            {
                return EntityShapeKind.AirTerminal;
            }
            if (up.Contains("SILENCER") || up.Contains("ATTENUATOR") || up.Contains("TIEUAM"))
            {
                return EntityShapeKind.Silencer;
            }
            if (up.Contains("CANVAS") || up.Contains("FLEX_CONN") || up.Contains("KHOPNOIMEM") || up.Contains("KNM"))
            {
                return EntityShapeKind.FlexConnector;
            }
            if (up.Contains("FCU") || up.Contains("AHU") || up.Contains("PAU") || up.Contains("FAU") ||
                up.Contains("INDOOR") || up.Contains("FXSQ") || up.Contains("FXDQ") || up.Contains("FXMQ") ||
                up.Contains("FAN") || up.Contains("QUAT"))
            {
                return EntityShapeKind.HvacEquipment;
            }
            return EntityShapeKind.BlockItem;
        }

        private static TakeoffItem TryReadHtriBlockXData(BlockReference br, Transaction tr, TakeoffConfig cfg)
        {
            ResultBuffer rb = br.GetXDataForApplication(HtriXDataAppName);
            if (rb == null) return null;
            try
            {
                TypedValue[] vals = rb.AsArray();
                // Format: [0]=AppName, [1]=System, [2]=Material, [3]=ShapeKindInt, [4]=SizeSpec, [5]=W, [6]=H, [7]=LengthM, [8]=AreaM2, [9]=Thickness
                if (vals.Length < 10) return null;
                TakeoffItem item = CreateBaseItem(br, "HTRI_BLOCK", cfg);
                item.SystemLabel = vals[1].Value.ToString();
                item.MaterialName = vals[2].Value.ToString();
                int kindInt = 0;
                int.TryParse(vals[3].Value.ToString(), out kindInt);
                item.ShapeKind = (EntityShapeKind)kindInt;
                item.SizeSpec = vals[4].Value.ToString();
                item.WidthMm = Convert.ToDouble(vals[5].Value, CultureInfo.InvariantCulture);
                item.HeightMm = Convert.ToDouble(vals[6].Value, CultureInfo.InvariantCulture);
                item.LengthM = Convert.ToDouble(vals[7].Value, CultureInfo.InvariantCulture);
                item.AreaM2 = Convert.ToDouble(vals[8].Value, CultureInfo.InvariantCulture);
                item.SheetThicknessMm = Convert.ToDouble(vals[9].Value, CultureInfo.InvariantCulture);
                item.CenterPoint = br.Position;
                item.Status = MatchStatus.FromHtriBlock;
                item.StatusNote = "Đọc trực tiếp từ Block chuẩn Hưng Trí";
                return item;
            }
            catch
            {
                return null;
            }
            finally
            {
                rb.Dispose();
            }
        }

        private static TakeoffItem TryExtractHtoolsBlockItem(
            BlockReference br, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            if (br == null) return null;

            string bName = br.Name ?? "";
            try
            {
                if (br.IsDynamicBlock && !br.DynamicBlockTableRecord.IsNull)
                {
                    BlockTableRecord effBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (effBtr != null && !string.IsNullOrEmpty(effBtr.Name))
                    {
                        bName = effBtr.Name;
                    }
                }
            }
            catch { }

            if (string.IsNullOrWhiteSpace(bName)) return null;

            // Strict Htools mode rule: ONLY scan blocks with HTS prefix (HTS- / HTS_), never NTT_* or non-HTS architectural blocks!
            string upCheck = bName.Trim().ToUpperInvariant();
            if (!upCheck.StartsWith("HTS-") && !upCheck.StartsWith("HTS_"))
            {
                return null;
            }
            try
            {
                ResultBuffer rbNtt1 = br.GetXDataForApplication("NTT_CONDUIT_DATA");
                if (rbNtt1 != null) { rbNtt1.Dispose(); return null; }
                ResultBuffer rbNtt2 = br.GetXDataForApplication("NTT_TMC_DATA");
                if (rbNtt2 != null) { rbNtt2.Dispose(); return null; }
            }
            catch { }

            // Strict per-system matching for HTS-* blocks
            if (!DoesHtsBlockMatchSystem(upCheck, br.Layer, cfg.SystemType))
            {
                return null;
            }

            // 1. If it's a standard Cable Tray dynamic block (HTS_Ladder / HTS_Cable_Tray / HTS_Elbow / HTS_GIADO), use full TMC extractor
            if (NttLibraryCatalog.IsNttCableTrayBlockName(bName))
            {
                TakeoffItem tmcItem = ExtractNttCableTrayBlock(br, bName, tr, cfg, scaleToMm);
                if (tmcItem != null)
                {
                    tmcItem.SourceEntityType = "HTOOLS_BLOCK";
                    ApplyHtoolsElevationAndVerticalData(br, tr, bName, tmcItem);
                    return tmcItem;
                }
            }

            string up = upCheck;
            TakeoffItem item = CreateBaseItem(br, "HTOOLS_BLOCK", cfg);
            item.CenterPoint = br.Position;
            item.StartPoint = br.Position;
            item.EndPoint = br.Position;
            item.AngleRad = br.Rotation;
            item.Quantity = 1;

            // 2. Read Elevation (EL/BOP) & Vertical Height H from XData, Attributes, Dynamic Props, or 3D Z
            bool hasVertDrop = ApplyHtoolsElevationAndVerticalData(br, tr, bName, item);

            // 3. Parse dimensions (W, H, D, L, Thickness) from Block Name + Attributes + Dynamic Props
            double widthMm = 0.0, heightMm = 0.0, diaMm = 0.0, lengthMm = 0.0, thickMm = 0.0;

            // Match W500-H100-L2500 / 500x300 L2000 / W500xH300x1.5mm
            Match mWH = Regex.Match(bName, @"W(\d{2,4})[-_xX×]H(\d{2,4})", RegexOptions.IgnoreCase);
            if (mWH.Success)
            {
                widthMm = ParseInvDouble(mWH.Groups[1].Value);
                heightMm = ParseInvDouble(mWH.Groups[2].Value);
            }
            else
            {
                Match mRect = Regex.Match(bName, @"(?:^|[^A-Za-z0-9])(\d{2,4})\s*[xX×]\s*(\d{2,4})(?=$|[^0-9])");
                if (mRect.Success)
                {
                    widthMm = ParseInvDouble(mRect.Groups[1].Value);
                    heightMm = ParseInvDouble(mRect.Groups[2].Value);
                }
            }

            Match mLen = Regex.Match(bName, @"(?:^|[-_\s])L(\d{2,5}(?:\.\d+)?)(?=$|[^0-9])", RegexOptions.IgnoreCase);
            if (mLen.Success) lengthMm = ParseInvDouble(mLen.Groups[1].Value);

            Match mDia = Regex.Match(bName, @"(?:^|[^A-Za-z])(DN\d{2,4}|[DØΦ]\d{2,4}(?:\.\d+)?)(?=$|[^0-9A-Za-z]|_)", RegexOptions.IgnoreCase);
            if (mDia.Success)
            {
                string ds = mDia.Groups[1].Value.ToUpperInvariant().Replace("DN", "").Replace("D", "").Replace("Ø", "").Replace("Φ", "");
                diaMm = ParseInvDouble(ds);
            }

            // Also read Attributes (WXH / SIZE / LENGTH / THICKNESS)
            string attrSize = ReadBlockAttributeValue(br, tr, new string[] { "CABLETRAY", "LADDER", "WXH", "SIZE", "DIMENSION", "SPEC" });
            if (widthMm <= 0 && !string.IsNullOrWhiteSpace(attrSize))
            {
                Match am = Regex.Match(attrSize, @"W?(\d{2,4})\s*[xX×]\s*H?(\d{2,4})", RegexOptions.IgnoreCase);
                if (am.Success)
                {
                    widthMm = ParseInvDouble(am.Groups[1].Value);
                    heightMm = ParseInvDouble(am.Groups[2].Value);
                }
            }
            if (lengthMm <= 0)
            {
                double dLen = ReadDynamicNumericProperty(br, new string[] { "Distance1", "Length", "Distance", "ChieuDai", "D1", "LengthMm" });
                if (dLen > 5.0) lengthMm = dLen * scaleToMm;
            }
            if (lengthMm <= 0)
            {
                string lenAttr = ReadBlockAttributeValue(br, tr, new string[] { "LENGTH", "L", "CHIEUDAI" });
                double parsedAttr = ParseInvDouble(lenAttr);
                if (parsedAttr > 5.0) lengthMm = parsedAttr;
            }
            if (widthMm <= 0)
            {
                double dW = ReadDynamicNumericProperty(br, new string[] { "Width", "ChieuRong", "W", "Distance2", "WidthMm" });
                if (dW > 10.0) widthMm = dW * scaleToMm;
            }
            string thickAttr = ReadBlockAttributeValue(br, tr, new string[] { "THICKNESS", "DAY", "DO_DAY", "T" });
            if (!string.IsNullOrWhiteSpace(thickAttr)) thickMm = ParseInvDouble(thickAttr);

            // 4. Classify Htools Block Kind & Material
            bool isTmcSys = (cfg.SystemType == MepSystemType.CableTray || cfg.SystemType == MepSystemType.Electrical);
            bool isTeeName = Regex.IsMatch(up, @"(?:^|[-_\s])(TE|TEE|CROSS|CHAC)(?:$|[-_\s\d])");
            bool isElbowName = Regex.IsMatch(up, @"(?:^|[-_\s])(CO|CO90|CO45|ELB|ELBOW|CUT)(?:$|[-_\s\d])");
            bool isReducerName = Regex.IsMatch(up, @"(?:^|[-_\s])(CON|RED|REDUCER|GIAM)(?:$|[-_\s\d])");
            bool isSupportName = up.Contains("GIADO") || up.Contains("SUPPORT") || up.Contains("TREO");
            bool isFittingName = isTeeName || isElbowName || isReducerName || isSupportName ||
                                 up.Contains("KEP") || up.Contains("DAUNOI") || up.Contains("MANGSONG") || up.Contains("BOX");
            bool isZOffsetName = Regex.IsMatch(up, @"(?:^|[-_])Z[-_]W\d") || up.Contains("DAZ") || up.Contains("ZOFFSET") || up.Contains("Z45") || up.Contains("Z90");
            bool isVerticalRiserName = isZOffsetName || up.Contains("CO-LEN") || up.Contains("CO_LEN") ||
                                       up.Contains("CO-XUONG") || up.Contains("CO_XUONG") ||
                                       up.Contains("LEN") || up.Contains("XUONG") || up.Contains("RISER") ||
                                       up.Contains("ELBOW_UP") || up.Contains("ELBOW UP") || up.Contains("ELBOW_DOWN") || up.Contains("ELBOW DOWN");

            string layUp = (br.Layer ?? "").ToUpperInvariant();
            bool isLadder = up.Contains("THANGCAP") || up.Contains("LADDER") || layUp.Contains("THANGCAP") || layUp.Contains("LADDER");
            bool isTrunking = !isLadder && (up.Contains("TRUNK") || layUp.Contains("TRUNK"));
            bool isTray = !isLadder && !isTrunking && (up.Contains("KHAYCAP") || up.Contains("TRAY") || up.Contains("MANGCAP") || layUp.Contains("KHAYCAP") || layUp.Contains("TRAY") || layUp.Contains("MANGCAP"));

            bool shouldMeasureLength = !isFittingName || isVerticalRiserName || hasVertDrop || item.IsVerticalRiser;

            // In Htools mode, do NOT fall back to NTT catalog for generic blocks
            NttBlockEntry catEntry = null;

            if (isTmcSys && (isLadder || isTray || isTrunking))
            {
                string trayFam = isLadder ? "Thang cáp (Htools)" : (isTrunking ? "Máng cáp Trunking (Htools)" : "Khay cáp (Htools)");
                string fitFam = isLadder ? "Phụ kiện thang cáp (Htools)" : (isTrunking ? "Phụ kiện máng cáp Trunking (Htools)" : "Phụ kiện khay cáp (Htools)");
                if (heightMm <= 0) heightMm = cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 100.0;
                string wxh = widthMm > 0
                    ? (thickMm > 0.05
                        ? string.Format(CultureInfo.InvariantCulture, "{0:0}Wx{1:0}Hx{2:0.##}mm", widthMm, heightMm, thickMm)
                        : string.Format(CultureInfo.InvariantCulture, "{0:0}Wx{1:0}H", widthMm, heightMm))
                    : bName;

                item.WidthMm = widthMm;
                item.HeightMm = heightMm;
                item.GeomWidthMm = widthMm;
                item.SheetThicknessMm = thickMm;

                if (isVerticalRiserName || hasVertDrop || item.IsVerticalRiser)
                {
                    item.MaterialName = trayFam;
                    item.ShapeKind = EntityShapeKind.Straight;
                    item.SizeSpec = wxh;
                    if (isZOffsetName)
                    {
                        item.SourceEntityType = "HTOOLS_BLOCK (ĐÁ Z)";
                        item.MatchedText = up.Contains("90") ? "TMC_ZOFFSET_90" : "TMC_ZOFFSET_45";
                        double dzMm = Math.Max(item.VerticalRiseMm, item.VerticalHeightM * 1000.0);
                        if (lengthMm > 5.0 && dzMm > 5.0)
                        {
                            lengthMm = Math.Sqrt(lengthMm * lengthMm + dzMm * dzMm);
                        }
                    }
                    else
                    {
                        item.SourceEntityType = "HTOOLS_BLOCK (ĐỨNG)";
                        item.MatchedText = up.Contains("45") ? "TMC_ZOFFSET_45" : "TMC_RISER_90";
                        // Pure vertical riser (CO-LEN / CO-XUONG): length equals vertical height H
                        double dzMm = Math.Max(item.VerticalRiseMm, item.VerticalHeightM * 1000.0);
                        if (dzMm > 5.0) lengthMm = dzMm;
                    }
                }
                else if (isFittingName)
                {
                    item.MaterialName = fitFam;
                    if (isSupportName) { item.ShapeKind = EntityShapeKind.CableTraySupport; item.SizeSpec = "Giá đỡ " + wxh; }
                    else if (isTeeName)
                    {
                        item.ShapeKind = EntityShapeKind.TeeOrCross;
                        if (up.Contains("CROSS"))
                        {
                            item.SizeSpec = "Ngã tư " + wxh;
                        }
                        else
                        {
                            string w3 = widthMm > 0
                                ? (thickMm > 0.05
                                    ? string.Format(CultureInfo.InvariantCulture, "{0:0}/{0:0}/{0:0}Wx{1:0}Hx{2:0.##}mm", widthMm, heightMm, thickMm)
                                    : string.Format(CultureInfo.InvariantCulture, "{0:0}/{0:0}/{0:0}Wx{1:0}H", widthMm, heightMm))
                                : wxh;
                            item.SizeSpec = "Tê " + w3;
                        }
                    }
                    else if (isReducerName) { item.ShapeKind = EntityShapeKind.Reducer; item.SizeSpec = "Giảm " + wxh; }
                    else { item.ShapeKind = EntityShapeKind.Elbow; item.SizeSpec = (up.Contains("45") ? "Co 45° " : "Co 90° ") + wxh; }
                }
                else
                {
                    item.MaterialName = trayFam;
                    item.ShapeKind = EntityShapeKind.Straight;
                    item.SizeSpec = wxh;
                }
            }
            else if (catEntry != null)
            {
                item.ShapeKind = catEntry.ShapeKind;
                if (!string.IsNullOrWhiteSpace(catEntry.SubSystem)) item.MaterialName = catEntry.SubSystem;
                item.SizeSpec = string.IsNullOrWhiteSpace(catEntry.DisplayName) ? bName : catEntry.DisplayName;
                shouldMeasureLength = catEntry.IsLengthBased || catEntry.ShapeKind == EntityShapeKind.ConduitPipe ||
                                      catEntry.ShapeKind == EntityShapeKind.Straight || hasVertDrop || item.IsVerticalRiser;
            }
            else
            {
                item.ShapeKind = ClassifyHvacBlockKind(bName, cfg);
                if (item.ShapeKind == EntityShapeKind.BlockItem && !isFittingName)
                {
                    item.ShapeKind = isTmcSys ? EntityShapeKind.ConduitPipe : EntityShapeKind.Straight;
                }
                item.WidthMm = widthMm;
                item.HeightMm = heightMm;
                item.GeomWidthMm = widthMm;
                item.DiameterMm = diaMm;
                item.IsRound = diaMm > 0 && widthMm <= 0;
                item.SizeSpec = widthMm > 0 && heightMm > 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0}x{1:0}", widthMm, heightMm)
                    : (diaMm > 0 ? string.Format(CultureInfo.InvariantCulture, "D{0:0}", diaMm) : bName);
            }

            // 5. Measure actual length from Block geometry when length-based (Htools requirement #1: đo độ dài block!)
            if (shouldMeasureLength)
            {
                if (lengthMm < 5.0)
                {
                    double refW = widthMm > 0 ? widthMm : diaMm;
                    lengthMm = MeasureBlockGeometryLengthMm(br, tr, refW, scaleToMm);
                }
                double minVertMm = Math.Max(item.VerticalRiseMm, item.VerticalHeightM * 1000.0);
                if (minVertMm > 5.0 && lengthMm < minVertMm)
                {
                    lengthMm = minVertMm;
                }
                if (lengthMm > 5.0)
                {
                    item.GeomLengthMm = lengthMm;
                    item.LengthM = lengthMm / 1000.0;
                    if (item.ShapeKind == EntityShapeKind.BlockItem)
                    {
                        item.ShapeKind = isTmcSys ? EntityShapeKind.ConduitPipe : EntityShapeKind.Straight;
                    }
                }
            }

            // Recalculate duct sheet metal area if HVAC
            if (cfg.SystemType == MepSystemType.HvacDuct && item.LengthM > 0 && (item.WidthMm > 0 || item.DiameterMm > 0))
            {
                TextSizeParser.RecalculateItemMetrics(item, cfg);
            }

            item.Status = MatchStatus.FromHtriBlock;
            item.StatusNote = item.LengthM > 0.001
                ? string.Format("Htools Block ({0}) | L={1:0.00}m", bName, item.LengthM)
                : string.Format("Htools Block ({0})", bName);
            return item;
        }

        private static bool DoesHtsBlockMatchSystem(string upBlockName, string layerName, MepSystemType targetSys)
        {
            if (targetSys == MepSystemType.Custom) return true;
            string up = (upBlockName ?? "").ToUpperInvariant();

            bool isTmcBlock = up.Contains("TRUNKING") || up.Contains("MANGCAP") || up.Contains("KHAYCAP") ||
                              up.Contains("THANGCAP") || up.Contains("LADDER") || up.Contains("CABLE_TRAY") ||
                              up.Contains("GIADO");
            bool isElecBlock = isTmcBlock || up.Contains("DIEN") || up.Contains("ELEC") || up.Contains("DEN") ||
                               up.Contains("LIGHT") || up.Contains("OCAM") || up.Contains("SOCKET") ||
                               up.Contains("CONGTAC") || up.Contains("ELV") || up.Contains("CAMERA") ||
                               up.Contains("TU_") || up.Contains("PANEL") || up.Contains("CONDUIT") ||
                               up.Contains("EMT") || up.Contains("IMC") || up.Contains("FMC");
            bool isHvacBlock = up.Contains("-OG-") || up.Contains("_OG_") || up.Contains("ONGGIO") ||
                               up.Contains("-MG-") || up.Contains("-VG-") || up.Contains("MIENGGIO") ||
                               up.Contains("VANGIO") || up.Contains("VCD") || up.Contains("MFD") ||
                               up.Contains("FCU") || up.Contains("AHU") || up.Contains("QUAT") ||
                               up.Contains("KNM") || up.Contains("TIEUAM") || up.Contains("LOUVER");
            bool isGasBlock = up.Contains("GAS") || up.Contains("ONGDONG") || up.Contains("REFNET") ||
                              up.Contains("KHRQ") || up.Contains("NGUNG") || up.Contains("VRV");
            bool isChillerBlock = up.Contains("CHILLER") || up.Contains("CHW");
            bool isPcccBlock = up.Contains("PCCC") || up.Contains("SPRINKLER") || up.Contains("FIRE") ||
                               up.Contains("HUTKHOI") || up.Contains("TANGAP") || up.Contains("BAOCHAY");
            bool isCtnBlock = up.Contains("CTN") || up.Contains("UPVC") || up.Contains("PPR") ||
                              up.Contains("HDPE") || up.Contains("CAPNUOC") || up.Contains("THOATNUOC");

            switch (targetSys)
            {
                case MepSystemType.CableTray:
                    return isTmcBlock || (!isHvacBlock && !isGasBlock && !isChillerBlock && !isPcccBlock && !isCtnBlock);
                case MepSystemType.Electrical:
                    return isElecBlock || (!isHvacBlock && !isGasBlock && !isChillerBlock && !isPcccBlock && !isCtnBlock);
                case MepSystemType.HvacDuct:
                    return isHvacBlock || (!isElecBlock && !isGasBlock && !isChillerBlock && !isPcccBlock && !isCtnBlock);
                case MepSystemType.RefAndCondensate:
                    return isGasBlock || (!isElecBlock && !isHvacBlock && !isChillerBlock && !isPcccBlock && !isCtnBlock);
                case MepSystemType.ChillerPipe:
                    return isChillerBlock || (!isElecBlock && !isHvacBlock && !isGasBlock && !isPcccBlock && !isCtnBlock);
                case MepSystemType.FireProtection:
                    return isPcccBlock || (!isElecBlock && !isGasBlock && !isChillerBlock && !isCtnBlock);
                case MepSystemType.Plumbing:
                    return isCtnBlock || (!isElecBlock && !isHvacBlock && !isGasBlock && !isChillerBlock && !isPcccBlock);
                default:
                    return true;
            }
        }

        private static bool ApplyHtoolsElevationAndVerticalData(BlockReference br, Transaction tr, string bName, TakeoffItem item)
        {
            if (br == null || item == null) return false;

            // 0. Parse Htools block-name elevation suffix: e.g. "...-Z-3500-1500" (Z1=3500mm, Z2=1500mm) or "...-Z-3500"
            if (!string.IsNullOrWhiteSpace(bName))
            {
                Match mZPair = Regex.Match(bName, @"[-_\s]Z[-_\s]([+-]?\d+(?:\.\d+)?)[-_\s]([+-]?\d+(?:\.\d+)?)(?=$|[^0-9])", RegexOptions.IgnoreCase);
                if (mZPair.Success)
                {
                    double z1 = ParseInvDouble(mZPair.Groups[1].Value);
                    double z2 = ParseInvDouble(mZPair.Groups[2].Value);
                    bool inMm = Math.Max(Math.Abs(z1), Math.Abs(z2)) > 30.0;
                    double z1Mm = inMm ? z1 : (z1 * 1000.0);
                    double z2Mm = inMm ? z2 : (z2 * 1000.0);
                    item.MinZMm = Math.Min(z1Mm, z2Mm);
                    item.MaxZMm = Math.Max(z1Mm, z2Mm);
                    item.VerticalHeightM = Math.Abs(z2Mm - z1Mm) / 1000.0;
                    return item.VerticalHeightM > 0.001;
                }
                Match mZSingle = Regex.Match(bName, @"[-_\s]Z[-_\s]([+-]?\d+(?:\.\d+)?)(?=$|[^0-9])", RegexOptions.IgnoreCase);
                if (mZSingle.Success)
                {
                    double zv = ParseInvDouble(mZSingle.Groups[1].Value);
                    double zMm = Math.Abs(zv) > 30.0 ? zv : (zv * 1000.0);
                    item.MinZMm = zMm;
                    item.MaxZMm = zMm;
                }
            }

            // 1. Check any Z1/Z2 or CDT elevation XData
            if (TryApplyNttVerticalZData(br, tr, item)) return true;

            // 2. Check Block Attributes / Dynamic Properties for EL / BOP / CAODO / H
            if (item.VerticalHeightM <= 0.001)
            {
                double hVal = ReadDynamicNumericProperty(br, new string[] { "H", "Height", "ChieuCao", "CaoDo", "DistanceZ", "Rise", "Drop", "Z" });
                if (hVal <= 0.0)
                {
                    string hStr = ReadBlockAttributeValue(br, tr, new string[] { "H", "HEIGHT", "CHIEUCAO", "CHIEU_CAO", "DROP", "RISE", "DZ" });
                    double parsedH = ParseInvDouble(hStr);
                    if (parsedH > 0.0) hVal = parsedH;
                }
                if (hVal > 0.0)
                {
                    item.VerticalHeightM = hVal > 25.0 ? (hVal / 1000.0) : hVal;
                    return true;
                }
            }

            if (Math.Abs(item.MinZMm) < 1.0 && Math.Abs(item.MaxZMm) < 1.0)
            {
                string elStr = ReadBlockAttributeValue(br, tr, new string[] { "BOP", "EL", "ELEV", "ELEVATION", "CAODO", "CAO_DO", "Z" });
                if (!string.IsNullOrWhiteSpace(elStr))
                {
                    Match mz = Regex.Match(elStr, @"([+-]?\d+(?:[.,]\d+)?)\s*(mm|m)?", RegexOptions.IgnoreCase);
                    if (mz.Success)
                    {
                        double zv = ParseInvDouble(mz.Groups[1].Value);
                        string zu = (mz.Groups[2].Value ?? "").ToLowerInvariant();
                        double zMm = (zu == "m") ? (zv * 1000.0) : ((zu == "mm") ? zv : (Math.Abs(zv) > 30.0 ? zv : zv * 1000.0));
                        item.MinZMm = zMm;
                        item.MaxZMm = zMm;
                    }
                }
            }
            return item.IsVerticalRiser;
        }

        private static TakeoffItem TryExtractNttBlockItem(BlockReference br, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            if (br == null) return null;

            string bName = br.Name ?? "";
            try
            {
                if (br.IsDynamicBlock && !br.DynamicBlockTableRecord.IsNull)
                {
                    BlockTableRecord effBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (effBtr != null && !string.IsNullOrEmpty(effBtr.Name))
                    {
                        bName = effBtr.Name;
                    }
                }
            }
            catch { }

            if (string.IsNullOrWhiteSpace(bName)) return null;

            // 0. Check NTT_TMC_DATA XData first (handles ALL NTT Cable Tray/Ladder/Trunking segments, Risers, VTEE, ZOFFSET, Fittings with exact W/H/L/Z/H!)
            TakeoffItem fromTmcXData = TryExtractNttTmcXDataBlock(br, bName, tr, cfg, scaleToMm);
            if (fromTmcXData != null) return fromTmcXData;

            // 1. Check NTT Cable Tray / Ladder / Elbow / Support dynamic blocks (legacy CableTrayService without XData)
            if (NttLibraryCatalog.IsNttCableTrayBlockName(bName))
            {
                return ExtractNttCableTrayBlock(br, bName, tr, cfg, scaleToMm);
            }

            // 2. Lookup in NTT DHKK & Electrical Library Catalog
            NttBlockEntry entry = NttLibraryCatalog.LookupBlock(bName);
            if (entry == null) return null;

            // Strict system isolation: never mix Electrical NTT blocks into HVAC/Gas/Chiller or DHKK blocks into Electrical/TMC
            if (cfg.SystemType != MepSystemType.Custom)
            {
                bool isNttElec = string.Equals(entry.SystemFolder, "Điện", StringComparison.OrdinalIgnoreCase);
                bool isNttDhkk = string.Equals(entry.SystemFolder, "DHKK", StringComparison.OrdinalIgnoreCase);
                bool isTargetElec = (cfg.SystemType == MepSystemType.Electrical || cfg.SystemType == MepSystemType.CableTray);
                bool isTargetHvac = (cfg.SystemType == MepSystemType.HvacDuct || cfg.SystemType == MepSystemType.RefAndCondensate || cfg.SystemType == MepSystemType.ChillerPipe);
                if ((isTargetHvac && isNttElec) || (isTargetElec && isNttDhkk))
                {
                    return null;
                }
            }

            TakeoffItem item = CreateBaseItem(br, "NTT_BLOCK", cfg);
            item.ShapeKind = entry.ShapeKind;
            item.Quantity = 1;
            item.CenterPoint = br.Position;
            item.StartPoint = br.Position;
            item.EndPoint = br.Position;
            item.AngleRad = br.Rotation;

            // Group cleanly by SubSystem in summary & Excel export
            if (!string.IsNullOrWhiteSpace(entry.SubSystem))
            {
                item.MaterialName = entry.SubSystem;
            }
            else if (!string.IsNullOrWhiteSpace(entry.Category))
            {
                item.MaterialName = entry.Category;
            }

            // Read optional size/model attributes from BlockReference
            string attrSize = ReadBlockAttributeValue(br, tr, new string[] { "WXH", "SIZE", "DIMENSION", "DN", "D", "MODEL", "SPEC", "CABLETRAY", "LADDER" });
            string displayName = string.IsNullOrWhiteSpace(entry.DisplayName) ? bName : entry.DisplayName;
            if (!string.IsNullOrWhiteSpace(attrSize) &&
                displayName.IndexOf(attrSize, StringComparison.OrdinalIgnoreCase) < 0)
            {
                item.SizeSpec = displayName + " (" + attrSize + ")";
            }
            else
            {
                item.SizeSpec = displayName;
            }

            // Extract W/H/D metrics if available
            string sizeProbe = !string.IsNullOrWhiteSpace(attrSize) ? attrSize : entry.ExtractedSize;
            if (!string.IsNullOrWhiteSpace(sizeProbe))
            {
                ParsedSizeInfo psi = TextSizeParser.Parse(sizeProbe);
                if (psi != null && psi.IsValid)
                {
                    item.WidthMm = psi.WidthMm;
                    item.HeightMm = psi.HeightMm;
                    item.DiameterMm = psi.DiameterMm;
                    item.IsRound = psi.IsRound;
                }
            }

            // 2.5 Read NTT XData VERT_DROP|Z1:...|Z2:... or Z_OFFSET|Z1:...|Z2:... (on BlockReference or inside BlockTableRecord)
            bool hasNttVertXData = TryApplyNttVerticalZData(br, tr, item);
            if (hasNttVertXData)
            {
                string upBn = (bName ?? "").ToUpperInvariant();
                if (upBn.Contains("DAZ"))
                    item.MatchedText = "CDT_ZOFFSET_45|" + (entry.ExtractedSize ?? "");
                else if (upBn.Contains("ONGLENXUONG") || entry.ShapeKind == EntityShapeKind.ConduitPipe)
                    item.MatchedText = "CDT_VERT_90|" + (entry.ExtractedSize ?? "");
            }

            // For length-based NTT blocks OR any vertical-riser non-equipment block (ΔZ > 150mm),
            // measure full 3D length (horizontal + vertical riser) from dynamic property or BlockTableRecord geometry!
            bool isNonEquipVerticalRiser = (hasNttVertXData || item.IsVerticalRiser) &&
                entry.ShapeKind != EntityShapeKind.HvacEquipment &&
                entry.ShapeKind != EntityShapeKind.ElectricalEquipment &&
                entry.ShapeKind != EntityShapeKind.LightingFixture &&
                entry.ShapeKind != EntityShapeKind.SwitchSocket &&
                entry.ShapeKind != EntityShapeKind.ElvDevice;

            if (entry.IsLengthBased || entry.ShapeKind == EntityShapeKind.ConduitPipe || isNonEquipVerticalRiser)
            {
                double measuredMm = 0.0;
                double dynLen = ReadDynamicNumericProperty(br, new string[] { "Distance1", "Length", "Distance", "ChieuDai", "D1", "LengthMm" });
                if (dynLen > 5.0)
                {
                    measuredMm = dynLen * scaleToMm;
                }
                else
                {
                    double attrLen = 0.0;
                    string lenStr = ReadBlockAttributeValue(br, tr, new string[] { "LENGTH", "L", "CHIEUDAI" });
                    if (!string.IsNullOrWhiteSpace(lenStr) &&
                        double.TryParse(lenStr, NumberStyles.Any, CultureInfo.InvariantCulture, out attrLen) &&
                        attrLen > 5.0)
                    {
                        measuredMm = attrLen;
                    }
                    else
                    {
                        measuredMm = MeasureBlockGeometryLengthMm(br, tr, item.DiameterMm, scaleToMm);
                    }
                }

                // Read optional vertical height H from Attributes or Dynamic Properties (e.g. OngLenXuong riser)
                if (item.VerticalHeightM <= 0.001)
                {
                    double hVal = ReadDynamicNumericProperty(br, new string[] { "H", "Height", "ChieuCao", "CaoDo", "DistanceZ", "Rise", "Drop", "Z" });
                    if (hVal <= 0.0)
                    {
                        string hStr = ReadBlockAttributeValue(br, tr, new string[] { "H", "HEIGHT", "CAODO", "CAO_DO", "CHIEUCAO", "CHIEU_CAO", "DROP", "RISE", "DZ", "Z", "ELEV" });
                        if (!string.IsNullOrWhiteSpace(hStr))
                        {
                            double parsedH;
                            if (double.TryParse(hStr.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out parsedH) && parsedH > 0.0)
                                hVal = parsedH;
                        }
                    }
                    if (hVal > 0.0)
                    {
                        // Values > 25 are in mm (e.g. 2800 -> 2.80 m); smaller values are already in meters (e.g. 2.8)
                        item.VerticalHeightM = hVal > 25.0 ? (hVal / 1000.0) : hVal;
                    }
                }

                // Vertical riser cannot be shorter than its Z-span ΔZ or VerticalHeightM
                double minVertMm = Math.Max(item.VerticalRiseMm, item.VerticalHeightM * 1000.0);
                if (minVertMm > 5.0 && measuredMm < minVertMm)
                {
                    measuredMm = minVertMm;
                }

                if (measuredMm > 5.0)
                {
                    item.GeomLengthMm = measuredMm;
                    item.LengthM = measuredMm / 1000.0;
                    if (isNonEquipVerticalRiser && entry.ShapeKind == EntityShapeKind.ConduitFitting)
                    {
                        item.ShapeKind = EntityShapeKind.ConduitPipe;
                    }
                }
            }

            if (item.IsVerticalRiser) item.SourceEntityType = "NTT_BLOCK (ĐỨNG)";
            item.Status = MatchStatus.FromNttLibrary;
            item.StatusNote = item.LengthM > 0.001
                ? string.Format("Thư viện NTT [{0}]: {1} | L={2:0.00}m", entry.SystemFolder, bName, item.LengthM)
                : string.Format("Thư viện NTT [{0}]: {1}", entry.SystemFolder, bName);
            return item;
        }

        private static TakeoffItem TryExtractNttTmcXDataBlock(
            BlockReference br, string bName, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            if (br == null) return null;
            ResultBuffer rb = null;
            try
            {
                rb = br.GetXDataForApplication("NTT_TMC_DATA");
                if (rb == null) return null;

                string payload = null;
                foreach (TypedValue tv in rb.AsArray())
                {
                    if (tv.Value == null) continue;
                    string s = tv.Value.ToString();
                    if (!string.IsNullOrEmpty(s) && s.StartsWith("TMC|", StringComparison.OrdinalIgnoreCase))
                    {
                        payload = s;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(payload)) return null;

                // Strict system isolation: skip TMC blocks when scanning HVAC/Gas/Chiller/PCCC/CTN
                if (cfg.SystemType != MepSystemType.CableTray &&
                    cfg.SystemType != MepSystemType.Electrical &&
                    cfg.SystemType != MepSystemType.Custom)
                {
                    return null;
                }

                string[] parts = payload.Split('|');
                if (parts.Length < 10) return null;

                string typeStr = (parts[1] ?? "").Trim().ToUpperInvariant();
                double widthMm = ParseInvDouble(parts[2]);
                double heightMm = ParseInvDouble(parts[3]);
                double thicknessMm = ParseInvDouble(parts[4]);
                string elevText = (parts[8] ?? "").Trim();
                double zMm = 0.0;

                // Parse ElevationText from parts[8] (e.g. "+3.20m" or "3200")
                if (!string.IsNullOrEmpty(elevText))
                {
                    Match mz = Regex.Match(elevText, @"([+-]?\d+(?:[.,]\d+)?)\s*(mm|m)?", RegexOptions.IgnoreCase);
                    if (mz.Success)
                    {
                        double zv = ParseInvDouble(mz.Groups[1].Value);
                        string zu = (mz.Groups[2].Value ?? "").ToLowerInvariant();
                        zMm = (zu == "m") ? (zv * 1000.0) : ((zu == "mm") ? zv : (Math.Abs(zv) > 30.0 ? zv : zv * 1000.0));
                    }
                }

                // Check for RISER / VTEE / ZOFFSET
                bool isRiser = false;
                bool isVTee = false;
                bool isZOffset = false;
                string riserDir = "";
                double z1Mm = zMm;
                double z2Mm = zMm;

                for (int i = 10; i < parts.Length; i++)
                {
                    string tok = (parts[i] ?? "").Trim().ToUpperInvariant();
                    if (tok == "RISER" && i + 3 < parts.Length)
                    {
                        isRiser = true;
                        riserDir = (parts[i + 1] ?? "").Trim().ToUpperInvariant();
                        z1Mm = ParseInvDouble(parts[i + 2]);
                        z2Mm = ParseInvDouble(parts[i + 3]);
                        break;
                    }
                    else if (tok == "VTEE" && i + 3 < parts.Length)
                    {
                        isVTee = true;
                        riserDir = (parts[i + 1] ?? "").Trim().ToUpperInvariant();
                        z1Mm = ParseInvDouble(parts[i + 2]);
                        z2Mm = ParseInvDouble(parts[i + 3]);
                        break;
                    }
                    else if (tok == "ZOFFSET" && i + 3 < parts.Length)
                    {
                        isZOffset = true;
                        riserDir = (parts[i + 1] ?? "").Trim().ToUpperInvariant();
                        z1Mm = ParseInvDouble(parts[i + 2]);
                        z2Mm = ParseInvDouble(parts[i + 3]);
                        break;
                    }
                }

                // Normalize Z1/Z2 unit (if both <= 30 and non-zero, convert m -> mm)
                if ((isRiser || isVTee || isZOffset) &&
                    Math.Max(Math.Abs(z1Mm), Math.Abs(z2Mm)) > 0.001 &&
                    Math.Max(Math.Abs(z1Mm), Math.Abs(z2Mm)) <= 30.0)
                {
                    z1Mm *= 1000.0;
                    z2Mm *= 1000.0;
                }

                double deltaZMm = Math.Abs(z2Mm - z1Mm);

                // Exact TaiAiAddin.Models.CableTrayType enum: 0 = Trunking, 1 = Ladder, 2 = Tray
                string upName = (bName ?? "").ToUpperInvariant();
                bool isLadder = (typeStr == "1" || typeStr == "LADDER" || upName.Contains("LADDER"));
                bool isTray = !isLadder && (typeStr == "2" || typeStr == "TRAY" || upName.Contains("TRAY") || upName.Contains("KHAY"));
                bool isTrunking = !isLadder && !isTray && (typeStr == "0" || typeStr == "TRUNKING" || upName.Contains("TRUNK"));

                // Read material finish from |MAT=... (STD / ZINC / KEM / HDG / NHUNGNONG / 0 / 1 / 2)
                // and powder-coat color from |COL=#RRGGBB
                string matKey = "STD";
                string colHex = "";
                for (int i = 10; i < parts.Length; i++)
                {
                    string tok = (parts[i] ?? "").Trim();
                    string tokUp = tok.ToUpperInvariant();
                    if (tokUp.StartsWith("MAT="))
                    {
                        string mv = tokUp.Substring(4).Trim();
                        if (mv == "2" || mv == "HDG" || mv.Contains("HOTDIP") || mv.Contains("NHUNGNONG"))
                            matKey = "HDG";
                        else if (mv == "1" || mv == "ZINC" || mv == "KEM" || mv.Contains("GALVANIZED"))
                            matKey = "ZINC";
                        else
                            matKey = "STD";
                    }
                    else if (tokUp.StartsWith("COL="))
                    {
                        colHex = tok.Substring(4).Trim().ToUpperInvariant();
                    }
                }

                string matSuffix;
                if (matKey == "HDG")
                {
                    matSuffix = "mạ kẽm nhúng nóng (HDG)";
                }
                else if (matKey == "ZINC")
                {
                    matSuffix = "tôn mạ kẽm";
                }
                else
                {
                    string colLabel = FormatTmcColorLabel(colHex);
                    matSuffix = string.IsNullOrEmpty(colLabel)
                        ? "sơn tĩnh điện"
                        : ("sơn tĩnh điện - " + colLabel);
                }

                string trayFamily = isLadder
                    ? ("Thang cáp " + matSuffix)
                    : (isTray ? ("Khay cáp " + matSuffix) : ("Máng cáp Trunking " + matSuffix));
                string fittingFamily = isLadder
                    ? ("Phụ kiện thang cáp " + matSuffix)
                    : (isTray ? ("Phụ kiện khay cáp " + matSuffix) : ("Phụ kiện máng cáp Trunking " + matSuffix));

                TakeoffItem item = CreateBaseItem(br, "NTT_TMC", cfg);
                item.CenterPoint = br.Position;
                item.StartPoint = br.Position;
                item.EndPoint = br.Position;
                item.AngleRad = br.Rotation;
                item.WidthMm = widthMm;
                item.HeightMm = heightMm;
                item.GeomWidthMm = widthMm;
                item.SheetThicknessMm = thicknessMm;
                item.Quantity = 1;
                item.MinZMm = Math.Min(z1Mm, z2Mm);
                item.MaxZMm = Math.Max(z1Mm, z2Mm);

                string matShort = matKey == "HDG" ? "HDG" : (matKey == "ZINC" ? "TMK" : "STĐ");
                string trayTypeLower = isLadder ? "thang cáp" : (isTray ? "khay cáp" : "máng cáp Trunking");
                string trayTypeTitle = isLadder ? "Thang cáp" : (isTray ? "Khay cáp" : "Máng cáp Trunking");

                // Exact drawing-tag spec format: "400Wx100Hx1.5T - STĐ"
                string hAndT = heightMm > 0
                    ? (thicknessMm > 0.05
                        ? string.Format(CultureInfo.InvariantCulture, "x{0:0}Hx{1:0.##}T - {2}", heightMm, thicknessMm, matShort)
                        : string.Format(CultureInfo.InvariantCulture, "x{0:0}H - {1}", heightMm, matShort))
                    : (" - " + matShort);
                string wxh = (widthMm > 0 && heightMm > 0)
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0}W{1}", widthMm, hAndT)
                    : bName;

                if (isRiser || isVTee || isZOffset)
                {
                    item.VerticalHeightM = deltaZMm / 1000.0;
                    if (isRiser)
                    {
                        item.MaterialName = trayFamily;
                        item.ShapeKind = EntityShapeKind.Straight;
                        // Use identical SizeSpec (e.g. "Khay cáp 400Wx100Hx1.5T - STĐ") so vertical + horizontal segments sum into ONE total row!
                        item.SizeSpec = string.Format("{0} {1}", trayTypeTitle, wxh);
                        item.GeomLengthMm = deltaZMm;
                        item.LengthM = item.VerticalHeightM;
                        item.SourceEntityType = "NTT_TMC (ĐỨNG)";
                        item.MatchedText = "TMC_RISER_90";
                    }
                    else if (isVTee)
                    {
                        item.MaterialName = trayFamily;
                        item.ShapeKind = EntityShapeKind.Straight;
                        item.SizeSpec = string.Format("{0} {1}", trayTypeTitle, wxh);
                        item.GeomLengthMm = deltaZMm;
                        item.LengthM = item.VerticalHeightM;
                        item.SourceEntityType = "NTT_TMC (TÊ ĐỨNG)";
                        item.MatchedText = "TMC_VTEE";
                    }
                    else // ZOFFSET
                    {
                        double horizLenMm = MeasureBlockGeometryLengthMm(br, tr, widthMm, scaleToMm);
                        double totalZOffMm = Math.Sqrt(horizLenMm * horizLenMm + deltaZMm * deltaZMm);
                        if (totalZOffMm < deltaZMm) totalZOffMm = deltaZMm;
                        item.MaterialName = trayFamily;
                        item.ShapeKind = EntityShapeKind.Straight;
                        item.SizeSpec = string.Format("{0} {1}", trayTypeTitle, wxh);
                        item.GeomLengthMm = totalZOffMm;
                        item.LengthM = totalZOffMm / 1000.0;
                        item.SourceEntityType = "NTT_TMC (ĐÁ Z)";
                        item.MatchedText = riserDir == "Z45" ? "TMC_ZOFFSET_45" : "TMC_ZOFFSET_90";
                    }
                }
                else if (upName.Contains("GIADO") || upName.Contains("SUPPORT"))
                {
                    item.MaterialName = "Giá đỡ treo trần Unistrut TMC";
                    item.ShapeKind = EntityShapeKind.CableTraySupport;
                    item.SizeSpec = "Giá đỡ " + trayTypeLower + " " + wxh;
                }
                else if (upName.Contains("ELBOW") || upName.Contains("CO90") || upName.Contains("CO45"))
                {
                    item.MaterialName = fittingFamily;
                    item.ShapeKind = EntityShapeKind.Elbow;
                    string deg = upName.Contains("45") ? "45°" : "90°";
                    item.SizeSpec = string.Format("Co {0} {1} {2}", deg, trayTypeLower, wxh);
                }
                else if (upName.Contains("CROSS"))
                {
                    item.MaterialName = fittingFamily;
                    item.ShapeKind = EntityShapeKind.TeeOrCross;
                    // Parse 4-branch widths from "NTT_Cross_Tray_400x100x400x100" -> "Chữ thập khay cáp 400/100/400/100Wx100Hx1.5T - STĐ"
                    Match mCross = Regex.Match(bName ?? "", @"(\d{2,4})[xX×](\d{2,4})[xX×](\d{2,4})[xX×](\d{2,4})");
                    if (mCross.Success)
                    {
                        string w4 = string.Format("{0}/{1}/{2}/{3}W{4}",
                            mCross.Groups[1].Value, mCross.Groups[2].Value, mCross.Groups[3].Value, mCross.Groups[4].Value, hAndT);
                        item.SizeSpec = string.Format("Chữ thập {0} {1}", trayTypeLower, w4);
                    }
                    else
                    {
                        item.SizeSpec = string.Format("Chữ thập {0} {1}", trayTypeLower, wxh);
                    }
                }
                else if (upName.Contains("TEE"))
                {
                    item.MaterialName = fittingFamily;
                    item.ShapeKind = EntityShapeKind.TeeOrCross;
                    // Parse widths from "NTT_Tee_Tray_400x200x300" or "NTT_Tee_Tray_400x200" or equal tee "NTT_Tee_Tray_100x100"
                    // Always write full 3-branch format: e.g. "Tê khay cáp 100/100/100Wx100Hx1.2T - STĐ"
                    Match mTee3 = Regex.Match(bName ?? "", @"(?:^|[_-])(\d{2,4})[xX×](\d{2,4})[xX×](\d{2,4})(?:\D|$)");
                    Match mTee = Regex.Match(bName ?? "", @"(?:^|[_-])(\d{2,4})[xX×](\d{2,4})(?:\D|$)");
                    if (mTee3.Success)
                    {
                        string w3 = string.Format("{0}/{1}/{2}W{3}", mTee3.Groups[1].Value, mTee3.Groups[2].Value, mTee3.Groups[3].Value, hAndT);
                        item.SizeSpec = string.Format("Tê {0} {1}", trayTypeLower, w3);
                    }
                    else if (mTee.Success)
                    {
                        string w3 = string.Format("{0}/{1}/{0}W{2}", mTee.Groups[1].Value, mTee.Groups[2].Value, hAndT);
                        item.SizeSpec = string.Format("Tê {0} {1}", trayTypeLower, w3);
                    }
                    else
                    {
                        string w3 = widthMm > 0
                            ? string.Format(CultureInfo.InvariantCulture, "{0:0}/{0:0}/{0:0}W{1}", widthMm, hAndT)
                            : wxh;
                        item.SizeSpec = string.Format("Tê {0} {1}", trayTypeLower, w3);
                    }
                }
                else if (upName.Contains("REDUCER") || upName.Contains("GIAM") || upName.Contains("CONLECH"))
                {
                    item.MaterialName = fittingFamily;
                    item.ShapeKind = EntityShapeKind.Reducer;
                    // Parse "NTT_ReducerH_Tray_100x100_100x50" (W1xH1_W2xH2) or "NTT_Reducer_Tray_400x200_H100x50" (W1xW2_H1xH2) or "NTT_Reducer_Tray_400x200"
                    Match mRedHeightOnly = Regex.Match(bName ?? "", @"REDUCERH[_-][^0-9]*(\d{2,4})[xX×](\d{2,4})[_-](\d{2,4})[xX×](\d{2,4})", RegexOptions.IgnoreCase);
                    Match mRedH = Regex.Match(bName ?? "", @"(\d{2,4})[xX×](\d{2,4})[_-]H(\d{2,4})[xX×](\d{2,4})", RegexOptions.IgnoreCase);
                    Match mRed = Regex.Match(bName ?? "", @"(?:^|[_-])(\d{2,4})[xX×](\d{2,4})(?:\D|$)");
                    if (mRedHeightOnly.Success)
                    {
                        string tPart = thicknessMm > 0.05
                            ? string.Format(CultureInfo.InvariantCulture, "x{0:0.##}T - {1}", thicknessMm, matShort)
                            : (" - " + matShort);
                        string rw1 = mRedHeightOnly.Groups[1].Value;
                        string rh1 = mRedHeightOnly.Groups[2].Value;
                        string rw2 = mRedHeightOnly.Groups[3].Value;
                        string rh2 = mRedHeightOnly.Groups[4].Value;
                        string wPart = string.Equals(rw1, rw2, StringComparison.Ordinal) ? rw1 : (rw1 + "/" + rw2);
                        item.SizeSpec = string.Format("Giảm {0} {1}Wx{2}/{3}H{4}",
                            trayTypeLower, wPart, rh1, rh2, tPart);
                    }
                    else if (mRedH.Success)
                    {
                        string tPart = thicknessMm > 0.05
                            ? string.Format(CultureInfo.InvariantCulture, "x{0:0.##}T - {1}", thicknessMm, matShort)
                            : (" - " + matShort);
                        item.SizeSpec = string.Format("Giảm {0} {1}/{2}Wx{3}/{4}H{5}",
                            trayTypeLower, mRedH.Groups[1].Value, mRedH.Groups[2].Value, mRedH.Groups[3].Value, mRedH.Groups[4].Value, tPart);
                    }
                    else if (mRed.Success)
                    {
                        item.SizeSpec = string.Format("Giảm {0} {1}/{2}W{3}",
                            trayTypeLower, mRed.Groups[1].Value, mRed.Groups[2].Value, hAndT);
                    }
                    else
                    {
                        item.SizeSpec = string.Format("Giảm {0} {1}", trayTypeLower, wxh);
                    }
                }
                else
                {
                    // Straight Tray / Ladder / Trunking segment:
                    // Priority 1: LENGTH attribute / Dynamic Distance1; Priority 2: "Tray 500x2488" block name; Priority 3: Block geometry
                    item.MaterialName = trayFamily;
                    item.ShapeKind = EntityShapeKind.Straight;
                    item.SizeSpec = string.Format("{0} {1}", trayTypeTitle, wxh);
                    double horizLenMm = ReadDynamicNumericProperty(br, new string[] { "Distance1", "Length", "Distance", "ChieuDai", "D1", "LengthMm" }) * scaleToMm;
                    if (horizLenMm < 5.0)
                    {
                        string lenAttr = ReadBlockAttributeValue(br, tr, new string[] { "LENGTH", "L", "CHIEUDAI" });
                        double parsedAttr = ParseInvDouble(lenAttr);
                        if (parsedAttr >= 50.0) horizLenMm = parsedAttr;
                    }
                    if (horizLenMm < 5.0)
                    {
                        Match mLen = Regex.Match(bName ?? "", @"(?:^|\D)(\d{2,4})[xX×](\d{3,5})(?:\D|$)");
                        if (mLen.Success)
                        {
                            double parsedL = ParseInvDouble(mLen.Groups[2].Value);
                            if (parsedL >= 50.0) horizLenMm = parsedL;
                        }
                    }
                    if (horizLenMm < 5.0)
                    {
                        horizLenMm = MeasureBlockGeometryLengthMm(br, tr, widthMm, scaleToMm);
                    }
                    item.GeomLengthMm = horizLenMm;
                    item.LengthM = horizLenMm / 1000.0;
                }

                item.Status = MatchStatus.FromNttLibrary;
                item.StatusNote = string.Format("NTT_TMC_DATA ({0}) | Z={1}", bName, item.ElevationText);
                return item;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (rb != null) rb.Dispose();
            }
        }

        private static string FormatTmcColorLabel(string rawCol)
        {
            if (string.IsNullOrWhiteSpace(rawCol)) return "";
            string c = rawCol.Trim().ToUpperInvariant();
            if (!c.StartsWith("#"))
            {
                if (Regex.IsMatch(c, "^[0-9A-F]{6}$")) c = "#" + c;
                else return c; // Already a named color or RAL code
            }
            if (c.Length != 7) return c;

            int r, g, b;
            if (!int.TryParse(c.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) ||
                !int.TryParse(c.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) ||
                !int.TryParse(c.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
            {
                return c;
            }

            int max = Math.Max(r, Math.Max(g, b));
            int min = Math.Min(r, Math.Min(g, b));
            int delta = max - min;
            double lum = (r * 0.299 + g * 0.587 + b * 0.114);

            string vnName;
            if (delta < 28 || (delta < 42 && lum < 75))
            {
                if (lum >= 235) vnName = "màu trắng";
                else if (lum >= 180) vnName = "màu ghi sáng";
                else if (lum >= 95) vnName = "màu xám";
                else vnName = "màu đen";
            }
            else
            {
                double hue = 0.0;
                if (max == r) hue = 60.0 * (((g - b) / (double)delta) % 6.0);
                else if (max == g) hue = 60.0 * (((b - r) / (double)delta) + 2.0);
                else hue = 60.0 * (((r - g) / (double)delta) + 4.0);
                if (hue < 0) hue += 360.0;

                if (hue < 16 || hue >= 345) vnName = "màu đỏ";
                else if (hue < 44) vnName = "màu cam";
                else if (hue < 68) vnName = "màu vàng";
                else if (hue < 165) vnName = "màu xanh lá";
                else if (hue < 200) vnName = "màu xanh ngọc";
                else if (hue < 255) vnName = "màu xanh dương";
                else if (hue < 305) vnName = "màu tím";
                else vnName = "màu hồng";
            }

            return string.Format("{0} ({1})", vnName, c);
        }

        private static double ParseInvDouble(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 0.0;
            double v;
            if (double.TryParse(s.Trim().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out v))
                return v;
            return 0.0;
        }

        /// <summary>
        /// Automatically generates required vertical elbow / 45-degree bend / vertical tee fittings
        /// whenever a TMC or Electrical Conduit elevation transition (RISER / ZOFFSET / VTEE / VERT_DROP) is detected.
        /// </summary>
        private static void AppendAutoVerticalFittingsIfNeeded(TakeoffItem parent, TakeoffConfig cfg, List<TakeoffItem> items)
        {
            if (parent == null || items == null) return;
            string tag = parent.MatchedText ?? "";
            if (string.IsNullOrEmpty(tag)) return;

            if (tag.StartsWith("CDT_VERT_90|", StringComparison.Ordinal))
            {
                string cSize = tag.Substring("CDT_VERT_90|".Length).Trim();
                string fitSpec = string.IsNullOrEmpty(cSize) ? "Co 90° ống điện" : ("Co 90° " + cSize);
                items.Add(CreateAutoVerticalFitting(parent, "NTT_BLOCK (PK ĐỨNG)", "Phụ kiện ống điện (NTT)", EntityShapeKind.ConduitFitting, fitSpec, "Tự sinh (co dưới) theo ống lên xuống"));
                items.Add(CreateAutoVerticalFitting(parent, "NTT_BLOCK (PK ĐỨNG)", "Phụ kiện ống điện (NTT)", EntityShapeKind.ConduitFitting, fitSpec, "Tự sinh (co trên) theo ống lên xuống"));
                return;
            }
            if (tag.StartsWith("CDT_ZOFFSET_45|", StringComparison.Ordinal))
            {
                string cSize = tag.Substring("CDT_ZOFFSET_45|".Length).Trim();
                string fitSpec = string.IsNullOrEmpty(cSize) ? "Lơi 45° ống điện" : ("Lơi 45° " + cSize);
                items.Add(CreateAutoVerticalFitting(parent, "NTT_BLOCK (PK ĐỨNG)", "Phụ kiện ống điện (NTT)", EntityShapeKind.ConduitFitting, fitSpec, "Tự sinh (lơi dưới) theo ống đá Z"));
                items.Add(CreateAutoVerticalFitting(parent, "NTT_BLOCK (PK ĐỨNG)", "Phụ kiện ống điện (NTT)", EntityShapeKind.ConduitFitting, fitSpec, "Tự sinh (lơi trên) theo ống đá Z"));
                return;
            }

            if (!tag.StartsWith("TMC_", StringComparison.Ordinal)) return;

            string pMat = parent.MaterialName ?? "";
            string fitMat = pMat.StartsWith("Thang cáp", StringComparison.OrdinalIgnoreCase)
                ? ("Phụ kiện " + char.ToLowerInvariant(pMat[0]) + pMat.Substring(1))
                : (pMat.StartsWith("Khay cáp", StringComparison.OrdinalIgnoreCase)
                    ? ("Phụ kiện " + char.ToLowerInvariant(pMat[0]) + pMat.Substring(1))
                    : (pMat.StartsWith("Máng cáp", StringComparison.OrdinalIgnoreCase)
                        ? ("Phụ kiện " + char.ToLowerInvariant(pMat[0]) + pMat.Substring(1))
                        : "Phụ kiện thang máng cáp"));
            string spec = parent.SizeSpec ?? "";

            if (tag == "TMC_RISER_90" || tag == "TMC_ZOFFSET_90")
            {
                items.Add(CreateAutoVerticalFitting(parent, "NTT_TMC (PK ĐỨNG)", fitMat, EntityShapeKind.Elbow, "Co đứng lên 90° " + spec, "Tự sinh theo trục đứng TMC"));
                items.Add(CreateAutoVerticalFitting(parent, "NTT_TMC (PK ĐỨNG)", fitMat, EntityShapeKind.Elbow, "Co đứng xuống 90° " + spec, "Tự sinh theo trục đứng TMC"));
            }
            else if (tag == "TMC_ZOFFSET_45")
            {
                items.Add(CreateAutoVerticalFitting(parent, "NTT_TMC (PK ĐỨNG)", fitMat, EntityShapeKind.Elbow, "Lơi đứng lên 45° " + spec, "Tự sinh theo Đá Z 45° TMC"));
                items.Add(CreateAutoVerticalFitting(parent, "NTT_TMC (PK ĐỨNG)", fitMat, EntityShapeKind.Elbow, "Lơi đứng xuống 45° " + spec, "Tự sinh theo Đá Z 45° TMC"));
            }
            else if (tag == "TMC_VTEE")
            {
                items.Add(CreateAutoVerticalFitting(parent, "NTT_TMC (PK ĐỨNG)", fitMat, EntityShapeKind.TeeOrCross, "Tê đứng " + spec, "Tự sinh theo Tê đứng TMC"));
                items.Add(CreateAutoVerticalFitting(parent, "NTT_TMC (PK ĐỨNG)", fitMat, EntityShapeKind.Elbow, "Co đứng xuống 90° " + spec, "Tự sinh theo Tê đứng TMC"));
            }
        }

        private static TakeoffItem CreateAutoVerticalFitting(
            TakeoffItem parent, string sourceType, string materialName, EntityShapeKind kind, string sizeSpec, string note)
        {
            TakeoffItem fit = new TakeoffItem();
            fit.Handle = parent.Handle;
            fit.ObjectId = parent.ObjectId;
            fit.SourceEntityType = sourceType;
            fit.Layer = parent.Layer;
            fit.SystemLabel = parent.SystemLabel;
            fit.MaterialName = materialName;
            fit.ShapeKind = kind;
            fit.SizeSpec = sizeSpec;
            fit.WidthMm = parent.WidthMm;
            fit.HeightMm = parent.HeightMm;
            fit.GeomWidthMm = parent.GeomWidthMm;
            fit.SheetThicknessMm = parent.SheetThicknessMm;
            fit.MinZMm = parent.MinZMm;
            fit.MaxZMm = parent.MaxZMm;
            fit.Quantity = 1;
            fit.LengthM = 0.0;
            fit.AreaM2 = 0.0;
            fit.CenterPoint = parent.CenterPoint;
            fit.StartPoint = parent.StartPoint;
            fit.EndPoint = parent.EndPoint;
            fit.HasValidBounds = parent.HasValidBounds;
            fit.MinPoint = parent.MinPoint;
            fit.MaxPoint = parent.MaxPoint;
            fit.Status = MatchStatus.FromNttLibrary;
            fit.StatusNote = note;
            return fit;
        }

        private static bool TryApplyNttVerticalZData(BlockReference br, Transaction tr, TakeoffItem item)
        {
            if (br == null || item == null) return false;
            try
            {
                // 1. Check XData directly on BlockReference (all registered apps)
                if (TryExtractZ1Z2FromXData(br.XData, item)) return true;

                // 2. Check XData on child entities inside BlockTableRecord (in case VERT_DROP/Z_OFFSET is tagged on inner geometry)
                if (tr != null && !br.BlockTableRecord.IsNull)
                {
                    BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (btr != null)
                    {
                        foreach (ObjectId cid in btr)
                        {
                            if (cid.IsErased) continue;
                            Entity sub = tr.GetObject(cid, OpenMode.ForRead) as Entity;
                            if (sub != null && TryExtractZ1Z2FromXData(sub.XData, item)) return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryExtractZ1Z2FromXData(ResultBuffer rb, TakeoffItem item)
        {
            if (rb == null || item == null) return false;
            bool foundVerticalDrop = false;
            try
            {
                foreach (TypedValue tv in rb.AsArray())
                {
                    if (tv.Value == null) continue;
                    string s = tv.Value.ToString();
                    if (string.IsNullOrEmpty(s)) continue;

                    // 1. Format from TaiAiAddin: "VERT_DROP|Z1:+3.20m|Z2:+1.20m" or "Z_OFFSET|Z1:2800|Z2:3200"
                    Match m = Regex.Match(
                        s,
                        @"Z1\s*:\s*([+-]?\d+(?:[.,]\d+)?)\s*(mm|m)?\s*\|\s*Z2\s*:\s*([+-]?\d+(?:[.,]\d+)?)\s*(mm|m)?",
                        RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        double z1, z2;
                        if (double.TryParse(m.Groups[1].Value.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out z1) &&
                            double.TryParse(m.Groups[3].Value.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out z2))
                        {
                            string u1 = (m.Groups[2].Value ?? "").ToLowerInvariant();
                            string u2 = (m.Groups[4].Value ?? "").ToLowerInvariant();
                            double z1Mm = (u1 == "m") ? (z1 * 1000.0) : ((u1 == "mm") ? z1 : (Math.Max(Math.Abs(z1), Math.Abs(z2)) > 30.0 ? z1 : z1 * 1000.0));
                            double z2Mm = (u2 == "m") ? (z2 * 1000.0) : ((u2 == "mm") ? z2 : (Math.Max(Math.Abs(z1), Math.Abs(z2)) > 30.0 ? z2 : z2 * 1000.0));
                            item.MinZMm = Math.Min(z1Mm, z2Mm);
                            item.MaxZMm = Math.Max(z1Mm, z2Mm);
                            item.VerticalHeightM = Math.Abs(z2Mm - z1Mm) / 1000.0;
                            foundVerticalDrop = true;
                        }
                    }

                    // 2. Format from TaiAiAddin NTT_CONDUIT_DATA: "CDT|0|20|0|0|+3.20m|0.0|RT:..."
                    if (!foundVerticalDrop && s.StartsWith("CDT|", StringComparison.OrdinalIgnoreCase))
                    {
                        string[] parts = s.Split('|');
                        if (parts.Length >= 6 && !string.IsNullOrWhiteSpace(parts[5]))
                        {
                            Match mz = Regex.Match(parts[5].Trim(), @"^([+-]?\d+(?:[.,]\d+)?)\s*(mm|m)?$", RegexOptions.IgnoreCase);
                            if (mz.Success)
                            {
                                double zVal;
                                if (double.TryParse(mz.Groups[1].Value.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out zVal))
                                {
                                    string zu = (mz.Groups[2].Value ?? "").ToLowerInvariant();
                                    double zMm = (zu == "m") ? (zVal * 1000.0) : ((zu == "mm") ? zVal : (Math.Abs(zVal) > 30.0 ? zVal : zVal * 1000.0));
                                    if (item.VerticalRiseMm <= 10.0)
                                    {
                                        item.MinZMm = zMm;
                                        item.MaxZMm = zMm;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                rb.Dispose();
            }
            return foundVerticalDrop;
        }

        private static double MeasureBlockGeometryLengthMm(
            BlockReference br, Transaction tr, double nominalDiaMm, double scaleToMm)
        {
            if (br == null || tr == null || br.BlockTableRecord.IsNull) return 0.0;
            try
            {
                BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                if (btr == null) return 0.0;

                Matrix3d xform = br.BlockTransform;
                double capThresholdMm = nominalDiaMm > 0 ? Math.Max(nominalDiaMm * 1.45, 25.0) : 35.0;

                double centerlineSumMm = 0.0;
                List<double> closedOutlinePerimsMm = new List<double>();
                List<double> openWallLensMm = new List<double>();
                double solidVolMm3 = 0.0;
                bool hasCurves = false;

                foreach (ObjectId entId in btr)
                {
                    if (entId.IsErased) continue;
                    Entity sub = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                    if (sub == null) continue;

                    Curve crv = sub as Curve;
                    if (crv != null)
                    {
                        // Skip circles/ellipses (cross-section rings)
                        if (crv is Circle || crv is Ellipse) continue;

                        double segLenMm = GetTransformedCurveLengthMm(crv, xform, scaleToMm);
                        if (segLenMm <= 1.0) continue;
                        hasCurves = true;

                        string layUp = (sub.Layer ?? "").ToUpperInvariant();
                        string ltUp = (sub.Linetype ?? "").ToUpperInvariant();
                        if (layUp.Contains("TIM") || layUp.Contains("TAM") || layUp.Contains("CENTER") ||
                            ltUp.Contains("CENTER") || ltUp.Contains("DASH"))
                        {
                            centerlineSumMm += segLenMm;
                            continue;
                        }

                        if (crv.Closed)
                        {
                            if (segLenMm > capThresholdMm * 2.5)
                            {
                                closedOutlinePerimsMm.Add(segLenMm);
                            }
                        }
                        else
                        {
                            if (segLenMm > capThresholdMm)
                            {
                                openWallLensMm.Add(segLenMm);
                            }
                        }
                        continue;
                    }

                    Solid3d s3d = sub as Solid3d;
                    if (s3d != null && nominalDiaMm > 0)
                    {
                        try
                        {
                            // Scale volume by |det(xform)| * scaleToMm^3
                            double det = Math.Abs(br.ScaleFactors.X * br.ScaleFactors.Y * br.ScaleFactors.Z);
                            if (det > 1e-9)
                            {
                                solidVolMm3 += s3d.MassProperties.Volume * det * scaleToMm * scaleToMm * scaleToMm;
                            }
                        }
                        catch { }
                    }
                }

                // Priority 1: Explicit centerline inside block
                if (centerlineSumMm > 5.0)
                {
                    return centerlineSumMm;
                }

                // Priority 2: Closed 2D pipe outline (straight or curved): Perimeter = 2*L + 2*D => L = (P - 2*D) / 2
                if (closedOutlinePerimsMm.Count > 0)
                {
                    double totalL = 0.0;
                    double deductEnds = nominalDiaMm > 0 ? (2.0 * nominalDiaMm) : 0.0;
                    foreach (double p in closedOutlinePerimsMm)
                    {
                        double l = (p - deductEnds) * 0.5;
                        if (l > 5.0) totalL += l;
                    }
                    if (totalL > 5.0) return totalL;
                }

                // Priority 3: Open wall curves (single-line vs double-wall pipe)
                if (openWallLensMm.Count > 0)
                {
                    double sum = 0.0;
                    foreach (double l in openWallLensMm) sum += l;
                    if (openWallLensMm.Count == 1)
                    {
                        return sum;
                    }
                    // Double-wall pipe (2 parallel walls, or N left + N right wall segments): centerline = sum / 2
                    return sum * 0.5;
                }

                // Priority 4: 3D Solid pipe volume / cross-section area
                if (!hasCurves && solidVolMm3 > 0 && nominalDiaMm > 0)
                {
                    double r = nominalDiaMm * 0.5;
                    double areaMm2 = Math.PI * r * r;
                    double estLen = solidVolMm3 / areaMm2;
                    if (estLen > 5.0 && estLen < 500000.0) return estLen;
                }

                // Priority 5: Bounding box max span fallback
                try
                {
                    Extents3d ext = br.GeometricExtents;
                    double dx = (ext.MaxPoint.X - ext.MinPoint.X) * scaleToMm;
                    double dy = (ext.MaxPoint.Y - ext.MinPoint.Y) * scaleToMm;
                    double dz = (ext.MaxPoint.Z - ext.MinPoint.Z) * scaleToMm;
                    double maxSpan = Math.Max(dx, Math.Max(dy, dz));
                    if (maxSpan > capThresholdMm) return maxSpan;
                }
                catch { }
            }
            catch { }
            return 0.0;
        }

        private static double GetTransformedCurveLengthMm(Curve crv, Matrix3d xform, double scaleToMm)
        {
            if (crv == null) return 0.0;
            Entity clone = null;
            try
            {
                clone = crv.GetTransformedCopy(xform);
                Curve tCrv = clone as Curve;
                if (tCrv != null)
                {
                    double endParam = tCrv.EndParam;
                    double len = tCrv.GetDistanceAtParameter(endParam);
                    return Math.Abs(len) * scaleToMm;
                }
            }
            catch
            {
                // Fallback for non-uniform scale on Arc/Polyline with bulges: approximate using average XY scale
                try
                {
                    double rawLen = Math.Abs(crv.GetDistanceAtParameter(crv.EndParam));
                    double sx = new Vector3d(xform[0, 0], xform[1, 0], xform[2, 0]).Length;
                    double sy = new Vector3d(xform[0, 1], xform[1, 1], xform[2, 1]).Length;
                    double avgScale = (sx + sy) * 0.5;
                    if (avgScale <= 1e-6) avgScale = 1.0;
                    return rawLen * avgScale * scaleToMm;
                }
                catch { }
            }
            finally
            {
                if (clone != null) clone.Dispose();
            }
            return 0.0;
        }

        private static TakeoffItem ExtractNttCableTrayBlock(
            BlockReference br, string bName, Transaction tr, TakeoffConfig cfg, double scaleToMm)
        {
            string up = bName.Trim().ToUpperInvariant().Replace(' ', '_').Replace('-', '_');
            bool isSupport = up.Contains("GIADO");
            bool isElbow90 = up.Contains("ELBOW") && !up.Contains("45");
            bool isElbow45 = up.Contains("ELBOW") && up.Contains("45");
            bool isLadder = up.Contains("LADDER");
            bool isPerforated = up.Contains("PERFORATED");

            // Read WxH and Length from Attributes (CableTrayService writes W300xH100 and lengthMm)
            string wxhAttr = ReadBlockAttributeValue(br, tr, new string[] { "CABLETRAY", "LADDER", "WXH", "SIZE", "DIMENSION" });
            string lenAttr = ReadBlockAttributeValue(br, tr, new string[] { "LENGTH", "L", "CHIEUDAI" });

            double widthMm = 0.0;
            double heightMm = cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 100.0;
            double lengthMm = 0.0;

            if (!string.IsNullOrWhiteSpace(wxhAttr))
            {
                Match m = Regex.Match(wxhAttr, @"W?(\d{2,4})\s*[xX×]\s*H?(\d{2,4})", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out widthMm);
                    double.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out heightMm);
                }
            }
            if (!string.IsNullOrWhiteSpace(lenAttr))
            {
                double.TryParse(lenAttr, NumberStyles.Any, CultureInfo.InvariantCulture, out lengthMm);
            }

            // Read Dynamic Block properties if present
            if (lengthMm <= 0.0)
            {
                double dLen = ReadDynamicNumericProperty(br, new string[] { "Distance1", "Length", "Distance", "ChieuDai", "D1", "LengthMm" });
                if (dLen > 5.0) lengthMm = dLen * scaleToMm;
            }
            if (widthMm <= 0.0)
            {
                double dW = ReadDynamicNumericProperty(br, new string[] { "Width", "ChieuRong", "W", "Distance2", "WidthMm" });
                if (dW > 10.0) widthMm = dW * scaleToMm;
            }

            // Fallback to ScaleFactors (matching CableTrayService.cs base dimensions)
            double sx = Math.Abs(br.ScaleFactors.X);
            double sy = Math.Abs(br.ScaleFactors.Y);
            if (isSupport)
            {
                double supLenMm = Math.Round(sx * 300.0 * scaleToMm, 0);
                if (widthMm <= 0.0 && supLenMm > 200.0) widthMm = supLenMm - 200.0;
            }
            else if (isElbow90)
            {
                if (widthMm <= 0.0)
                    widthMm = Math.Round(sx * (isLadder ? 300.0 : 200.0) * scaleToMm, 0);
            }
            else if (isElbow45)
            {
                if (widthMm <= 0.0)
                    widthMm = Math.Round(sx * (isLadder ? 100.0 : 300.0) * scaleToMm, 0);
            }
            else
            {
                double baseLen = isLadder ? 300.0 : 500.0;
                if (lengthMm <= 0.0) lengthMm = sx * baseLen * scaleToMm;
                if (widthMm <= 0.0) widthMm = Math.Round(sy * 300.0 * scaleToMm, 0);
            }

            TakeoffItem item = CreateBaseItem(br, "NTT_TMC_BLOCK", cfg);
            item.CenterPoint = br.Position;
            item.StartPoint = br.Position;
            item.EndPoint = br.Position;
            item.AngleRad = br.Rotation;
            item.WidthMm = widthMm;
            item.HeightMm = heightMm;
            item.GeomWidthMm = widthMm;
            item.Quantity = 1;

            string wxhLabel = widthMm > 0
                ? string.Format(CultureInfo.InvariantCulture, "W{0:0}xH{1:0}", widthMm, heightMm)
                : bName;

            if (isSupport)
            {
                item.MaterialName = "Giá đỡ treo trần Unistrut TMC (NTT)";
                item.ShapeKind = EntityShapeKind.CableTraySupport;
                item.SizeSpec = widthMm > 0
                    ? string.Format(CultureInfo.InvariantCulture, "Unistrut L={0:0}mm ({1})", widthMm + 200.0, wxhLabel)
                    : "Giá đỡ TMC Unistrut";
            }
            else if (isElbow90)
            {
                item.MaterialName = isLadder ? "Phụ kiện thang cáp (NTT)" : "Phụ kiện máng cáp (NTT)";
                item.ShapeKind = EntityShapeKind.Elbow;
                item.SizeSpec = "Co 90° " + wxhLabel;
            }
            else if (isElbow45)
            {
                item.MaterialName = isLadder ? "Phụ kiện thang cáp (NTT)" : "Phụ kiện máng cáp (NTT)";
                item.ShapeKind = EntityShapeKind.Elbow;
                item.SizeSpec = "Co 45° " + wxhLabel;
            }
            else
            {
                item.MaterialName = isLadder
                    ? "Thang cáp sơn tĩnh điện (NTT)"
                    : (isPerforated ? "Khay cáp đột lỗ (NTT)" : "Máng cáp sơn tĩnh điện (NTT)");
                item.ShapeKind = EntityShapeKind.Straight;
                item.GeomLengthMm = lengthMm;
                item.LengthM = lengthMm / 1000.0;
                item.SizeSpec = wxhLabel;
            }

            item.Status = MatchStatus.FromNttLibrary;
            item.StatusNote = string.Format("TMC NTT ({0}) | L={1:0.00}m", bName, item.LengthM);
            return item;
        }

        private static bool TryApplyNttHvacPipeXData(Entity ent, TakeoffItem item)
        {
            if (ent == null || item == null) return false;
            ResultBuffer rb = null;
            try
            {
                rb = ent.GetXDataForApplication(NttLibraryCatalog.NttHvacPipeXDataAppName);
                if (rb == null) return false;

                double kw = -1.0;
                foreach (TypedValue tv in rb.AsArray())
                {
                    if (tv.TypeCode == (int)DxfCode.ExtendedDataReal && tv.Value != null)
                    {
                        kw = Convert.ToDouble(tv.Value, CultureInfo.InvariantCulture);
                        break;
                    }
                }
                if (kw <= 0.0) return false;

                string layUp = (ent.Layer ?? "").ToUpperInvariant();
                if (layUp.Contains("NGUNG") || layUp.Contains("DRAIN"))
                {
                    double drainDia;
                    string drainSpec = NttLibraryCatalog.GetCondensateDrainSizeFromKw(kw, out drainDia);
                    item.ShapeKind = EntityShapeKind.CondensatePipe;
                    item.MaterialName = "Ống nước ngưng uPVC có bảo ôn (NTT)";
                    item.SizeSpec = drainSpec;
                    item.DiameterMm = drainDia;
                    item.IsRound = true;
                    item.Status = MatchStatus.FromNttLibrary;
                    item.StatusNote = string.Format(CultureInfo.InvariantCulture, "NTT_HVAC_PIPE ({0:0.##} kW -> {1})", kw, drainSpec);
                    return true;
                }

                double gasDia, liqDia;
                string refnetModel, pairLabel;
                NttLibraryCatalog.GetDaikinVrvSpecFromKw(kw, out gasDia, out liqDia, out refnetModel, out pairLabel);

                item.ShapeKind = EntityShapeKind.CopperGasPipe;
                item.IsRound = true;
                if (layUp.Contains("ONG_DONG_LONG") || layUp.Contains("LIQ"))
                {
                    item.MaterialName = "Ống đồng đường lỏng VRV (NTT)";
                    item.SizeSpec = string.Format(CultureInfo.InvariantCulture, "Ø{0:0.##}", liqDia);
                    item.DiameterMm = liqDia;
                }
                else if (layUp.Contains("ONG_DONG_GAS"))
                {
                    item.MaterialName = "Ống đồng đường hơi VRV (NTT)";
                    item.SizeSpec = string.Format(CultureInfo.InvariantCulture, "Ø{0:0.##}", gasDia);
                    item.DiameterMm = gasDia;
                }
                else
                {
                    item.MaterialName = "Ống gas đồng đôi VRV (NTT)";
                    item.SizeSpec = pairLabel;
                    item.DiameterMm = gasDia;
                }

                item.Status = MatchStatus.FromNttLibrary;
                item.StatusNote = string.Format(CultureInfo.InvariantCulture, "NTT_HVAC_PIPE ({0:0.##} kW -> {1})", kw, item.SizeSpec);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (rb != null) rb.Dispose();
            }
        }

        private static string ReadBlockAttributeValue(BlockReference br, Transaction tr, string[] tags)
        {
            if (br == null || tr == null || tags == null || br.AttributeCollection == null) return "";
            try
            {
                foreach (ObjectId attId in br.AttributeCollection)
                {
                    if (attId.IsErased) continue;
                    AttributeReference attRef = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                    if (attRef == null || string.IsNullOrWhiteSpace(attRef.TextString)) continue;
                    string tag = (attRef.Tag ?? "").Trim().ToUpperInvariant();
                    for (int i = 0; i < tags.Length; i++)
                    {
                        if (tag == tags[i]) return attRef.TextString.Trim();
                    }
                }
            }
            catch { }
            return "";
        }

        private static double ReadDynamicNumericProperty(BlockReference br, string[] propNames)
        {
            if (br == null || !br.IsDynamicBlock || propNames == null) return 0.0;
            try
            {
                foreach (DynamicBlockReferenceProperty prop in br.DynamicBlockReferencePropertyCollection)
                {
                    if (prop == null || prop.Value == null) continue;
                    for (int i = 0; i < propNames.Length; i++)
                    {
                        if (string.Equals(prop.PropertyName, propNames[i], StringComparison.OrdinalIgnoreCase))
                        {
                            double val;
                            if (double.TryParse(Convert.ToString(prop.Value, CultureInfo.InvariantCulture),
                                NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val > 0.0)
                            {
                                return val;
                            }
                        }
                    }
                }
            }
            catch { }
            return 0.0;
        }

        private class EquipmentHint
        {
            public Point3d Center;
            public Point3d MinPoint;
            public Point3d MaxPoint;
            public bool HasBounds;
            public double RotationRad;
            public bool HasRotation;
            public string Name;
        }

        private class GrilleHint
        {
            public Point3d Position;
            public bool IsSupply; // true = SAG/SAD/SA, false = RAG/RAD/RA
        }

        private class BlockHint
        {
            public ObjectId ObjectId;
            public string Handle;
            public string Name;
            public string Layer;
            public Point3d Position;
            public Point3d Center;
            public EntityShapeKind Kind;
            public bool Used;
        }

        private class AirflowArrowHint
        {
            public ObjectId ObjectId;
            public Point3d Center;
            public Point3d Tip;
            public Vector2d Dir;
        }

        private class HvacAccessoryCandidate
        {
            public ObjectId ObjectId;
            public string Handle;
            public string Layer;
            public Point3d Position;
            public EntityShapeKind Kind;
            public string CleanSpec; // e.g. "SAG 600x600", "VCD Ø150", "FD 600x300"
            public int Quantity;     // e.g. 2 for "2xRAG 600x600"
            public string RawText;
            public bool InsideWindow;
            public bool Consumed;
        }

        // Regexes for HVAC Air Terminals (Grilles/Diffusers/Louvers) and Dampers/Silencers
        private static readonly Regex AirTerminalRegex = new Regex(
            @"(?:(?<qty>\d+)\s*[xX×]\s*)?(?<code>SAG|RAG|SAD|RAD|SLD|RLD|EAG|EAD|EAL|FAG|FAD|FAL|OAG|OAL|CD|DD|LOUVER)\b[^\r\n]{0,28}?(?<size>\d{2,4}\s*[xX×\*]\s*\d{2,4}|(?:%%[cC]|Ø|Φ|ø|φ|[Dd])\s*\d{2,4})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex AirDamperRegex = new Regex(
            @"(?:(?<qty>\d+)\s*[xX×]\s*)?(?<code>MSFD|MFD|VCD|NRD|RND|CBD|OBD|PRD|BPD|FD|MD)\b[^\r\n]{0,30}?(?<size>\d{2,4}\s*[xX×\*]\s*\d{2,4}|(?:%%[cC]|Ø|Φ|ø|φ|[Dd])\s*\d{2,4})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex SilencerRegex = new Regex(
            @"(?:(?<qty>\d+)\s*[xX×]\s*)?(?<code>SILENCER|ATTENUATOR|ATT|TIEU\s*AM)\b[^\r\n]{0,25}?(?<size>\d{2,4}\s*[xX×\*]\s*\d{2,4}(?:\s*[xX×\*]\s*\d{2,4})?|(?:%%[cC]|Ø|Φ|ø|φ|[Dd])\s*\d{2,4})?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Regexes for Refrigerant Refnet / Gas distributor (Daikin KHRQ/KHRP, Mitsubishi CMY, Toshiba RBC, Midea FQZHN, Panasonic CZ, LG ARBLN, Generic REFNET/BCG/CHIA GAS)
        private static readonly Regex RefnetRegex = new Regex(
            @"(?:(?<qty>\d+)\s*[xX×]\s*)?(?<code>KHRQ[0-9A-Za-z\-]+|KHRP[0-9A-Za-z\-]+|HRQ[0-9A-Za-z\-]+|CMY-[YR][0-9A-Za-z\-]+|DIS-(?:22|180|371|540|WA)[0-9A-Za-z\-]*|UTP-AX[0-9A-Za-z\-]+|FQZHN-[0-9A-Za-z\-]+|RBC-TWP[0-9A-Za-z\-]+|ARBLN[0-9A-Za-z\-]+|REFNET(?:[\s\-_]*[0-9A-Za-z]+)?|Y-?BRANCH(?:[\s\-_]*[0-9A-Za-z]+)?|BCG(?:[\s\-_]*[0-9A-Za-z]+)?|B[ỘO]\s*CHIA\s*GAS(?:[\s\-_]*[0-9A-Za-z]+)?|CHIA\s*GAS(?:[\s\-_]*[0-9A-Za-z]+)?)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex OilTrapRegex = new Regex(
            @"\b(OIL\s*TRAP|B[ẪA]Y\s*D[ẦA]U)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex CondPumpRegex = new Regex(
            @"\b(COND(?:ENSATE)?\s*PUMP|DRAIN\s*PUMP|B[ƠO]M\s*N[ƯU][ỚO]C\s*NG[ƯU]NG)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static void ResolveEntityColor(
            Entity ent, Dictionary<string, Autodesk.AutoCAD.Colors.Color> layerColorCache, TakeoffItem item)
        {
            try
            {
                Autodesk.AutoCAD.Colors.Color col = ent.Color;
                if (col == null || col.IsByLayer)
                {
                    Autodesk.AutoCAD.Colors.Color layCol;
                    if (layerColorCache.TryGetValue(ent.Layer ?? "", out layCol) && layCol != null)
                    {
                        col = layCol;
                    }
                }
                if (col != null)
                {
                    item.ColorAci = col.ColorIndex;
                    System.Drawing.Color rgb = col.ColorValue;
                    item.ColorR = rgb.R;
                    item.ColorG = rgb.G;
                    item.ColorB = rgb.B;
                }
            }
            catch { }
        }

        private static void TryCollectEquipmentAndGrilleHints(
            Entity ent, Transaction tr, TakeoffConfig cfg, double pad, double scaleToMm,
            List<EquipmentHint> equipHints, List<GrilleHint> grilleHints,
            List<HvacAccessoryCandidate> accessoryTexts, List<BlockHint> allSceneBlocks)
        {
            BlockReference br = ent as BlockReference;
            if (br != null)
            {
                if (cfg.UseWindowSelection && !IsPointInExpandedWindow(br.Position, cfg.WindowMin, cfg.WindowMax, pad)) return;
                string bName = br.Name ?? "";
                try
                {
                    if (br.IsDynamicBlock && !br.DynamicBlockTableRecord.IsNull)
                    {
                        BlockTableRecord btr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                        if (btr != null) bName = btr.Name ?? bName;
                    }
                }
                catch { }

                Point3d centerPt = br.Position;
                Extents3d ext = new Extents3d();
                bool hasExt = false;
                try
                {
                    ext = br.GeometricExtents;
                    hasExt = true;
                    centerPt = MidPoint(ext.MinPoint, ext.MaxPoint);
                }
                catch { }

                EntityShapeKind bKind = ClassifyHvacBlockKind(bName, cfg);
                if (bKind == EntityShapeKind.AirTerminal || bKind == EntityShapeKind.AirDamper ||
                    bKind == EntityShapeKind.Silencer || bKind == EntityShapeKind.FlexConnector ||
                    bKind == EntityShapeKind.HvacEquipment || bKind == EntityShapeKind.RefnetJoint ||
                    bKind == EntityShapeKind.CondensatePump || bKind == EntityShapeKind.OilTrap ||
                    !bName.StartsWith("*"))
                {
                    BlockHint bh = new BlockHint();
                    bh.ObjectId = br.ObjectId;
                    bh.Handle = br.Handle.ToString();
                    bh.Name = bName;
                    bh.Layer = br.Layer;
                    bh.Position = br.Position;
                    bh.Center = centerPt;
                    bh.Kind = bKind;
                    allSceneBlocks.Add(bh);
                }

                string up = bName.ToUpperInvariant();
                bool isEquipByName = up.Contains("FCU") || up.Contains("AHU") || up.Contains("FXSQ") ||
                                     up.Contains("FXDQ") || up.Contains("FXMQ") || up.Contains("INDOOR") ||
                                     up.Contains("PAU") || up.Contains("FAU") || up.Contains("ACU") ||
                                     up.Contains("FAN") || up.Contains("UNIT");

                bool isLargeHvacBlock = false;
                if (hasExt)
                {
                    double bw = (ext.MaxPoint.X - ext.MinPoint.X) * scaleToMm;
                    double bhSize = (ext.MaxPoint.Y - ext.MinPoint.Y) * scaleToMm;
                    double maxSide = Math.Max(bw, bhSize);
                    double minSide = Math.Min(bw, bhSize);
                    if (maxSide >= 450.0 && maxSide <= 3500.0 && minSide >= 250.0 && minSide <= 2200.0)
                    {
                        isLargeHvacBlock = true;
                    }
                }

                if (isEquipByName || isLargeHvacBlock)
                {
                    EquipmentHint eh = new EquipmentHint();
                    eh.Name = bName;
                    eh.RotationRad = br.Rotation;
                    eh.HasRotation = true;
                    eh.HasBounds = hasExt;
                    if (hasExt)
                    {
                        eh.MinPoint = ext.MinPoint;
                        eh.MaxPoint = ext.MaxPoint;
                        eh.Center = centerPt;
                    }
                    else
                    {
                        eh.Center = br.Position;
                    }
                    equipHints.Add(eh);
                }
                return;
            }

            // Collect FCU/AHU/kW text labels, SAG/RAG grille labels, and VCD/FD/MFD damper labels
            string raw = null;
            Point3d pos = Point3d.Origin;
            DBText dbt = ent as DBText;
            if (dbt != null)
            {
                raw = dbt.TextString;
                pos = dbt.Position;
                try { Extents3d ex = dbt.GeometricExtents; pos = MidPoint(ex.MinPoint, ex.MaxPoint); } catch { }
            }
            else
            {
                MText mt = ent as MText;
                if (mt != null)
                {
                    raw = mt.Contents;
                    pos = mt.Location;
                    try { Extents3d ex = mt.GeometricExtents; pos = MidPoint(ex.MinPoint, ex.MaxPoint); } catch { }
                }
            }
            if (string.IsNullOrEmpty(raw)) return;
            if (cfg.UseWindowSelection && !IsPointInExpandedWindow(pos, cfg.WindowMin, cfg.WindowMax, pad)) return;

            string clean = TextSizeParser.CleanMText(raw);
            string upper = clean.ToUpperInvariant();
            bool insideWin = !cfg.UseWindowSelection ||
                             (pos.X >= cfg.WindowMin.X && pos.X <= cfg.WindowMax.X &&
                              pos.Y >= cfg.WindowMin.Y && pos.Y <= cfg.WindowMax.Y);

            if (upper.Contains("FCU") || upper.Contains("AHU") || upper.Contains("PAU") || upper.Contains("KW"))
            {
                EquipmentHint eh = new EquipmentHint();
                eh.Name = upper;
                eh.Center = pos;
                eh.HasBounds = false;
                eh.HasRotation = false;
                equipHints.Add(eh);
            }

            if (upper.StartsWith("SAG") || upper.StartsWith("SAD") || upper.Contains(" SAG") || upper.Contains(" SAD") ||
                upper.StartsWith("SA ") || upper.StartsWith("SA-"))
            {
                grilleHints.Add(new GrilleHint { Position = pos, IsSupply = true });
            }
            else if (upper.StartsWith("RAG") || upper.StartsWith("RAD") || upper.Contains(" RAG") || upper.Contains(" RAD") ||
                     upper.StartsWith("RA ") || upper.StartsWith("RA-"))
            {
                grilleHints.Add(new GrilleHint { Position = pos, IsSupply = false });
            }

            // Parse HVAC Air Terminal (SAG/RAG/SAD/RAD/SLD/EAG/EAL/FAL...)
            Match mTerm = AirTerminalRegex.Match(clean);
            if (mTerm.Success)
            {
                int qty = 1;
                if (mTerm.Groups["qty"].Success) int.TryParse(mTerm.Groups["qty"].Value, out qty);
                if (qty < 1 || qty > 20) qty = 1;
                string code = mTerm.Groups["code"].Value.ToUpperInvariant();
                string sizeNorm = NormalizeAccessorySize(mTerm.Groups["size"].Value);
                HvacAccessoryCandidate ac = new HvacAccessoryCandidate();
                ac.ObjectId = ent.ObjectId;
                ac.Handle = ent.Handle.ToString();
                ac.Layer = ent.Layer;
                ac.Position = pos;
                if (code == "EAL") ac.Kind = EntityShapeKind.ExhaustLouver;
                else if (code == "FAL" || code == "OAL") ac.Kind = EntityShapeKind.FreshAirLouver;
                else if (code == "LOUVER")
                {
                    ac.Kind = (upper.Contains("FRESH") || upper.Contains("TUOI") || upper.Contains("CAP"))
                        ? EntityShapeKind.FreshAirLouver
                        : EntityShapeKind.ExhaustLouver;
                }
                else ac.Kind = EntityShapeKind.AirTerminal;
                ac.CleanSpec = string.Format("{0} {1}", code, sizeNorm);
                ac.Quantity = qty;
                ac.RawText = clean;
                ac.InsideWindow = insideWin;
                accessoryTexts.Add(ac);
                return;
            }

            // Parse HVAC Air Damper (VCD / FD / MFD / MSFD / MD / NRD / OBD...)
            Match mDamp = AirDamperRegex.Match(clean);
            if (mDamp.Success)
            {
                int qty = 1;
                if (mDamp.Groups["qty"].Success) int.TryParse(mDamp.Groups["qty"].Value, out qty);
                if (qty < 1 || qty > 20) qty = 1;
                string code = mDamp.Groups["code"].Value.ToUpperInvariant();
                string sizeNorm = NormalizeAccessorySize(mDamp.Groups["size"].Value);
                HvacAccessoryCandidate ac = new HvacAccessoryCandidate();
                ac.ObjectId = ent.ObjectId;
                ac.Handle = ent.Handle.ToString();
                ac.Layer = ent.Layer;
                ac.Position = pos;
                ac.Kind = EntityShapeKind.AirDamper;
                ac.CleanSpec = string.Format("{0} {1}", code, sizeNorm);
                ac.Quantity = qty;
                ac.RawText = clean;
                ac.InsideWindow = insideWin;
                accessoryTexts.Add(ac);
                return;
            }

            // Parse Silencer / Attenuator
            Match mSil = SilencerRegex.Match(clean);
            if (mSil.Success)
            {
                int qty = 1;
                if (mSil.Groups["qty"].Success) int.TryParse(mSil.Groups["qty"].Value, out qty);
                if (qty < 1 || qty > 20) qty = 1;
                string sizeNorm = mSil.Groups["size"].Success ? NormalizeAccessorySize(mSil.Groups["size"].Value) : "";
                HvacAccessoryCandidate ac = new HvacAccessoryCandidate();
                ac.ObjectId = ent.ObjectId;
                ac.Handle = ent.Handle.ToString();
                ac.Layer = ent.Layer;
                ac.Position = pos;
                ac.Kind = EntityShapeKind.Silencer;
                ac.CleanSpec = string.IsNullOrEmpty(sizeNorm) ? "Tiêu âm" : ("ATT " + sizeNorm);
                ac.Quantity = qty;
                ac.RawText = clean;
                ac.InsideWindow = insideWin;
                accessoryTexts.Add(ac);
                return;
            }

            // Parse Refrigerant Refnet / Gas Distributor, Oil Trap & Condensate Pump
            if (cfg.SystemType == MepSystemType.RefAndCondensate)
            {
                Match mRef = RefnetRegex.Match(clean);
                if (mRef.Success)
                {
                    int qty = 1;
                    if (mRef.Groups["qty"].Success) int.TryParse(mRef.Groups["qty"].Value, out qty);
                    if (qty < 1 || qty > 20) qty = 1;
                    string code = Regex.Replace(mRef.Groups["code"].Value.Trim(), @"\s+", " ").ToUpperInvariant();
                    HvacAccessoryCandidate ac = new HvacAccessoryCandidate();
                    ac.ObjectId = ent.ObjectId;
                    ac.Handle = ent.Handle.ToString();
                    ac.Layer = ent.Layer;
                    ac.Position = pos;
                    ac.Kind = EntityShapeKind.RefnetJoint;
                    ac.CleanSpec = code;
                    ac.Quantity = qty;
                    ac.RawText = clean;
                    ac.InsideWindow = insideWin;
                    accessoryTexts.Add(ac);
                    return;
                }
                if (OilTrapRegex.IsMatch(clean))
                {
                    HvacAccessoryCandidate ac = new HvacAccessoryCandidate();
                    ac.ObjectId = ent.ObjectId;
                    ac.Handle = ent.Handle.ToString();
                    ac.Layer = ent.Layer;
                    ac.Position = pos;
                    ac.Kind = EntityShapeKind.OilTrap;
                    ac.CleanSpec = "Bẫy dầu";
                    ac.Quantity = 1;
                    ac.RawText = clean;
                    ac.InsideWindow = insideWin;
                    accessoryTexts.Add(ac);
                    return;
                }
                if (CondPumpRegex.IsMatch(clean))
                {
                    HvacAccessoryCandidate ac = new HvacAccessoryCandidate();
                    ac.ObjectId = ent.ObjectId;
                    ac.Handle = ent.Handle.ToString();
                    ac.Layer = ent.Layer;
                    ac.Position = pos;
                    ac.Kind = EntityShapeKind.CondensatePump;
                    ac.CleanSpec = "Bơm nước ngưng";
                    ac.Quantity = 1;
                    ac.RawText = clean;
                    ac.InsideWindow = insideWin;
                    accessoryTexts.Add(ac);
                    return;
                }
            }
        }

        private static string NormalizeAccessorySize(string rawSize)
        {
            if (string.IsNullOrEmpty(rawSize)) return "";
            string s = Regex.Replace(rawSize, @"\s+", "").ToUpperInvariant();
            s = s.Replace("%%C", "Ø").Replace("Φ", "Ø").Replace("×", "x").Replace("*", "x").Replace("X", "x");
            if (s.StartsWith("D") && s.Length > 1 && char.IsDigit(s[1]))
            {
                s = "Ø" + s.Substring(1);
            }
            return s;
        }

        private static void ClassifyEndCaps(List<TakeoffItem> items, double scaleToMm)
        {
            foreach (TakeoffItem item in items)
            {
                if (!item.IsRectangle || item.ShapeKind != EntityShapeKind.Straight) continue;
                double shortSide = Math.Min(item.RectEdge1Mm, item.RectEdge2Mm);
                double longSide = Math.Max(item.RectEdge1Mm, item.RectEdge2Mm);
                // Very short cap rectangle (depth <= 100mm, width >= 150mm, aspect >= 2.2)
                if (shortSide <= 105.0 && longSide >= 150.0 && (longSide / Math.Max(1.0, shortSide)) >= 2.2)
                {
                    item.ShapeKind = EntityShapeKind.EndCap;
                    item.GeomWidthMm = longSide;
                    item.GeomLengthMm = shortSide;
                    if (item.WidthMm <= 0) item.WidthMm = Math.Round(longSide, 0);
                }
            }
        }

        // =========================================================================
        // AIRFLOW ARROW & WEATHER LOUVER CLASSIFIER (Exhaust Louver vs Fresh Air Louver)
        // Arrow pointing OUTWARD (away from duct) -> "Louver gió thải"
        // Arrow pointing INWARD (into duct)       -> "Louver gió tươi"
        // =========================================================================
        private static void TryCollectAirflowArrowHint(
            Entity ent, Transaction tr, TakeoffConfig cfg, double pad, double scaleToMm,
            List<AirflowArrowHint> arrowHints, Dictionary<ObjectId, AirflowArrowHint> blockInternalArrows)
        {
            if (ent == null) return;
            if (cfg.UseWindowSelection)
            {
                try
                {
                    Extents3d ex = ent.GeometricExtents;
                    Point3d c = MidPoint(ex.MinPoint, ex.MaxPoint);
                    if (!IsPointInExpandedWindow(c, cfg.WindowMin, cfg.WindowMax, pad)) return;
                }
                catch { }
            }

            // 1. Direct entity in ModelSpace (Solid / Tapered Polyline / Triangle Polyline / Hatch)
            AirflowArrowHint direct = TryExtractArrowFromEntity(ent, Matrix3d.Identity, scaleToMm);
            if (direct != null)
            {
                direct.ObjectId = ent.ObjectId;
                arrowHints.Add(direct);
                return;
            }

            // 2. BlockReference: inspect internal geometry (either Louver block containing its arrow, or standalone arrow block)
            BlockReference br = ent as BlockReference;
            if (br != null && !br.BlockTableRecord.IsNull)
            {
                try
                {
                    string bName = br.Name ?? "";
                    if (br.IsDynamicBlock && !br.DynamicBlockTableRecord.IsNull)
                    {
                        BlockTableRecord dynBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                        if (dynBtr != null) bName = dynBtr.Name ?? bName;
                    }
                    string up = bName.ToUpperInvariant();
                    bool isLouverBlk = up.Contains("LOUV") || up.Contains("EAL") || up.Contains("FAL") || up.Contains("OAL");

                    // Only inspect reasonably sized blocks (avoid scanning huge architectural xref/floorplan blocks)
                    Extents3d bext = br.GeometricExtents;
                    double bw = (bext.MaxPoint.X - bext.MinPoint.X) * scaleToMm;
                    double bh = (bext.MaxPoint.Y - bext.MinPoint.Y) * scaleToMm;
                    if (!isLouverBlk && Math.Max(bw, bh) > 2500.0) return;

                    BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (btr == null) return;

                    Matrix3d xform = br.BlockTransform;
                    int scanned = 0;
                    foreach (ObjectId subId in btr)
                    {
                        if (++scanned > 120) break;
                        if (subId.IsErased) continue;
                        Entity sub = tr.GetObject(subId, OpenMode.ForRead) as Entity;
                        if (sub == null) continue;
                        AirflowArrowHint subArrow = TryExtractArrowFromEntity(sub, xform, scaleToMm);
                        if (subArrow != null)
                        {
                            subArrow.ObjectId = br.ObjectId;
                            if (isLouverBlk)
                            {
                                blockInternalArrows[br.ObjectId] = subArrow;
                            }
                            else
                            {
                                arrowHints.Add(subArrow);
                            }
                            break;
                        }
                    }
                }
                catch { }
            }
        }

        private static AirflowArrowHint TryExtractArrowFromEntity(Entity ent, Matrix3d xform, double scaleToMm)
        {
            // A. 2D Solid triangle arrowhead
            Solid sol = ent as Solid;
            if (sol != null)
            {
                List<Point3d> pts = new List<Point3d>();
                for (int i = 0; i < 4; i++)
                {
                    Point3d p = sol.GetPointAt((short)i).TransformBy(xform);
                    bool dup = false;
                    foreach (Point3d q in pts)
                    {
                        if (q.DistanceTo(p) * scaleToMm < 2.0) { dup = true; break; }
                    }
                    if (!dup) pts.Add(p);
                }
                if (pts.Count == 3)
                {
                    return BuildArrowFromTriangle(pts[0], pts[1], pts[2], scaleToMm);
                }
                return null;
            }

            // B. Polyline: either tapered arrow segment (StartWidth != EndWidth) OR closed 3-vertex triangle
            Polyline pl = ent as Polyline;
            if (pl != null && pl.NumberOfVertices >= 2 && pl.NumberOfVertices <= 24)
            {
                // B1. Tapered arrow segment (e.g. zigzag stem ending with wide->0 arrowhead!)
                int segCount = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
                for (int i = 0; i < segCount; i++)
                {
                    double w0 = pl.GetStartWidthAt(i) * scaleToMm;
                    double w1 = pl.GetEndWidthAt(i) * scaleToMm;
                    Point3d p0 = pl.GetPoint3dAt(i).TransformBy(xform);
                    Point3d p1 = pl.GetPoint3dAt((i + 1) % pl.NumberOfVertices).TransformBy(xform);
                    double lenMm = p0.DistanceTo(p1) * scaleToMm;
                    if (lenMm < 35.0 || lenMm > 1400.0) continue;

                    if (w0 >= 15.0 && w1 <= w0 * 0.35)
                    {
                        Vector2d dir = new Vector2d(p1.X - p0.X, p1.Y - p0.Y);
                        if (dir.Length > 1e-6)
                        {
                            return new AirflowArrowHint { Tip = p1, Center = MidPoint(p0, p1), Dir = dir.GetNormal() };
                        }
                    }
                    else if (w1 >= 15.0 && w0 <= w1 * 0.35)
                    {
                        Vector2d dir = new Vector2d(p0.X - p1.X, p0.Y - p1.Y);
                        if (dir.Length > 1e-6)
                        {
                            return new AirflowArrowHint { Tip = p0, Center = MidPoint(p0, p1), Dir = dir.GetNormal() };
                        }
                    }
                }

                // B2. Closed 3-vertex triangle arrowhead
                if (pl.Closed || pl.GetPoint3dAt(0).DistanceTo(pl.GetPoint3dAt(pl.NumberOfVertices - 1)) * scaleToMm < 3.0)
                {
                    List<Point3d> pts = new List<Point3d>();
                    for (int i = 0; i < pl.NumberOfVertices; i++)
                    {
                        Point3d p = pl.GetPoint3dAt(i).TransformBy(xform);
                        bool dup = false;
                        foreach (Point3d q in pts)
                        {
                            if (q.DistanceTo(p) * scaleToMm < 2.0) { dup = true; break; }
                        }
                        if (!dup) pts.Add(p);
                    }
                    if (pts.Count == 3)
                    {
                        return BuildArrowFromTriangle(pts[0], pts[1], pts[2], scaleToMm);
                    }
                }
                return null;
            }

            // C. Solid Hatch triangular arrowhead
            Hatch hatch = ent as Hatch;
            if (hatch != null && hatch.NumberOfLoops == 1)
            {
                try
                {
                    HatchLoop loop = hatch.GetLoopAt(0);
                    if (loop != null && loop.IsPolyline && loop.Polyline != null)
                    {
                        List<Point3d> pts = new List<Point3d>();
                        foreach (BulgeVertex bv in loop.Polyline)
                        {
                            Point3d p = new Point3d(bv.Vertex.X, bv.Vertex.Y, 0).TransformBy(xform);
                            bool dup = false;
                            foreach (Point3d q in pts)
                            {
                                if (q.DistanceTo(p) * scaleToMm < 2.0) { dup = true; break; }
                            }
                            if (!dup) pts.Add(p);
                        }
                        if (pts.Count == 3)
                        {
                            return BuildArrowFromTriangle(pts[0], pts[1], pts[2], scaleToMm);
                        }
                    }
                }
                catch { }
            }

            return null;
        }

        private static AirflowArrowHint BuildArrowFromTriangle(Point3d a, Point3d b, Point3d c, double scaleToMm)
        {
            double sab = a.DistanceTo(b) * scaleToMm;
            double sbc = b.DistanceTo(c) * scaleToMm;
            double sca = c.DistanceTo(a) * scaleToMm;
            double maxS = Math.Max(sab, Math.Max(sbc, sca));
            double minS = Math.Min(sab, Math.Min(sbc, sca));
            if (maxS < 35.0 || maxS > 1400.0 || minS < 12.0) return null;

            Point3d tip, b1, b2;
            if (sab <= sbc && sab <= sca) { tip = c; b1 = a; b2 = b; }
            else if (sbc <= sab && sbc <= sca) { tip = a; b1 = b; b2 = c; }
            else { tip = b; b1 = c; b2 = a; }

            Point3d baseMid = MidPoint(b1, b2);
            double heightMm = tip.DistanceTo(baseMid) * scaleToMm;
            double baseMm = b1.DistanceTo(b2) * scaleToMm;
            // Arrowhead triangle is elongated (height >= 1.15 * base) and roughly symmetric
            double leg1 = tip.DistanceTo(b1);
            double leg2 = tip.DistanceTo(b2);
            if (heightMm < baseMm * 1.15) return null;
            if (Math.Abs(leg1 - leg2) > Math.Max(leg1, leg2) * 0.28) return null;

            Vector2d dir = new Vector2d(tip.X - baseMid.X, tip.Y - baseMid.Y);
            if (dir.Length < 1e-6) return null;
            return new AirflowArrowHint
            {
                Tip = tip,
                Center = MidPoint(tip, baseMid),
                Dir = dir.GetNormal()
            };
        }

        private static void ClassifyWeatherLouvers(
            List<TakeoffItem> items, List<AirflowArrowHint> arrowHints,
            Dictionary<ObjectId, AirflowArrowHint> blockInternalArrows, TakeoffConfig cfg, double scaleToMm)
        {
            double ductSearchUnits = 1600.0 / scaleToMm;
            double arrowSearchUnits = 2400.0 / scaleToMm;

            // Collect straight ducts for outward-direction reference
            List<TakeoffItem> ducts = new List<TakeoffItem>();
            foreach (TakeoffItem it in items)
            {
                if (it.ShapeKind == EntityShapeKind.Straight ||
                    it.ShapeKind == EntityShapeKind.PipeLine ||
                    it.ShapeKind == EntityShapeKind.FlexDuct)
                {
                    if (it.GeomLengthMm >= 180.0 || it.LengthM >= 0.18)
                    {
                        ducts.Add(it);
                    }
                }
            }

            // Step 1: Detect raw-drawn (non-Block) Louver clusters:
            // A shallow wall-frame rectangle (EndCap or short Straight) sitting at a duct end with an airflow arrow directly outside it!
            foreach (TakeoffItem it in items)
            {
                if (it.ShapeKind != EntityShapeKind.EndCap && !(it.IsRectangle && it.ShapeKind == EntityShapeKind.Straight)) continue;
                double shortSide = Math.Min(it.RectEdge1Mm, it.RectEdge2Mm);
                double longSide = Math.Max(it.RectEdge1Mm, it.RectEdge2Mm);
                if (longSide < 280.0 || longSide > 3200.0 || shortSide < 55.0 || shortSide > 550.0) continue;
                if (longSide / Math.Max(1.0, shortSide) < 1.35) continue;

                // Must have a nearby airflow arrow aligned along the louver's normal axis
                AirflowArrowHint nearArrow = FindNearestArrow(it.CenterPoint, arrowHints, arrowSearchUnits);
                if (nearArrow == null) continue;

                double normalAng = (it.RectEdge1Mm <= it.RectEdge2Mm) ? it.RectAngle1Rad : it.RectAngle2Rad;
                Vector2d normVec = new Vector2d(Math.Cos(normalAng), Math.Sin(normalAng));
                if (Math.Abs(nearArrow.Dir.DotProduct(normVec)) < 0.75) continue;

                // Must also be near a duct end
                TakeoffItem nearDuct = FindNearestDuct(it, ducts, ductSearchUnits);
                if (nearDuct == null) continue;

                it.ShapeKind = EntityShapeKind.ExhaustLouver; // refined in Step 2 using arrow direction!
                if (string.IsNullOrEmpty(it.SizeSpec) || it.SizeSpec.EndsWith("*"))
                {
                    if (!string.IsNullOrEmpty(nearDuct.SizeSpec)) it.SizeSpec = "Louver " + nearDuct.SizeSpec;
                    else it.SizeSpec = string.Format("Louver {0:0}x{1:0}", longSide, cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 300);
                }
            }

            // Step 2: Classify every Louver item as ExhaustLouver ("Louver gió thải") vs FreshAirLouver ("Louver gió tươi")
            // AND absorb nearby loose arrow/frame entities so the whole cluster counts as 1 Louver!
            HashSet<TakeoffItem> absorbed = new HashSet<TakeoffItem>();
            HashSet<ObjectId> absorbedArrowIds = new HashSet<ObjectId>();

            foreach (TakeoffItem lv in items)
            {
                if (lv.ShapeKind != EntityShapeKind.ExhaustLouver && lv.ShapeKind != EntityShapeKind.FreshAirLouver) continue;

                // Ensure valid CenterPoint from bounds if Block insertion point was offset
                if (lv.HasValidBounds)
                {
                    lv.CenterPoint = MidPoint(lv.MinPoint, lv.MaxPoint);
                }

                TakeoffItem nearDuct = FindNearestDuct(lv, ducts, ductSearchUnits);

                AirflowArrowHint arrow = null;
                bool isInternalArrow = false;
                if (blockInternalArrows.TryGetValue(lv.ObjectId, out arrow))
                {
                    isInternalArrow = true;
                }
                else
                {
                    arrow = FindNearestArrow(lv.CenterPoint, arrowHints, arrowSearchUnits);
                }

                if (arrow != null && nearDuct != null)
                {
                    Vector2d outward = new Vector2d(lv.CenterPoint.X - nearDuct.CenterPoint.X, lv.CenterPoint.Y - nearDuct.CenterPoint.Y);
                    if (outward.Length > 1e-3)
                    {
                        outward = outward.GetNormal();
                        double dot = arrow.Dir.DotProduct(outward);
                        if (dot >= 0.25)
                        {
                            lv.ShapeKind = EntityShapeKind.ExhaustLouver;
                            lv.StatusNote = "Louver gió thải (mũi tên hướng ra ngoài)";
                        }
                        else if (dot <= -0.25)
                        {
                            lv.ShapeKind = EntityShapeKind.FreshAirLouver;
                            lv.StatusNote = "Louver gió tươi (mũi tên hướng vào trong)";
                        }
                    }

                    if (!isInternalArrow && !arrow.ObjectId.IsNull && arrow.ObjectId != lv.ObjectId)
                    {
                        if (!lv.ChildObjectIds.Contains(arrow.ObjectId))
                        {
                            lv.ChildObjectIds.Add(arrow.ObjectId);
                        }
                        absorbedArrowIds.Add(arrow.ObjectId);
                    }
                }
                else
                {
                    // Fallback when no arrow found: check block name & layer name
                    string comb = ((lv.SizeSpec ?? "") + " " + (lv.Layer ?? "")).ToUpperInvariant();
                    if (comb.Contains("FAL") || comb.Contains("OAL") || comb.Contains("FRESH") ||
                        comb.Contains("TUOI") || comb.Contains("M-F-") || comb.Contains("SUPPLY"))
                    {
                        lv.ShapeKind = EntityShapeKind.FreshAirLouver;
                        lv.StatusNote = "Louver gió tươi (theo tên Block/Layer)";
                    }
                    else
                    {
                        lv.ShapeKind = EntityShapeKind.ExhaustLouver;
                        lv.StatusNote = "Louver gió thải (theo tên Block/Layer)";
                    }
                }

                // Enrich generic Louver block name with connected duct size if available
                if (nearDuct != null && !string.IsNullOrEmpty(nearDuct.SizeSpec) && !nearDuct.SizeSpec.Contains("Chưa rõ"))
                {
                    string spUp = (lv.SizeSpec ?? "").ToUpperInvariant();
                    if (!Regex.IsMatch(spUp, @"\d{3}\s*[X×]\s*\d{3}") && !spUp.Contains("Ø"))
                    {
                        lv.SizeSpec = string.Format("{0} ({1})", lv.SizeSpec, nearDuct.SizeSpec.Replace("*", ""));
                    }
                }

                lv.Status = MatchStatus.MatchedExact;

                // Absorb any small stray arrow/blade/frame entities belonging to this louver cluster
                double clusterPad = (arrow != null ? lv.CenterPoint.DistanceTo(arrow.Tip) + (180.0 / scaleToMm) : (350.0 / scaleToMm));
                foreach (TakeoffItem other in items)
                {
                    if (object.ReferenceEquals(other, lv) || absorbed.Contains(other)) continue;
                    if (other.ShapeKind == EntityShapeKind.ExhaustLouver || other.ShapeKind == EntityShapeKind.FreshAirLouver) continue;
                    if (object.ReferenceEquals(other, nearDuct)) continue;

                    if (absorbedArrowIds.Contains(other.ObjectId))
                    {
                        absorbed.Add(other);
                        continue;
                    }

                    // Absorb short zigzag/blade lines or sub-rectangles inside the louver frame
                    if ((other.ShapeKind == EntityShapeKind.PipeLine || other.ShapeKind == EntityShapeKind.CustomPolygon || other.ShapeKind == EntityShapeKind.EndCap) &&
                        other.GeomLengthMm <= 1600.0 && other.CenterPoint.DistanceTo(lv.CenterPoint) <= clusterPad)
                    {
                        bool insideLouverBox = lv.HasValidBounds && other.HasValidBounds &&
                            other.MinPoint.X >= lv.MinPoint.X - (60.0 / scaleToMm) &&
                            other.MaxPoint.X <= lv.MaxPoint.X + (60.0 / scaleToMm) &&
                            other.MinPoint.Y >= lv.MinPoint.Y - (60.0 / scaleToMm) &&
                            other.MaxPoint.Y <= lv.MaxPoint.Y + (60.0 / scaleToMm);
                        bool nearArrowTip = (arrow != null && other.CenterPoint.DistanceTo(arrow.Center) <= 500.0 / scaleToMm);

                        if (insideLouverBox || nearArrowTip)
                        {
                            if (!lv.ChildObjectIds.Contains(other.ObjectId)) lv.ChildObjectIds.Add(other.ObjectId);
                            absorbed.Add(other);
                        }
                    }
                }
            }

            if (absorbed.Count > 0)
            {
                items.RemoveAll(delegate(TakeoffItem x) { return absorbed.Contains(x); });
            }
        }

        private static AirflowArrowHint FindNearestArrow(Point3d center, List<AirflowArrowHint> arrows, double maxDistUnits)
        {
            AirflowArrowHint best = null;
            double bestD = maxDistUnits;
            foreach (AirflowArrowHint a in arrows)
            {
                double d = center.DistanceTo(a.Center);
                if (d < bestD)
                {
                    bestD = d;
                    best = a;
                }
            }
            return best;
        }

        private static TakeoffItem FindNearestDuct(TakeoffItem target, List<TakeoffItem> ducts, double maxDistUnits)
        {
            TakeoffItem best = null;
            double bestD = maxDistUnits;
            foreach (TakeoffItem d in ducts)
            {
                if (object.ReferenceEquals(d, target)) continue;
                double gap = BoundingBoxGap(target, d);
                if (gap < bestD)
                {
                    bestD = gap;
                    best = d;
                }
            }
            return best;
        }

        private static void MergeHvacGrillesDampersAndAccessories(
            List<TakeoffItem> items, List<HvacAccessoryCandidate> accessoryTexts,
            List<BlockHint> allSceneBlocks, TakeoffConfig cfg, double scaleToMm)
        {
            double matchBlockRadiusUnits = 1100.0 / scaleToMm;
            HashSet<ObjectId> existingBlockIds = new HashSet<ObjectId>();
            foreach (TakeoffItem it in items)
            {
                if (!it.ObjectId.IsNull) existingBlockIds.Add(it.ObjectId);
            }

            // Step 1: Enrich existing Block items already collected on selected layers using nearest Grille/Damper text
            foreach (TakeoffItem it in items)
            {
                if (it.SourceEntityType != "BLOCK") continue;
                HvacAccessoryCandidate bestText = null;
                double bestDist = matchBlockRadiusUnits;

                foreach (HvacAccessoryCandidate ac in accessoryTexts)
                {
                    if (ac.Consumed) continue;
                    // If block already has a known kind, prefer matching kind
                    if ((it.ShapeKind == EntityShapeKind.AirTerminal || it.ShapeKind == EntityShapeKind.AirDamper) &&
                        it.ShapeKind != ac.Kind)
                    {
                        continue;
                    }
                    double d = it.CenterPoint.DistanceTo(ac.Position);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestText = ac;
                    }
                }

                if (bestText != null)
                {
                    it.ShapeKind = bestText.Kind;
                    it.SizeSpec = bestText.CleanSpec;
                    it.MatchedText = bestText.RawText;
                    it.Status = MatchStatus.MatchedExact;
                    it.StatusNote = string.Format("Gắn nhãn {0} từ Text '{1}'", it.ShapeKindLabel, bestText.RawText);
                    // If text says "2xRAG 600x600", keep qty=1 on this block if another block exists nearby; otherwise mark consumed
                    bestText.Quantity--;
                    if (bestText.Quantity <= 0) bestText.Consumed = true;
                }
            }

            // Step 2: For remaining unconsumed Grille/Damper/Silencer texts inside scan window ->
            // bind to real scene Block (even if on another layer!) or directly to the text annotation so nothing is missed!
            foreach (HvacAccessoryCandidate ac in accessoryTexts)
            {
                if (ac.Consumed || !ac.InsideWindow) continue;
                int qtyLeft = Math.Max(1, ac.Quantity);

                // Try finding closest matching scene block not yet in items
                BlockHint bestBh = null;
                double bestDist = matchBlockRadiusUnits;
                foreach (BlockHint bh in allSceneBlocks)
                {
                    if (bh.Used || existingBlockIds.Contains(bh.ObjectId)) continue;
                    if (bh.Kind != ac.Kind && bh.Kind != EntityShapeKind.BlockItem) continue;
                    double d = bh.Center.DistanceTo(ac.Position);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestBh = bh;
                    }
                }

                TakeoffItem accItem = new TakeoffItem();
                accItem.SystemLabel = cfg.SystemLabel;
                accItem.MaterialName = cfg.MaterialName;
                accItem.ShapeKind = ac.Kind;
                accItem.SizeSpec = ac.CleanSpec;
                accItem.Quantity = qtyLeft;
                accItem.MatchedText = ac.RawText;
                accItem.Status = MatchStatus.MatchedExact;

                if (bestBh != null)
                {
                    bestBh.Used = true;
                    existingBlockIds.Add(bestBh.ObjectId);
                    accItem.ObjectId = bestBh.ObjectId;
                    accItem.Handle = bestBh.Handle;
                    accItem.Layer = bestBh.Layer;
                    accItem.SourceEntityType = "BLOCK";
                    accItem.CenterPoint = bestBh.Center;
                    accItem.StartPoint = bestBh.Center;
                    accItem.EndPoint = bestBh.Center;
                    accItem.ChildObjectIds.Add(ac.ObjectId);
                    accItem.StatusNote = string.Format("Tự nhận diện {0} ({1} + Block {2})", accItem.ShapeKindLabel, ac.CleanSpec, bestBh.Name);
                }
                else
                {
                    accItem.ObjectId = ac.ObjectId;
                    accItem.Handle = ac.Handle;
                    accItem.Layer = ac.Layer;
                    accItem.SourceEntityType = "TEXT_TAG";
                    accItem.CenterPoint = ac.Position;
                    accItem.StartPoint = ac.Position;
                    accItem.EndPoint = ac.Position;
                    accItem.StatusNote = string.Format("Tự nhận diện {0} từ nhãn '{1}' (SL={2})", accItem.ShapeKindLabel, ac.RawText, qtyLeft);
                }

                items.Add(accItem);
                ac.Consumed = true;
            }
        }

        private static readonly double[] StandardCopperDiaMm = new double[]
        {
            6.35, 6.4, 9.5, 9.52, 12.7, 15.88, 15.9, 19.05, 19.1, 22.2, 22.22, 25.4, 28.58, 28.6, 31.8, 34.9, 34.92, 38.1, 41.28, 41.3, 44.5, 53.98, 54.0
        };

        private static bool IsCopperDiameter(double d)
        {
            if (d <= 0 || d > 55.0) return false;
            for (int i = 0; i < StandardCopperDiaMm.Length; i++)
            {
                if (Math.Abs(d - StandardCopperDiaMm[i]) <= 0.35) return true;
            }
            return false;
        }

        private static void ClassifyRefAndCondensateEntities(
            List<TakeoffItem> items, List<HvacAccessoryCandidate> accessoryTexts,
            List<BlockHint> allSceneBlocks, TakeoffConfig cfg, double scaleToMm)
        {
            string matLower = (cfg.MaterialName ?? "").ToLowerInvariant();
            bool forceCondensate = (matLower.Contains("ngưng") || matLower.Contains("drain")) && !matLower.Contains("gas") && !matLower.Contains("đồng");
            bool forceGas = (matLower.Contains("gas") || matLower.Contains("đồng")) && !matLower.Contains("ngưng");

            // 1. Classify straight/pipe lines into CopperGasPipe vs CondensatePipe, and small polygons touching gas pipes as RefnetJoint
            List<TakeoffItem> gasPipes = new List<TakeoffItem>();
            foreach (TakeoffItem it in items)
            {
                if (it.Status == MatchStatus.FromHtriBlock || it.Status == MatchStatus.FromNttLibrary) continue;

                string layUp = (it.Layer ?? "").ToUpperInvariant();
                string specUp = (it.SizeSpec ?? "").ToUpperInvariant();
                string txtUp = (it.MatchedText ?? "").ToUpperInvariant();

                bool layerSaysCond = layUp.Contains("NGUNG") || layUp.Contains("DRAIN") || layUp.Contains("COND") ||
                                     layUp.Contains("UPVC") || layUp.Contains("PVC") || Regex.IsMatch(layUp, @"(?:^|[-_\s])CD(?:$|[-_\s])");
                bool layerSaysGas = layUp.Contains("GAS") || layUp.Contains("REF") || layUp.Contains("VRV") ||
                                    layUp.Contains("VRF") || layUp.Contains("COPPER") || Regex.IsMatch(layUp, @"(?:^|[-_\s])CU(?:$|[-_\s])");
                bool textSaysCond = txtUp.Contains("NGUNG") || txtUp.Contains("DRAIN") || txtUp.Contains("PVC") ||
                                    specUp.StartsWith("DN") || Regex.IsMatch(txtUp, @"\bCD\b");
                bool textSaysGas = specUp.Contains("/") || txtUp.Contains("GAS") || txtUp.Contains("CU") ||
                                   txtUp.Contains("VRV") || txtUp.Contains("VRF") || IsCopperDiameter(it.DiameterMm);

                if (it.ShapeKind == EntityShapeKind.PipeLine || it.ShapeKind == EntityShapeKind.Straight)
                {
                    bool isCond = false;
                    if (forceCondensate) isCond = true;
                    else if (forceGas) isCond = false;
                    else if (layerSaysCond || (textSaysCond && !textSaysGas)) isCond = true;
                    else if (layerSaysGas || textSaysGas) isCond = false;
                    else isCond = (it.DiameterMm >= 20.0 && Math.Abs(it.DiameterMm - Math.Round(it.DiameterMm)) < 0.05 && !IsCopperDiameter(it.DiameterMm));

                    it.ShapeKind = isCond ? EntityShapeKind.CondensatePipe : EntityShapeKind.CopperGasPipe;
                    if (it.ShapeKind == EntityShapeKind.CopperGasPipe)
                    {
                        gasPipes.Add(it);
                    }
                }
                else if (!forceCondensate &&
                         (it.ShapeKind == EntityShapeKind.CustomPolygon || it.ShapeKind == EntityShapeKind.Reducer ||
                          it.ShapeKind == EntityShapeKind.ShoeTap || it.ShapeKind == EntityShapeKind.TeeOrCross))
                {
                    // Small triangle/Y/trapezoid symbol (<= 320mm) on gas layer -> Refnet Joint!
                    double maxDim = Math.Max(it.GeomLengthMm, Math.Max(it.GeomWidthMm, it.GeomWidth2Mm));
                    if (it.HasValidBounds)
                    {
                        double bw = (it.MaxPoint.X - it.MinPoint.X) * scaleToMm;
                        double bh = (it.MaxPoint.Y - it.MinPoint.Y) * scaleToMm;
                        maxDim = Math.Max(maxDim, Math.Max(bw, bh));
                    }
                    if (maxDim > 0 && maxDim <= 340.0 && !layerSaysCond)
                    {
                        it.ShapeKind = EntityShapeKind.RefnetJoint;
                        if (string.IsNullOrEmpty(it.SizeSpec) || it.SizeSpec.EndsWith("*"))
                        {
                            it.SizeSpec = "Bộ chia gas (Refnet)";
                        }
                        it.Status = MatchStatus.MatchedExact;
                        it.StatusNote = "Nhận diện ký hiệu Bộ chia gas (Refnet)";
                    }
                }
            }

            // 2. Match Refnet / OilTrap / CondensatePump texts to existing Blocks or scene Blocks or directly as tags
            double matchRadiusUnits = 900.0 / scaleToMm;
            HashSet<ObjectId> existingIds = new HashSet<ObjectId>();
            foreach (TakeoffItem it in items)
            {
                if (!it.ObjectId.IsNull) existingIds.Add(it.ObjectId);
            }

            // 2a. Enrich existing Refnet / Block items with nearest Refnet model text (e.g. KHRQ22M20T)
            foreach (TakeoffItem it in items)
            {
                if (it.ShapeKind != EntityShapeKind.RefnetJoint && it.ShapeKind != EntityShapeKind.BlockItem) continue;
                HvacAccessoryCandidate bestAc = null;
                double bestD = matchRadiusUnits;
                foreach (HvacAccessoryCandidate ac in accessoryTexts)
                {
                    if (ac.Consumed) continue;
                    if (it.ShapeKind == EntityShapeKind.RefnetJoint && ac.Kind != EntityShapeKind.RefnetJoint) continue;
                    double d = it.CenterPoint.DistanceTo(ac.Position);
                    if (d < bestD)
                    {
                        bestD = d;
                        bestAc = ac;
                    }
                }
                if (bestAc != null)
                {
                    it.ShapeKind = bestAc.Kind;
                    it.SizeSpec = bestAc.CleanSpec;
                    it.MatchedText = bestAc.RawText;
                    it.Status = MatchStatus.MatchedExact;
                    it.StatusNote = string.Format("Nhận diện {0} từ nhãn '{1}'", it.ShapeKindLabel, bestAc.RawText);
                    bestAc.Quantity--;
                    if (bestAc.Quantity <= 0) bestAc.Consumed = true;
                }
            }

            // 2b. Add remaining Refnet / OilTrap / CondensatePump texts inside window (bind to scene block if present)
            if (cfg.IncludeHvacGrillesAndDampers)
            {
                foreach (HvacAccessoryCandidate ac in accessoryTexts)
                {
                    if (ac.Consumed || !ac.InsideWindow) continue;
                    if (ac.Kind != EntityShapeKind.RefnetJoint &&
                        ac.Kind != EntityShapeKind.OilTrap &&
                        ac.Kind != EntityShapeKind.CondensatePump) continue;

                    BlockHint bestBh = null;
                    double bestDist = matchRadiusUnits;
                    foreach (BlockHint bh in allSceneBlocks)
                    {
                        if (bh.Used || existingIds.Contains(bh.ObjectId)) continue;
                        if (bh.Kind != ac.Kind && bh.Kind != EntityShapeKind.BlockItem) continue;
                        double d = bh.Center.DistanceTo(ac.Position);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestBh = bh;
                        }
                    }

                    TakeoffItem accItem = new TakeoffItem();
                    accItem.SystemLabel = cfg.SystemLabel;
                    accItem.MaterialName = cfg.MaterialName;
                    accItem.ShapeKind = ac.Kind;
                    accItem.SizeSpec = ac.CleanSpec;
                    accItem.Quantity = Math.Max(1, ac.Quantity);
                    accItem.MatchedText = ac.RawText;
                    accItem.Status = MatchStatus.MatchedExact;

                    if (bestBh != null)
                    {
                        bestBh.Used = true;
                        existingIds.Add(bestBh.ObjectId);
                        accItem.ObjectId = bestBh.ObjectId;
                        accItem.Handle = bestBh.Handle;
                        accItem.Layer = bestBh.Layer;
                        accItem.SourceEntityType = "BLOCK";
                        accItem.CenterPoint = bestBh.Center;
                        accItem.StartPoint = bestBh.Center;
                        accItem.EndPoint = bestBh.Center;
                        accItem.ChildObjectIds.Add(ac.ObjectId);
                        accItem.StatusNote = string.Format("Tự nhận diện {0} ({1} + Block {2})", accItem.ShapeKindLabel, ac.CleanSpec, bestBh.Name);
                    }
                    else
                    {
                        accItem.ObjectId = ac.ObjectId;
                        accItem.Handle = ac.Handle;
                        accItem.Layer = ac.Layer;
                        accItem.SourceEntityType = "TEXT_TAG";
                        accItem.CenterPoint = ac.Position;
                        accItem.StartPoint = ac.Position;
                        accItem.EndPoint = ac.Position;
                        accItem.StatusNote = string.Format("Tự nhận diện {0} từ nhãn '{1}'", accItem.ShapeKindLabel, ac.RawText);
                    }
                    items.Add(accItem);
                    ac.Consumed = true;
                }
            }

            // 3. Geometric T/Y branch detection on Copper Gas pipes (detects unlabeled Refnet joints at 3-way splits!)
            if (!forceCondensate && gasPipes.Count >= 2 && cfg.IncludeHvacGrillesAndDampers)
            {
                double junctionTol = 65.0 / scaleToMm;
                double existingRefnetGuard = 360.0 / scaleToMm;

                List<Point3d> existingRefnetPts = new List<Point3d>();
                foreach (TakeoffItem it in items)
                {
                    if (it.ShapeKind == EntityShapeKind.RefnetJoint)
                    {
                        existingRefnetPts.Add(it.CenterPoint);
                    }
                }

                // Collect endpoints of gas pipes; a T-junction occurs when pipe A's endpoint touches the interior of pipe B
                // or when >= 3 pipe endpoints meet at the same cluster point!
                List<Point3d> detectedBranchPts = new List<Point3d>();
                List<TakeoffItem> detectedBranchOwners = new List<TakeoffItem>();

                // 3a. T-junction (endpoint of A touches interior of B)
                for (int i = 0; i < gasPipes.Count; i++)
                {
                    TakeoffItem a = gasPipes[i];
                    if (a.StartPoint.DistanceTo(a.EndPoint) < 1e-3) continue;
                    Point3d[] endsA = new Point3d[] { a.StartPoint, a.EndPoint };

                    for (int e = 0; e < 2; e++)
                    {
                        Point3d pt = endsA[e];
                        bool touchesInterior = false;
                        for (int j = 0; j < gasPipes.Count; j++)
                        {
                            if (i == j) continue;
                            TakeoffItem b = gasPipes[j];
                            if (b.StartPoint.DistanceTo(b.EndPoint) < 1e-3) continue;
                            double dStart = pt.DistanceTo(b.StartPoint);
                            double dEnd = pt.DistanceTo(b.EndPoint);
                            if (dStart <= junctionTol || dEnd <= junctionTol) continue;
                            double dSeg = DistancePointToSegment2d(pt, b.StartPoint, b.EndPoint);
                            if (dSeg <= junctionTol)
                            {
                                touchesInterior = true;
                                break;
                            }
                        }
                        if (touchesInterior)
                        {
                            detectedBranchPts.Add(pt);
                            detectedBranchOwners.Add(a);
                        }
                    }
                }

                // 3b. 3-way vertex cluster (>= 3 distinct gas pipe endpoints meeting within junctionTol)
                List<Point3d> allEndPts = new List<Point3d>();
                List<TakeoffItem> allEndOwners = new List<TakeoffItem>();
                foreach (TakeoffItem gp in gasPipes)
                {
                    if (gp.StartPoint.DistanceTo(gp.EndPoint) < 1e-3) continue;
                    allEndPts.Add(gp.StartPoint);
                    allEndOwners.Add(gp);
                    allEndPts.Add(gp.EndPoint);
                    allEndOwners.Add(gp);
                }
                bool[] visited = new bool[allEndPts.Count];
                for (int i = 0; i < allEndPts.Count; i++)
                {
                    if (visited[i]) continue;
                    HashSet<TakeoffItem> distinctPipes = new HashSet<TakeoffItem>();
                    distinctPipes.Add(allEndOwners[i]);
                    visited[i] = true;
                    for (int j = i + 1; j < allEndPts.Count; j++)
                    {
                        if (visited[j]) continue;
                        if (allEndPts[i].DistanceTo(allEndPts[j]) <= junctionTol)
                        {
                            visited[j] = true;
                            distinctPipes.Add(allEndOwners[j]);
                        }
                    }
                    if (distinctPipes.Count >= 3)
                    {
                        detectedBranchPts.Add(allEndPts[i]);
                        detectedBranchOwners.Add(allEndOwners[i]);
                    }
                }

                for (int k = 0; k < detectedBranchPts.Count; k++)
                {
                    Point3d jp = detectedBranchPts[k];
                    bool nearExisting = false;
                    foreach (Point3d ep in existingRefnetPts)
                    {
                        if (ep.DistanceTo(jp) <= existingRefnetGuard) { nearExisting = true; break; }
                    }
                    if (nearExisting) continue;

                    existingRefnetPts.Add(jp);
                    TakeoffItem owner = detectedBranchOwners[k];
                    TakeoffItem refItem = new TakeoffItem();
                    refItem.ObjectId = owner.ObjectId;
                    refItem.Handle = owner.Handle;
                    refItem.Layer = owner.Layer;
                    refItem.SourceEntityType = "REFNET_AUTO";
                    refItem.SystemLabel = cfg.SystemLabel;
                    refItem.MaterialName = cfg.MaterialName;
                    refItem.ShapeKind = EntityShapeKind.RefnetJoint;
                    refItem.SizeSpec = string.IsNullOrEmpty(owner.SizeSpec)
                        ? "Refnet (Ngã rẽ gas)"
                        : ("Refnet (" + owner.SizeSpec + ")");
                    refItem.Quantity = 1;
                    refItem.CenterPoint = jp;
                    refItem.StartPoint = jp;
                    refItem.EndPoint = jp;
                    refItem.Status = MatchStatus.MatchedTextOnly;
                    refItem.StatusNote = "Tự phát hiện Bộ chia gas tại ngã 3 rẽ nhánh ống đồng";
                    items.Add(refItem);
                }
            }
        }

        private static void ClassifyPlenumBoxes(
            List<TakeoffItem> items, List<EquipmentHint> equipHints, List<GrilleHint> grilleHints,
            TakeoffConfig cfg, double scaleToMm)
        {
            double touchEquipRectUnits = 240.0 / scaleToMm;
            double touchEquipTrapUnits = 280.0 / scaleToMm; // allows canvas flex connector (~100-150mm) between FCU & supply box
            double nearEquipTextUnits = 1400.0 / scaleToMm;
            double grilleRadiusUnits = 4200.0 / scaleToMm;
            double inlineTouchTol = 70.0 / scaleToMm;

            foreach (TakeoffItem item in items)
            {
                bool isCandidateRect = (item.IsRectangle && item.ShapeKind == EntityShapeKind.Straight);
                bool isCandidateTrap = (item.ShapeKind == EntityShapeKind.Reducer);
                if (!isCandidateRect && !isCandidateTrap) continue;
                if (item.Status == MatchStatus.FromHtriBlock || item.Status == MatchStatus.FromNttLibrary) continue;

                double maxEdge = isCandidateRect
                    ? Math.Max(item.RectEdge1Mm, item.RectEdge2Mm)
                    : Math.Max(item.GeomWidthMm, item.GeomWidth2Mm);
                double minEdge = isCandidateRect
                    ? Math.Min(item.RectEdge1Mm, item.RectEdge2Mm)
                    : Math.Min(item.GeomLengthMm, Math.Min(item.GeomWidthMm, item.GeomWidth2Mm));

                if (maxEdge < 420.0 || maxEdge > 2800.0 || minEdge < 140.0 || minEdge > 1100.0) continue;
                if (isCandidateRect && (maxEdge / Math.Max(1.0, minEdge) > 5.2)) continue;

                // Find nearest equipment hint (Block or FCU text)
                EquipmentHint nearEq = null;
                double bestEqDist = double.MaxValue;
                foreach (EquipmentHint eh in equipHints)
                {
                    double d;
                    if (eh.HasBounds && item.HasValidBounds)
                    {
                        double dx = Math.Max(0.0, Math.Max(item.MinPoint.X - eh.MaxPoint.X, eh.MinPoint.X - item.MaxPoint.X));
                        double dy = Math.Max(0.0, Math.Max(item.MinPoint.Y - eh.MaxPoint.Y, eh.MinPoint.Y - item.MaxPoint.Y));
                        d = Math.Sqrt(dx * dx + dy * dy);
                    }
                    else
                    {
                        d = item.CenterPoint.DistanceTo(eh.Center);
                    }

                    if (d < bestEqDist)
                    {
                        bestEqDist = d;
                        nearEq = eh;
                    }
                }

                bool isPlenumBox = false;
                if (isCandidateRect)
                {
                    bool touchingEquipBlock = (nearEq != null && nearEq.HasBounds && bestEqDist <= touchEquipRectUnits);
                    bool nearEquipLabel = (nearEq != null && !nearEq.HasBounds && bestEqDist <= nearEquipTextUnits);
                    bool mismatchedRoundSpigot = (item.Status == MatchStatus.SizeMismatch && item.IsRound);
                    bool notExactRectDuct = (item.Status != MatchStatus.MatchedExact || item.IsRound);

                    if (mismatchedRoundSpigot || (touchingEquipBlock && notExactRectDuct) ||
                        (nearEquipLabel && (item.Status == MatchStatus.MissingText || item.Status == MatchStatus.SizeMismatch)))
                    {
                        isPlenumBox = true;
                    }
                }
                else if (isCandidateTrap)
                {
                    // Trapezoidal FCU Supply/Return Transition Box ("box cấp" / "box hồi" directly attached to FCU face):
                    // Must touch an FCU/AHU block (within 280mm including flex canvas) AND NOT be sandwiched between 2 inline ducts!
                    bool touchingEquipBlock = (nearEq != null && nearEq.HasBounds && bestEqDist <= touchEquipTrapUnits);
                    if (touchingEquipBlock)
                    {
                        bool bothEndsConnectDucts = ConnectsTwoInlineStraightDucts(item, items, inlineTouchTol);
                        if (!bothEndsConnectDucts)
                        {
                            isPlenumBox = true;
                        }
                    }
                }

                if (!isPlenumBox) continue;

                // Determine Supply ("Box gió cấp") vs Return ("Box gió hồi"):
                // Priority 1: Explicit Layer Name (Return/Hoi/RA vs Supply/Cap/SA)
                // Priority 2: Direction towards nearby Supply (SAG/SAD) vs Return (RAG/RAD) grilles relative to FCU
                // Priority 3: Entity/Layer Color (Cyan/Blue/Green = Supply, Red = Return)
                // Priority 4: Equipment Block rotation vector
                bool isSupply = true;
                string reason = "";

                string layUp = (item.Layer ?? "").ToUpperInvariant();
                bool layerSaysReturn = layUp.Contains("RETURN") || layUp.Contains("-RET") || layUp.Contains("_RET") ||
                                       layUp.Contains("HOI") || layUp.EndsWith("-RA") || layUp.EndsWith("_RA");
                bool layerSaysSupply = layUp.Contains("SUPPLY") || layUp.Contains("-SUP") || layUp.Contains("_SUP") ||
                                       layUp.Contains("CAP") || layUp.EndsWith("-SA") || layUp.EndsWith("_SA");

                if (layerSaysReturn && !layerSaysSupply)
                {
                    isSupply = false;
                    reason = "Box gió hồi (theo Layer " + item.Layer + ")";
                }
                else if (layerSaysSupply && !layerSaysReturn)
                {
                    isSupply = true;
                    reason = "Box gió cấp (theo Layer " + item.Layer + ")";
                }
                else
                {
                    // Check grille direction (SAG vs RAG) first if available
                    int grilleDir = InferSupplyReturnByNearbyGrilles(item, nearEq, grilleHints, grilleRadiusUnits);
                    if (grilleDir == 1)
                    {
                        isSupply = true;
                        reason = "Box gió cấp (theo hướng miệng gió cấp SAG/SAD)";
                    }
                    else if (grilleDir == -1)
                    {
                        isSupply = false;
                        reason = "Box gió hồi (theo hướng miệng gió hồi RAG/RAD)";
                    }
                    else
                    {
                        int colorClass = ClassifySupplyReturnByColor(item.ColorAci, item.ColorR, item.ColorG, item.ColorB);
                        if (colorClass == 1)
                        {
                            isSupply = true;
                            reason = "Box gió cấp (theo màu xanh)";
                        }
                        else if (colorClass == -1)
                        {
                            isSupply = false;
                            reason = "Box gió hồi (theo màu đỏ)";
                        }
                        else
                        {
                            int rotDir = InferSupplyReturnByEquipmentRotation(item, nearEq);
                            isSupply = (rotDir >= 0);
                            reason = isSupply
                                ? "Box gió cấp (không màu → theo hướng thiết bị)"
                                : "Box gió hồi (không màu → theo hướng thiết bị)";
                        }
                    }
                }

                double boxH = cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 300.0;
                item.ShapeKind = isSupply ? EntityShapeKind.SupplyPlenumBox : EntityShapeKind.ReturnPlenumBox;
                item.IsRound = false;

                if (isCandidateTrap)
                {
                    double w1 = Math.Round(Math.Max(item.GeomWidthMm, item.GeomWidth2Mm), 0);
                    double w2 = Math.Round(Math.Min(item.GeomWidthMm, item.GeomWidth2Mm), 0);
                    double lenD = Math.Round(item.GeomLengthMm > 0 ? item.GeomLengthMm : 400.0, 0);
                    item.WidthMm = w1;
                    item.GeomWidthMm = lenD;
                    item.HeightMm = boxH;
                    item.SizeSpec = string.Format("{0:0}-{1:0}x{2:0}", w1, w2, boxH);
                }
                else
                {
                    double boxW = Math.Round(maxEdge, 0);
                    double boxD = Math.Round(minEdge, 0);
                    item.WidthMm = boxW;
                    item.GeomWidthMm = boxD;
                    item.HeightMm = boxH;
                    item.SizeSpec = string.Format("{0:0}x{1:0}x{2:0}", boxW, boxD, boxH);
                }

                item.Status = MatchStatus.MatchedExact;
                item.StatusNote = reason;
                TextSizeParser.RecalculateItemMetrics(item, cfg);
            }
        }

        /// <summary>
        /// Every ducted FCU/AHU has a paired Supply Box and Return Box on opposite faces (180 deg apart).
        /// When a Return Box is detected on one side of an FCU, automatically locate and pair the Supply Box
        /// on the opposite side of that same FCU (even if it is a trapezoid or lives on another unselected layer), and vice versa.
        /// </summary>
        private static void PairOppositePlenumBoxesAcrossEquipment(
            List<TakeoffItem> items, List<EquipmentHint> equipHints,
            List<TakeoffItem> otherLayerBoxCandidates, TakeoffConfig cfg, double scaleToMm)
        {
            if (items == null || equipHints == null || equipHints.Count == 0) return;

            double touchEquipUnits = 340.0 / scaleToMm; // allows canvas flex connector between FCU & box
            double inlineTouchTol = 70.0 / scaleToMm;
            double boxH = cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 300.0;

            HashSet<ObjectId> existingIds = new HashSet<ObjectId>();
            List<TakeoffItem> knownBoxes = new List<TakeoffItem>();
            foreach (TakeoffItem it in items)
            {
                if (!it.ObjectId.IsNull) existingIds.Add(it.ObjectId);
                if (it.ShapeKind == EntityShapeKind.SupplyPlenumBox || it.ShapeKind == EntityShapeKind.ReturnPlenumBox)
                {
                    knownBoxes.Add(it);
                }
            }
            if (knownBoxes.Count == 0) return;

            List<TakeoffItem> newlyAdded = new List<TakeoffItem>();

            foreach (TakeoffItem box1 in knownBoxes)
            {
                // 1. Find the FCU/AHU block that box1 is attached to
                EquipmentHint hostEq = null;
                double bestEqDist = touchEquipUnits;
                foreach (EquipmentHint eh in equipHints)
                {
                    if (!eh.HasBounds) continue;
                    double d = GapBetweenItemAndEquip(box1, eh);
                    if (d <= bestEqDist)
                    {
                        bestEqDist = d;
                        hostEq = eh;
                    }
                }
                if (hostEq == null) continue;

                Vector2d v1 = new Vector2d(box1.CenterPoint.X - hostEq.Center.X, box1.CenterPoint.Y - hostEq.Center.Y);
                if (v1.Length < 1e-3) continue;
                Vector2d dirAcross = new Vector2d(-v1.X, -v1.Y).GetNormal(); // exact opposite side of the FCU!

                EntityShapeKind expectedOppositeKind = (box1.ShapeKind == EntityShapeKind.ReturnPlenumBox)
                    ? EntityShapeKind.SupplyPlenumBox
                    : EntityShapeKind.ReturnPlenumBox;

                // 2. Search existing items first (to upgrade/pair an opposite trapezoid or rectangle already scanned)
                TakeoffItem bestMatch = FindOppositeBoxCandidate(box1, hostEq, dirAcross, items, touchEquipUnits, inlineTouchTol, items);
                bool fromOtherLayer = false;

                // 3. If not found on currently selected layer(s), search across OTHER layers (e.g. ME-M-Supply when scanning ME-M-Return!)
                if (bestMatch == null && otherLayerBoxCandidates != null && otherLayerBoxCandidates.Count > 0)
                {
                    bestMatch = FindOppositeBoxCandidate(box1, hostEq, dirAcross, otherLayerBoxCandidates, touchEquipUnits, inlineTouchTol, items);
                    if (bestMatch != null && !existingIds.Contains(bestMatch.ObjectId))
                    {
                        fromOtherLayer = true;
                    }
                    else
                    {
                        bestMatch = null;
                    }
                }

                if (bestMatch == null) continue;

                // If opposite side already has the exact expected box type, nothing to fix
                if (!fromOtherLayer && bestMatch.ShapeKind == expectedOppositeKind) continue;

                bool isTrap = (!bestMatch.IsRectangle && (bestMatch.ShapeKind == EntityShapeKind.Reducer || bestMatch.ShapeKind == EntityShapeKind.ShoeTap));
                bestMatch.ShapeKind = expectedOppositeKind;
                bestMatch.IsRound = false;

                if (isTrap)
                {
                    double w1 = Math.Round(Math.Max(bestMatch.GeomWidthMm, bestMatch.GeomWidth2Mm), 0);
                    double w2 = Math.Round(Math.Min(bestMatch.GeomWidthMm, bestMatch.GeomWidth2Mm), 0);
                    double lenD = Math.Round(bestMatch.GeomLengthMm > 0 ? bestMatch.GeomLengthMm : 400.0, 0);
                    bestMatch.WidthMm = w1;
                    bestMatch.GeomWidthMm = lenD;
                    bestMatch.HeightMm = boxH;
                    bestMatch.SizeSpec = string.Format("{0:0}-{1:0}x{2:0}", w1, w2, boxH);
                }
                else
                {
                    double maxE = bestMatch.IsRectangle
                        ? Math.Max(bestMatch.RectEdge1Mm, bestMatch.RectEdge2Mm)
                        : Math.Max(bestMatch.WidthMm, bestMatch.GeomWidthMm);
                    double minE = bestMatch.IsRectangle
                        ? Math.Min(bestMatch.RectEdge1Mm, bestMatch.RectEdge2Mm)
                        : Math.Min(bestMatch.WidthMm, bestMatch.GeomWidthMm);
                    bestMatch.WidthMm = Math.Round(maxE, 0);
                    bestMatch.GeomWidthMm = Math.Round(minE, 0);
                    bestMatch.HeightMm = boxH;
                    bestMatch.SizeSpec = string.Format("{0:0}x{1:0}x{2:0}", bestMatch.WidthMm, bestMatch.GeomWidthMm, boxH);
                }

                bestMatch.Status = MatchStatus.MatchedExact;
                bestMatch.StatusNote = string.Format("{0} (tự ghép đối xứng qua dàn lạnh từ {1} {2})",
                    bestMatch.ShapeKindLabel, box1.ShapeKindLabel, box1.Handle);
                TextSizeParser.RecalculateItemMetrics(bestMatch, cfg);

                if (fromOtherLayer)
                {
                    existingIds.Add(bestMatch.ObjectId);
                    newlyAdded.Add(bestMatch);
                }
            }

            if (newlyAdded.Count > 0)
            {
                items.AddRange(newlyAdded);
            }
        }

        private static TakeoffItem FindOppositeBoxCandidate(
            TakeoffItem box1, EquipmentHint hostEq, Vector2d dirAcross,
            List<TakeoffItem> pool, double touchEquipUnits, double inlineTouchTol, List<TakeoffItem> allItems)
        {
            TakeoffItem best = null;
            double bestScore = double.MinValue;

            foreach (TakeoffItem cand in pool)
            {
                if (object.ReferenceEquals(cand, box1) || cand.ObjectId == box1.ObjectId) continue;

                bool eligible = cand.IsRectangle ||
                                cand.ShapeKind == EntityShapeKind.Reducer ||
                                cand.ShapeKind == EntityShapeKind.ShoeTap ||
                                cand.ShapeKind == EntityShapeKind.SupplyPlenumBox ||
                                cand.ShapeKind == EntityShapeKind.ReturnPlenumBox;
                if (!eligible) continue;

                // Plausible plenum box size
                double maxE = cand.IsRectangle
                    ? Math.Max(cand.RectEdge1Mm, cand.RectEdge2Mm)
                    : Math.Max(cand.GeomWidthMm, Math.Max(cand.GeomWidth2Mm, cand.WidthMm));
                double minE = cand.IsRectangle
                    ? Math.Min(cand.RectEdge1Mm, cand.RectEdge2Mm)
                    : Math.Min(cand.GeomLengthMm > 0 ? cand.GeomLengthMm : 300.0, Math.Max(150.0, Math.Min(cand.GeomWidthMm, cand.GeomWidth2Mm)));
                if (maxE < 400.0 || maxE > 2800.0 || minE < 120.0 || minE > 1200.0) continue;

                double gap = GapBetweenItemAndEquip(cand, hostEq);
                if (gap > touchEquipUnits) continue;

                Vector2d vc = new Vector2d(cand.CenterPoint.X - hostEq.Center.X, cand.CenterPoint.Y - hostEq.Center.Y);
                if (vc.Length < 1e-3) continue;
                double align = vc.GetNormal().DotProduct(dirAcross);
                if (align < 0.55) continue; // must sit on the OPPOSITE side of the FCU!

                // Avoid mistaking a long straight main duct run (> 2.6m) or mid-line reducer sandwiched between 2 ducts
                if (cand.IsRectangle && maxE > 2500.0) continue;
                if (!cand.IsRectangle && cand.ShapeKind == EntityShapeKind.Reducer && ConnectsTwoInlineStraightDucts(cand, allItems, inlineTouchTol))
                {
                    continue;
                }

                double score = align * 500.0 - gap;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }

            return best;
        }

        private static double GapBetweenItemAndEquip(TakeoffItem item, EquipmentHint eh)
        {
            if (eh.HasBounds && item.HasValidBounds)
            {
                double dx = Math.Max(0.0, Math.Max(item.MinPoint.X - eh.MaxPoint.X, eh.MinPoint.X - item.MaxPoint.X));
                double dy = Math.Max(0.0, Math.Max(item.MinPoint.Y - eh.MaxPoint.Y, eh.MinPoint.Y - item.MaxPoint.Y));
                return Math.Sqrt(dx * dx + dy * dy);
            }
            return item.CenterPoint.DistanceTo(eh.Center);
        }

        private static bool ConnectsTwoInlineStraightDucts(TakeoffItem trap, List<TakeoffItem> items, double touchTol)
        {
            Vector2d trapVec = new Vector2d(trap.EndPoint.X - trap.StartPoint.X, trap.EndPoint.Y - trap.StartPoint.Y);
            if (trapVec.Length < 1e-3) return false;
            Vector2d trapAxis = trapVec.GetNormal();
            bool startInline = false, endInline = false;

            foreach (TakeoffItem other in items)
            {
                if (object.ReferenceEquals(trap, other)) continue;
                if (other.ShapeKind != EntityShapeKind.Straight) continue;
                double dS = DistancePointToItem(trap.StartPoint, other);
                double dE = DistancePointToItem(trap.EndPoint, other);
                if (dS > touchTol && dE > touchTol) continue;

                Vector2d ductAxis = new Vector2d(Math.Cos(other.AngleRad), Math.Sin(other.AngleRad));
                if (Math.Abs(trapAxis.DotProduct(ductAxis)) >= 0.80)
                {
                    if (dS <= touchTol) startInline = true;
                    if (dE <= touchTol) endInline = true;
                }
            }
            return startInline && endInline;
        }

        private static int InferSupplyReturnByNearbyGrilles(
            TakeoffItem box, EquipmentHint nearEq, List<GrilleHint> grilleHints, double maxDistUnits)
        {
            if (nearEq == null || grilleHints == null || grilleHints.Count == 0) return 0;
            Vector2d vToBox = new Vector2d(box.CenterPoint.X - nearEq.Center.X, box.CenterPoint.Y - nearEq.Center.Y);
            if (vToBox.Length < 1e-3) return 0;

            Vector2d nToBox = vToBox.GetNormal();
            double supplyScore = 0.0;
            double returnScore = 0.0;

            foreach (GrilleHint gh in grilleHints)
            {
                double dist = box.CenterPoint.DistanceTo(gh.Position);
                if (dist > maxDistUnits) continue;

                Vector2d vToGrille = new Vector2d(gh.Position.X - nearEq.Center.X, gh.Position.Y - nearEq.Center.Y);
                if (vToGrille.Length < 1e-3) continue;
                double align = nToBox.DotProduct(vToGrille.GetNormal());
                if (align > 0.30)
                {
                    double weight = align / (1.0 + dist * 0.001);
                    if (gh.IsSupply) supplyScore += weight;
                    else returnScore += weight;
                }
            }

            if (supplyScore > returnScore + 0.05) return 1;
            if (returnScore > supplyScore + 0.05) return -1;
            return 0;
        }

        private static int InferSupplyReturnByEquipmentRotation(TakeoffItem box, EquipmentHint nearEq)
        {
            if (nearEq == null || !nearEq.HasRotation) return 0;
            Vector2d vToBox = new Vector2d(box.CenterPoint.X - nearEq.Center.X, box.CenterPoint.Y - nearEq.Center.Y);
            if (vToBox.Length < 1e-3) return 0;

            Vector2d blowDir = new Vector2d(
                Math.Cos(nearEq.RotationRad + Math.PI * 0.5),
                Math.Sin(nearEq.RotationRad + Math.PI * 0.5));
            double dot = vToBox.GetNormal().DotProduct(blowDir);
            if (Math.Abs(dot) > 0.25) return dot > 0 ? 1 : -1;
            return 0;
        }

        /// <summary>
        /// Returns +1 for Green/Cyan/Blue (Supply), -1 for Red (Return), 0 for colorless/neutral (White/Gray/Black/Yellow).
        /// </summary>
        private static int ClassifySupplyReturnByColor(int aci, int r, int g, int b)
        {
            // Neutral / colorless check (white, black, gray ACI 7, 8, 9, 250-255 or nearly equal RGB)
            if (aci == 7 || aci == 8 || aci == 9 || (aci >= 250 && aci <= 255))
            {
                return 0;
            }
            // Explicit standard AutoCAD ACI colors
            if (aci == 3 || aci == 4 || aci == 5 || (aci >= 70 && aci <= 179)) return 1;  // Green / Cyan / Blue -> Supply
            if (aci == 1 || (aci >= 10 && aci <= 24) || (aci >= 230 && aci <= 249)) return -1; // Red -> Return

            // TrueColor RGB fallback
            int maxC = Math.Max(r, Math.Max(g, b));
            int minC = Math.Min(r, Math.Min(g, b));
            if (maxC - minC < 30) return 0; // neutral / colorless

            if (g >= r + 25 || b >= r + 25) return 1;     // Green / Cyan / Blue
            if (r >= g + 40 && r >= b + 40) return -1;    // Red
            return 0;
        }

        private static int InferSupplyReturnByEquipmentDirection(
            TakeoffItem box, EquipmentHint nearEq, List<GrilleHint> grilleHints, double maxDistUnits)
        {
            // Method 1: Check nearby SAG/SAD (supply) vs RAG/RAD (return) grilles in the direction of this box
            if (nearEq != null)
            {
                Vector2d vToBox = new Vector2d(box.CenterPoint.X - nearEq.Center.X, box.CenterPoint.Y - nearEq.Center.Y);
                if (vToBox.Length > 1e-3)
                {
                    Vector2d nToBox = vToBox.GetNormal();
                    double supplyScore = 0.0;
                    double returnScore = 0.0;

                    foreach (GrilleHint gh in grilleHints)
                    {
                        double dist = box.CenterPoint.DistanceTo(gh.Position);
                        if (dist > maxDistUnits) continue;

                        Vector2d vToGrille = new Vector2d(gh.Position.X - nearEq.Center.X, gh.Position.Y - nearEq.Center.Y);
                        if (vToGrille.Length < 1e-3) continue;
                        double align = nToBox.DotProduct(vToGrille.GetNormal());
                        if (align > 0.25)
                        {
                            double weight = align / (1.0 + dist * 0.001);
                            if (gh.IsSupply) supplyScore += weight;
                            else returnScore += weight;
                        }
                    }

                    if (supplyScore > returnScore + 0.05) return 1;
                    if (returnScore > supplyScore + 0.05) return -1;

                    // Method 2: Equipment block rotation vector (standard HVAC FCU blows along local +Y = rot + PI/2)
                    if (nearEq.HasRotation)
                    {
                        Vector2d blowDir = new Vector2d(
                            Math.Cos(nearEq.RotationRad + Math.PI * 0.5),
                            Math.Sin(nearEq.RotationRad + Math.PI * 0.5));
                        double dot = nToBox.DotProduct(blowDir);
                        if (Math.Abs(dot) > 0.25)
                        {
                            return dot > 0 ? 1 : -1;
                        }
                    }
                }
            }
            return 0;
        }

        private static void RefineShoeTapVsReducerByTopology(List<TakeoffItem> items, double scaleToMm)
        {
            if (items == null || items.Count < 2) return;
            double touchTol = 70.0 / scaleToMm;

            foreach (TakeoffItem trap in items)
            {
                if (trap.ShapeKind != EntityShapeKind.ShoeTap && trap.ShapeKind != EntityShapeKind.Reducer) continue;
                // If it absorbed internal square-to-round diagonal crease lines, it is 100% a Shoe Tap ("Gót giày")!
                if (trap.ChildObjectIds != null && trap.ChildObjectIds.Count > 0)
                {
                    SetAsShoeTap(trap);
                    continue;
                }

                Vector2d trapVec = new Vector2d(trap.EndPoint.X - trap.StartPoint.X, trap.EndPoint.Y - trap.StartPoint.Y);
                if (trapVec.Length < 1e-3) continue;
                Vector2d trapAxis = trapVec.GetNormal();

                bool attachesPerpendicularToMainSide = false;
                bool startInlineDuct = false;
                bool endInlineDuct = false;

                foreach (TakeoffItem other in items)
                {
                    if (object.ReferenceEquals(trap, other)) continue;
                    if (other.ShapeKind != EntityShapeKind.Straight) continue;

                    double dStart = DistancePointToItem(trap.StartPoint, other);
                    double dEnd = DistancePointToItem(trap.EndPoint, other);
                    if (dStart > touchTol && dEnd > touchTol) continue;

                    Vector2d ductAxis = new Vector2d(Math.Cos(other.AngleRad), Math.Sin(other.AngleRad));
                    double align = Math.Abs(trapAxis.DotProduct(ductAxis));

                    if (align <= 0.35)
                    {
                        // Perpendicular (~90 deg): trapezoid root sits on the SIDE WALL of a straight main duct -> Shoe Tap!
                        attachesPerpendicularToMainSide = true;
                    }
                    else if (align >= 0.85)
                    {
                        // Parallel / Collinear (~0 deg): trapezoid connects inline along the duct axis -> Reducer!
                        if (dStart <= touchTol) startInlineDuct = true;
                        if (dEnd <= touchTol) endInlineDuct = true;
                    }
                }

                if (attachesPerpendicularToMainSide)
                {
                    // Branching off the side of a straight duct -> strictly "Gót giày"
                    SetAsShoeTap(trap);
                }
                else if (startInlineDuct && endInlineDuct)
                {
                    // Connects two collinear straight ducts at both ends -> strictly "Côn thu"
                    SetAsReducer(trap);
                }
            }
        }

        private static void SetAsShoeTap(TakeoffItem trap)
        {
            trap.ShapeKind = EntityShapeKind.ShoeTap;
            if (trap.GeomWidth2Mm > 0 && trap.GeomWidth2Mm < trap.GeomWidthMm)
            {
                double tmp = trap.GeomWidthMm;
                trap.GeomWidthMm = trap.GeomWidth2Mm;
                trap.GeomWidth2Mm = tmp;
            }
        }

        private static void SetAsReducer(TakeoffItem trap)
        {
            trap.ShapeKind = EntityShapeKind.Reducer;
            if (trap.GeomWidth2Mm > trap.GeomWidthMm)
            {
                double tmp = trap.GeomWidthMm;
                trap.GeomWidthMm = trap.GeomWidth2Mm;
                trap.GeomWidth2Mm = tmp;
            }
        }

        private static void AbsorbInnerDetailEntities(List<TakeoffItem> items, double scaleToMm)
        {
            if (items == null || items.Count < 2) return;
            double tolUnits = 18.0 / scaleToMm;

            // Collect closed polygonal host candidates (ShoeTap, Reducer, Elbow, Tee, CustomPolygon, Rectangle)
            List<TakeoffItem> hosts = new List<TakeoffItem>();
            foreach (TakeoffItem it in items)
            {
                if (!it.HasValidBounds) continue;
                if (it.ShapeKind == EntityShapeKind.ShoeTap ||
                    it.ShapeKind == EntityShapeKind.Reducer ||
                    it.ShapeKind == EntityShapeKind.Elbow ||
                    it.ShapeKind == EntityShapeKind.TeeOrCross ||
                    it.ShapeKind == EntityShapeKind.CustomPolygon ||
                    it.ShapeKind == EntityShapeKind.FlexDuct ||
                    it.IsRectangle)
                {
                    hosts.Add(it);
                }
            }
            if (hosts.Count == 0) return;

            // Sort hosts by smallest plan area first so inner detail attaches to its tightest enclosing fitting
            hosts.Sort(delegate(TakeoffItem a, TakeoffItem b)
            {
                return a.PlanAreaMm2.CompareTo(b.PlanAreaMm2);
            });

            HashSet<TakeoffItem> absorbed = new HashSet<TakeoffItem>();

            foreach (TakeoffItem child in items)
            {
                if (!child.HasValidBounds) continue;
                if (child.ShapeKind == EntityShapeKind.BlockItem) continue;

                bool isOpenLine = (child.ShapeKind == EntityShapeKind.PipeLine);
                bool isSmallSubPoly = (child.ShapeKind == EntityShapeKind.CustomPolygon ||
                                       child.ShapeKind == EntityShapeKind.Reducer ||
                                       child.ShapeKind == EntityShapeKind.ShoeTap);

                if (!isOpenLine && !isSmallSubPoly) continue;

                foreach (TakeoffItem host in hosts)
                {
                    if (object.ReferenceEquals(host, child)) continue;
                    if (absorbed.Contains(host)) continue;

                    // If child is a closed polygon, it must be strictly smaller than host
                    if (isSmallSubPoly && (host.PlanAreaMm2 <= 0 || child.PlanAreaMm2 >= host.PlanAreaMm2 * 0.85))
                    {
                        continue;
                    }

                    // Bounding box of child lies completely inside host bounding box (within tolerance)
                    bool boxInside =
                        child.MinPoint.X >= host.MinPoint.X - tolUnits &&
                        child.MaxPoint.X <= host.MaxPoint.X + tolUnits &&
                        child.MinPoint.Y >= host.MinPoint.Y - tolUnits &&
                        child.MaxPoint.Y <= host.MaxPoint.Y + tolUnits;

                    if (!boxInside) continue;

                    // For open lines inside rectangles, only absorb if line is diagonal/internal fold (not the full duct centerline!)
                    if (host.IsRectangle && isOpenLine)
                    {
                        double hostSpan = Math.Max(host.RectEdge1Mm, host.RectEdge2Mm);
                        // Keep long duct centerlines if somehow on same layer, absorb short internal fold/cross lines
                        if (child.GeomLengthMm > hostSpan * 0.92 && child.SourceEntityType == "LINE")
                        {
                            // diagonal cross X has length > hostSpan, straight centerline ~ hostSpan
                            double angDiff = NormalizeAngleDiff(child.AngleRad, host.AngleRad);
                            if (angDiff < 0.08) continue;
                        }
                    }

                    host.ChildObjectIds.Add(child.ObjectId);
                    if (child.ChildObjectIds != null && child.ChildObjectIds.Count > 0)
                    {
                        host.ChildObjectIds.AddRange(child.ChildObjectIds);
                    }

                    // If an open centerline sits cleanly inside a FlexDuct, absorb it and adopt its exact centerline length!
                    if (host.ShapeKind == EntityShapeKind.FlexDuct && isOpenLine && child.GeomLengthMm >= 150.0)
                    {
                        double hostDiagMm = host.MinPoint.DistanceTo(host.MaxPoint) * scaleToMm;
                        if (child.GeomLengthMm >= hostDiagMm * 0.55 && child.GeomLengthMm <= hostDiagMm * 1.85)
                        {
                            host.GeomLengthMm = child.GeomLengthMm;
                            host.LengthM = child.GeomLengthMm / 1000.0;
                        }
                    }

                    // A short trapezoid (or small polygon) containing diagonal square-to-round fold lines is definitely a Shoe Tap ("Gót giày")!
                    if (host.ShapeKind == EntityShapeKind.Reducer && host.GeomLengthMm <= 420.0)
                    {
                        host.ShapeKind = EntityShapeKind.ShoeTap;
                        if (host.GeomWidth2Mm > 0 && host.GeomWidth2Mm < host.GeomWidthMm)
                        {
                            double tmp = host.GeomWidthMm;
                            host.GeomWidthMm = host.GeomWidth2Mm;
                            host.GeomWidth2Mm = tmp;
                        }
                    }

                    absorbed.Add(child);
                    break;
                }
            }

            if (absorbed.Count > 0)
            {
                items.RemoveAll(delegate(TakeoffItem x) { return absorbed.Contains(x); });
            }
        }

        private static TakeoffItem CreateBaseItem(Entity ent, string sourceType, TakeoffConfig cfg)
        {
            TakeoffItem item = new TakeoffItem();
            item.Handle = ent.Handle.ToString();
            item.ObjectId = ent.ObjectId;
            item.SourceEntityType = sourceType;
            item.Layer = ent.Layer;
            item.SystemLabel = cfg.SystemLabel;
            item.MaterialName = cfg.MaterialName;
            try
            {
                Extents3d ext = ent.GeometricExtents;
                item.HasValidBounds = true;
                item.MinPoint = ext.MinPoint;
                item.MaxPoint = ext.MaxPoint;
                double scaleToMm = (cfg != null && cfg.UnitScaleToMeter > 0 ? cfg.UnitScaleToMeter : 0.001) * 1000.0;
                item.MinZMm = ext.MinPoint.Z * scaleToMm;
                item.MaxZMm = ext.MaxPoint.Z * scaleToMm;
                if (item.VerticalRiseMm > 10.0)
                {
                    item.VerticalHeightM = item.VerticalRiseMm / 1000.0;
                }
            }
            catch
            {
                item.HasValidBounds = false;
            }
            return item;
        }

        private static void MatchTextToItem(TakeoffItem item, List<TextCandidate> texts, TakeoffConfig cfg, double scaleToMm)
        {
            if (texts.Count == 0) return;

            double maxDistUnits = cfg.TextSearchRadiusMm / scaleToMm;
            TextCandidate bestCand = null;
            double bestScore = double.MinValue;
            bool bestWidthMatched = false;

            foreach (TextCandidate tc in texts)
            {
                double distUnits = DistancePointToItem(tc.Position, item);
                if (distUnits > maxDistUnits) continue;

                ParsedSizeInfo si = tc.SizeInfo;
                // Flex ducts are ALWAYS round (Ø150/Ø200/Ø250/Ø300/Ø350) -> ignore rectangular WxH texts completely!
                if (item.ShapeKind == EntityShapeKind.FlexDuct && !si.IsRound)
                {
                    continue;
                }

                double distMm = distUnits * scaleToMm;
                double score = 500.0 - distMm * 0.25; // closer text gets higher score
                bool widthMatched = false;

                if (item.IsRectangle)
                {
                    // Check if W (or round diameter D) matches either edge of rectangle!
                    double targetW = si.IsRound ? si.DiameterMm : si.WidthMm;
                    double diff1 = Math.Abs(targetW - item.RectEdge1Mm);
                    double diff2 = Math.Abs(targetW - item.RectEdge2Mm);
                    if (Math.Min(diff1, diff2) <= cfg.WidthToleranceMm)
                    {
                        score += 1200.0;
                        widthMatched = true;
                    }
                    else if (!si.IsRound)
                    {
                        // Also check if Height matches edge (rotated view)
                        double diffH1 = Math.Abs(si.HeightMm - item.RectEdge1Mm);
                        double diffH2 = Math.Abs(si.HeightMm - item.RectEdge2Mm);
                        if (Math.Min(diffH1, diffH2) <= cfg.WidthToleranceMm)
                        {
                            score += 700.0;
                            widthMatched = true;
                        }
                    }
                }
                else if (item.GeomWidthMm > 0)
                {
                    double targetW = si.IsRound ? si.DiameterMm : si.WidthMm;
                    double diff = Math.Abs(targetW - item.GeomWidthMm);
                    double diff2 = item.GeomWidth2Mm > 0 ? Math.Abs(targetW - item.GeomWidth2Mm) : double.MaxValue;
                    if (Math.Min(diff, diff2) <= cfg.WidthToleranceMm)
                    {
                        score += 1200.0;
                        widthMatched = true;
                    }
                    else if (!si.IsRound && Math.Abs(si.HeightMm - item.GeomWidthMm) <= cfg.WidthToleranceMm)
                    {
                        score += 700.0;
                        widthMatched = true;
                    }
                }
                else
                {
                    // Single-line pipe/cable: prioritize nominal pipe DN/Ø for pipe systems
                    if ((cfg.SystemType == MepSystemType.ChillerPipe ||
                         cfg.SystemType == MepSystemType.FireProtection ||
                         cfg.SystemType == MepSystemType.Plumbing) && si.IsRound)
                    {
                        score += 300.0;
                    }
                }

                // Bonus if text angle roughly aligns with duct/pipe axis
                double angDiff = NormalizeAngleDiff(tc.RotationRad, item.AngleRad);
                if (angDiff < 0.15) score += 60.0;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestCand = tc;
                    bestWidthMatched = widthMatched;
                }
            }

            if (bestCand == null) return;

            ApplyParsedSize(item, bestCand.SizeInfo, bestCand.CleanText, bestWidthMatched, cfg);
        }

        private static void ApplyParsedSize(
            TakeoffItem item, ParsedSizeInfo si, string matchedText, bool widthMatched, TakeoffConfig cfg)
        {
            item.MatchedText = matchedText;
            item.IsRound = si.IsRound;
            item.WidthMm = si.WidthMm;
            item.HeightMm = si.HeightMm;
            item.DiameterMm = si.DiameterMm;
            item.SizeSpec = si.NormalizedSpec;

            if (item.ShapeKind == EntityShapeKind.Reducer && si.SecondaryWidthMm > 0)
            {
                item.GeomWidth2Mm = si.SecondaryWidthMm;
            }
            else if (item.ShapeKind == EntityShapeKind.Reducer && item.GeomWidth2Mm > 0 && !si.IsRound)
            {
                item.SizeSpec = string.Format("{0:0}x{1:0}-{2:0}x{1:0}",
                    si.WidthMm, si.HeightMm, Math.Round(item.GeomWidth2Mm, 0));
            }

            if (item.GeomWidthMm > 0)
            {
                if (widthMatched)
                {
                    item.Status = MatchStatus.MatchedExact;
                    item.StatusNote = string.Format("Khớp Text '{0}' với W hình học", matchedText);
                }
                else
                {
                    item.Status = MatchStatus.SizeMismatch;
                    item.StatusNote = string.Format("Text '{0}' lệch W đo CAD ({1:0}mm)", matchedText, item.GeomWidthMm);
                }
            }
            else
            {
                item.Status = MatchStatus.MatchedTextOnly;
                item.StatusNote = string.Format("Lấy theo Text '{0}'", matchedText);
            }
        }

        private static void PropagateSizes(List<TakeoffItem> items, TakeoffConfig cfg, double scaleToMm)
        {
            double touchTolUnits = Math.Max(60.0, cfg.WidthToleranceMm * 4.0) / scaleToMm;
            bool changed = true;
            int maxIter = 8;

            while (changed && maxIter-- > 0)
            {
                changed = false;
                for (int i = 0; i < items.Count; i++)
                {
                    TakeoffItem target = items[i];
                    if (target.ShapeKind == EntityShapeKind.BlockItem || !string.IsNullOrEmpty(target.SizeSpec))
                    {
                        continue;
                    }

                    // Find closest adjacent already-matched item with compatible width
                    TakeoffItem bestNeighbor = null;
                    double bestDist = double.MaxValue;

                    for (int j = 0; j < items.Count; j++)
                    {
                        if (i == j) continue;
                        TakeoffItem src = items[j];
                        if (src.ShapeKind == EntityShapeKind.BlockItem || string.IsNullOrEmpty(src.SizeSpec)) continue;
                        if (src.Status == MatchStatus.MissingText) continue;

                        double gap = BoundingBoxGap(target, src);
                        if (gap > touchTolUnits) continue;

                        // Check width compatibility if both have physical width
                        if (target.GeomWidthMm > 0 && src.WidthMm > 0)
                        {
                            bool ok = false;
                            if (target.IsRectangle)
                            {
                                ok = Math.Abs(target.RectEdge1Mm - src.WidthMm) <= cfg.WidthToleranceMm ||
                                     Math.Abs(target.RectEdge2Mm - src.WidthMm) <= cfg.WidthToleranceMm;
                            }
                            else
                            {
                                ok = Math.Abs(target.GeomWidthMm - src.WidthMm) <= cfg.WidthToleranceMm;
                            }
                            if (!ok) continue;
                        }

                        if (gap < bestDist)
                        {
                            bestDist = gap;
                            bestNeighbor = src;
                        }
                    }

                    if (bestNeighbor != null)
                    {
                        target.IsRound = bestNeighbor.IsRound;
                        target.WidthMm = bestNeighbor.WidthMm;
                        target.HeightMm = bestNeighbor.HeightMm;
                        target.DiameterMm = bestNeighbor.DiameterMm;
                        target.SizeSpec = bestNeighbor.SizeSpec;
                        target.MatchedText = bestNeighbor.MatchedText;
                        target.Status = MatchStatus.Propagated;
                        target.StatusNote = string.Format("Lan truyền từ đối tượng {0} ({1})", bestNeighbor.Handle, bestNeighbor.SizeSpec);
                        changed = true;
                    }
                }
            }
        }

        private static double DistancePointToItem(Point3d pt, TakeoffItem item)
        {
            // Distance to segment StartPoint -> EndPoint if straight/pipeline
            if (item.StartPoint.DistanceTo(item.EndPoint) > 1e-3)
            {
                double dSeg = DistancePointToSegment2d(pt, item.StartPoint, item.EndPoint);
                if (item.HasValidBounds)
                {
                    double dBox = DistancePointToBox2d(pt, item.MinPoint, item.MaxPoint);
                    return Math.Min(dSeg, dBox);
                }
                return dSeg;
            }
            if (item.HasValidBounds)
            {
                return DistancePointToBox2d(pt, item.MinPoint, item.MaxPoint);
            }
            return pt.DistanceTo(item.CenterPoint);
        }

        private static double DistancePointToSegment2d(Point3d p, Point3d a, Point3d b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            if (len2 < 1e-9) return Math.Sqrt(Math.Pow(p.X - a.X, 2) + Math.Pow(p.Y - a.Y, 2));
            double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
            if (t < 0.0) t = 0.0;
            if (t > 1.0) t = 1.0;
            double px = a.X + t * dx;
            double py = a.Y + t * dy;
            return Math.Sqrt(Math.Pow(p.X - px, 2) + Math.Pow(p.Y - py, 2));
        }

        private static double DistancePointToBox2d(Point3d p, Point3d minPt, Point3d maxPt)
        {
            double dx = 0.0;
            if (p.X < minPt.X) dx = minPt.X - p.X;
            else if (p.X > maxPt.X) dx = p.X - maxPt.X;

            double dy = 0.0;
            if (p.Y < minPt.Y) dy = minPt.Y - p.Y;
            else if (p.Y > maxPt.Y) dy = p.Y - maxPt.Y;

            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double BoundingBoxGap(TakeoffItem a, TakeoffItem b)
        {
            if (!a.HasValidBounds || !b.HasValidBounds)
            {
                return a.CenterPoint.DistanceTo(b.CenterPoint);
            }
            double dx = Math.Max(0.0, Math.Max(a.MinPoint.X - b.MaxPoint.X, b.MinPoint.X - a.MaxPoint.X));
            double dy = Math.Max(0.0, Math.Max(a.MinPoint.Y - b.MaxPoint.Y, b.MinPoint.Y - a.MaxPoint.Y));
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double NormalizeAngleDiff(double a1, double a2)
        {
            double d = Math.Abs(a1 - a2) % Math.PI;
            if (d > Math.PI * 0.5) d = Math.PI - d;
            return d;
        }

        private static bool IsInsideWindow(Entity ent, Point3d minPt, Point3d maxPt)
        {
            try
            {
                Extents3d ext = ent.GeometricExtents;
                Point3d c = MidPoint(ext.MinPoint, ext.MaxPoint);
                return c.X >= minPt.X && c.X <= maxPt.X && c.Y >= minPt.Y && c.Y <= maxPt.Y;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsPointInExpandedWindow(Point3d p, Point3d minPt, Point3d maxPt, double pad)
        {
            return p.X >= minPt.X - pad && p.X <= maxPt.X + pad &&
                   p.Y >= minPt.Y - pad && p.Y <= maxPt.Y + pad;
        }

        private static Point3d MidPoint(Point3d a, Point3d b)
        {
            return new Point3d((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5, (a.Z + b.Z) * 0.5);
        }
    }
}
