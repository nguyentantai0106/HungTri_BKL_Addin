using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HungTri.BklAddin.Core
{
    public static class TextSizeParser
    {
        // Strip MText formatting codes such as \fArial;, \H1.5x;, \C1;, \P, { }
        private static readonly Regex MTextFormatRegex = new Regex(
            @"(\\[A-Za-z][^;\\]*;|\\[PpLlOoKk~]|[\{\}])",
            RegexOptions.Compiled);

        // Reducer text: 800x400-600x400 or 800x400/600x400 or 800x400->600x400
        private static readonly Regex ReducerRectRegex = new Regex(
            @"(?<w1>\d{2,4})\s*[xX×\*]\s*(?<h1>\d{2,4})\s*(?:-|->|=>|/|>)\s*(?<w2>\d{2,4})\s*[xX×\*]\s*(?<h2>\d{2,4})",
            RegexOptions.Compiled);

        // Rectangular WxH: 800x400, W800xH400, 100Wx50H, 100wx50h, 300*100, 1000×500
        private static readonly Regex RectWxHRegex = new Regex(
            @"(?:^|[^0-9A-Za-z])(?:[WwRr]\s*)?(?<w>\d{2,4})\s*[Ww]?\s*[xX×\*]\s*(?:[HhCc]\s*)?(?<h>\d{2,4})(?:\s*[Hh](?![0-9])|(?:\s*[mM]{2})?(?:$|[^0-9xX×\*]))",
            RegexOptions.Compiled);

        // Dual copper pipe: Ø22.2/Ø12.7 or Ø15.9+Ø9.5 or D19.1-D9.5 or 15.9/9.5 or Ø9.52/Ø15.88
        private static readonly Regex CopperPairRegex = new Regex(
            @"(?:%%[cC]|Ø|Φ|ø|φ|[Dd])?\s*(?<d1>\d{1,2}(?:[\.,]\d{1,2})?)\s*(?:/|\+|&|-)\s*(?:%%[cC]|Ø|Φ|ø|φ|[Dd])?\s*(?<d2>\d{1,2}(?:[\.,]\d{1,2})?)(?:\s*[mM]{2})?(?:$|[^0-9xX×\*])",
            RegexOptions.Compiled);

        // Nominal pipe DN50, DN100, DN150
        private static readonly Regex DnPipeRegex = new Regex(
            @"(?:^|[^A-Za-z0-9])(?<prefix>DN|OD|PN|NB)\s*[-]?\s*(?<d>\d{2,4})(?:$|[^0-9])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Round duct or pipe diameter: Ø300, Φ250, %%C400, D300, D110, Ø6.4, Ø9.5, Ø12.7, D27
        private static readonly Regex RoundDiaRegex = new Regex(
            @"(?:^|[^A-Za-z0-9])(?:%%[cC]|Ø|Φ|ø|φ|[Dd](?!N|n))\s*[-]?\s*(?<d>\d{1,4}(?:[\.,]\d{1,2})?)(?:\s*[mM]{2})?(?:$|[^0-9])",
            RegexOptions.Compiled);

        public static string CleanMText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Replace("\\P", " ").Replace("\\p", " ").Replace("\r", " ").Replace("\n", " ");
            s = MTextFormatRegex.Replace(s, " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        public static ParsedSizeInfo Parse(string rawText)
        {
            ParsedSizeInfo info = new ParsedSizeInfo();
            info.RawText = rawText ?? string.Empty;
            string clean = CleanMText(rawText);
            if (string.IsNullOrEmpty(clean))
            {
                return info;
            }

            // 1. Check Reducer W1xH1 - W2xH2
            Match mRed = ReducerRectRegex.Match(clean);
            if (mRed.Success)
            {
                double w1 = ParseDouble(mRed.Groups["w1"].Value);
                double h1 = ParseDouble(mRed.Groups["h1"].Value);
                double w2 = ParseDouble(mRed.Groups["w2"].Value);
                double h2 = ParseDouble(mRed.Groups["h2"].Value);
                if (IsPlausibleDim(w1) && IsPlausibleDim(h1) && IsPlausibleDim(w2) && IsPlausibleDim(h2))
                {
                    info.IsValid = true;
                    info.IsRound = false;
                    info.WidthMm = w1;
                    info.HeightMm = h1;
                    info.SecondaryWidthMm = w2;
                    info.SecondaryHeightMm = h2;
                    info.NormalizedSpec = string.Format("{0:0}x{1:0}-{2:0}x{3:0}", w1, h1, w2, h2);
                    return info;
                }
            }

            // 2. Check Rectangular WxH
            Match mRect = RectWxHRegex.Match(clean);
            if (mRect.Success)
            {
                double w = ParseDouble(mRect.Groups["w"].Value);
                double h = ParseDouble(mRect.Groups["h"].Value);
                if (IsPlausibleDim(w) && IsPlausibleDim(h))
                {
                    info.IsValid = true;
                    info.IsRound = false;
                    info.WidthMm = w;
                    info.HeightMm = h;
                    info.NormalizedSpec = string.Format("{0:0}x{1:0}", w, h);
                    return info;
                }
            }

            // 3. Check Copper pipe pair (Gas VRV/VRF/Split): require explicit diameter symbol or standard copper decimal values to avoid dates/room numbers like 1-2 or 10/12
            Match mCu = CopperPairRegex.Match(clean);
            if (mCu.Success)
            {
                string mText = mCu.Value;
                bool hasDiaSymbol = mText.IndexOf("Ø", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    mText.IndexOf("Φ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    mText.IndexOf("%%C", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    mText.IndexOf("D", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    mText.IndexOf(".") >= 0 || mText.IndexOf(",") >= 0;
                double d1 = ParseDouble(mCu.Groups["d1"].Value);
                double d2 = ParseDouble(mCu.Groups["d2"].Value);
                if (hasDiaSymbol && d1 >= 6.0 && d1 <= 65.0 && d2 >= 6.0 && d2 <= 65.0 && Math.Abs(d1 - d2) >= 2.0)
                {
                    double dSmall = Math.Min(d1, d2);
                    double dLarge = Math.Max(d1, d2);
                    info.IsValid = true;
                    info.IsRound = true;
                    info.IsPipeNominal = true;
                    info.DiameterMm = dLarge;
                    info.WidthMm = dSmall;
                    info.HeightMm = dLarge;
                    info.NormalizedSpec = string.Format("Ø{0:0.#}/Ø{1:0.#}", dSmall, dLarge);
                    return info;
                }
            }

            // 4. Check DNxxx / ODxxx pipe
            Match mDn = DnPipeRegex.Match(clean);
            if (mDn.Success)
            {
                string prefix = mDn.Groups["prefix"].Value.ToUpperInvariant();
                if (prefix != "PN") // avoid pressure rating PN10/PN16
                {
                    double d = ParseDouble(mDn.Groups["d"].Value);
                    if (d >= 15 && d <= 2000)
                    {
                        info.IsValid = true;
                        info.IsRound = true;
                        info.IsPipeNominal = true;
                        info.DiameterMm = d;
                        info.WidthMm = d;
                        info.HeightMm = d;
                        info.NormalizedSpec = string.Format("{0}{1:0}", prefix, d);
                        return info;
                    }
                }
            }

            // 5. Check Round diameter Ø300 / D300 / Ø6.4 / Ø9.5 / D27
            Match mRnd = RoundDiaRegex.Match(clean);
            if (mRnd.Success)
            {
                double d = ParseDouble(mRnd.Groups["d"].Value);
                if (d >= 6.0 && d <= 2500.0)
                {
                    info.IsValid = true;
                    info.IsRound = true;
                    info.DiameterMm = d;
                    info.WidthMm = d;
                    info.HeightMm = d;
                    info.NormalizedSpec = string.Format("Ø{0:0.#}", d);
                    return info;
                }
            }

            return info;
        }

        private static bool IsPlausibleDim(double val)
        {
            return val >= 30.0 && val <= 5000.0;
        }

        private static double ParseDouble(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0.0;
            string norm = s.Replace(",", ".");
            double v;
            if (double.TryParse(norm, NumberStyles.Any, CultureInfo.InvariantCulture, out v))
            {
                return v;
            }
            return 0.0;
        }

        /// <summary>
        /// Standard galvanized sheet thickness (mm) per TCVN / SMACNA by longest duct side.
        /// </summary>
        public static double GetDuctSheetThicknessMm(double maxSideMm)
        {
            if (maxSideMm <= 0) return 0.0;
            if (maxSideMm <= 300) return 0.58;
            if (maxSideMm <= 750) return 0.75;
            if (maxSideMm <= 1350) return 0.95;
            if (maxSideMm <= 2100) return 1.15;
            return 1.35;
        }

        /// <summary>
        /// Recalculates length (if rectangle swapped), surface area (m2), and sheet thickness
        /// based on current SizeSpec and geometry.
        /// </summary>
        public static void RecalculateItemMetrics(TakeoffItem item, TakeoffConfig cfg)
        {
            if (item == null || cfg == null) return;
            if (item.ShapeKind == EntityShapeKind.BlockItem ||
                item.ShapeKind == EntityShapeKind.AirTerminal ||
                item.ShapeKind == EntityShapeKind.AirDamper ||
                item.ShapeKind == EntityShapeKind.Silencer ||
                item.ShapeKind == EntityShapeKind.FlexConnector ||
                item.ShapeKind == EntityShapeKind.HvacEquipment ||
                item.ShapeKind == EntityShapeKind.RefnetJoint ||
                item.ShapeKind == EntityShapeKind.CondensatePump ||
                item.ShapeKind == EntityShapeKind.OilTrap ||
                item.ShapeKind == EntityShapeKind.ExhaustLouver ||
                item.ShapeKind == EntityShapeKind.FreshAirLouver)
            {
                item.AreaM2 = 0.0;
                item.LengthM = 0.0;
                item.SheetThicknessMm = 0.0;
                return;
            }

            if (item.ShapeKind == EntityShapeKind.EndCap)
            {
                double ew = (item.WidthMm > 0 ? item.WidthMm : item.GeomWidthMm) / 1000.0;
                double eh = (item.HeightMm > 0 ? item.HeightMm : (cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 300.0)) / 1000.0;
                item.LengthM = item.GeomLengthMm / 1000.0;
                item.SheetThicknessMm = GetDuctSheetThicknessMm(Math.Max(ew, eh) * 1000.0);
                item.AreaM2 = ew * eh + 2.0 * (ew + eh) * item.LengthM;
                return;
            }

            double scale = cfg.UnitScaleToMeter > 0 ? cfg.UnitScaleToMeter : 0.001;
            double scaleToMm = scale * 1000.0; // if drawing is mm => 1.0, if m => 1000.0

            if (item.ShapeKind == EntityShapeKind.FlexDuct)
            {
                // Flex duct is measured by actual linear meter (m), NOT sheet metal m2!
                item.LengthM = item.GeomLengthMm / 1000.0;
                item.AreaM2 = 0.0;
                item.SheetThicknessMm = 0.0;
                return;
            }

            if (item.ShapeKind == EntityShapeKind.SupplyPlenumBox || item.ShapeKind == EntityShapeKind.ReturnPlenumBox)
            {
                double bw = (item.WidthMm > 0 ? item.WidthMm : item.RectEdge1Mm) / 1000.0;
                double bd = (item.GeomWidthMm > 0 ? item.GeomWidthMm : item.RectEdge2Mm) / 1000.0;
                double bh = (item.HeightMm > 0 ? item.HeightMm : (cfg.DefaultHeightMm > 0 ? cfg.DefaultHeightMm : 300.0)) / 1000.0;
                item.LengthM = Math.Max(bw, bd);
                item.SheetThicknessMm = GetDuctSheetThicknessMm(Math.Max(bw, Math.Max(bd, bh)) * 1000.0);
                // 6-sided plenum box sheet metal area: 2 * (W*D + W*H + D*H)
                item.AreaM2 = 2.0 * (bw * bd + bw * bh + bd * bh);
                return;
            }

            // If rectangle and we know WidthMm, pick matching edge as W and other edge as L
            if (item.IsRectangle && item.RectEdge1Mm > 0 && item.RectEdge2Mm > 0)
            {
                double e1 = item.RectEdge1Mm;
                double e2 = item.RectEdge2Mm;
                if (item.WidthMm > 0)
                {
                    double diff1 = Math.Abs(e1 - item.WidthMm);
                    double diff2 = Math.Abs(e2 - item.WidthMm);
                    if (diff1 <= diff2)
                    {
                        item.GeomWidthMm = e1;
                        item.GeomLengthMm = e2;
                        item.AngleRad = item.RectAngle2Rad;
                    }
                    else
                    {
                        item.GeomWidthMm = e2;
                        item.GeomLengthMm = e1;
                        item.AngleRad = item.RectAngle1Rad;
                    }
                }
                else
                {
                    item.GeomWidthMm = Math.Min(e1, e2);
                    item.GeomLengthMm = Math.Max(e1, e2);
                }
                item.LengthM = item.GeomLengthMm / 1000.0;
            }
            else if (item.ShapeKind == EntityShapeKind.Straight ||
                     item.ShapeKind == EntityShapeKind.PipeLine ||
                     item.ShapeKind == EntityShapeKind.CopperGasPipe ||
                     item.ShapeKind == EntityShapeKind.CondensatePipe)
            {
                item.LengthM = item.GeomLengthMm / 1000.0;
            }
            else
            {
                // Polygon fittings (Elbow, Reducer, Tee, CustomPolygon)
                double effW = item.WidthMm > 0 ? item.WidthMm : item.GeomWidthMm;
                if (item.GeomLengthMm > 0)
                {
                    item.LengthM = item.GeomLengthMm / 1000.0;
                }
                else if (effW > 0 && item.PlanAreaMm2 > 0)
                {
                    item.LengthM = (item.PlanAreaMm2 / effW) / 1000.0;
                }
            }

            // Compute sheet thickness for HVAC / Fire smoke ducts
            bool isDuctSystem = (cfg.SystemType == MepSystemType.HvacDuct) ||
                                (cfg.SystemType == MepSystemType.FireProtection && !item.IsRound && item.WidthMm >= 150);

            double w = item.WidthMm > 0 ? item.WidthMm : item.GeomWidthMm;
            double h = item.HeightMm > 0 ? item.HeightMm : cfg.DefaultHeightMm;
            double d = item.DiameterMm > 0 ? item.DiameterMm : w;

            if (isDuctSystem)
            {
                double maxDim = item.IsRound ? d : Math.Max(w, h);
                item.SheetThicknessMm = GetDuctSheetThicknessMm(maxDim);
            }
            else
            {
                item.SheetThicknessMm = 0.0;
            }

            // Compute Surface Area (m2)
            if (isDuctSystem)
            {
                if (item.IsRound && d > 0)
                {
                    item.AreaM2 = Math.PI * (d / 1000.0) * item.LengthM;
                }
                else if (item.ShapeKind == EntityShapeKind.ShoeTap && item.GeomWidthMm > 0 && item.GeomWidth2Mm > 0 && item.GeomLengthMm > 0)
                {
                    // Right trapezoid (Shoe Tap / Gót giày): 1 straight side L + 1 angled side slant
                    double wSmallM = Math.Min(item.GeomWidthMm, item.GeomWidth2Mm) / 1000.0;
                    double wLargeM = Math.Max(item.GeomWidthMm, item.GeomWidth2Mm) / 1000.0;
                    double hm = h / 1000.0;
                    double lm = item.GeomLengthMm / 1000.0;
                    double slant = Math.Sqrt(lm * lm + Math.Pow(wLargeM - wSmallM, 2));
                    item.AreaM2 = (wSmallM + wLargeM) * lm + hm * (lm + slant);
                }
                else if (item.ShapeKind == EntityShapeKind.Reducer && item.GeomWidthMm > 0 && item.GeomWidth2Mm > 0 && item.GeomLengthMm > 0)
                {
                    double w1m = (item.WidthMm > 0 ? item.WidthMm : item.GeomWidthMm) / 1000.0;
                    double w2m = item.GeomWidth2Mm / 1000.0;
                    double hm = h / 1000.0;
                    double lm = item.GeomLengthMm / 1000.0;
                    double slant = Math.Sqrt(lm * lm + Math.Pow((w1m - w2m) * 0.5, 2));
                    // 2 trapezoidal faces (top+bottom) + 2 side faces (slant * H)
                    item.AreaM2 = (w1m + w2m) * lm + 2.0 * hm * slant;
                }
                else if ((item.ShapeKind == EntityShapeKind.Elbow ||
                          item.ShapeKind == EntityShapeKind.TeeOrCross ||
                          item.ShapeKind == EntityShapeKind.CustomPolygon) &&
                         item.PlanAreaMm2 > 0 && item.PlanPerimeterMm > 0)
                {
                    // Exact 3D sheet surface for any 2D polygon fitting of height H:
                    // Top + Bottom = 2 * PlanArea; Side walls = (Perimeter - openEnds * W) * H
                    double planAreaM2 = item.PlanAreaMm2 / 1000000.0;
                    int ends = item.OpenEndsCount > 0 ? item.OpenEndsCount : (item.ShapeKind == EntityShapeKind.TeeOrCross ? 3 : 2);
                    double sidePerimMm = Math.Max(0.0, item.PlanPerimeterMm - ends * w);
                    double sideAreaM2 = (sidePerimMm / 1000.0) * (h / 1000.0);
                    item.AreaM2 = 2.0 * planAreaM2 + sideAreaM2;
                }
                else if (w > 0 && h > 0)
                {
                    item.AreaM2 = 2.0 * ((w + h) / 1000.0) * item.LengthM;
                }
                else
                {
                    item.AreaM2 = 0.0;
                }
            }
            else if (cfg.SystemType == MepSystemType.ChillerPipe && cfg.InsulationThicknessMm > 0 && d > 0)
            {
                // Insulation outer surface area for Chiller pipe
                double outerDiaM = (d + 2.0 * cfg.InsulationThicknessMm) / 1000.0;
                item.AreaM2 = Math.PI * outerDiaM * item.LengthM;
            }
            else
            {
                // TMC / PCCC pipe / CTN: length is primary, area can be 0 or plan area
                item.AreaM2 = 0.0;
            }

            // Keep scaleToMm reference clean
            if (scaleToMm <= 0) item.AreaM2 = 0.0;
        }
    }
}
